using System.Data;
using System.Globalization;
using System.Text.Json;
using Application.DTOs.Customers;
using Application.Common;
using Application.Interfaces.Repositories;
using Infrastructure.Caching;
using Domain.Constants;
using Domain.Entities;
using Domain.Services;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Shared.Json;
using Shared.Exceptions;

namespace Infrastructure.Repositories;

public sealed class CustomerRepository : ICustomerRepository
{
    private const int MaxRows = 50000;
    private const ulong DistributorCustomerType = 1;
    private const string DistributorRoleName = "Distributor";
    private const string GuardName = "users";
    private static readonly string[] DistributorPermissions =
    [
        "dashboard.view",
        "scheme.view",
        "invoice_transaction.view",
        "invoice_transaction.create"
    ];
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly AppDbContext _dbContext;

    private readonly CustomerKycIndex _kycIndex;

    public CustomerRepository(AppDbContext dbContext, CustomerKycIndex kycIndex)
    {
        _dbContext = dbContext;
        _kycIndex = kycIndex;
    }

    public async Task<PagedResult<CustomerDto>> GetCustomersAsync(CustomerListFilterDto filter, CancellationToken cancellationToken)
    {
        var query = _dbContext.Customers.AsNoTracking().Where(x => x.DeletedAt == null);

        var dealerCustomerId = await DealerCustomerIdAsync(filter.ActorUserId, cancellationToken);
        query = PinToDealer(query, dealerCustomerId);

        query = await ApplyReportingScopeAsync(query, filter.ActorUserId, dealerCustomerId, cancellationToken);

        if (filter.CustomerType.HasValue) query = query.Where(x => x.CustomerType == filter.CustomerType);
        if (!string.IsNullOrWhiteSpace(filter.Active)) query = query.Where(x => x.Active == NormalizeActive(filter.Active));
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var search = filter.Search.Trim();
            query = query.Where(x =>
                x.Name.Contains(search)
                || (x.Mobile != null && x.Mobile.Contains(search))
                || (x.Email != null && x.Email.Contains(search))
                || x.CustomerCode.Contains(search)
                || (x.CustomFields != null && x.CustomFields.Contains(search)));
        }

        if (!string.IsNullOrWhiteSpace(filter.OwnerName))
        {
            var ownerName = filter.OwnerName.Trim();
            query = query.Where(x => x.CustomFields != null && EF.Functions.Like(x.CustomFields, $"%\"owner_name\":%{ownerName}%"));
        }
        if (!string.IsNullOrWhiteSpace(filter.ShopName))
        {
            var shopName = filter.ShopName.Trim();
            query = query.Where(x => x.Name.Contains(shopName) || (x.CustomFields != null && EF.Functions.Like(x.CustomFields, $"%\"shop_name\":%{shopName}%")));
        }
        if (!string.IsNullOrWhiteSpace(filter.Mobile))
        {
            var mobile = filter.Mobile.Trim();
            query = query.Where(x => (x.Mobile != null && x.Mobile.Contains(mobile)) || (x.CustomFields != null && x.CustomFields.Contains(mobile)));
        }
        if (filter.BeatId.HasValue)
        {
            var beatId = filter.BeatId.Value.ToString();
            query = query.Where(x => x.CustomFields != null &&
                (EF.Functions.Like(x.CustomFields, $"%\"beat_id\":\"{beatId}\"%") || EF.Functions.Like(x.CustomFields, $"%\"beat_id\":{beatId},%") || EF.Functions.Like(x.CustomFields, $"%\"beat_id\":{beatId}}}%")));
        }
        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            // The stored custom_fields JSON is inconsistently spaced ("status":"X" vs
            // "status": "X"), so strip spaces before matching - otherwise the space-less LIKE
            // silently drops most rows (the listing read far fewer than the export derived).
            var status = filter.Status.Trim().ToUpperInvariant();
            if (status == "PENDING")
            {
                // A retailer with no stored status - the "status" key missing, blank, or "-" -
                // is Pending, the same default the export's status column uses (RetailerApprovalStatus)
                // and the status a newly created retailer gets. Count those here too, otherwise the
                // Pending filter under-reports every legacy retailer that was never reviewed (the
                // listing showed 72 while the export derived far more for the same set).
                query = query.Where(x =>
                    x.CustomFields == null
                    || !EF.Functions.Like(x.CustomFields.Replace(" ", ""), "%\"status\":%")
                    || EF.Functions.Like(x.CustomFields.Replace(" ", ""), "%\"status\":\"\"%")
                    || EF.Functions.Like(x.CustomFields.Replace(" ", ""), "%\"status\":\"-\"%")
                    || EF.Functions.Like(x.CustomFields.Replace(" ", ""), "%\"status\":\"PENDING\"%"));
            }
            else
            {
                query = query.Where(x => x.CustomFields != null && EF.Functions.Like(x.CustomFields.Replace(" ", ""), $"%\"status\":\"{status}\"%"));
            }
        }
        if (filter.StartDate.HasValue) query = query.Where(x => x.CreatedAt >= filter.StartDate.Value.Date);
        if (filter.EndDate.HasValue) query = query.Where(x => x.CreatedAt < filter.EndDate.Value.Date.AddDays(1));
        query = query.WhereFinancialYear(filter.FinancialYear, x => x.CreatedAt);

        if (filter.DealerId.HasValue)
        {
            // A dealer's customers: every customer mapped to it as the domestic or the agri
            // dealer - the two differ on a couple of hundred retailers - and every customer
            // whose parent it is. Compared as numbers, so one id can never match as the
            // prefix of a longer one. The dealer itself is not one of its own customers.
            // The LIKE only narrows which rows get their JSON parsed; the JSON_VALUE check
            // still decides. Measured on 14,148 customers: 934 ms without it, 609 ms with it.
            var dealerCustomerIds = await QueryULongListAsync(@"SELECT id FROM customers
WHERE deleted_at IS NULL AND id <> {0}
AND (parent_id = {0}
  OR (custom_fields LIKE {1}
      AND (TRY_CONVERT(decimal(20,0), NULLIF(JSON_VALUE(custom_fields, '$.distributor_name'), '')) = {0}
        OR TRY_CONVERT(decimal(20,0), NULLIF(JSON_VALUE(custom_fields, '$.agri_distributor'), '')) = {0}
        OR TRY_CONVERT(decimal(20,0), NULLIF(JSON_VALUE(custom_fields, '$.dealer_name'), '')) = {0})))",
                [filter.DealerId.Value, $"%{filter.DealerId.Value}%"], cancellationToken);
            query = dealerCustomerIds.Count == 0 ? query.Where(_ => false) : query.Where(x => dealerCustomerIds.Contains(x.Id));
        }

        if (filter.StateId.HasValue)
        {
            var stateId = filter.StateId.Value;
            var addressCustomerIds = await QueryULongListAsync(
                "SELECT DISTINCT customer_id FROM addresses WHERE deleted_at IS NULL AND customer_id IS NOT NULL AND state_id = {0}",
                [stateId], cancellationToken);
            query = query.Where(x => addressCustomerIds.Contains(x.Id) || (x.CustomFields != null &&
                (EF.Functions.Like(x.CustomFields, $"%\"state_id\":\"{stateId}\"%") ||
                 EF.Functions.Like(x.CustomFields, $"%\"state_id\":{stateId},%") ||
                 EF.Functions.Like(x.CustomFields, $"%\"state_id\":{stateId}}}%") ||
                 EF.Functions.Like(x.CustomFields, $"%\"billing_state\":\"{stateId}\"%"))));
        }
        if (filter.CityId.HasValue)
        {
            var cityId = filter.CityId.Value;
            var addressCustomerIds = await QueryULongListAsync(
                "SELECT DISTINCT customer_id FROM addresses WHERE deleted_at IS NULL AND customer_id IS NOT NULL AND city_id = {0}",
                [cityId], cancellationToken);
            query = query.Where(x => addressCustomerIds.Contains(x.Id) || (x.CustomFields != null &&
                (EF.Functions.Like(x.CustomFields, $"%\"city_id\":\"{cityId}\"%") ||
                 EF.Functions.Like(x.CustomFields, $"%\"city_id\":{cityId},%") ||
                 EF.Functions.Like(x.CustomFields, $"%\"city_id\":{cityId}}}%") ||
                 EF.Functions.Like(x.CustomFields, $"%\"billing_city\":\"{cityId}\"%"))));
        }
        if (filter.PincodeId.HasValue) query = query.Where(x => x.CustomFields != null && EF.Functions.Like(x.CustomFields, $"%\"pincode_id\":\"{filter.PincodeId.Value}\"%"));
        if (filter.UserId.HasValue)
        {
            var userId = filter.UserId.Value.ToString();
            var assignedCustomerIds = await QueryULongListAsync(
                @"SELECT DISTINCT customer_id
FROM employee_details
WHERE user_id = {0}
  AND customer_id IS NOT NULL
  AND deleted_at IS NULL
  AND active = 'Y'",
                [filter.UserId.Value], cancellationToken);
            query = query.Where(x => assignedCustomerIds.Contains(x.Id) || (x.CustomFields != null &&
                (EF.Functions.Like(x.CustomFields, $"%\"employee_id\":\"{userId}\"%")
                 || EF.Functions.Like(x.CustomFields, $"%\"employee_id\":{userId},%")
                 || EF.Functions.Like(x.CustomFields, $"%\"employee_id\":{userId}}}%")
                 || EF.Functions.Like(x.CustomFields, $"%\"employee_id\":[%{userId}%]%")
                 || EF.Functions.Like(x.CustomFields, $"%\"sales_executive_id\":\"{userId}\"%")
                 || EF.Functions.Like(x.CustomFields, $"%\"sales_executive_id\":{userId},%")
                 || EF.Functions.Like(x.CustomFields, $"%\"sales_executive_id\":{userId}}}%"))));
        }

        if (filter.DesignationIds is { Length: > 0 })
        {
            var designationIds = filter.DesignationIds.Distinct().ToArray();
            var placeholders = string.Join(',', designationIds.Select((_, index) => "{" + index + "}"));
            var customerIds = await QueryULongListAsync($@"
SELECT DISTINCT ed.customer_id
FROM employee_details ed
INNER JOIN users u ON u.id = ed.user_id AND u.deleted_at IS NULL
WHERE ed.deleted_at IS NULL AND ed.customer_id IS NOT NULL AND u.designation_id IN ({placeholders})
UNION
SELECT DISTINCT c.id
FROM customers c
INNER JOIN users u ON u.id = c.created_by AND u.deleted_at IS NULL
WHERE c.deleted_at IS NULL AND u.designation_id IN ({placeholders})", designationIds.Cast<object?>().ToArray(), cancellationToken);
            query = customerIds.Count == 0 ? query.Where(_ => false) : query.Where(x => customerIds.Contains(x.Id));
        }

        var total = await query.LongCountAsync(cancellationToken);
        var page = Pagination.Page(filter.Page);
        var pageSize = Pagination.PageSize(filter.PageSize);
        var ordered = query.OrderByDescending(x => x.Id);
        var pagedQuery = filter.Unpaged
            ? ordered.Take(MaxRows)
            : ordered.Skip((page - 1) * pageSize).Take(pageSize);

        var rows = await pagedQuery
            .Select(x => new
            {
                Customer = x,
                CreatedByName = _dbContext.Users.Where(user => user.Id == x.CreatedBy).Select(user => user.Name).FirstOrDefault(),
                ParentName = _dbContext.Customers.Where(parent => parent.Id == x.ParentId).Select(parent => parent.Name).FirstOrDefault()
            })
            .ToListAsync(cancellationToken);

        var listActorUnrestricted = await ReportingVisibility.HasUnrestrictedDataScopeAsync(_dbContext, filter.ActorUserId, cancellationToken);
        var customers = rows.Select(row =>
        {
            var dto = ToCustomerDto(row.Customer, row.CreatedByName, row.ParentName);
            dto.CanReviewApproval = CanReviewApproval(row.Customer, filter.ActorUserId, listActorUnrestricted);
            return dto;
        }).ToList();
        await AttachAddressFallbackAsync(customers, cancellationToken);
        await AttachAddressNamesAsync(customers, cancellationToken);
        await AttachAssignmentFallbackAsync(customers, cancellationToken);
        await AttachLookupNamesAsync(customers, cancellationToken);
        return new PagedResult<CustomerDto>(customers, total, page, filter.Unpaged ? customers.Count : pageSize);
    }

    /// <summary>The KYC screen's listing: the same customers, read for their paperwork.
    ///
    /// Every question this screen asks - is the file in, are the details in, has it been
    /// signed off, which dealer is it under - is answered from <see cref="CustomerKycIndex"/>
    /// rather than from SQL. Asking the database instead would mean a LIKE pattern per field
    /// spelling per document against an nvarchar(max) column, which is where the seconds went
    /// before. The index is read once and reused, so the listing, the tiles and the filters
    /// all come back together.
    ///
    /// The tiles are counted after every filter except the KYC stage itself - a tile is a
    /// filter, and picking one must not empty the others.</summary>
    /// <summary>Read from the same index the KYC screen lists from, so the export can never
    /// disagree with it. A document with nothing uploaded or entered and no review reads Not
    /// Started; one submitted but not yet reviewed reads Pending - the screen's own wording.</summary>
    /// <summary>
    /// The scheme on each retailer's most recent invoice.
    ///
    /// "Most recent" is the latest invoice date, and the highest id where two share a date -
    /// the last one raised. Its loyalty scheme's name is returned; a retailer with no
    /// invoice, or whose last invoice carries no scheme, is simply left out, so the export
    /// cell reads blank. new_invoices is not soft-deleted, so there is no deleted filter.
    /// </summary>
    public async Task<IReadOnlyDictionary<ulong, string>> GetLastInvoiceSchemeNamesAsync(IReadOnlyCollection<ulong> retailerIds, CancellationToken cancellationToken)
    {
        if (retailerIds.Count == 0) return new Dictionary<ulong, string>();
        var ids = retailerIds.ToHashSet();

        var invoices = await _dbContext.NewInvoices.AsNoTracking()
            .Where(x => ids.Contains(x.SecondaryCustomerId))
            .Select(x => new { x.SecondaryCustomerId, x.InvoiceDate, x.Id, x.LoyaltySchemeId })
            .ToListAsync(cancellationToken);

        var lastByRetailer = invoices
            .GroupBy(x => x.SecondaryCustomerId)
            .Select(group => group.OrderByDescending(x => x.InvoiceDate).ThenByDescending(x => x.Id).First())
            .Where(x => x.LoyaltySchemeId.HasValue)
            .ToList();
        if (lastByRetailer.Count == 0) return new Dictionary<ulong, string>();

        var schemeIds = lastByRetailer.Select(x => x.LoyaltySchemeId!.Value).Distinct().ToArray();
        var schemeNames = await _dbContext.LoyaltySchemes.AsNoTracking()
            .Where(x => schemeIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.SchemeName, cancellationToken);

        return lastByRetailer
            .Where(x => schemeNames.ContainsKey(x.LoyaltySchemeId!.Value))
            .ToDictionary(x => x.SecondaryCustomerId, x => schemeNames[x.LoyaltySchemeId!.Value]);
    }

    public async Task<IReadOnlyDictionary<ulong, CustomerKycExportStateDto>> GetKycExportStatesAsync(IReadOnlyCollection<ulong> customerIds, CancellationToken cancellationToken)
    {
        var wanted = customerIds.ToHashSet();
        var snapshot = await _kycIndex.GetAsync(cancellationToken);
        return snapshot.Entries
            .Where(entry => wanted.Contains(entry.Id))
            .ToDictionary(
                entry => entry.Id,
                entry => new CustomerKycExportStateDto
                {
                    Stage = entry.Stage,
                    DocumentStatus = entry.Documents.ToDictionary(
                        document => document.Key,
                        document => document.Status == CustomerKycEntry.StatusApproved ? "Approved"
                            : document.Status == CustomerKycEntry.StatusRejected ? "Rejected"
                            : document.Uploaded || document.DetailsFilled ? "Pending"
                            : "Not Started",
                        StringComparer.OrdinalIgnoreCase),
                    DocumentRemark = entry.Documents
                        .Where(document => document.Status == CustomerKycEntry.StatusRejected
                            && !string.IsNullOrWhiteSpace(document.Remark))
                        .ToDictionary(document => document.Key, document => document.Remark!.Trim(),
                            StringComparer.OrdinalIgnoreCase)
                });
    }

    public async Task<CustomerKycListResultDto> GetKycListAsync(CustomerKycFilterDto filter, CancellationToken cancellationToken)
    {
        var snapshot = await _kycIndex.GetAsync(cancellationToken);
        IEnumerable<CustomerKycEntry> entries = snapshot.Entries;

        // A dealer login sees its own record and the retailers mapped to it, nothing else.
        var dealerLoginCustomerId = await DealerCustomerIdAsync(filter.ActorUserId, cancellationToken);
        if (dealerLoginCustomerId.HasValue)
        {
            var dealerId = dealerLoginCustomerId.Value;
            entries = entries.Where(entry => entry.Id == dealerId || entry.DealerIds.Contains(dealerId));
        }
        else if (!await ReportingVisibility.HasUnrestrictedDataScopeAsync(_dbContext, filter.ActorUserId, cancellationToken))
        {
            if (_scope is null || _scopedFor != filter.ActorUserId)
            {
                _scope = await ResolveScopeAsync(filter.ActorUserId, cancellationToken);
                _scopedFor = filter.ActorUserId;
            }

            var (visibleUserIds, customerIds) = _scope.Value;
            entries = visibleUserIds.Count == 0
                ? []
                : entries.Where(entry => customerIds.Contains(entry.Id)
                    || (entry.CreatedBy.HasValue && visibleUserIds.Contains(entry.CreatedBy.Value)));
        }

        if (filter.CustomerType.HasValue) entries = entries.Where(entry => entry.CustomerType == filter.CustomerType);
        entries = entries.WhereFinancialYear(filter.FinancialYear, entry => entry.CreatedAt);
        // A customer switched off in the master is out of the KYC screen - both the tiles and
        // the list - the same as everywhere else outside Customers Management itself. Asking
        // for a particular Active value still answers exactly that.
        var kycActive = string.IsNullOrWhiteSpace(filter.Active) ? "Y" : NormalizeActive(filter.Active);
        entries = entries.Where(entry => entry.Active == kycActive);

        // The dealer filter answers "show me this dealer's retailers", so the dealer's own
        // record is not one of them.
        if (filter.DealerCustomerId is > 0)
        {
            var dealerId = filter.DealerCustomerId.Value;
            entries = entries.Where(entry => entry.DealerIds.Contains(dealerId));
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var search = filter.Search.Trim().ToLowerInvariant();
            entries = entries.Where(entry => entry.SearchText.Contains(search, StringComparison.Ordinal));
        }

        var filtered = entries as IList<CustomerKycEntry> ?? entries.ToList();

        // Active customers: retailers who have submitted at least one loyalty invoice - any
        // approval stage, any date, the same rule as "No. of Active Retailers" in the Loyalty
        // Performance Report. Dealers do not submit invoices, so they are never counted here.
        // new_invoices has no deleted_at; a removed invoice is gone from the table.
        var invoicingCustomerIds = (await _dbContext.NewInvoices.AsNoTracking()
                .Select(invoice => invoice.SecondaryCustomerId)
                .Distinct()
                .ToListAsync(cancellationToken))
            .ToHashSet();
        var invoiceActive = filtered
            .Where(entry => entry.CustomerType != DistributorCustomerType && invoicingCustomerIds.Contains(entry.Id))
            .ToList();

        var summary = KycSummary(filtered);
        var activeSummary = KycSummary(invoiceActive);

        var stage = filter.KycStatus?.Trim().ToLowerInvariant();
        IList<CustomerKycEntry> scoped = filter.InvoiceActive ? invoiceActive : filtered;
        IEnumerable<CustomerKycEntry> rows = scoped;
        if (!string.IsNullOrWhiteSpace(stage) && stage != "all")
        {
            rows = stage == CustomerKycEntry.StatusRejected
                ? scoped.Where(entry => entry.RejectedCount > 0)
                : scoped.Where(entry => entry.Stage == stage);
        }

        var ordered = rows
            .OrderBy(KycSortGroup)
            .ThenBy(KycSortStanding)
            .ThenByDescending(KycPendingCount)
            .ThenByDescending(entry => entry.Id)
            .ToList();
        var total = ordered.Count;
        var page = Pagination.Page(filter.Page);
        var pageSize = Pagination.PageSize(filter.PageSize);
        // The work order: see KycSortGroup / KycSortStanding. Newest customer first within a rank.
        var pageEntries = (filter.Unpaged ? ordered.Take(MaxRows) : ordered.Skip((page - 1) * pageSize).Take(pageSize))
            .ToList();

        // The dealer a customer is mapped to is held as an id, and its name is another row in
        // the same index. The dealers are a few hundred rows, so they are turned into a lookup
        // once rather than scanned per customer.
        var dealerNames = snapshot.Entries
            .Where(entry => entry.CustomerType == DistributorCustomerType)
            .GroupBy(entry => entry.Id)
            .ToDictionary(group => group.Key, group => group.First().FirmName);

        var items = pageEntries.Select(entry => ToKycListItem(entry, dealerNames)).ToList();

        return new CustomerKycListResultDto(
            new PagedResult<CustomerKycListItemDto>(items, total, page, filter.Unpaged ? items.Count : pageSize),
            summary,
            activeSummary);
    }

    // The KYC listing is a work queue, ordered the way the reviewers work it:
    //   1. every document submitted (Awaiting Review or Fully Approved), then Partly Submitted,
    //      then Not Started;
    //   2. inside each: customers with documents waiting for review first - the most waiting
    //      first (4, 3, 2, 1) - then those with a rejection and nothing waiting, then the rest
    //      (all approved);
    //   3. newest customer first within the same rank.
    private static int KycSortGroup(CustomerKycEntry entry) => entry.Stage switch
    {
        CustomerKycEntry.StageCompletePending or CustomerKycEntry.StageApproved => 0,
        CustomerKycEntry.StagePartial => 1,
        _ => 2
    };

    private static int KycSortStanding(CustomerKycEntry entry) =>
        KycPendingCount(entry) > 0 ? 0 : entry.RejectedCount > 0 ? 1 : 2;

    /// <summary>Documents submitted - a file or the details - and not yet approved or rejected.</summary>
    private static int KycPendingCount(CustomerKycEntry entry) => entry.Documents.Count(document =>
        (document.Uploaded || document.DetailsFilled)
        && document.Status != CustomerKycEntry.StatusApproved
        && document.Status != CustomerKycEntry.StatusRejected);

    private static CustomerKycSummaryDto KycSummary(IList<CustomerKycEntry> entries) => new()
    {
        TotalCustomers = entries.Count,
        Approved = entries.Count(entry => entry.Stage == CustomerKycEntry.StageApproved),
        CompletePending = entries.Count(entry => entry.Stage == CustomerKycEntry.StageCompletePending),
        Partial = entries.Count(entry => entry.Stage == CustomerKycEntry.StagePartial),
        NotStarted = entries.Count(entry => entry.Stage == CustomerKycEntry.StageNone),
        Rejected = entries.Count(entry => entry.RejectedCount > 0)
    };

    /// <summary>The dealers offered in the KYC filter. A dealer login gets only itself, so the
    /// dropdown can never be used to look at another dealer's retailers.</summary>
    public async Task<IReadOnlyCollection<CustomerKycDealerOptionDto>> GetKycDealerOptionsAsync(ulong? actorUserId, CancellationToken cancellationToken)
    {
        var snapshot = await _kycIndex.GetAsync(cancellationToken);
        var dealerLoginCustomerId = await DealerCustomerIdAsync(actorUserId, cancellationToken);

        return snapshot.Entries
            .Where(entry => entry.CustomerType == DistributorCustomerType
                && entry.Active == "Y"
                && (!dealerLoginCustomerId.HasValue || entry.Id == dealerLoginCustomerId.Value))
            .Select(entry => new CustomerKycDealerOptionDto { Id = entry.Id, Name = entry.FirmName })
            .OrderBy(option => option.Name)
            .ToList();
    }

    private static CustomerKycListItemDto ToKycListItem(
        CustomerKycEntry entry,
        IReadOnlyDictionary<ulong, string> dealerNames) => new()
    {
        Id = entry.Id,
        OwnerName = entry.OwnerName,
        FirmName = entry.FirmName,
        Mobile = entry.Mobile,
        CustomerCode = entry.CustomerCode,
        DealerName = entry.DealerIds
            .Select(dealerId => dealerNames.GetValueOrDefault(dealerId))
            .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)),
        CustomerTypeName = CustomerTypeName(entry.CustomerType),
        Active = entry.Active,
        Documents = entry.Documents.Select(document => new CustomerKycDocumentStateDto
        {
            Key = document.Key,
            Label = document.Label,
            Uploaded = document.Uploaded,
            AttachmentPath = document.AttachmentPath,
            DetailsFilled = document.DetailsFilled,
            DetailSummary = document.DetailSummary,
            Details = document.Details
                .Select(detail => new CustomerKycDetailDto { Label = detail.Label, Value = detail.Value, Field = detail.Field })
                .ToList(),
            Status = document.Status,
            Remark = document.Remark,
            ActionByName = document.ActionByName,
            ActionAt = document.ActionAt
        }).ToList(),
        DocumentCount = entry.Documents.Count,
        UploadedCount = entry.UploadedCount,
        DetailsCount = entry.DetailsCount,
        ApprovedCount = entry.ApprovedCount,
        RejectedCount = entry.RejectedCount,
        Stage = entry.Stage,
        OverallStatus = entry.ApprovedCount == entry.Documents.Count && entry.Documents.Count > 0
            ? CustomerKycEntry.StatusApproved
            : entry.RejectedCount > 0 ? CustomerKycEntry.StatusRejected : CustomerKycEntry.StatusPending,
        LastActionAt = entry.LastActionAt
    };

    /// <summary>Narrows the customers to the ones the actor is allowed to see. A dealer login
    /// is already pinned to its own retailers by the caller, and an admin-named or privileged
    /// role sees everything; everyone else sees the customers assigned to themselves and to
    /// their reporting descendants, to the end of the chain. Assignment is read from
    /// employee_details, from executive_id, and from the employee_id / sales_executive_id
    /// custom fields, because live data carries it in all three.</summary>
    public async Task<IReadOnlyCollection<ulong>> FilterVisibleCustomerIdsAsync(
        ulong? actorUserId,
        IReadOnlyCollection<ulong> candidateIds,
        CancellationToken cancellationToken)
    {
        if (candidateIds.Count == 0) return [];
        if (await ReportingVisibility.HasUnrestrictedDataScopeAsync(_dbContext, actorUserId, cancellationToken))
            return candidateIds.Distinct().ToArray();

        // This one is not pinned by its caller, so it is pinned here. Standing the
        // reporting scope aside without pinning would have widened what a dealer sees,
        // which is the opposite mistake to the one being fixed.
        var dealerCustomerId = await DealerCustomerIdAsync(actorUserId, cancellationToken);
        var scoped = await ApplyReportingScopeAsync(
            PinToDealer(_dbContext.Customers.AsNoTracking().Where(x => candidateIds.Contains(x.Id)), dealerCustomerId),
            actorUserId,
            dealerCustomerId,
            cancellationToken);

        return await scoped.Select(x => x.Id).Distinct().ToArrayAsync(cancellationToken);
    }

    /// <summary>
    /// The customers a dealer login may see: itself, and the retailers whose custom_fields
    /// name it. Live data records that link under three different keys, so all three are
    /// matched. Written once here because the listing, the detail and the reporting filter
    /// all need exactly the same rule - the detail used to leave out dealer_name, so a
    /// retailer linked that way appeared in the list and then could not be opened.
    /// </summary>
    private static IQueryable<Customer> PinToDealer(IQueryable<Customer> query, ulong? dealerCustomerId)
    {
        if (!dealerCustomerId.HasValue) return query;

        var id = dealerCustomerId.Value.ToString();
        return query.Where(x => x.Id == dealerCustomerId.Value ||
            (x.CustomerType != DistributorCustomerType && x.CustomFields != null &&
             (EF.Functions.Like(x.CustomFields, $"%\"distributor_name\":\"{id}\"%") ||
              EF.Functions.Like(x.CustomFields, $"%\"distributor_name\":{id}%") ||
              EF.Functions.Like(x.CustomFields, $"%\"dealer_name\":\"{id}\"%") ||
              EF.Functions.Like(x.CustomFields, $"%\"dealer_name\":{id}%") ||
              EF.Functions.Like(x.CustomFields, $"%\"agri_distributor\":\"{id}\"%") ||
              EF.Functions.Like(x.CustomFields, $"%\"agri_distributor\":{id}%"))));
    }

    private async Task<IQueryable<Customer>> ApplyReportingScopeAsync(
        IQueryable<Customer> query,
        ulong? actorUserId,
        ulong? dealerCustomerId,
        CancellationToken cancellationToken)
    {
        // A dealer login has already been pinned to its own customers by the caller.
        // Running the reporting scope over that as well narrowed it a second time, down
        // to the retailers of whichever of the dealer's people carry an ASR or DSR
        // designation - so a dealer whose employee is a TM or a BDM simply lost that
        // employee's retailers. The pin above is the dealer's scope; this one is not.
        if (dealerCustomerId.HasValue) return query;

        if (await ReportingVisibility.HasUnrestrictedDataScopeAsync(_dbContext, actorUserId, cancellationToken)) return query;

        // Resolved once per request; the repository is scoped to the request.
        if (_scope is null || _scopedFor != actorUserId)
        {
            _scope = await ResolveScopeAsync(actorUserId, cancellationToken);
            _scopedFor = actorUserId;
        }

        var (visibleUserIds, customerIds) = _scope.Value;
        if (visibleUserIds.Count == 0) return query.Where(_ => false);

        return query.Where(x => customerIds.Contains(x.Id)
            || (x.CreatedBy.HasValue && visibleUserIds.Contains(x.CreatedBy.Value)));
    }

    private (HashSet<ulong> VisibleUserIds, HashSet<ulong> CustomerIds)? _scope;
    private ulong? _scopedFor;

    private async Task<(HashSet<ulong>, HashSet<ulong>)> ResolveScopeAsync(ulong? actorUserId, CancellationToken cancellationToken)
    {
        var visibleUserIds = (await ReportingVisibility.GetVisibleUserIdsAsync(_dbContext, actorUserId, cancellationToken)).ToHashSet();
        if (visibleUserIds.Count == 0) return ([], []);
        return (visibleUserIds, await ReportingVisibility.GetVisibleCustomerIdsAsync(_dbContext, visibleUserIds, cancellationToken));
    }

    private async Task<ulong?> DealerCustomerIdAsync(ulong? actorUserId, CancellationToken cancellationToken)
    {
        if (!actorUserId.HasValue) return null;
        return await _dbContext.Users.AsNoTracking()
            .Where(x => x.Id == actorUserId.Value && x.CustomerId.HasValue)
            .Join(_dbContext.Customers.AsNoTracking(), x => x.CustomerId, x => x.Id, (_, customer) => customer)
            .Where(x => x.DeletedAt == null && x.CustomerType == DistributorCustomerType)
            .Select(x => (ulong?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<CustomerDto?> GetCustomerAsync(ulong id, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var query = _dbContext.Customers.AsNoTracking().Where(x => x.Id == id && x.DeletedAt == null);
        var dealerCustomerId = await DealerCustomerIdAsync(actorUserId, cancellationToken);
        query = PinToDealer(query, dealerCustomerId);

        query = await ApplyReportingScopeAsync(query, actorUserId, dealerCustomerId, cancellationToken);

        var row = await query
            .Select(x => new
            {
                Customer = x,
                CreatedByName = _dbContext.Users.Where(user => user.Id == x.CreatedBy).Select(user => user.Name).FirstOrDefault(),
                ParentName = _dbContext.Customers.Where(parent => parent.Id == x.ParentId).Select(parent => parent.Name).FirstOrDefault()
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (row is null) return null;
        var dto = ToCustomerDto(row.Customer, row.CreatedByName, row.ParentName);
        await AttachAddressFallbackAsync([dto], cancellationToken);
        await AttachAddressNamesAsync([dto], cancellationToken);
        await AttachAssignmentFallbackAsync([dto], cancellationToken);
        await AttachLookupNamesAsync([dto], cancellationToken);
        await AttachPointSummaryAsync(dto, row.Customer, cancellationToken);
        return dto;
    }

    public async Task<CustomerDto> CreateCustomerAsync(CustomerRequestDto request, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var assignedUserIds = AssignedUserIdsOrCreator(request.AssignedUserIds, actorUserId);
        var customer = new Customer
        {
            Active = NormalizeActive(request.Active) ?? "Y",
            Name = request.Name!.Trim(),
            FirstName = NormalizeText(request.FirstName) ?? string.Empty,
            LastName = NormalizeText(request.LastName) ?? string.Empty,
            Mobile = NormalizeText(request.Mobile),
            ContactNumber = NormalizeText(request.ContactNumber),
            Email = NormalizeText(request.Email),
            ProfileImage = NormalizeText(request.ProfileImage) ?? string.Empty,
            ShopImage = NormalizeText(request.ShopImage),
            // Only a dealer may take its code from distributor_code. On a retailer that key
            // means the parent dealer's code, and copying it here put one customer's code on
            // another customer's record.
            CustomerCode = NormalizeText(request.CustomerCode)
                ?? (request.CustomerType == DistributorCustomerType ? NormalizeText(ReadField(request.CustomFields, "distributor_code")) : null)
                ?? string.Empty,
            CustomerType = request.CustomerType,
            FirmType = request.FirmType,
            ParentId = request.ParentId,
            SapCode = NormalizeText(request.SapCode),
            ManagerName = NormalizeText(request.ManagerName) ?? string.Empty,
            ManagerPhone = NormalizeText(request.ManagerPhone) ?? string.Empty,
            ExecutiveId = FirstAssignedUserId(assignedUserIds),
            CustomFields = SerializeFields(request.CustomFields),
            CreatedBy = actorUserId,
            CreatedAt = now,
            UpdatedAt = now
        };

        await _dbContext.Customers.AddAsync(customer, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        _kycIndex.Invalidate();
        await SyncCustomerRelatedTablesAsync(customer.Id, request.CustomFields, actorUserId, cancellationToken);
        await SyncCustomerAssignmentsAsync(customer.Id, assignedUserIds, actorUserId, cancellationToken);
        return ToCustomerDto(customer, null, null);
    }

    public async Task<CustomerDto?> UpdateCustomerAsync(ulong id, CustomerRequestDto request, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var customer = await _dbContext.Customers.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, cancellationToken);
        if (customer is null) return null;

        if (!string.IsNullOrWhiteSpace(request.Name)) customer.Name = request.Name.Trim();
        if (request.FirstName is not null) customer.FirstName = NormalizeText(request.FirstName) ?? string.Empty;
        if (request.LastName is not null) customer.LastName = NormalizeText(request.LastName) ?? string.Empty;
        if (request.Mobile is not null) customer.Mobile = NormalizeText(request.Mobile);
        if (request.ContactNumber is not null) customer.ContactNumber = NormalizeText(request.ContactNumber);
        if (request.Email is not null) customer.Email = NormalizeText(request.Email);
        if (request.ProfileImage is not null) customer.ProfileImage = NormalizeText(request.ProfileImage) ?? string.Empty;
        if (request.ShopImage is not null) customer.ShopImage = NormalizeText(request.ShopImage);
        if (request.CustomerCode is not null) customer.CustomerCode = NormalizeText(request.CustomerCode) ?? string.Empty;
        if (request.CustomerType.HasValue) customer.CustomerType = request.CustomerType;
        if (request.FirmType.HasValue) customer.FirmType = request.FirmType;
        if (request.ParentId.HasValue) customer.ParentId = request.ParentId;
        if (request.SapCode is not null) customer.SapCode = NormalizeText(request.SapCode);
        if (request.ManagerName is not null) customer.ManagerName = NormalizeText(request.ManagerName) ?? string.Empty;
        if (request.ManagerPhone is not null) customer.ManagerPhone = NormalizeText(request.ManagerPhone) ?? string.Empty;
        // Assignment is posted either as AssignedUserIds or (from the CRM form) as the employee_id /
        // sales_executive_id custom field. Derive it so employee_details and the executive_id column
        // stay in step with the form - otherwise an unchecked employee survives in employee_details and
        // the read (AttachAssignmentFallbackAsync) unions it straight back into employee_id.
        var assignedUserIds = request.AssignedUserIds ?? AssignedIdsFromFields(request.CustomFields, customer.CustomerType);
        if (assignedUserIds is not null) customer.ExecutiveId = FirstAssignedUserId(assignedUserIds);
        // An update carries only the fields its caller knows about. The CRM form posts
        // the whole document, but the apps and any partial API call post a handful, and
        // assigning the request wholesale silently dropped everything they left out -
        // KYC approvals and the distributor assignment included. Start from what is
        // stored and let the request overwrite only the keys it actually names.
        if (request.CustomFields is not null)
        {
            var merged = DeserializeFields(customer.CustomFields);
            foreach (var (key, value) in request.CustomFields) merged[key] = value;
            customer.CustomFields = SerializeFields(merged);
        }

        var active = NormalizeActive(request.Active);
        if (active is not null) customer.Active = active;
        customer.UpdatedBy = actorUserId;
        customer.UpdatedAt = DateTime.UtcNow;

        await _dbContext.SaveChangesAsync(cancellationToken);
        _kycIndex.Invalidate();
        await SyncCustomerRelatedTablesAsync(customer.Id, request.CustomFields, actorUserId, cancellationToken);
        await SyncCustomerAssignmentsAsync(customer.Id, assignedUserIds, actorUserId, cancellationToken);
        return ToCustomerDto(customer, null, null);
    }

    public async Task<CustomerDto?> UpdateKycStatusAsync(ulong id, string documentKey, string status, string? remark, ulong actorUserId, CancellationToken cancellationToken)
    {
        var customer = await _dbContext.Customers.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, cancellationToken);
        if (customer is null) return null;

        var fields = DeserializeFields(customer.CustomFields);
        var attachmentKey = KycAttachmentKey(documentKey);
        if (!fields.TryGetValue(attachmentKey, out var attachment) || string.IsNullOrWhiteSpace(attachment))
        {
            throw new InvalidOperationException("KYC document is not uploaded.");
        }

        var approverName = await _dbContext.Users.AsNoTracking()
            .Where(x => x.Id == actorUserId)
            .Select(x => x.Name)
            .FirstOrDefaultAsync(cancellationToken);

        var prefix = $"{documentKey}_kyc";
        fields[$"{prefix}_status"] = status;
        fields[$"{prefix}_remark"] = NormalizeText(remark);
        fields[$"{prefix}_action_by"] = actorUserId.ToString();
        fields[$"{prefix}_action_by_name"] = NormalizeText(approverName);
        fields[$"{prefix}_action_at"] = DateTime.UtcNow.ToString("O");

        customer.CustomFields = SerializeFields(fields);
        customer.UpdatedBy = actorUserId;
        customer.UpdatedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);
        _kycIndex.Invalidate();

        var dto = ToCustomerDto(customer, null, null);
        await AttachAddressNamesAsync([dto], cancellationToken);
        await AttachPointSummaryAsync(dto, customer, cancellationToken);
        return dto;
    }

    /// <summary>
    /// Whether this actor may change the retailer's approval.
    ///
    /// An admin always may. A field user may not when they created the retailer or it is
    /// assigned to them - both see it in their reporting-wise list, but the decision comes
    /// from a reporting manager above them. The same rule gates the action and hides the
    /// buttons, so the screen never offers what the server would refuse.
    /// </summary>
    private static bool CanReviewApproval(Customer customer, ulong? actorUserId, bool actorUnrestricted)
    {
        if (actorUnrestricted) return true;
        if (!actorUserId.HasValue) return false;
        var assignee = customer.AssignedEmployeeId
            ?? customer.AssignedSalesExecutiveId
            ?? customer.AssignedFallbackEmployeeId
            ?? customer.ExecutiveId;
        return customer.CreatedBy != actorUserId.Value && assignee != actorUserId.Value;
    }

    public async Task<CustomerDto?> SetRetailerApprovalStatusAsync(ulong id, string status, string? remark, ulong actorUserId, CancellationToken cancellationToken)
    {
        var customer = await _dbContext.Customers.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, cancellationToken);
        // Retailers and influencers both go through approval (both sign up in the loyalty app).
        if (customer is null || (!IsRetailerCustomer(customer) && customer.CustomerType != 3)) return null;

        // A retailer is reviewed by a reporting manager above it, not by the person who
        // created it or the one it is assigned to - both see it in their reporting-wise
        // list, but the decision has to come from higher up. Admins are exempt.
        var actorUnrestricted = await ReportingVisibility.HasUnrestrictedDataScopeAsync(_dbContext, actorUserId, cancellationToken);
        if (!CanReviewApproval(customer, actorUserId, actorUnrestricted))
        {
            throw new LaravelHttpException(LaravelStatusCodes.Forbidden,
                "You cannot change the approval of a retailer you created or are assigned to - it is reviewed by a reporting manager above you.");
        }

        var fields = DeserializeFields(customer.CustomFields);
        fields["status"] = status;
        fields["remark"] = NormalizeText(remark);
        fields["approve_reject_by"] = actorUserId.ToString();
        fields["status_updated_at"] = DateTime.UtcNow.ToString("O");

        customer.CustomFields = SerializeFields(fields);
        customer.UpdatedBy = actorUserId;
        customer.UpdatedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);
        _kycIndex.Invalidate();
        await UpsertRetailerApprovalStatusAsync(customer.Id, status, cancellationToken);

        var dto = ToCustomerDto(customer, null, null);
        await AttachAddressFallbackAsync([dto], cancellationToken);
        await AttachAddressNamesAsync([dto], cancellationToken);
        await AttachLookupNamesAsync([dto], cancellationToken);
        await AttachPointSummaryAsync(dto, customer, cancellationToken);
        return dto;
    }

    public async Task<CustomerDto?> SetCustomerActiveAsync(ulong id, string? active, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var customer = await _dbContext.Customers.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, cancellationToken);
        if (customer is null) return null;

        customer.Active = NormalizeActive(active) ?? ToggleActive(customer.Active);
        customer.UpdatedBy = actorUserId;
        customer.UpdatedAt = DateTime.UtcNow;
        await SyncLinkedUserActiveAsync(customer.Id, customer.Active, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        _kycIndex.Invalidate();
        return ToCustomerDto(customer, null, null);
    }

    public async Task<bool> DeleteCustomerAsync(ulong id, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var customer = await _dbContext.Customers.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, cancellationToken);
        if (customer is null) return false;

        customer.Active = "N";
        customer.DeletedAt = DateTime.UtcNow;
        customer.UpdatedBy = actorUserId;
        customer.UpdatedAt = DateTime.UtcNow;
        await SyncLinkedUserActiveAsync(customer.Id, "N", cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        _kycIndex.Invalidate();
        return true;
    }

    public async Task EnsureDistributorLoginUserAsync(ulong customerId, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var customer = await _dbContext.Customers
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == customerId && x.DeletedAt == null, cancellationToken);

        if (customer?.CustomerType != DistributorCustomerType) return;

        var mobile = NormalizeMobile(customer.Mobile ?? FirstMobile(ReadCustomerField(customer, "mobile_numbers")));
        if (string.IsNullOrWhiteSpace(mobile) || mobile.Length > 11) return;

        var email = NormalizeText(customer.Email) ?? $"customer{customer.Id}@gmail.com";
        var name = FirstNonBlank(
            ReadCustomerField(customer, "contact_person"),
            ReadCustomerField(customer, "trade_name"),
            ReadCustomerField(customer, "legal_name"),
            customer.Name) ?? $"Dealer {customer.Id}";
        var (firstName, lastName) = SplitName(name);
        var role = await EnsureDistributorRoleAsync(cancellationToken);

        // A deleted login is not reused: switching it back on left deleted_at set, so the
        // dealer held an account that was deleted and no fresh login was ever made. The
        // unique indexes on mobile and email skip deleted rows, so a new user can take them.
        var user = await _dbContext.Users
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.CustomerId == customer.Id && x.DeletedAt == null && !x.IsDeleted, cancellationToken);

        if (user is null)
        {
            var emailUser = await _dbContext.Users
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Email == email && x.DeletedAt == null && !x.IsDeleted, cancellationToken);

            if (emailUser is not null)
            {
                if (emailUser.CustomerId != customer.Id) return;
                user = emailUser;
            }
        }

        var mobileOwner = await _dbContext.Users
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Mobile == mobile && x.DeletedAt == null && !x.IsDeleted && (user == null || x.Id != user.Id), cancellationToken);
        if (mobileOwner is not null) return;

        // The dealer code is the login password. A dealer cannot be given a login
        // without one, and existing users keep the password they already have so
        // dealers created under the old mobile-number rule are not locked out.
        var dealerCode = NormalizeText(customer.CustomerCode)
            ?? NormalizeText(ReadCustomerField(customer, "distributor_code"));
        if (user is null && string.IsNullOrWhiteSpace(dealerCode)) return;

        var now = DateTime.UtcNow;

        if (user is null)
        {
            user = new User
            {
                Active = NormalizeActive(customer.Active) ?? "Y",
                Name = name,
                FirstName = firstName,
                LastName = lastName,
                Mobile = mobile,
                Email = email,
                Password = BCrypt.Net.BCrypt.HashPassword(dealerCode),
                PasswordString = dealerCode,
                ReportingId = actorUserId,
                CustomerId = customer.Id,
                CreatedBy = actorUserId,
                CreatedAt = now,
                UpdatedAt = now
            };
            await _dbContext.Users.AddAsync(user, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        else
        {
            user.Active = NormalizeActive(customer.Active) ?? user.Active;
            user.Name = name;
            user.FirstName = firstName;
            user.LastName = lastName;
            user.Mobile = mobile;
            user.Email = email;
            user.CustomerId = customer.Id;
            user.UpdatedAt = now;
            if (!user.ReportingId.HasValue) user.ReportingId = actorUserId;
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        var hasRole = await _dbContext.ModelHasRoles.AnyAsync(
            x => x.ModelId == user.Id && x.ModelType == LaravelModelTypes.User && x.RoleId == role.Id,
            cancellationToken);

        if (!hasRole)
        {
            await _dbContext.ModelHasRoles.AddAsync(new ModelHasRole
            {
                RoleId = role.Id,
                ModelId = user.Id,
                ModelType = LaravelModelTypes.User
            }, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<bool> MobileExistsAsync(string mobile, ulong? exceptId, CancellationToken cancellationToken) =>
        await _dbContext.Customers.AnyAsync(x => x.DeletedAt == null && x.Mobile == mobile && (!exceptId.HasValue || x.Id != exceptId), cancellationToken);

    public async Task<bool> EmailExistsAsync(string email, ulong? exceptId, CancellationToken cancellationToken) =>
        await _dbContext.Customers.AnyAsync(x => x.DeletedAt == null && x.Email == email && (!exceptId.HasValue || x.Id != exceptId), cancellationToken);

    public async Task<IReadOnlyDictionary<string, ulong>> GetUserIdsByEmployeeCodesAsync(
        IEnumerable<string> employeeCodes,
        CancellationToken cancellationToken)
    {
        var codes = employeeCodes
            .Select(code => code.Trim())
            .Where(code => code.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (codes.Length == 0) return new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);

        var normalizedCodes = codes.Select(code => code.ToUpper()).ToArray();
        var users = await _dbContext.Users.AsNoTracking()
            .Where(user => user.DeletedAt == null
                && user.EmployeeCodes != null
                && normalizedCodes.Contains(user.EmployeeCodes.Trim().ToUpper()))
            .Select(user => new { user.Id, user.EmployeeCodes })
            .ToListAsync(cancellationToken);

        return users
            .Where(user => !string.IsNullOrWhiteSpace(user.EmployeeCodes))
            .GroupBy(user => user.EmployeeCodes!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Id, StringComparer.OrdinalIgnoreCase);
    }

    private static ulong? FirstAssignedUserId(IReadOnlyCollection<ulong>? userIds)
    {
        var userId = userIds?.FirstOrDefault(id => id > 0) ?? 0;
        return userId > 0 ? userId : null;
    }

    /// <summary>The assigned employees a customer update posts in its custom fields - employee_id for a
    /// retailer/influencer, sales_executive_id for a dealer. Returns null when the key was not posted
    /// (a partial update that does not touch the assignment), so employee_details is left untouched;
    /// an empty list means the user cleared the assignment.</summary>
    private static IReadOnlyCollection<ulong>? AssignedIdsFromFields(IReadOnlyDictionary<string, string?>? customFields, ulong? customerType)
    {
        if (customFields is null) return null;
        var key = customerType == DistributorCustomerType ? "sales_executive_id" : "employee_id";
        if (!customFields.ContainsKey(key)) return null;
        return ReadULongs(customFields[key]).Where(id => id > 0).Distinct().ToArray();
    }

    private static IReadOnlyCollection<ulong>? AssignedUserIdsOrCreator(IReadOnlyCollection<ulong>? assignedUserIds, ulong? actorUserId)
    {
        var ids = assignedUserIds?.Where(id => id > 0).Distinct().ToArray() ?? [];
        if (ids.Length > 0) return ids;
        return actorUserId.HasValue && actorUserId.Value > 0 ? [actorUserId.Value] : assignedUserIds;
    }

    private async Task SyncCustomerAssignmentsAsync(ulong customerId, IReadOnlyCollection<ulong>? assignedUserIds, ulong? actorUserId, CancellationToken cancellationToken)
    {
        if (assignedUserIds is null) return;

        var userIds = assignedUserIds.Where(id => id > 0).Distinct().ToArray();

        // Soft-delete every current assignment that is not in the new set. An empty set clears them all
        // (the caller passes an empty set only when the user cleared the assignment, never on a partial
        // update - a partial update passes null above and returns).
        var keepFilter = userIds.Length > 0 ? $" AND (user_id IS NULL OR user_id NOT IN ({string.Join(',', userIds)}))" : "";
        await _dbContext.Database.ExecuteSqlRawAsync(
            $@"UPDATE employee_details
SET deleted_at = SYSUTCDATETIME(), updated_by = {{0}}, updated_at = SYSUTCDATETIME()
WHERE customer_id = {{1}} AND deleted_at IS NULL{keepFilter}",
            [actorUserId, customerId],
            cancellationToken);

        foreach (var userId in userIds)
        {
            await _dbContext.Database.ExecuteSqlRawAsync(
                @"UPDATE employee_details
SET active = 'Y', deleted_at = NULL, updated_by = {2}, updated_at = SYSUTCDATETIME()
WHERE customer_id = {0} AND user_id = {1} AND deleted_at IS NOT NULL",
                [customerId, userId, actorUserId],
                cancellationToken);

            await _dbContext.Database.ExecuteSqlRawAsync(
                @"INSERT INTO employee_details (active, customer_id, user_id, created_by, created_at, updated_at)
SELECT 'Y', {0}, {1}, {2}, SYSUTCDATETIME(), SYSUTCDATETIME()
WHERE EXISTS (SELECT 1 FROM users WHERE id = {1} AND deleted_at IS NULL)
AND NOT EXISTS (
    SELECT 1 FROM employee_details
    WHERE customer_id = {0} AND user_id = {1} AND deleted_at IS NULL
)",
                [customerId, userId, actorUserId],
                cancellationToken);
        }
    }

    private async Task SyncCustomerRelatedTablesAsync(ulong customerId, IReadOnlyDictionary<string, string?>? fields, ulong? actorUserId, CancellationToken cancellationToken)
    {
        if (fields is null) return;
        await SyncCustomerAddressAsync(customerId, fields, actorUserId, cancellationToken);
        await SyncCustomerDetailsAsync(customerId, fields, cancellationToken);
        await SyncBeatCustomerAsync(customerId, fields, cancellationToken);
    }

    private async Task SyncCustomerAddressAsync(ulong customerId, IReadOnlyDictionary<string, string?> fields, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var address1 = FirstNonBlank(ReadField(fields, "address_line"), ReadField(fields, "address1"), ReadField(fields, "billing_address"));
        var address2 = FirstNonBlank(ReadField(fields, "shipping_address"), ReadField(fields, "address2"));
        var countryId = ReadULong(fields, "country_id") ?? ReadULong(fields, "billing_country");
        var stateId = ReadULong(fields, "state_id") ?? ReadULong(fields, "billing_state");
        var districtId = ReadULong(fields, "district_id") ?? ReadULong(fields, "billing_district");
        var cityId = ReadULong(fields, "city_id") ?? ReadULong(fields, "billing_city");
        var pincodeId = ReadULong(fields, "pincode_id") ?? ReadULong(fields, "billing_pincode");

        if (string.IsNullOrWhiteSpace(address1) && string.IsNullOrWhiteSpace(address2) && !countryId.HasValue && !stateId.HasValue && !districtId.HasValue && !cityId.HasValue && !pincodeId.HasValue) return;

        var existingId = await QueryScalarLongAsync("SELECT COALESCE(MAX(id), 0) FROM addresses WHERE customer_id = {0} AND deleted_at IS NULL", [customerId], cancellationToken);
        if (existingId > 0)
        {
            await _dbContext.Database.ExecuteSqlRawAsync(
                @"UPDATE addresses SET address1 = {0}, address2 = {1}, country_id = {2}, state_id = {3}, district_id = {4}, city_id = {5}, pincode_id = {6}, updated_at = SYSUTCDATETIME()
WHERE id = {7}",
                [address1 ?? string.Empty, address2 ?? string.Empty, countryId, stateId, districtId, cityId, pincodeId, existingId],
                cancellationToken);
            return;
        }

        await _dbContext.Database.ExecuteSqlRawAsync(
            @"INSERT INTO addresses (active, customer_id, address1, address2, country_id, state_id, district_id, city_id, pincode_id, created_by, created_at, updated_at)
VALUES ('Y', {0}, {1}, {2}, {3}, {4}, {5}, {6}, {7}, {8}, SYSUTCDATETIME(), SYSUTCDATETIME())",
            [customerId, address1 ?? string.Empty, address2 ?? string.Empty, countryId, stateId, districtId, cityId, pincodeId, actorUserId],
            cancellationToken);
    }

    private async Task SyncCustomerDetailsAsync(ulong customerId, IReadOnlyDictionary<string, string?> fields, CancellationToken cancellationToken)
    {
        var gst = FirstNonBlank(ReadField(fields, "gst_number"), ReadField(fields, "gstin_no"));
        var pan = FirstNonBlank(ReadField(fields, "pan_number"), ReadField(fields, "pan_no"));
        var aadhar = ReadField(fields, "aadhar_no");
        var accountHolder = FirstNonBlank(ReadField(fields, "account_holder_name"), ReadField(fields, "account_holder"));
        var accountNumber = FirstNonBlank(ReadField(fields, "bank_account_number"), ReadField(fields, "account_number"));
        var bankName = ReadField(fields, "bank_name");
        var ifscCode = FirstNonBlank(ReadField(fields, "ifsc_code"), ReadField(fields, "ifsc"));
        var shopImage = FirstNonBlank(ReadField(fields, "shop_photo"), ReadField(fields, "shop_image"));
        var visitStatus = FirstNonBlank(ReadField(fields, "business_status"), ReadField(fields, "status"));

        if (new[] { gst, pan, aadhar, accountHolder, accountNumber, bankName, ifscCode, shopImage, visitStatus }.All(string.IsNullOrWhiteSpace)) return;

        var existingId = await QueryScalarLongAsync("SELECT COALESCE(MAX(id), 0) FROM customer_details WHERE customer_id = {0} AND deleted_at IS NULL", [customerId], cancellationToken);
        if (existingId > 0)
        {
            await _dbContext.Database.ExecuteSqlRawAsync(
                @"UPDATE customer_details SET gstin_no = {0}, pan_no = {1}, aadhar_no = {2}, account_holder = {3}, account_number = {4}, bank_name = {5}, ifsc_code = {6}, shop_image = {7}, visit_status = {8}, updated_at = SYSUTCDATETIME()
WHERE id = {9}",
                [gst, pan, aadhar, accountHolder, accountNumber, bankName, ifscCode, shopImage ?? string.Empty, visitStatus ?? string.Empty, existingId],
                cancellationToken);
            return;
        }

        await _dbContext.Database.ExecuteSqlRawAsync(
            @"INSERT INTO customer_details (active, customer_id, gstin_no, pan_no, aadhar_no, account_holder, account_number, bank_name, ifsc_code, shop_image, visit_status, created_at, updated_at)
VALUES ('Y', {0}, {1}, {2}, {3}, {4}, {5}, {6}, {7}, {8}, {9}, SYSUTCDATETIME(), SYSUTCDATETIME())",
            [customerId, gst, pan, aadhar, accountHolder, accountNumber, bankName, ifscCode, shopImage ?? string.Empty, visitStatus ?? string.Empty],
            cancellationToken);
    }

    private async Task UpsertRetailerApprovalStatusAsync(ulong customerId, string status, CancellationToken cancellationToken)
    {
        var existingId = await QueryScalarLongAsync("SELECT COALESCE(MAX(id), 0) FROM customer_details WHERE customer_id = {0} AND deleted_at IS NULL", [customerId], cancellationToken);
        if (existingId > 0)
        {
            await _dbContext.Database.ExecuteSqlRawAsync(
                "UPDATE customer_details SET visit_status = {0}, updated_at = SYSUTCDATETIME() WHERE id = {1}",
                [status, existingId],
                cancellationToken);
            return;
        }

        await _dbContext.Database.ExecuteSqlRawAsync(
            "INSERT INTO customer_details (active, customer_id, visit_status, created_at, updated_at) VALUES ('Y', {0}, {1}, SYSUTCDATETIME(), SYSUTCDATETIME())",
            [customerId, status],
            cancellationToken);
    }

    private async Task SyncBeatCustomerAsync(ulong customerId, IReadOnlyDictionary<string, string?> fields, CancellationToken cancellationToken)
    {
        var beatId = ReadULong(fields, "beat_id");
        if (!beatId.HasValue) return;

        var existingId = await QueryScalarLongAsync("SELECT COALESCE(MAX(id), 0) FROM beat_customers WHERE customer_id = {0}", [customerId], cancellationToken);
        if (existingId > 0)
        {
            await _dbContext.Database.ExecuteSqlRawAsync("UPDATE beat_customers SET active = 'Y', beat_id = {0}, updated_at = SYSUTCDATETIME() WHERE id = {1}", [beatId, existingId], cancellationToken);
            return;
        }

        await _dbContext.Database.ExecuteSqlRawAsync(
            "INSERT INTO beat_customers (active, beat_id, customer_id, created_at, updated_at) VALUES ('Y', {0}, {1}, SYSUTCDATETIME(), SYSUTCDATETIME())",
            [beatId, customerId],
            cancellationToken);
    }

    private async Task<long> QueryScalarLongAsync(string sql, object?[] parameters, CancellationToken cancellationToken)
    {
        var connection = _dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open) await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = SqlServerSql.Normalize(sql);
        for (var index = 0; index < parameters.Length; index++)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = "p" + index;
            parameter.Value = SqlServerSql.ParameterValue(parameters[index]);
            command.Parameters.Add(parameter);
            command.CommandText = command.CommandText.Replace("{" + index + "}", "@" + parameter.ParameterName, StringComparison.Ordinal);
        }

        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null or DBNull ? 0 : Convert.ToInt64(value);
    }

    private async Task<List<ulong>> QueryULongListAsync(string sql, object?[] parameters, CancellationToken cancellationToken)
    {
        var connection = _dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open) await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = SqlServerSql.Normalize(sql);
        for (var index = 0; index < parameters.Length; index++)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = "p" + index;
            parameter.Value = SqlServerSql.ParameterValue(parameters[index]);
            command.Parameters.Add(parameter);
            command.CommandText = command.CommandText.Replace("{" + index + "}", "@" + parameter.ParameterName, StringComparison.Ordinal);
        }

        var values = new List<ulong>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (!reader.IsDBNull(0) && ulong.TryParse(Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture), out var value)) values.Add(value);
        }
        return values.Distinct().ToList();
    }

    private static IEnumerable<CustomerDto> ApplyJsonFilters(IEnumerable<CustomerDto> customers, CustomerListFilterDto filter)
    {
        if (filter.StateId.HasValue) customers = customers.Where(x => x.StateId == filter.StateId);
        if (filter.CityId.HasValue) customers = customers.Where(x => x.CityId == filter.CityId);
        if (filter.PincodeId.HasValue) customers = customers.Where(x => x.PincodeId == filter.PincodeId);
        return customers;
    }

    private async Task AttachAddressNamesAsync(IReadOnlyCollection<CustomerDto> customers, CancellationToken cancellationToken)
    {
        var countryIds = customers.Select(x => x.CountryId).Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        var stateIds = customers.Select(x => x.StateId).Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        var districtIds = customers.Select(x => x.DistrictId).Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        var cityIds = customers.Select(x => x.CityId).Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        var pincodeIds = customers.Select(x => x.PincodeId).Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();

        var countries = await _dbContext.Countries.AsNoTracking().Where(x => countryIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.CountryName, cancellationToken);
        var states = await _dbContext.States.AsNoTracking().Where(x => stateIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.StateName, cancellationToken);
        var districts = await _dbContext.Districts.AsNoTracking().Where(x => districtIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.DistrictName, cancellationToken);
        var cities = await _dbContext.Cities.AsNoTracking().Where(x => cityIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.CityName, cancellationToken);
        var pincodes = await _dbContext.Pincodes.AsNoTracking().Where(x => pincodeIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.PinCode, cancellationToken);

        foreach (var customer in customers)
        {
            if (customer.CountryId.HasValue && countries.TryGetValue(customer.CountryId.Value, out var country)) customer.CountryName = country;
            if (customer.StateId.HasValue && states.TryGetValue(customer.StateId.Value, out var state)) customer.StateName = state;
            if (customer.DistrictId.HasValue && districts.TryGetValue(customer.DistrictId.Value, out var district)) customer.DistrictName = district;
            if (customer.CityId.HasValue && cities.TryGetValue(customer.CityId.Value, out var city)) customer.CityName = city;
            if (customer.PincodeId.HasValue && pincodes.TryGetValue(customer.PincodeId.Value, out var pincode)) customer.Pincode = pincode;
        }
    }

    private async Task AttachAddressFallbackAsync(IReadOnlyCollection<CustomerDto> customers, CancellationToken cancellationToken)
    {
        var customerIds = customers
            .Where(customer => !customer.CountryId.HasValue || !customer.StateId.HasValue || !customer.DistrictId.HasValue || !customer.CityId.HasValue || !customer.PincodeId.HasValue)
            .Select(customer => customer.Id)
            .Distinct()
            .ToArray();
        if (customerIds.Length == 0) return;

        var idCsv = string.Join(',', customerIds);
        var connection = _dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open) await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $@"SELECT a.customer_id, a.address1, a.country_id, a.state_id, a.district_id, a.city_id, a.pincode_id
FROM addresses a
INNER JOIN (
    SELECT customer_id, MAX(id) AS id
    FROM addresses
    WHERE deleted_at IS NULL AND customer_id IN ({idCsv})
    GROUP BY customer_id
) latest ON latest.id = a.id";

        var addressRows = new Dictionary<ulong, Dictionary<string, object?>>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < reader.FieldCount; index++) row[reader.GetName(index)] = reader.IsDBNull(index) ? null : reader.GetValue(index);
            var customerId = ToULong(row, "customer_id");
            if (customerId > 0) addressRows[customerId] = row;
        }

        foreach (var customer in customers)
        {
            if (!addressRows.TryGetValue(customer.Id, out var row)) continue;
            customer.CountryId ??= ToNullableULong(row, "country_id");
            customer.StateId ??= ToNullableULong(row, "state_id");
            customer.DistrictId ??= ToNullableULong(row, "district_id");
            customer.CityId ??= ToNullableULong(row, "city_id");
            customer.PincodeId ??= ToNullableULong(row, "pincode_id");
            SetFieldIfPresent(customer.CustomFields, "address_line", ToStringValue(row, "address1"));
            SetFieldIfPresent(customer.CustomFields, "address1", ToStringValue(row, "address1"));
            SetFieldIfPresent(customer.CustomFields, "country_id", customer.CountryId?.ToString());
            SetFieldIfPresent(customer.CustomFields, "state_id", customer.StateId?.ToString());
            SetFieldIfPresent(customer.CustomFields, "district_id", customer.DistrictId?.ToString());
            SetFieldIfPresent(customer.CustomFields, "city_id", customer.CityId?.ToString());
            SetFieldIfPresent(customer.CustomFields, "pincode_id", customer.PincodeId?.ToString());
        }
    }

    private async Task AttachLookupNamesAsync(IReadOnlyCollection<CustomerDto> customers, CancellationToken cancellationToken)
    {
        var distributorIds = customers
            .SelectMany(customer => new[] { ReadULong(customer.CustomFields, "distributor_name"), ReadULong(customer.CustomFields, "agri_distributor") })
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToArray();

        var userIds = customers
            .SelectMany(customer => new[] { "employee_id", "sales_executive_id", "supervisor_id" }
                .SelectMany(key => ReadULongs(ReadField(customer.CustomFields, key))))
            .Concat(customers.Select(customer => ReadULong(customer.CustomFields, "approve_reject_by")).Where(id => id.HasValue).Select(id => id!.Value))
            .Distinct()
            .ToArray();

        var beatIds = customers
            .Select(customer => ReadULong(customer.CustomFields, "beat_id"))
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToArray();

        var distributorRows = await _dbContext.Customers.AsNoTracking()
            .Where(customer => distributorIds.Contains(customer.Id))
            .Select(customer => new
            {
                customer.Id,
                customer.Name,
                customer.CustomerCode,
                customer.CustomFields
            })
            .ToListAsync(cancellationToken);
        var distributors = distributorRows.ToDictionary(customer => customer.Id, customer => new CustomerExportLookup(
            FirstNonBlank(ReadField(DeserializeFields(customer.CustomFields), "legal_name"), ReadField(DeserializeFields(customer.CustomFields), "shop_name"), customer.Name) ?? customer.Name,
            FirstNonBlank(customer.CustomerCode, ReadField(DeserializeFields(customer.CustomFields), "distributor_code"))));

        // A superadmin is on almost every dealer's assignment only because a superadmin
        // created it - 454 of 459 dealers carry one. Counted as an assignee it put the
        // superadmin's own zone on every dealer ("South, West"), and its name and branch
        // beside the real field staff. It is left out of what an assignment describes.
        var superAdminIds = (await _dbContext.ModelHasRoles.AsNoTracking()
            .Where(x => x.ModelType == LaravelModelTypes.User && userIds.Contains(x.ModelId))
            .Join(_dbContext.Roles.AsNoTracking(), modelRole => modelRole.RoleId, role => role.Id, (modelRole, role) => new { modelRole.ModelId, role.Name })
            .Where(x => x.Name == "superadmin")
            .Select(x => x.ModelId)
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var users = await _dbContext.Users.AsNoTracking()
            .Where(user => userIds.Contains(user.Id))
            .Select(user => new { user.Id, user.Name, user.EmployeeCodes, user.BranchId, user.PrimaryBranchId, user.DesignationId, user.DivisionId, user.ReportingId })
            .ToDictionaryAsync(user => user.Id, cancellationToken);

        var beats = await _dbContext.Beats.AsNoTracking()
            .Where(beat => beatIds.Contains(beat.Id))
            .ToDictionaryAsync(beat => beat.Id, beat => beat.BeatName, cancellationToken);

        var branchIds = users.Values
            .SelectMany(x => x.PrimaryBranchId.HasValue ? new[] { x.PrimaryBranchId.Value } : ReadULongs(x.BranchId))
            .Distinct().ToArray();
        var designationIds = users.Values.Where(x => x.DesignationId.HasValue).Select(x => x.DesignationId!.Value).Distinct().ToArray();
        var divisionIds = users.Values.Where(x => x.DivisionId.HasValue).Select(x => x.DivisionId!.Value).Distinct().ToArray();
        var reportingIds = users.Values.Where(x => x.ReportingId.HasValue).Select(x => x.ReportingId!.Value).Distinct().ToArray();
        var branches = await _dbContext.Branches.AsNoTracking().Where(x => branchIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.BranchName, cancellationToken);
        var designations = await _dbContext.Designations.AsNoTracking().Where(x => designationIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.DesignationName, cancellationToken);
        var divisions = await _dbContext.Divisions.AsNoTracking().Where(x => divisionIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.DivisionName, cancellationToken);
        var managers = await _dbContext.Users.AsNoTracking().Where(x => reportingIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);

        foreach (var customer in customers)
        {
            SetDistributorExportLookup(customer.CustomFields, "distributor_name", "distributor_code", distributors);
            SetDistributorExportLookup(customer.CustomFields, "agri_distributor", "agri_distributor_code", distributors);
            // The employees are the people assigned to the customer. The supervisor is filled in
            // automatically from the creator's reporting manager and has its own field, so it is
            // only used here for an old record that has no employee at all - otherwise a retailer
            // made in the field app listed the creator's manager as a second employee.
            var assignedIds = new[] { "employee_id", "sales_executive_id" }
                .SelectMany(key => ReadULongs(ReadField(customer.CustomFields, key))).Distinct().ToArray();
            if (assignedIds.Length == 0) assignedIds = ReadULongs(ReadField(customer.CustomFields, "supervisor_id"));
            var assigned = assignedIds
                .Where(id => !superAdminIds.Contains(id))
                .Where(users.ContainsKey).Select(id => users[id]).ToArray();
            if (assigned.Length > 0)
            {
                customer.CustomFields["employee_id_name"] = JoinExportValues(assigned.Select(x => x.Name));
                customer.CustomFields["employee_codes"] = JoinExportValues(assigned.Select(x => x.EmployeeCodes));
                customer.CustomFields["branch_name"] = JoinExportValues(assigned.SelectMany(x =>
                {
                    var ids = x.PrimaryBranchId.HasValue ? new[] { x.PrimaryBranchId.Value } : ReadULongs(x.BranchId);
                    return ids.Select(id => branches.TryGetValue(id, out var value) ? value : null);
                }));
                customer.CustomFields["employee_designations"] = JoinExportValues(assigned.Select(x => x.DesignationId.HasValue && designations.TryGetValue(x.DesignationId.Value, out var value) ? value : null));
                customer.CustomFields["zone"] = JoinExportValues(assigned.Select(x => x.DivisionId.HasValue && divisions.TryGetValue(x.DivisionId.Value, out var value) ? value : null));
                customer.CustomFields["reporting_managers"] = JoinExportValues(assigned.Select(x => x.ReportingId.HasValue && managers.TryGetValue(x.ReportingId.Value, out var value) ? value : null));
            }
            else
            {
                // Nobody left to describe - no assignee, or only a superadmin. These are read
                // from the assignment every time; a copy saved into custom_fields by an older
                // form post would otherwise stand in for it and show a zone nobody holds.
                foreach (var derived in AssignmentDerivedKeys) customer.CustomFields.Remove(derived);
            }
            var approvalUserId = ReadULong(customer.CustomFields, "approve_reject_by");
            if (approvalUserId.HasValue && users.TryGetValue(approvalUserId.Value, out var approvalUser))
                customer.CustomFields["approve_reject_by_name"] = approvalUser.Name;
            SetCustomerLookupName(customer.CustomFields, "beat_id", beats);
            if (customer.CustomFields.TryGetValue("beat_id_name", out var beatName) && !string.IsNullOrWhiteSpace(beatName))
                customer.CustomFields["beat_name"] = beatName;
        }
    }

    private async Task AttachAssignmentFallbackAsync(IReadOnlyCollection<CustomerDto> customers, CancellationToken cancellationToken)
    {
        if (customers.Count == 0) return;
        var customerIds = customers.Select(x => x.Id).Distinct().ToArray();
        var customerIdCsv = string.Join(',', customerIds);
        var relationRows = new List<(ulong CustomerId, ulong UserId)>();
        var connection = _dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open) await connection.OpenAsync(cancellationToken);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = $@"SELECT DISTINCT customer_id, user_id
FROM employee_details
WHERE customer_id IN ({customerIdCsv})
  AND customer_id IS NOT NULL
  AND user_id IS NOT NULL
  AND deleted_at IS NULL
  AND (active = 'Y' OR active IS NULL)";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var customerId = Convert.ToUInt64(reader.GetValue(0));
                var userId = Convert.ToUInt64(reader.GetValue(1));
                if (customerId > 0 && userId > 0) relationRows.Add((customerId, userId));
            }
        }

        var assignedByCustomer = relationRows
            .GroupBy(x => x.CustomerId)
            .ToDictionary(x => x.Key, x => x.Select(row => row.UserId).Distinct().ToArray());
        var allAssignedIds = customers
            .SelectMany(customer => new[] { "employee_id", "sales_executive_id" }
                .SelectMany(key => ReadULongs(ReadField(customer.CustomFields, key))))
            .Concat(relationRows.Select(x => x.UserId))
            .Distinct()
            .ToArray();
        var reportingIds = await _dbContext.Users.AsNoTracking()
            .Where(user => allAssignedIds.Contains(user.Id))
            .Select(user => new { user.Id, user.ReportingId })
            .ToDictionaryAsync(user => user.Id, user => user.ReportingId, cancellationToken);

        foreach (var customer in customers)
        {
            var assignmentKey = customer.CustomerType == DistributorCustomerType ? "sales_executive_id" : "employee_id";
            var assignedIds = new[] { "employee_id", "sales_executive_id" }
                .SelectMany(key => ReadULongs(ReadField(customer.CustomFields, key)))
                .Concat(assignedByCustomer.GetValueOrDefault(customer.Id) ?? [])
                .Where(id => id > 0)
                .Distinct()
                .ToArray();
            if (assignedIds.Length > 0) customer.CustomFields[assignmentKey] = string.Join(',', assignedIds);

            var supervisorIds = ReadULongs(ReadField(customer.CustomFields, "supervisor_id"));
            if (supervisorIds.Length == 0)
            {
                supervisorIds = assignedIds
                    .Where(reportingIds.ContainsKey)
                    .Select(id => reportingIds[id])
                    .Where(id => id.HasValue && id.Value > 0)
                    .Select(id => id!.Value)
                    .Distinct()
                    .ToArray();
            }
            if (supervisorIds.Length > 0) customer.CustomFields["supervisor_id"] = supervisorIds[0].ToString();
        }
    }

    private static readonly string[] AssignmentDerivedKeys =
        ["employee_id_name", "employee_codes", "branch_name", "employee_designations", "zone", "reporting_managers"];

    private static string JoinExportValues(IEnumerable<string?> values) =>
        string.Join(", ", values.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase));

    private static void SetDistributorExportLookup(Dictionary<string, string?> fields, string key, string codeKey, IReadOnlyDictionary<ulong, CustomerExportLookup> lookups)
    {
        var id = ReadULong(fields, key);
        if (!id.HasValue || !lookups.TryGetValue(id.Value, out var lookup)) return;
        fields[$"{key}_name"] = lookup.Name;
        if (!string.IsNullOrWhiteSpace(lookup.Code)) fields[codeKey] = lookup.Code;
    }

    private sealed record CustomerExportLookup(string Name, string? Code);

    public async Task<CustomerDto> GetPointSummaryAsync(ulong customerId, CancellationToken cancellationToken, int? financialYear = null)
    {
        var dto = new CustomerDto { Id = customerId };
        var customer = await _dbContext.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId, cancellationToken);
        if (customer is not null) await AttachPointSummaryAsync(dto, customer, cancellationToken, financialYear);
        return dto;
    }

    /// <param name="financialYear">Jan-Dec year for the Wallet Report: only points from that year's
    /// invoices and that year's redemptions are counted. Slabs are still measured on every invoice,
    /// exactly as without a year, so an invoice earns the same points either way. Null = whole wallet.</param>
    private async Task AttachPointSummaryAsync(CustomerDto customerDto, Customer customer, CancellationToken cancellationToken, int? financialYear = null)
    {
        DateTime? yearStart = null, yearEnd = null;
        if (FinancialYear.IsValid(financialYear)) (yearStart, yearEnd) = FinancialYear.Range(financialYear!.Value);
        // Approved invoices earn points; the ones still moving through approval are what the
        // customer can expect. Rejected ones earn nothing and are left out of both.
        var rows = await (from invoice in _dbContext.NewInvoices.AsNoTracking()
                          where invoice.SecondaryCustomerId == customer.Id
                          && invoice.ApprovalStatus != NewInvoice.StatusRejected
                          join creatorRow in _dbContext.Users.AsNoTracking() on invoice.CreatedBy equals creatorRow.Id into creators
                          from creator in creators.DefaultIfEmpty()
                          join branchRow in _dbContext.Branches.AsNoTracking() on creator.PrimaryBranchId equals branchRow.Id into branches
                          from branch in branches.DefaultIfEmpty()
                          select new CustomerInvoiceRow(invoice, branch))
            .ToListAsync(cancellationToken);

        if (rows.Count > 0)
        {
            var invoiceIds = rows.Select(x => x.Invoice.Id).ToArray();
            var hoApprovalRows = await _dbContext.NewInvoiceApprovalLogs.AsNoTracking()
                .Where(x => x.NewInvoiceId.HasValue
                    && invoiceIds.Contains(x.NewInvoiceId.Value)
                    && x.ToStatus == NewInvoice.StatusApprovedHo)
                .OrderByDescending(x => x.CreatedAt)
                .ThenByDescending(x => x.Id)
                .Select(x => new { InvoiceId = x.NewInvoiceId!.Value, x.ApprovedAmount })
                .ToListAsync(cancellationToken);
            var hoApprovedAmounts = hoApprovalRows
                .GroupBy(x => x.InvoiceId)
                .ToDictionary(x => x.Key, x => x.First().ApprovedAmount);

            var dates = rows.Select(x => DateOnly.FromDateTime(x.Invoice.InvoiceDate.Date)).ToArray();
            var minDate = dates.Min();
            var maxDate = dates.Max();
            var schemes = await _dbContext.LoyaltySchemes.AsNoTracking()
                .Include(x => x.Slabs)
                .Where(x => x.DeletedAt == null
                    && x.Active == "Y"
                    && (x.Status == "Published" || x.Status == "Live")
                    && (x.SchemeType == "Invoice" || x.SchemeType == "Quantity")
                    && x.StartDate <= maxDate
                    && x.EndDate >= minDate)
                .ToListAsync(cancellationToken);

            var zoneName = await LoadAssignedZoneNameAsync(customer, cancellationToken);
            var stateName = await LoadCustomerStateNameAsync(customer, cancellationToken);
            var assignedBranchName = await LoadAssignedBranchNameAsync(customer, cancellationToken);

            // The dealer this customer is mapped to, so earned points agree with what the
            // invoice dropdown offered: a scheme shown through the dealer must also pay.
            var dealerId = SchemeEligibility.ReadDealerId(customer);
            var dealer = dealerId.HasValue
                ? await _dbContext.Customers.AsNoTracking().Where(x => x.Id == dealerId.Value)
                    .Select(x => new { x.CustomerCode, x.Name }).FirstOrDefaultAsync(cancellationToken)
                : null;

            foreach (var row in rows)
            {
                if (yearStart.HasValue && (row.Invoice.InvoiceDate < yearStart.Value || row.Invoice.InvoiceDate >= yearEnd!.Value)) continue;
                var invoiceDate = DateOnly.FromDateTime(row.Invoice.InvoiceDate.Date);
                var matchingSchemes = schemes.Where(scheme =>
                    row.Invoice.LoyaltySchemeId == scheme.Id
                    && SchemeMatchesCustomer(scheme, invoiceDate, customer, assignedBranchName ?? row.Branch?.BranchName, zoneName, stateName, dealer?.CustomerCode, dealer?.Name));
                var isApproved = row.Invoice.ApprovalStatus == NewInvoice.StatusApprovedHo;
                // Which invoices set the slab. An approved invoice is measured against the
                // approved total only - the figure it was actually awarded on, unchanged by
                // anything still in the queue. One still awaiting approval is measured
                // against that total plus the rest of the queue, because that is what it
                // would land on. This is the same rule the invoice screen applies.
                var periodInvoices = isApproved
                    ? rows.Where(x => x.Invoice.ApprovalStatus == NewInvoice.StatusApprovedHo).Select(x => x.Invoice)
                    : rows.Select(x => x.Invoice);
                foreach (var scheme in matchingSchemes)
                {
                    // A Quantity Slab invoice already carries its earned points (worked out on the
                    // product quantities when it was saved); the rupee slab calc does not apply.
                    decimal points;
                    if (SchemeKinds.IsQuantity(scheme.SchemeType))
                    {
                        points = row.Invoice.Points;
                    }
                    else
                    {
                        var periodAmount = PeriodAmount(customer.Id, scheme, periodInvoices, hoApprovedAmounts);
                        var approvedInvoiceAmount = hoApprovedAmounts.GetValueOrDefault(row.Invoice.Id) ?? row.Invoice.Amount;
                        points = CalculateSchemePoints(approvedInvoiceAmount, periodAmount, scheme);
                    }
                    if (points <= 0) continue;

                    var booster = string.Equals(scheme.SchemeTag, "Booster", StringComparison.OrdinalIgnoreCase);
                    if (isApproved)
                    {
                        customerDto.TotalPoints += points;
                        if (booster) customerDto.TotalBoosterPoints += points;
                        else customerDto.TotalRegularPoints += points;
                    }
                    else
                    {
                        customerDto.TotalExpectedPoints += points;
                        if (booster) customerDto.TotalExpectedBoosterPoints += points;
                        else customerDto.TotalExpectedRegularPoints += points;
                    }
                }
            }
        }

        var redemptionRows = await _dbContext.LoyaltyRedemptions.AsNoTracking()
            .Where(x => x.DeletedAt == null && x.CustomerId == customer.Id)
            .Where(x => yearStart == null || (x.CreatedAt >= yearStart && x.CreatedAt < yearEnd))
            .GroupBy(x => x.Status)
            .Select(x => new { Status = x.Key, Points = x.Sum(row => row.Points) })
            .ToListAsync(cancellationToken);

        // Redeemed points subtract from the balance for EVERY redemption that is not Rejected
        // - pending, approved or hold all hold the points. Only a rejected request gives them
        // back. The same rule applies everywhere: these cards, the CRM "available to redeem",
        // the app wallet and the Wallet Report export.
        customerDto.TotalRedeemPoints = redemptionRows
            .Where(x => x.Status != LoyaltyRedemption.StatusRejected)
            .Sum(x => x.Points);
        customerDto.TotalRejectedPoints = redemptionRows
            .Where(x => x.Status == LoyaltyRedemption.StatusRejected)
            .Sum(x => x.Points);
        customerDto.TotalBalancePoints = Math.Max(0, customerDto.TotalPoints - customerDto.TotalRedeemPoints);
    }

    /// <summary>
    /// State name used by State-scoped schemes. Comes from the customer's own address:
    /// the legacy custom_fields JSON first, then the addresses table.
    /// </summary>
    private async Task<string?> LoadCustomerStateNameAsync(Customer customer, CancellationToken cancellationToken)
    {
        var stateId = SchemeEligibility.ReadStateId(customer);
        if (!stateId.HasValue)
        {
            var connection = _dbContext.Database.GetDbConnection();
            if (connection.State != ConnectionState.Open) await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT TOP 1 state_id FROM addresses WHERE deleted_at IS NULL AND state_id IS NOT NULL AND customer_id = @customer_id";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@customer_id";
            parameter.Value = Convert.ToDecimal(customer.Id);
            command.Parameters.Add(parameter);
            var value = await command.ExecuteScalarAsync(cancellationToken);
            if (value is null or DBNull) return null;
            stateId = Convert.ToUInt64(value, CultureInfo.InvariantCulture);
        }

        return await _dbContext.States.AsNoTracking()
            .Where(x => x.Id == stateId.Value)
            .Select(x => x.StateName)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// Branch a Branch-scoped scheme is matched against. The invoice screen reads it
    /// from the customer's assigned employee and only falls back to whoever created
    /// the invoice, so this does the same - a dealer login has no branch of its own,
    /// and reading only the creator left branch schemes matching nothing.
    /// </summary>
    private async Task<string?> LoadAssignedBranchNameAsync(Customer customer, CancellationToken cancellationToken)
    {
        var employeeId = AssignedEmployeeId(customer);
        if (!employeeId.HasValue) return null;

        var employee = await _dbContext.Users.AsNoTracking()
            .Where(x => x.Id == employeeId.Value)
            .Select(x => new { x.PrimaryBranchId, x.BranchId })
            .FirstOrDefaultAsync(cancellationToken);

        var branchId = employee?.PrimaryBranchId ?? FirstULong(employee?.BranchId);
        if (!branchId.HasValue) return null;

        return await _dbContext.Branches.AsNoTracking()
            .Where(x => x.Id == branchId.Value)
            .Select(x => x.BranchName)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static ulong? AssignedEmployeeId(Customer customer) =>
        FirstULong(ReadCustomerField(customer, "employee_id"))
            ?? FirstULong(ReadCustomerField(customer, "sales_executive_id"))
            ?? customer.ExecutiveId;

    private async Task<string?> LoadAssignedZoneNameAsync(Customer customer, CancellationToken cancellationToken)
    {
        var employeeId = AssignedEmployeeId(customer);
        if (!employeeId.HasValue) return null;

        return await (from user in _dbContext.Users.AsNoTracking()
                      where user.Id == employeeId.Value
                      join divisionRow in _dbContext.Divisions.AsNoTracking() on user.DivisionId equals divisionRow.Id into divisions
                      from division in divisions.DefaultIfEmpty()
                      select division != null ? division.DivisionName : null)
            .FirstOrDefaultAsync(cancellationToken);
    }

    // Delegates to the shared matcher so customer point totals cannot drift from
    // what the invoice screen and the mobile apps consider eligible.
    private static bool SchemeMatchesCustomer(LoyaltyScheme scheme, DateOnly invoiceDate, Customer customer, string? branchName, string? zoneName, string? stateName, string? dealerCode, string? dealerName) =>
        SchemeEligibility.Matches(scheme, invoiceDate, new SchemeAudience(
            customer.CustomerType, customer.Name, customer.CustomerCode, branchName, zoneName, stateName,
            SchemeEligibility.ReadDealerId(customer), dealerCode, dealerName));

    private static decimal PeriodAmount(
        ulong customerId,
        LoyaltyScheme scheme,
        IEnumerable<NewInvoice> invoices,
        IReadOnlyDictionary<ulong, decimal?> hoApprovedAmounts)
    {
        var startDate = scheme.StartDate.ToDateTime(TimeOnly.MinValue);
        var endDate = scheme.EndDate.ToDateTime(TimeOnly.MaxValue);
        return invoices
            .Where(x => x.SecondaryCustomerId == customerId
                && x.LoyaltySchemeId == scheme.Id
                && x.InvoiceDate >= startDate
                && x.InvoiceDate <= endDate)
            .Sum(x => hoApprovedAmounts.GetValueOrDefault(x.Id) ?? x.Amount);
    }

    private static decimal CalculateSchemePoints(decimal invoiceAmount, decimal periodAmount, LoyaltyScheme scheme)
    {
        var achieved = scheme.Slabs
            .Where(x => x.DeletedAt == null)
            .OrderBy(x => x.ValueFrom)
            .ThenBy(x => x.SortOrder)
            .LastOrDefault(slab => periodAmount >= slab.ValueFrom && (!slab.ValueTo.HasValue || periodAmount <= slab.ValueTo.Value));

        if (achieved is null) return 0;

        return SchemeReward.PointsFor(invoiceAmount, periodAmount, scheme, achieved);
    }

    private static CustomerDto ToCustomerDto(Customer customer, string? createdByName, string? parentName)
    {
        var fields = DeserializeFields(customer.CustomFields);
        NormalizeMediaFields(fields);
        return new CustomerDto
        {
            Id = customer.Id,
            Active = customer.Active,
            Name = customer.Name,
            Mobile = customer.Mobile,
            ContactNumber = customer.ContactNumber,
            Email = customer.Email,
            CustomerCode = customer.CustomerCode,
            ProfileImage = NormalizeMediaPath(customer.ProfileImage),
            ShopImage = NormalizeMediaPath(customer.ShopImage),
            Latitude = customer.Latitude,
            Longitude = customer.Longitude,
            CustomerType = customer.CustomerType,
            CustomerTypeName = CustomerTypeName(customer.CustomerType),
            SapCode = customer.SapCode,
            ParentId = customer.ParentId,
            ParentName = parentName,
            CountryId = ReadULong(fields, "country_id"),
            StateId = ReadULong(fields, "state_id"),
            DistrictId = ReadULong(fields, "district_id"),
            CityId = ReadULong(fields, "city_id"),
            PincodeId = ReadULong(fields, "pincode_id"),
            CreatedBy = customer.CreatedBy,
            CreatedByName = createdByName,
            CreatedAt = customer.CreatedAt,
            UpdatedAt = customer.UpdatedAt,
            CustomFields = fields
        };
    }

    private static void NormalizeMediaFields(Dictionary<string, string?> fields)
    {
        string[] mediaKeys =
        [
            "owner_photo", "shop_photo", "shop_image", "profile_image",
            "gst_attachment", "pan_attachment", "aadhar_attachment", "bank_proof",
            "mou_file"
        ];

        foreach (var key in mediaKeys)
        {
            if (fields.TryGetValue(key, out var value)) fields[key] = NormalizeMediaPath(value);
        }
    }

    private static string? NormalizeMediaPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;
        var value = path.Trim().Replace('\\', '/');
        // See MobileStoragePath: on Linux Uri.TryCreate accepts "/public/..." as an
        // absolute file:// URI, so the scheme has to be checked explicitly.
        if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return value;
        value = value.TrimStart('/');
        if (value.StartsWith("storage/", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("public/storage/", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("uploads/", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("public/uploads/", StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        return value.StartsWith("secondary-customers/", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("secondary_customers/", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("distributors/", StringComparison.OrdinalIgnoreCase)
                ? $"storage/{value}"
                : value;
    }

    private static Dictionary<string, string?> DeserializeFields(string? json) => CustomFieldsJson.Read(json);

    private static string? SerializeFields(Dictionary<string, string?>? fields) =>
        fields is null ? null : JsonSerializer.Serialize(fields.Where(x => !string.IsNullOrWhiteSpace(x.Value)).ToDictionary(x => x.Key, x => x.Value), JsonOptions);

    private static string CustomerTypeName(ulong? type) => type switch
    {
        1 => "Dealer",
        2 => "Retailer",
        3 => "Influencer",
        null => string.Empty,
        _ => $"Type {type}"
    };

    private static bool IsRetailerCustomer(Customer customer)
    {
        if (customer.CustomerType == 2) return true;
        var fields = DeserializeFields(customer.CustomFields);
        var type = ReadField(fields, "customer_type");
        return string.Equals(type, "2", StringComparison.OrdinalIgnoreCase)
            || ContainsRetailer(ReadField(fields, "customer_type_name"))
            || ContainsRetailer(ReadField(fields, "type"))
            || ContainsRetailer(ReadField(fields, "type_name"));
    }

    private static bool ContainsRetailer(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Contains("retailer", StringComparison.OrdinalIgnoreCase);

    private static string? ReadField(IReadOnlyDictionary<string, string?>? fields, string key) =>
        fields is not null && fields.TryGetValue(key, out var value) ? value : null;

    private static string? ReadCustomerField(Customer customer, string key) =>
        ReadField(DeserializeFields(customer.CustomFields), key);

    private static string KycAttachmentKey(string documentKey) => documentKey switch
    {
        "gst" => "gst_attachment",
        "pan" => "pan_attachment",
        "aadhar" => "aadhar_attachment",
        "bank" => "bank_proof",
        _ => documentKey
    };

    private static ulong? ReadULong(IReadOnlyDictionary<string, string?> fields, string key) =>
        ReadULongs(ReadField(fields, key)).FirstOrDefault() is var parsed && parsed > 0 ? parsed : null;

    private static void SetFieldIfPresent(IDictionary<string, string?> fields, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) fields[key] = value.Trim();
    }

    private static string? ToStringValue(IReadOnlyDictionary<string, object?> row, string key) =>
        row.TryGetValue(key, out var value) && value is not null and not DBNull ? Convert.ToString(value) : null;

    private static ulong ToULong(IReadOnlyDictionary<string, object?> row, string key) =>
        ulong.TryParse(ToStringValue(row, key), out var parsed) ? parsed : 0;

    private static ulong? ToNullableULong(IReadOnlyDictionary<string, object?> row, string key)
    {
        var value = ToULong(row, key);
        return value > 0 ? value : null;
    }

    private static ulong? FirstULong(string? value) =>
        ReadULongs(value).FirstOrDefault() is var parsed && parsed > 0 ? parsed : null;

    private static ulong[] ReadULongs(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        var values = new HashSet<ulong>();

        void Collect(string? candidate, int depth)
        {
            if (depth > 6 || string.IsNullOrWhiteSpace(candidate)) return;
            var trimmed = candidate.Trim();
            if (ulong.TryParse(trimmed, out var scalar) && scalar > 0)
            {
                values.Add(scalar);
                return;
            }
            try
            {
                using var document = JsonDocument.Parse(trimmed);
                var root = document.RootElement;
                if (root.ValueKind == JsonValueKind.String)
                {
                    Collect(root.GetString(), depth + 1);
                    return;
                }
                if (root.ValueKind == JsonValueKind.Number && root.TryGetUInt64(out var number) && number > 0)
                {
                    values.Add(number);
                    return;
                }
                if (root.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in root.EnumerateArray())
                        Collect(item.ValueKind == JsonValueKind.String ? item.GetString() : item.GetRawText(), depth + 1);
                    return;
                }
            }
            catch
            {
                // Legacy imports can contain CSV or partially escaped JSON.
            }

            foreach (var item in trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var cleaned = item.Trim(' ', '[', ']', '"', '\\');
                if (ulong.TryParse(cleaned, out var parsed) && parsed > 0) values.Add(parsed);
            }
        }

        Collect(value, 0);
        return values.ToArray();
    }

    private static void SetCustomerLookupName(Dictionary<string, string?> fields, string key, IReadOnlyDictionary<ulong, string> names)
    {
        var id = ReadULong(fields, key);
        if (id.HasValue && names.TryGetValue(id.Value, out var name)) fields[$"{key}_name"] = name;
    }

    private static void SetUserLookupName(Dictionary<string, string?> fields, string key, IReadOnlyDictionary<ulong, string> names)
    {
        var values = ReadULongs(ReadField(fields, key));
        if (values.Length == 0) return;

        var labels = values
            .Select(id => names.TryGetValue(id, out var name) ? name : null)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToArray();

        if (labels.Length > 0) fields[$"{key}_name"] = string.Join(", ", labels);
    }

    private static string DistributorDisplayName(string? customerCode, string name, IReadOnlyDictionary<string, string?> fields)
    {
        var legalName = FirstNonBlank(ReadField(fields, "legal_name"), ReadField(fields, "shop_name"), name) ?? name;
        return string.Join(" - ", new[] { customerCode, legalName }.Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    private static string? NormalizeText(string? value)
    {
        if (value is null) return null;
        var trimmed = value.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static string? NormalizeActive(string? active)
    {
        if (string.IsNullOrWhiteSpace(active)) return null;
        return active.Trim().Equals("N", StringComparison.OrdinalIgnoreCase) ? "N" : "Y";
    }

    private static string ToggleActive(string active) =>
        active.Equals("Y", StringComparison.OrdinalIgnoreCase) ? "N" : "Y";

    private async Task<Role> EnsureDistributorRoleAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var role = await _dbContext.Roles.FirstOrDefaultAsync(
            x => x.Name == DistributorRoleName && x.GuardName == GuardName,
            cancellationToken);

        if (role is null)
        {
            role = new Role
            {
                Name = DistributorRoleName,
                GuardName = GuardName,
                CreatedAt = now,
                UpdatedAt = now
            };
            await _dbContext.Roles.AddAsync(role, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        var permissionIds = await _dbContext.Permissions
            .Where(x => x.GuardName == GuardName && DistributorPermissions.Contains(x.Name))
            .Select(x => x.Id)
            .ToArrayAsync(cancellationToken);

        var assignedPermissionIds = await _dbContext.RoleHasPermissions
            .Where(x => x.RoleId == role.Id)
            .Select(x => x.PermissionId)
            .ToArrayAsync(cancellationToken);

        var missingPermissions = permissionIds
            .Except(assignedPermissionIds)
            .Select(permissionId => new RoleHasPermission
            {
                RoleId = role.Id,
                PermissionId = permissionId
            })
            .ToArray();

        if (missingPermissions.Length > 0)
        {
            await _dbContext.RoleHasPermissions.AddRangeAsync(missingPermissions, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        return role;
    }

    private async Task SyncLinkedUserActiveAsync(ulong customerId, string active, CancellationToken cancellationToken)
    {
        // A deleted login stays off when its dealer is switched back on.
        var users = await _dbContext.Users.IgnoreQueryFilters()
            .Where(x => x.CustomerId == customerId && x.DeletedAt == null && !x.IsDeleted)
            .ToListAsync(cancellationToken);

        foreach (var user in users)
        {
            user.Active = active;
            user.UpdatedAt = DateTime.UtcNow;
        }
    }

    private static string? FirstNonBlank(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();

    private static string? FirstMobile(string? mobileNumbers) =>
        mobileNumbers?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();

    private static string? NormalizeMobile(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var digits = new string(value.Where(char.IsDigit).ToArray());
        if (digits.Length > 10 && digits.StartsWith("91", StringComparison.Ordinal)) digits = digits[2..];
        return string.IsNullOrWhiteSpace(digits) ? null : digits;
    }

    private static (string FirstName, string LastName) SplitName(string name)
    {
        var parts = name.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return (parts.FirstOrDefault() ?? name, parts.Length > 1 ? parts[1] : string.Empty);
    }

    private sealed record CustomerInvoiceRow(NewInvoice Invoice, Branch? Branch);
}
