using System.Globalization;
using Api.Filters;
using ClosedXML.Excel;
using Domain.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Api.Controllers;

/// <summary>
/// Distance Travelled report (Reports Management &gt; User): for one day, how far each field user
/// travelled and whether their phone sent a live location every 12 minutes after punch-in.
///
/// Distance is added up point to point in time order - punch-in, every live location, every
/// check-in and check-out, punch-out - never first-to-last. It is straight-line (GPS) distance
/// between consecutive points, so roads that wind make the real distance somewhat longer.
/// Two kinds of noise are left out: a point less than 50 m from the last counted point (a phone
/// standing still still drifts a few metres), and a single point that jumps far away and straight
/// back (a bad GPS fix). The "Route Points" sheet lists every point and whether it was counted.
/// </summary>
public sealed partial class ReportManagementController
{
    private const int LiveIntervalMinutes = 12;
    // A gap is late once it passes the 12-minute interval with room for the phone's own delay.
    private const int LateGapMinutes = 20;
    private const double MinMoveKm = 0.05;
    private const double SpikeKm = 2.0;
    private const double MaxKmPerHour = 150;

    [HttpGet("distance-travelled/export")]
    [RequirePermission("distance_travelled_report.export")]
    public async Task<IActionResult> ExportDistanceTravelled([FromQuery] DistanceTravelledFilter filter, CancellationToken cancellationToken)
    {
        if (filter.Date == default)
            return BadRequest(new { status = false, message = "Date is required." });
        if (filter.DesignationIds.Length == 0)
            return BadRequest(new { status = false, message = "Designation is required." });

        var actor = CurrentUserId();
        var employeeStatus = EmployeeStatus.Read(filter.EmployeeStatus);
        var visibleIds = (await _hr.GetVisibleUserIdsAsync(actor, includeInactive: true, cancellationToken)).Distinct().ToHashSet();
        var divisions = await _db.Divisions.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.DivisionName, cancellationToken);
        var branches = await _db.Branches.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.BranchName, cancellationToken);
        var designations = await _db.Designations.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.DesignationName, cancellationToken);
        var userNames = await _db.Users.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);

        var users = (await _db.Users.AsNoTracking().Where(x => visibleIds.Contains(x.Id) && !x.IsDeleted && x.DeletedAt == null)
                .ToListAsync(cancellationToken))
            .Where(x => (!filter.EmployeeId.HasValue || x.Id == filter.EmployeeId)
                && (filter.DivisionIds.Length == 0 || (x.DivisionId.HasValue && filter.DivisionIds.Contains(x.DivisionId.Value)))
                && x.DesignationId.HasValue && filter.DesignationIds.Contains(x.DesignationId.Value)
                && (!filter.BranchId.HasValue || UserHasBranch(x, filter.BranchId.Value))
                && EmployeeStatus.Matches(employeeStatus, x.Active)
                && ZoneOrder.IsSalesZone(Name(divisions, x.DivisionId)))
            .OrderBy(x => ZoneOrder.Rank(Name(divisions, x.DivisionId))).ThenBy(x => Name(divisions, x.DivisionId))
            .ThenBy(x => BranchName(x, branches)).ThenBy(x => x.Name)
            .ToList();

        var day = filter.Date.ToDateTime(TimeOnly.MinValue);
        var nextDay = day.AddDays(1);
        var dayText = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var nextDayText = nextDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var ids = string.Join(',', users.Select(x => x.Id.ToString(CultureInfo.InvariantCulture)));
        var attendanceRows = new List<Dictionary<string, object?>>();
        var liveRows = new List<Dictionary<string, object?>>();
        var visitRows = new List<Dictionary<string, object?>>();
        var cityRows = new List<Dictionary<string, object?>>();
        if (users.Count > 0)
        {
            attendanceRows = await Query($@"SELECT user_id, punchin_time, punchout_date, punchout_time, punchin_latitude, punchin_longitude,
punchout_latitude, punchout_longitude, working_type
FROM attendances WHERE deleted_at IS NULL AND user_id IN ({ids}) AND punchin_date = '{dayText}'", cancellationToken);
            liveRows = await Query($@"SELECT userid, latitude, longitude, [time]
FROM user_live_locations WHERE deleted_at IS NULL AND userid IN ({ids}) AND [time] >= '{dayText}' AND [time] < '{nextDayText}'", cancellationToken);
            visitRows = await Query($@"SELECT ci.user_id, ci.checkin_date, ci.checkin_time, ci.checkin_latitude, ci.checkin_longitude,
ci.checkout_date, ci.checkout_time, ci.checkout_latitude, ci.checkout_longitude, c.name AS customer_name
FROM check_in ci LEFT JOIN customers c ON c.id = ci.customer_id
WHERE ci.deleted_at IS NULL AND ci.user_id IN ({ids}) AND ci.checkin_date = '{dayText}'", cancellationToken);
            cityRows = await Query($@"SELECT a.userid, ct.city_name
FROM user_city_assigns a JOIN cities ct ON ct.id = a.city_id
WHERE a.deleted_at IS NULL AND a.userid IN ({ids})", cancellationToken);
        }

        var cities = cityRows.GroupBy(x => ULong(x, "userid"))
            .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => Str(x, "city_name")).Where(x => x.Length > 0).Distinct().OrderBy(x => x)));
        var now = DateTime.UtcNow.AddHours(5).AddMinutes(30);

        var reports = new List<DistanceUserReport>();
        foreach (var user in users)
        {
            var attendance = attendanceRows.Where(x => ULong(x, "user_id") == user.Id).ToList();
            DateTime? punchIn = attendance.Select(x => At(day, Obj(x, "punchin_time"))).Where(x => x.HasValue).OrderBy(x => x).FirstOrDefault();
            DateTime? punchOut = attendance.Select(x => After(At(day, Obj(x, "punchin_time")), At(day, Obj(x, "punchout_time")), DateOf(Obj(x, "punchout_date")))).Where(x => x.HasValue).OrderBy(x => x).LastOrDefault();
            var workingType = string.Join(", ", attendance.Select(x => Str(x, "working_type")).Where(x => x.Length > 0).Distinct());

            var points = new List<RoutePoint>();
            foreach (var row in attendance)
            {
                var inAt = At(day, Obj(row, "punchin_time"));
                if (inAt.HasValue && Coordinates(Str(row, "punchin_latitude"), Str(row, "punchin_longitude")) is { } pin)
                    points.Add(new RoutePoint(inAt.Value, 0, "Punch In", pin.Lat, pin.Lng));
                var outAt = After(inAt, At(day, Obj(row, "punchout_time")), DateOf(Obj(row, "punchout_date")));
                if (outAt.HasValue && Coordinates(Str(row, "punchout_latitude"), Str(row, "punchout_longitude")) is { } pout)
                    points.Add(new RoutePoint(outAt.Value, 4, "Punch Out", pout.Lat, pout.Lng));
            }

            // Live points count from punch-in to punch-out; before punch-in or after punch-out the
            // user was not on duty.
            var windowStart = punchIn ?? day;
            var windowEnd = punchOut ?? nextDay;
            var live = liveRows.Where(x => ULong(x, "userid") == user.Id)
                .Select(x => (Time: Obj(x, "time") is DateTime t ? t : (DateTime?)null, Point: Coordinates(Str(x, "latitude"), Str(x, "longitude"))))
                .Where(x => x.Time.HasValue && x.Time.Value >= windowStart && x.Time.Value <= windowEnd)
                .ToList();
            foreach (var item in live.Where(x => x.Point is not null))
                points.Add(new RoutePoint(item.Time!.Value, 1, "Live Location", item.Point!.Value.Lat, item.Point.Value.Lng));

            var visits = visitRows.Where(x => ULong(x, "user_id") == user.Id).ToList();
            foreach (var row in visits)
            {
                var customer = Str(row, "customer_name");
                var inAt = At(DateOf(Obj(row, "checkin_date")) ?? day, Obj(row, "checkin_time"));
                if (inAt.HasValue && Coordinates(Str(row, "checkin_latitude"), Str(row, "checkin_longitude")) is { } cin)
                    points.Add(new RoutePoint(inAt.Value, 2, "Check In" + (customer.Length > 0 ? " : " + customer : ""), cin.Lat, cin.Lng));
                // A check-out stamped on another day (the user forgot and closed the visit later)
                // is not part of this day's route.
                var checkoutDate = DateOf(Obj(row, "checkout_date"));
                var outAt = checkoutDate.HasValue && checkoutDate.Value != (DateOf(Obj(row, "checkin_date")) ?? day)
                    ? null
                    : After(inAt, At(DateOf(Obj(row, "checkin_date")) ?? day, Obj(row, "checkout_time")), null);
                if (outAt.HasValue && Coordinates(Str(row, "checkout_latitude"), Str(row, "checkout_longitude")) is { } cout)
                    points.Add(new RoutePoint(outAt.Value, 3, "Check Out" + (customer.Length > 0 ? " : " + customer : ""), cout.Lat, cout.Lng));
            }

            var route = MeasureRoute(points);

            // Tracking health: live points only, from punch-in to punch-out (or now, for a day still
            // in progress; or the last thing the user did, when they never punched out).
            var liveTimes = live.Select(x => x.Time!.Value).OrderBy(x => x).ToList();
            int expected = 0, gapsLate = 0, longestGap = 0;
            string status;
            if (!punchIn.HasValue)
            {
                status = IsLeave(workingType) ? "On Leave" : "Not Punched In";
            }
            else
            {
                var end = punchOut ?? (day == now.Date ? now : points.Select(x => x.Time).DefaultIfEmpty(punchIn.Value).Max());
                if (end < punchIn.Value) end = punchIn.Value;
                expected = (int)Math.Floor((end - punchIn.Value).TotalMinutes / LiveIntervalMinutes);
                var marks = new List<DateTime> { punchIn.Value };
                marks.AddRange(liveTimes);
                marks.Add(end);
                for (var i = 1; i < marks.Count; i++)
                {
                    var gap = (int)Math.Round((marks[i] - marks[i - 1]).TotalMinutes);
                    if (gap > LateGapMinutes) gapsLate++;
                    if (gap > longestGap) longestGap = gap;
                }
                status = liveTimes.Count == 0 ? (expected == 0 ? "Proper" : "Not Received") : gapsLate == 0 ? "Proper" : "Partial";
            }

            reports.Add(new DistanceUserReport(user.EmployeeCodes ?? string.Empty, user.Name, EmployeeStatus.Of(user.Active), user.Mobile ?? string.Empty,
                Name(designations, user.DesignationId), Name(divisions, user.DivisionId), BranchName(user, branches), cities.GetValueOrDefault(user.Id, string.Empty),
                Name(userNames, user.ReportingId), punchIn, punchOut, workingType,
                visits.Count, visits.Count(x => Obj(x, "checkout_time") is not null && (DateOf(Obj(x, "checkout_date")) is not { } outDay || outDay == (DateOf(Obj(x, "checkin_date")) ?? day))),
                expected, liveTimes.Count, gapsLate, longestGap, status, route.TotalKm, route.Points));
        }

        using var workbook = new XLWorkbook();
        WriteDistanceSummary(workbook.Worksheets.Add("Distance Travelled"), reports, day);
        WriteRoutePoints(workbook.Worksheets.Add("Route Points"), reports);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"Distance_travelled_report_{dayText}.xlsx");
    }

    private static void WriteDistanceSummary(IXLWorksheet sheet, IReadOnlyList<DistanceUserReport> reports, DateTime day)
    {
        var headers = new[]
        {
            "Employee Code", "Employee Name", "Employee Status", "Mobile", "Designation", "Zone", "Branch", "City", "Reporting Manager",
            "Date", "Punch In", "Punch Out", "Working Type", "Check-Ins", "Check-Outs",
            $"Live Points Expected (every {LiveIntervalMinutes} min)", "Live Points Received", "Tracking %",
            $"Gaps Over {LateGapMinutes} Min", "Longest Gap (Min)", "Tracking Status", "Distance Travelled (KM)",
        };
        for (var column = 0; column < headers.Length; column++) sheet.Cell(1, column + 1).Value = headers[column];
        var row = 2;
        foreach (var report in reports)
        {
            var tracking = report.Expected > 0 ? Math.Min(100m, Math.Round(report.Received * 100m / report.Expected, 1)) : (decimal?)null;
            WriteRow(sheet, row, new object?[]
            {
                report.EmployeeCode, report.Name, report.EmployeeStatus, report.Mobile, report.Designation, report.Zone, report.Branch, report.City, report.ReportingManager,
                day.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture), Clock(report.PunchIn), Clock(report.PunchOut), report.WorkingType,
                report.CheckIns, report.CheckOuts, report.Expected, report.Received, tracking.HasValue ? $"{tracking.Value:0.#} %" : "",
                report.GapsLate, report.LongestGap, report.Status, Math.Round(report.TotalKm, 2),
            });
            var statusCell = sheet.Cell(row, 21);
            statusCell.Style.Font.Bold = true;
            statusCell.Style.Font.FontColor = report.Status switch
            {
                "Proper" => XLColor.FromHtml("2E7D32"),
                "Partial" => XLColor.FromHtml("EF6C00"),
                "Not Received" => XLColor.FromHtml("C62828"),
                _ => XLColor.FromHtml("616161"),
            };
            row++;
        }

        sheet.Cell(row, 2).Value = "GRAND TOTAL";
        sheet.Cell(row, 14).Value = reports.Sum(x => x.CheckIns);
        sheet.Cell(row, 15).Value = reports.Sum(x => x.CheckOuts);
        sheet.Cell(row, 16).Value = reports.Sum(x => x.Expected);
        sheet.Cell(row, 17).Value = reports.Sum(x => x.Received);
        sheet.Cell(row, 22).Value = Math.Round(reports.Sum(x => x.TotalKm), 2);
        var total = sheet.Range(row, 1, row, headers.Length);
        total.Style.Font.Bold = true;
        total.Style.Fill.BackgroundColor = XLColor.FromHtml("43A047");
        total.Style.Font.FontColor = XLColor.White;
        StyleSheet(sheet, headers.Length, row);
    }

    private static void WriteRoutePoints(IXLWorksheet sheet, IReadOnlyList<DistanceUserReport> reports)
    {
        var headers = new[] { "Employee Code", "Employee Name", "Time", "Point", "Latitude", "Longitude", "KM From Previous Point", "Running KM", "Counted" };
        for (var column = 0; column < headers.Length; column++) sheet.Cell(1, column + 1).Value = headers[column];
        var row = 2;
        foreach (var report in reports)
        {
            foreach (var point in report.Points)
            {
                WriteRow(sheet, row++, new object?[]
                {
                    report.EmployeeCode, report.Name, point.Time.ToString("hh:mm:ss tt", CultureInfo.InvariantCulture), point.Label,
                    Math.Round(point.Lat, 6), Math.Round(point.Lng, 6), Math.Round(point.StepKm, 3), Math.Round(point.RunningKm, 2), point.Counted,
                });
            }
        }
        StyleSheet(sheet, headers.Length, row - 1);
    }

    private static void StyleSheet(IXLWorksheet sheet, int columns, int lastRow)
    {
        var header = sheet.Range(1, 1, 1, columns);
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("1E88E5");
        header.Style.Font.Bold = true;
        header.Style.Font.FontColor = XLColor.White;
        header.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        header.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        header.Style.Alignment.WrapText = true;
        sheet.Row(1).Height = 30;
        var used = sheet.Range(1, 1, Math.Max(lastRow, 1), columns);
        used.Style.Font.FontName = "Calibri";
        used.Style.Font.FontSize = 9;
        sheet.SheetView.FreezeRows(1);
        sheet.Columns().AdjustToContents(8, 40);
    }

    /// <summary>Adds the route up point to point in time order, leaving out GPS noise.</summary>
    private static (double TotalKm, List<MeasuredPoint> Points) MeasureRoute(List<RoutePoint> points)
    {
        var ordered = points.OrderBy(x => x.Time).ThenBy(x => x.Order).ToList();
        var measured = new List<MeasuredPoint>();
        if (ordered.Count == 0) return (0, measured);

        // A single fix that jumps far away and straight back is a bad GPS reading, not travel.
        var spike = new bool[ordered.Count];
        for (var i = 1; i < ordered.Count - 1; i++)
        {
            var previous = ordered[i - 1];
            var current = ordered[i];
            var next = ordered[i + 1];
            var outKm = Haversine(previous, current);
            var backKm = Haversine(current, next);
            var hours = Math.Max((current.Time - previous.Time).TotalHours, 1.0 / 3600);
            if (outKm > SpikeKm && backKm > SpikeKm && outKm / hours > MaxKmPerHour && Haversine(previous, next) < outKm / 2)
                spike[i] = true;
        }

        double total = 0;
        RoutePoint? anchor = null;
        for (var i = 0; i < ordered.Count; i++)
        {
            var point = ordered[i];
            if (anchor is null)
            {
                if (spike[i]) { measured.Add(new MeasuredPoint(point.Time, point.Label, point.Lat, point.Lng, 0, total, "No - GPS jump")); continue; }
                anchor = point;
                measured.Add(new MeasuredPoint(point.Time, point.Label, point.Lat, point.Lng, 0, total, "Start"));
                continue;
            }
            var km = Haversine(anchor.Value, point);
            if (spike[i])
            {
                measured.Add(new MeasuredPoint(point.Time, point.Label, point.Lat, point.Lng, 0, total, "No - GPS jump"));
                continue;
            }
            if (km < MinMoveKm)
            {
                measured.Add(new MeasuredPoint(point.Time, point.Label, point.Lat, point.Lng, 0, total, "No - under 50 m"));
                continue;
            }
            total += km;
            anchor = point;
            measured.Add(new MeasuredPoint(point.Time, point.Label, point.Lat, point.Lng, km, total, "Yes"));
        }
        return (total, measured);
    }

    private static double Haversine(RoutePoint a, RoutePoint b)
    {
        const double earthKm = 6371.0088;
        double Rad(double degrees) => degrees * Math.PI / 180;
        var dLat = Rad(b.Lat - a.Lat);
        var dLng = Rad(b.Lng - a.Lng);
        var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(Rad(a.Lat)) * Math.Cos(Rad(b.Lat)) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return 2 * earthKm * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    /// <summary>Reads a stored latitude/longitude pair. Some rows hold the two swapped; in India the
    /// latitude (about 6-37) is always the smaller number, so the pair is put right by value.
    /// A point outside India is dropped.</summary>
    private static (double Lat, double Lng)? Coordinates(string latitude, string longitude)
    {
        if (!double.TryParse(latitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
            || !double.TryParse(longitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lng)) return null;
        if (lat == 0 || lng == 0 || Math.Abs(lat) > 180 || Math.Abs(lng) > 180) return null;
        if (lat > lng) (lat, lng) = (lng, lat);
        // Only points inside India count: anything else is an emulator, a test or a broken fix.
        if (lat < 6 || lat > 38 || lng < 68 || lng > 98) return null;
        return (lat, lng);
    }

    private static DateTime? DateOf(object? value) => value switch
    {
        DateTime dateTime => dateTime.Date,
        DateOnly date => date.ToDateTime(TimeOnly.MinValue),
        _ => null,
    };

    private static DateTime? At(DateTime date, object? time) => time switch
    {
        TimeSpan span => date.Date + span,
        TimeOnly only => date.Date + only.ToTimeSpan(),
        DateTime dateTime => date.Date + dateTime.TimeOfDay,
        _ => null,
    };

    /// <summary>The punch-out / check-out moment. Stored out-dates are not reliable (old rows carry
    /// the next day on a same-day punch-out), so the time goes on the in-day. Only when it is
    /// earlier than the in-time does the out-date decide: the next day means work past midnight,
    /// otherwise the clock was a few minutes off and the out is taken as the in-time.</summary>
    private static DateTime? After(DateTime? start, DateTime? end, DateTime? outDate)
    {
        if (!end.HasValue || !start.HasValue || end.Value >= start.Value) return end;
        return outDate.HasValue && outDate.Value.Date == start.Value.Date.AddDays(1) ? end.Value.AddDays(1) : start;
    }

    private static string Clock(DateTime? value) => value?.ToString("hh:mm tt", CultureInfo.InvariantCulture) ?? "";

    private static bool IsLeave(string workingType) =>
        workingType.Contains("Leave", StringComparison.OrdinalIgnoreCase) || workingType.Contains("Holiday", StringComparison.OrdinalIgnoreCase);

    private readonly record struct RoutePoint(DateTime Time, int Order, string Label, double Lat, double Lng);

    private sealed record MeasuredPoint(DateTime Time, string Label, double Lat, double Lng, double StepKm, double RunningKm, string Counted);

    private sealed record DistanceUserReport(string EmployeeCode, string Name, string EmployeeStatus, string Mobile, string Designation,
        string Zone, string Branch, string City, string ReportingManager, DateTime? PunchIn, DateTime? PunchOut, string WorkingType,
        int CheckIns, int CheckOuts, int Expected, int Received, int GapsLate, int LongestGap, string Status, double TotalKm,
        List<MeasuredPoint> Points);
}

public sealed class DistanceTravelledFilter
{
    /// <summary>"Y", "N" or nothing at all - see Domain.Services.EmployeeStatus.</summary>
    [FromQuery(Name = "employee_status")] public string? EmployeeStatus { get; set; }
    [FromQuery(Name = "employee_id")] public ulong? EmployeeId { get; set; }
    [FromQuery(Name = "division_id")] public ulong[] DivisionIds { get; set; } = [];
    [FromQuery(Name = "branch_id")] public ulong? BranchId { get; set; }
    [FromQuery(Name = "designation_id")] public ulong[] DesignationIds { get; set; } = [];
    [FromQuery(Name = "date")] public DateOnly Date { get; set; }
}
