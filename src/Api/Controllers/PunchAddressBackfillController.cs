using System.Globalization;
using System.Security.Claims;
using Api.Services;
using Domain.Entities;
using Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Api.Controllers;

/// <summary>
/// One-time clean-up: fills the address on attendances saved with coordinates only. New punches
/// get theirs as they are saved. Superadmin only, a few rows per call; the caller passes the
/// returned next_after_id back until done is true. Only blank addresses are ever written.
/// </summary>
[ApiController]
[Authorize]
[Route("api/attendances/missing-addresses")]
public sealed class PunchAddressBackfillController : ControllerBase
{
    private const int MaxRowsPerCall = 10;
    // The key-free map service allows one request a second.
    private static readonly TimeSpan LookupGap = TimeSpan.FromMilliseconds(1100);
    private static readonly SemaphoreSlim OneRunAtATime = new(1, 1);

    private readonly AppDbContext _dbContext;
    private readonly AddressLookupService _addressLookup;

    public PunchAddressBackfillController(AppDbContext dbContext, AddressLookupService addressLookup)
    {
        _dbContext = dbContext;
        _addressLookup = addressLookup;
    }

    /// <summary>How many rows are waiting. Changes nothing.</summary>
    [HttpGet]
    public async Task<IActionResult> Count(CancellationToken cancellationToken)
    {
        if (!IsSuperAdmin()) return Forbid();
        return Ok(new
        {
            status = "success",
            rows = await Waiting().CountAsync(cancellationToken),
            first_date = await Waiting().MinAsync(x => (DateTime?)x.PunchinDate, cancellationToken),
            last_date = await Waiting().MaxAsync(x => (DateTime?)x.PunchinDate, cancellationToken)
        });
    }

    [HttpPost]
    public async Task<IActionResult> Fill([FromQuery(Name = "after_id")] ulong afterId = 0, [FromQuery] int limit = 5, CancellationToken cancellationToken = default)
    {
        if (!IsSuperAdmin()) return Forbid();
        if (!await OneRunAtATime.WaitAsync(0, cancellationToken))
            return Conflict(new { status = "error", message = "Another run is in progress." });

        try
        {
            var take = Math.Clamp(limit, 1, MaxRowsPerCall);
            var rows = await Waiting().Where(x => x.Id > afterId).OrderBy(x => x.Id).Take(take)
                .Select(x => new { x.Id, x.PunchinLatitude, x.PunchinLongitude, x.PunchinAddress, x.PunchoutLatitude, x.PunchoutLongitude, x.PunchoutAddress })
                .ToListAsync(cancellationToken);

            var filled = new List<object>();
            var notFound = new List<object>();
            foreach (var row in rows)
            {
                if (IsMissing(row.PunchinAddress, row.PunchinLatitude, row.PunchinLongitude))
                {
                    var address = await Find(row.PunchinLatitude, row.PunchinLongitude, cancellationToken);
                    var saved = address.Length > 0 && await _dbContext.Attendances
                        .Where(x => x.Id == row.Id && (x.PunchinAddress == null || x.PunchinAddress == ""))
                        .ExecuteUpdateAsync(set => set.SetProperty(x => x.PunchinAddress, address), cancellationToken) > 0;
                    (saved ? filled : notFound).Add(new { id = row.Id, type = "punchin", latitude = row.PunchinLatitude, longitude = row.PunchinLongitude, address });
                }

                if (IsMissing(row.PunchoutAddress, row.PunchoutLatitude, row.PunchoutLongitude))
                {
                    var address = await Find(row.PunchoutLatitude, row.PunchoutLongitude, cancellationToken);
                    var saved = address.Length > 0 && await _dbContext.Attendances
                        .Where(x => x.Id == row.Id && (x.PunchoutAddress == null || x.PunchoutAddress == ""))
                        .ExecuteUpdateAsync(set => set.SetProperty(x => x.PunchoutAddress, address), cancellationToken) > 0;
                    (saved ? filled : notFound).Add(new { id = row.Id, type = "punchout", latitude = row.PunchoutLatitude, longitude = row.PunchoutLongitude, address });
                }
            }

            return Ok(new
            {
                status = "success",
                filled,
                not_found = notFound,
                next_after_id = rows.Count > 0 ? rows[^1].Id : afterId,
                done = rows.Count < take
            });
        }
        finally
        {
            OneRunAtATime.Release();
        }
    }

    private IQueryable<Attendance> Waiting() => _dbContext.Attendances.AsNoTracking().Where(x =>
        ((x.PunchinAddress == null || x.PunchinAddress == "")
            && x.PunchinLatitude != null && x.PunchinLatitude != "" && x.PunchinLongitude != null && x.PunchinLongitude != "")
        || ((x.PunchoutAddress == null || x.PunchoutAddress == "")
            && x.PunchoutLatitude != null && x.PunchoutLatitude != "" && x.PunchoutLongitude != null && x.PunchoutLongitude != ""));

    private static bool IsMissing(string? address, string? latitude, string? longitude) =>
        string.IsNullOrEmpty(address) && !string.IsNullOrEmpty(latitude) && !string.IsNullOrEmpty(longitude);

    private async Task<string> Find(string? latitude, string? longitude, CancellationToken cancellationToken)
    {
        // Some older rows hold the two the wrong way round.
        var (lat, lng) = BeatRouteOptimizerController.ResolvePair(latitude, longitude);
        if (!lat.HasValue || !lng.HasValue) return string.Empty;
        await Task.Delay(LookupGap, cancellationToken);
        return await _addressLookup.FindAsync(
            lat.Value.ToString(CultureInfo.InvariantCulture), lng.Value.ToString(CultureInfo.InvariantCulture), cancellationToken);
    }

    private bool IsSuperAdmin() =>
        User.Claims.Any(claim => claim.Type == ClaimTypes.Role
            && string.Equals(claim.Value, "superadmin", StringComparison.OrdinalIgnoreCase));
}
