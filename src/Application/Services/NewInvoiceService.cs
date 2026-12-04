using Application.Common;
using Application.DTOs.MasterData;
using Application.DTOs.NewInvoices;
using Application.Interfaces.Repositories;
using Application.Interfaces.Services;
using ClosedXML.Excel;
using Domain.Entities;
using Domain.Services;
using Shared.Exceptions;
using Shared.Json;
using Shared.Responses;
using System.Globalization;
using System.Text.Json;

namespace Application.Services;

public sealed class NewInvoiceService : INewInvoiceService
{
    private readonly INewInvoiceRepository _repository;

    public NewInvoiceService(INewInvoiceRepository repository)
    {
        _repository = repository;
    }

    public async Task<LaravelApiResponse> GetInvoicesAsync(NewInvoiceFilterDto filter, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var result = await _repository.GetInvoicesAsync(filter, actorUserId, cancellationToken);

        // The totals cover every invoice the filters match, not the page that was
        // asked for, so they stay unpaged.
        var summaryFilter = new NewInvoiceFilterDto
        {
            DistributorCustomerId = filter.DistributorCustomerId, SecondaryCustomerIds = filter.SecondaryCustomerIds,
            SchemeId = filter.SchemeId, RetailerSearch = filter.RetailerSearch, InvoiceNumber = filter.InvoiceNumber,
            ApprovalStatus = filter.ApprovalStatus, ApprovalStatuses = filter.ApprovalStatuses,
            BranchId = filter.BranchId, DivisionIds = filter.DivisionIds, AssignedUserId = filter.AssignedUserId,
            FromDate = filter.FromDate, ToDate = filter.ToDate, FinancialYear = filter.FinancialYear, Audience = filter.Audience, Search = filter.Search, Unpaged = true
        };
        var summaryInvoices = (await _repository.GetInvoicesAsync(summaryFilter, actorUserId, cancellationToken)).Items;
        var summary = BuildSummary(summaryInvoices);

        // The per-stage counts double as the stage filter buttons, so they deliberately
        // ignore the selected stage. Counting inside the selection would leave every
        // other stage reading zero and hide where the invoices actually are.
        var stageFilter = new NewInvoiceFilterDto
        {
            DistributorCustomerId = filter.DistributorCustomerId, SecondaryCustomerIds = filter.SecondaryCustomerIds,
            SchemeId = filter.SchemeId, RetailerSearch = filter.RetailerSearch, InvoiceNumber = filter.InvoiceNumber,
            BranchId = filter.BranchId, DivisionIds = filter.DivisionIds, AssignedUserId = filter.AssignedUserId,
            FromDate = filter.FromDate, ToDate = filter.ToDate, FinancialYear = filter.FinancialYear, Audience = filter.Audience, Search = filter.Search, Unpaged = true
        };
        var stageCounts = await _repository.GetInvoiceSummaryAsync(stageFilter, actorUserId, cancellationToken);

        return LaravelApiResponse.Success("new_invoices", new
        {
            invoices = result.Items,
            summary,
            stage_counts = stageCounts,
            total = result.Total,
            page = result.Page,
            page_size = result.PageSize,
            approval_statuses = ApprovalStatuses()
        });
    }

    public async Task<MasterDataFileDto> ExportInvoicesAsync(NewInvoiceFilterDto filter, ulong? actorUserId, string baseUrl, CancellationToken cancellationToken)
    {
        filter.Unpaged = true;
        var invoices = (await _repository.GetInvoicesAsync(filter, actorUserId, cancellationToken)).Items;
        // Named for the screen it comes from, and stamped so a second download does
        // not overwrite the first in the browser's downloads folder.
        var fileName = $"invoice-transactions-{IndiaToday():yyyy-MM-dd}.xlsx";

        // Hold takes a remark and no amount, so it contributes one column, not two.
        return CreateWorkbook(fileName,
            ["id", AudienceIdHeading(filter.Audience), "customer", "shop", "mobile", "dealer_code", "assigned_dealer", "assigned_employee", "city", "zone", "branch", "invoice_date", "invoice_number", "amount", "hold_remark", "ss_approved_amount", "ss_remark", "ss_approved_by", "ss_approved_at", "sales_approved_amount", "sales_remark", "sales_approved_by", "sales_approved_at", "ho_approved_amount", "ho_remark", "ho_approved_by", "ho_approved_at", "scheme_name", "points", "scheme_hint", "attachment", "status", "created_by", "created_at"],
            invoices.Select(x => new object?[]
            {
                x.Id,
                x.SecondaryCustomerId,
                x.CustomerName,
                x.ShopName,
                x.MobileNumber,
                x.AssignedDistributorCode,
                x.AssignedDistributorName,
                x.AssignedEmployeeName,
                x.CityName,
                x.ZoneName,
                x.BranchName,
                x.InvoiceDate,
                x.InvoiceNumber,
                x.Amount,
                x.HoldRemark,
                x.SsApprovedAmount,
                x.SsApprovalRemark,
                x.SsApprovedByName,
                x.SsApprovedAt,
                x.SalesApprovedAmount,
                x.SalesApprovalRemark,
                x.SalesApprovedByName,
                x.SalesApprovedAt,
                x.HoApprovedAmount,
                x.HoApprovalRemark,
                x.HoApprovedByName,
                x.HoApprovedAt,
                x.SchemeName,
                x.SchemePoints,
                x.SchemeHintMessage,
                ExportHyperlinkFactory.Attachment(x.Attachment, baseUrl),
                x.ApprovalStatusLabel,
                x.CreatedByLabel ?? x.CreatedByName,
                x.CreatedAt
            }));
    }

    public async Task<LaravelApiResponse> GetInvoiceAsync(ulong id, ulong? actorUserId, CancellationToken cancellationToken) =>
        LaravelApiResponse.Success("new_invoice", await GetOrThrowAsync(id, actorUserId, cancellationToken));

    public async Task<LaravelApiResponse> GetRetailersAsync(string? search, ulong? actorUserId, CancellationToken cancellationToken) =>
        LaravelApiResponse.Success("retailers", await _repository.GetRetailerOptionsAsync(search, actorUserId, cancellationToken));

    public async Task<LaravelApiResponse> GetRetailersAsync(string? search, ulong? actorUserId, int page, int pageSize, CancellationToken cancellationToken, string? audience = null)
    {
        var result = await _repository.GetRetailerOptionPageAsync(search, actorUserId, page, pageSize, cancellationToken, audience);
        var response = LaravelApiResponse.Success("retailers", result.Items);
        response.Extra["total"] = result.Total;
        response.Extra["page"] = result.Page;
        response.Extra["page_size"] = result.PageSize;
        response.Extra["has_more"] = result.Page * (long)result.PageSize < result.Total;
        return response;
    }

    public async Task<LaravelApiResponse> GetDealersAsync(ulong? actorUserId, CancellationToken cancellationToken) =>
        LaravelApiResponse.Success("dealers", await _repository.GetDealerOptionsAsync(actorUserId, cancellationToken));

    public async Task<LaravelApiResponse> GetAssignedUsersAsync(ulong? actorUserId, CancellationToken cancellationToken) =>
        LaravelApiResponse.Success("users", await _repository.GetAssignedUserOptionsAsync(actorUserId, cancellationToken));

    /// <summary>The dealers one retailer is mapped to, so the invoice form can ask which one
    /// it is for - or simply show the answer when there is only one.</summary>
    public async Task<LaravelApiResponse> GetRetailerDealersAsync(ulong customerId, CancellationToken cancellationToken) =>
        LaravelApiResponse.Success("dealers", await _repository.GetRetailerDealerOptionsAsync(customerId, cancellationToken));

    public async Task<LaravelApiResponse> GetSchemeOptionsAsync(ulong customerId, DateTime? invoiceDate, CancellationToken cancellationToken)
    {
        if (customerId == 0 || !invoiceDate.HasValue) return LaravelApiResponse.Success("schemes", Array.Empty<InvoiceSchemeOptionDto>());
        return LaravelApiResponse.Success("schemes", await _repository.GetEligibleSchemeOptionsAsync(customerId, invoiceDate.Value, cancellationToken));
    }

    public async Task<LaravelApiResponse> GetSchemeFilterOptionsAsync(CancellationToken cancellationToken, string? audience = null) =>
        LaravelApiResponse.Success("schemes", await _repository.GetInvoiceSchemeFilterOptionsAsync(cancellationToken, audience));

    /// <summary>The products a Quantity Slab scheme covers, for the invoice table's product dropdown.</summary>
    public async Task<LaravelApiResponse> GetSchemeProductsAsync(ulong schemeId, CancellationToken cancellationToken) =>
        LaravelApiResponse.Success("products", await _repository.GetSchemeResolvedProductsAsync(schemeId, cancellationToken));

    /// <summary>Live preview: what the entered quantities would earn on a Quantity Slab scheme,
    /// using each product's cumulative quantity in the scheme period, with a per-line hint.</summary>
    public async Task<LaravelApiResponse> PreviewQuantityPointsAsync(QuantityPointsPreviewRequest request, CancellationToken cancellationToken)
    {
        var dto = await ComputeQuantityPointsAsync(
            request.SchemeId, request.CustomerId, request.InvoiceDate,
            request.Lines.Select(line => new InvoiceItemInput { ProductId = line.ProductId, Quantity = line.Quantity }).ToList(),
            request.ExceptInvoiceId, cancellationToken);
        return LaravelApiResponse.Success("preview", dto);
    }

    /// <summary>Works out, for a save, whether the chosen scheme is a Quantity Slab and if so the
    /// cleaned product lines, the invoice amount (sum of quantity x price) and the points earned.
    /// For every other scheme type the amount is the entered one and points stay 0 (read-time
    /// calc, unchanged).</summary>
    private async Task<(bool QuantitySlab, List<InvoiceItemInput> Items, decimal Amount, decimal Points)> ResolveQuantitySlabAsync(
        NewInvoiceRequestDto request, ulong? exceptInvoiceId, CancellationToken cancellationToken)
    {
        var scheme = request.SchemeId.HasValue
            ? await _repository.GetSchemeWithSlabsAsync(request.SchemeId.Value, cancellationToken)
            : null;
        if (scheme is null || !SchemeKinds.IsQuantity(scheme.SchemeType))
        {
            return (false, [], request.Amount ?? 0, 0);
        }

        var items = (request.Items ?? [])
            .Where(x => x.ProductId > 0 && x.Quantity > 0)
            .Select(x => new InvoiceItemInput { ProductId = x.ProductId, Quantity = x.Quantity, Price = x.Price })
            .ToList();
        if (items.Count == 0)
        {
            throw Http(LaravelStatusCodes.NoContentLikeValidation, new { items = new[] { "Add at least one product line with a quantity." } });
        }

        var amount = items.Sum(x => decimal.Round(x.Quantity * x.Price, 2));
        var preview = await ComputeQuantityPointsAsync(
            request.SchemeId!.Value, request.SecondaryCustomerId, request.InvoiceDate, items, exceptInvoiceId, cancellationToken);
        return (true, items, amount, preview.TotalPoints);
    }

    /// <summary>Shared by the preview and the save path: the whole invoice's quantity (every product
    /// line summed) is matched to the scheme's quantity slabs - the slab the running period total reaches
    /// sets the per-unit rate, and the invoice earns that rate on its own quantity. The product rows are
    /// echoed back for the table, but the points are a single figure on the total, not per product.</summary>
    private async Task<QuantityPointsPreviewDto> ComputeQuantityPointsAsync(
        ulong schemeId, ulong customerId, DateTime? invoiceDate, IReadOnlyList<InvoiceItemInput> lines, ulong? exceptInvoiceId, CancellationToken cancellationToken)
    {
        var result = new QuantityPointsPreviewDto();
        if (schemeId == 0 || customerId == 0 || lines.Count == 0) return result;

        var scheme = await _repository.GetSchemeWithSlabsAsync(schemeId, cancellationToken);
        if (scheme is null || !SchemeKinds.IsQuantity(scheme.SchemeType)) return result;

        var prior = await _repository.GetCumulativeQuantitiesAsync(
            schemeId, customerId, scheme.StartDate.ToDateTime(TimeOnly.MinValue), scheme.EndDate.ToDateTime(TimeOnly.MinValue), exceptInvoiceId, cancellationToken);

        var groupMap = await _repository.GetSchemeProductGroupMapAsync(schemeId, cancellationToken);
        var names = (await _repository.GetSchemeResolvedProductsAsync(schemeId, cancellationToken))
            .ToDictionary(x => x.Id, x => x.Name);

        // This invoice's quantity per product (several lines of one product summed).
        var thisByProduct = lines
            .Where(x => x.ProductId > 0 && x.Quantity > 0)
            .GroupBy(x => x.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

        // One ladder (list of bands) per group.
        var slabsByGroup = scheme.Slabs
            .Where(s => s.DeletedAt == null)
            .GroupBy(s => s.GroupNo)
            .ToDictionary(g => g.Key, g => g.OrderBy(s => s.ValueFrom).ThenBy(s => s.SortOrder).ToList());

        // Each group runs its OWN ladder on its OWN products' quantity, so points are the sum over groups.
        // A product belongs to exactly one group (groupMap), so no quantity is counted twice.
        foreach (var (groupNo, slabs) in slabsByGroup.OrderBy(g => g.Key))
        {
            var groupLines = new List<QuantityPointsLineDto>();
            decimal thisQty = 0;
            foreach (var (productId, qty) in thisByProduct)
            {
                if (!groupMap.TryGetValue(productId, out var pg) || pg != groupNo) continue;
                thisQty += qty;
                groupLines.Add(new QuantityPointsLineDto
                {
                    ProductId = productId,
                    ProductName = names.GetValueOrDefault(productId, string.Empty),
                    Quantity = qty
                });
            }
            if (thisQty <= 0) continue; // this invoice has nothing in this group

            var priorQty = prior
                .Where(kv => groupMap.TryGetValue(kv.Key, out var pg) && pg == groupNo)
                .Sum(kv => kv.Value);

            var reward = QuantitySlabReward.ForLine(priorQty, thisQty, slabs);

            result.Groups.Add(new QuantityPointsGroupDto
            {
                GroupNo = groupNo,
                Quantity = thisQty,
                CumulativeQuantity = priorQty + thisQty,
                Rate = reward.Rate,
                TierName = reward.TierName,
                Points = reward.Points,
                Hint = reward.Hint,
                Lines = groupLines
            });
            result.Lines.AddRange(groupLines);
            result.TotalPoints += reward.Points;
            result.TotalQuantity += thisQty;
            result.CumulativeQuantity += priorQty + thisQty;
        }

        // A single-group scheme behaves like the old one ladder, so keep the top-level fields filled.
        if (result.Groups.Count == 1)
        {
            var only = result.Groups[0];
            result.Rate = only.Rate;
            result.TierName = only.TierName;
            result.Hint = only.Hint;
        }
        return result;
    }

    /// <summary>True when the invoice belongs to a Quantity Slab scheme - such invoices store their
    /// earned points (the read path shows the stored value), so a transition must not blindly zero them.</summary>
    private async Task<bool> IsQuantitySchemeInvoiceAsync(NewInvoice invoice, CancellationToken cancellationToken)
    {
        if (invoice.LoyaltySchemeId is not ulong schemeId || schemeId == 0) return false;
        var scheme = await _repository.GetSchemeWithSlabsAsync(schemeId, cancellationToken);
        return scheme is not null && SchemeKinds.IsQuantity(scheme.SchemeType);
    }

    public async Task<LaravelApiResponse> CreateInvoiceAsync(NewInvoiceRequestDto request, ulong? actorUserId, CancellationToken cancellationToken)
    {
        if (!actorUserId.HasValue) throw Http(LaravelStatusCodes.Unauthorized, "Unauthenticated.");
        await ValidateRequestAsync(request, null, actorUserId, cancellationToken);

        var (quantitySlab, items, amount, points) = await ResolveQuantitySlabAsync(request, null, cancellationToken);

        var now = DateTime.UtcNow;
        var invoice = new NewInvoice
        {
            SecondaryCustomerId = request.SecondaryCustomerId,
            DealerCustomerId = request.DealerCustomerId,
            LoyaltySchemeId = request.SchemeId,
            InvoiceNumber = request.InvoiceNumber!.Trim(),
            InvoiceDate = request.InvoiceDate!.Value.Date,
            Amount = amount,
            Points = points,
            Attachment = NormalizeText(request.Attachment),
            ApprovalStatus = NewInvoice.StatusPending,
            CreatedBy = actorUserId.Value,
            CreatedAt = now,
            UpdatedAt = now
        };

        var created = await _repository.CreateInvoiceAsync(invoice, cancellationToken);
        if (quantitySlab)
        {
            await _repository.SaveInvoiceItemsAsync(created.Id, items, cancellationToken);
        }
        if (request.Attachments is { Count: > 0 })
        {
            await _repository.SaveAttachmentsAsync(created.Id, request.Attachments, [], cancellationToken);
        }
        // The row was just written by this actor against a retailer already checked
        // against their scope, so it is re-read without one - a scope lookup that came
        // back empty here would cost the invoice its "generated" history entry.
        var entity = await _repository.FindInvoiceEntityAsync(created.Id, null, cancellationToken);
        if (entity is not null)
        {
            await _repository.SaveInvoiceAsync(entity, "generated", null, NewInvoice.StatusPending, actorUserId.Value, null, null, null, null, cancellationToken);
            created = await _repository.GetInvoiceAsync(created.Id, actorUserId, cancellationToken) ?? created;
        }

        return LaravelApiResponse.Success("new_invoice", created, "Invoice created successfully");
    }

    /// <summary>An invoice may be corrected while it is still pending or on hold. The
    /// edit puts it back to pending - whoever reviews it next is looking at different
    /// figures - and the history records field by field what the editor changed.</summary>
    public async Task<LaravelApiResponse> UpdateInvoiceAsync(ulong id, NewInvoiceRequestDto request, ulong? actorUserId, CancellationToken cancellationToken)
    {
        if (!actorUserId.HasValue) throw Http(LaravelStatusCodes.Unauthorized, "Unauthenticated.");
        var invoice = await FindOrThrowAsync(id, actorUserId, cancellationToken);
        if (invoice.ApprovalStatus is not (NewInvoice.StatusPending or NewInvoice.StatusHold))
        {
            throw Http(403, "Only a pending or held invoice can be edited.");
        }

        var resolved = await ValidateRequestAsync(request, id, actorUserId, cancellationToken);
        var before = await _repository.GetInvoiceAsync(id, null, cancellationToken);
        var fromStatus = invoice.ApprovalStatus;

        var changes = DescribeChanges(invoice, before, request, resolved);

        invoice.SecondaryCustomerId = request.SecondaryCustomerId;
        if (request.DealerCustomerId.HasValue) invoice.DealerCustomerId = request.DealerCustomerId;
        invoice.LoyaltySchemeId = request.SchemeId;
        invoice.InvoiceNumber = request.InvoiceNumber!.Trim();
        invoice.InvoiceDate = request.InvoiceDate!.Value.Date;
        var (quantitySlab, items, amount, points) = await ResolveQuantitySlabAsync(request, id, cancellationToken);
        invoice.Amount = amount;
        invoice.Points = points;
        if (request.Attachment is not null) invoice.Attachment = NormalizeText(request.Attachment);

        // Back to pending: an edited invoice has to be looked at again, and a hold is
        // answered by the correction that was asked for.
        invoice.ApprovalStatus = NewInvoice.StatusPending;
        invoice.ApprovalRemark = null;

        var remark = changes.Count == 0
            ? "Resubmitted without any change."
            : string.Join("\n", changes);

        var updated = await _repository.SaveInvoiceAsync(invoice, "edited", fromStatus, NewInvoice.StatusPending, actorUserId.Value, remark, null, null, null, cancellationToken);
        // Replace the product lines (empty when the scheme is no longer a Quantity Slab, which
        // also clears any lines left over from before the edit).
        await _repository.SaveInvoiceItemsAsync(id, quantitySlab ? items : [], cancellationToken);

        var addedFiles = request.Attachments ?? [];
        var removedIds = request.RemovedAttachmentIds ?? [];
        if (addedFiles.Count > 0 || removedIds.Count > 0)
        {
            var removedFiles = await _repository.SaveAttachmentsAsync(id, addedFiles, removedIds, cancellationToken);
            updated = await _repository.GetInvoiceAsync(id, actorUserId, cancellationToken) ?? updated;
            // The caller clears these off disk once this response has been accepted.
            var response = LaravelApiResponse.Success("new_invoice", updated, "Invoice updated successfully");
            response.Extra["removed_files"] = removedFiles;
            return response;
        }

        return LaravelApiResponse.Success("new_invoice", updated, "Invoice updated successfully");
    }

    /// <summary>Field by field record of an edit, for the approval history. Ids are
    /// reported as the names the reviewer sees on the screen.</summary>
    private static List<string> DescribeChanges(NewInvoice invoice, NewInvoiceDto? before, NewInvoiceRequestDto request, ValidatedInvoice resolved)
    {
        var changes = new List<string>();

        if (invoice.SecondaryCustomerId != request.SecondaryCustomerId)
        {
            changes.Add($"Customer: {Or(before?.CustomerName)} -> {Or(resolved.RetailerName)}");
        }

        if (invoice.LoyaltySchemeId != request.SchemeId)
        {
            changes.Add($"Scheme: {Or(before?.SchemeName)} -> {Or(resolved.SchemeName)}");
        }

        var newNumber = request.InvoiceNumber!.Trim();
        if (!string.Equals(invoice.InvoiceNumber, newNumber, StringComparison.Ordinal))
        {
            changes.Add($"Invoice number: {Or(invoice.InvoiceNumber)} -> {newNumber}");
        }

        var newDate = request.InvoiceDate!.Value.Date;
        if (invoice.InvoiceDate.Date != newDate)
        {
            changes.Add($"Invoice date: {invoice.InvoiceDate:dd-MM-yyyy} -> {newDate:dd-MM-yyyy}");
        }

        if (invoice.Amount != request.Amount!.Value)
        {
            changes.Add($"Amount: {invoice.Amount.ToString("N2", CultureInfo.InvariantCulture)} -> {request.Amount.Value.ToString("N2", CultureInfo.InvariantCulture)}");
        }

        var added = request.Attachments?.Count ?? 0;
        var removed = request.RemovedAttachmentIds?.Count ?? 0;
        if (added > 0) changes.Add($"Attachments: {added} added");
        if (removed > 0) changes.Add($"Attachments: {removed} removed");

        return changes;
    }

    private static string Or(string? value) => string.IsNullOrWhiteSpace(value) ? "-" : value.Trim();

    /// <summary>How far a deletion may reach is decided by the caller: the CRM allows a
    /// pending invoice, the field app a pending or held one, and a superadmin any of them.
    /// Whatever the policy, the invoice still has to be one the actor can see.</summary>
    public async Task<LaravelApiResponse> DeleteInvoiceAsync(ulong id, InvoiceDeletePolicy policy, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var invoice = await FindOrThrowAsync(id, actorUserId, cancellationToken);
        var deletable = policy switch
        {
            InvoiceDeletePolicy.AnyStatus => true,
            InvoiceDeletePolicy.PendingOrHold => invoice.ApprovalStatus is NewInvoice.StatusPending or NewInvoice.StatusHold,
            _ => invoice.ApprovalStatus == NewInvoice.StatusPending
        };

        if (!deletable)
        {
            throw Http(403, policy == InvoiceDeletePolicy.PendingOrHold
                ? "Only a pending or held invoice can be deleted."
                : "Only pending invoices can be deleted.");
        }

        var removedFiles = await _repository.DeleteInvoiceAsync(invoice, cancellationToken);
        var response = LaravelApiResponse.MessageOnly("success", "Invoice deleted successfully");
        response.Extra["removed_files"] = removedFiles;
        return response;
    }

    public async Task<LaravelApiResponse> ApproveInvoiceAsync(ulong id, string level, string? remark, decimal? approvedAmount, decimal? approvedQuantity, IReadOnlyDictionary<int, decimal>? approvedQuantities, ulong? actorUserId, CancellationToken cancellationToken)
    {
        if (!actorUserId.HasValue) throw Http(LaravelStatusCodes.Unauthorized, "Unauthenticated.");
        var invoice = await FindOrThrowAsync(id, actorUserId, cancellationToken);
        var fromStatus = invoice.ApprovalStatus;
        var (toStatus, statusType) = level.ToLowerInvariant() switch
        {
            "ss" => (NewInvoice.StatusApprovedSs, "approved by ss"),
            "sales" => (NewInvoice.StatusApprovedSales, "approved by sales"),
            "ho" => (NewInvoice.StatusApprovedHo, "approved by ho"),
            _ => throw Http(LaravelStatusCodes.NotFound, "Approval level not found.")
        };

        if (!CanMoveToStatus(invoice, toStatus))
        {
            throw Http(LaravelStatusCodes.NoContentLikeValidation, "Invoice cannot move to the selected approval status.");
        }

        // A Quantity Slab invoice runs the whole slab flow on the invoice's total quantity instead of
        // its rupee amount: the reviewer approves a quantity, and the points follow the scheme's
        // quantity slabs - exactly the way an amount scheme is approved on, and earns from, its amount.
        var scheme = invoice.LoyaltySchemeId is ulong schemeId && schemeId != 0
            ? await _repository.GetSchemeWithSlabsAsync(schemeId, cancellationToken)
            : null;
        var isQuantity = scheme is not null && SchemeKinds.IsQuantity(scheme.SchemeType);

        decimal? finalApprovedAmount;
        decimal? finalApprovedQuantity = null;
        string? finalApprovedQuantitiesJson = null;

        if (isQuantity)
        {
            // A Quantity Slab scheme is read PER GROUP: each group runs its own ladder on its own
            // products' quantity. The reviewer approves a quantity for each group; its points follow
            // that group's ladder, and the invoice's points are the sum over groups.
            var items = await _repository.GetInvoiceItemsAsync(id, cancellationToken);
            var groupMap = await _repository.GetSchemeProductGroupMapAsync(scheme!.Id, cancellationToken);
            var slabsByGroup = scheme.Slabs
                .Where(s => s.DeletedAt == null)
                .GroupBy(s => s.GroupNo)
                .ToDictionary(g => g.Key, g => g.OrderBy(s => s.ValueFrom).ThenBy(s => s.SortOrder).ToList());

            // The invoice's quantity per group - the default figure offered for approval.
            var invoiceGroupQty = new Dictionary<int, decimal>();
            foreach (var item in items)
                if (groupMap.TryGetValue(item.ProductId, out var g))
                    invoiceGroupQty[g] = invoiceGroupQty.GetValueOrDefault(g) + item.Quantity;

            // The running period total per group (every other non-rejected invoice of this customer+scheme).
            var cumulative = await _repository.GetCumulativeQuantitiesAsync(
                scheme.Id, invoice.SecondaryCustomerId,
                scheme.StartDate.ToDateTime(TimeOnly.MinValue), scheme.EndDate.ToDateTime(TimeOnly.MinValue),
                id, cancellationToken);
            var priorGroupQty = new Dictionary<int, decimal>();
            foreach (var kv in cumulative)
                if (groupMap.TryGetValue(kv.Key, out var g))
                    priorGroupQty[g] = priorGroupQty.GetValueOrDefault(g) + kv.Value;

            decimal totalPoints = 0;
            var approvedPerGroup = new Dictionary<int, decimal>();
            foreach (var (groupNo, slabs) in slabsByGroup.OrderBy(g => g.Key))
            {
                // The reviewer's per-group figure if given; else a single total on a one-group scheme;
                // else the invoice's own quantity for the group.
                var approvedQ =
                    approvedQuantities is not null && approvedQuantities.TryGetValue(groupNo, out var supplied) ? supplied
                    : approvedQuantities is null && approvedQuantity.HasValue && slabsByGroup.Count == 1 ? approvedQuantity.Value
                    : invoiceGroupQty.GetValueOrDefault(groupNo);
                if (approvedQ < 0)
                    throw Http(LaravelStatusCodes.NoContentLikeValidation, new { approved_quantities = new[] { $"Approved quantity for group {groupNo} cannot be negative." } });
                approvedPerGroup[groupNo] = approvedQ;
                totalPoints += QuantitySlabReward.ForLine(priorGroupQty.GetValueOrDefault(groupNo), approvedQ, slabs).Points;
            }

            var totalApproved = approvedPerGroup.Values.Sum();
            if (totalApproved <= 0)
            {
                throw Http(LaravelStatusCodes.NoContentLikeValidation, new { approved_quantity = new[] { "Approved invoice quantity must be greater than 0." } });
            }

            // Stored as the invoice's earned points; only credited (not just previewed) once HO approves,
            // so adjusting a group's quantity at SS/Sales updates the expected figure and HO settles it.
            invoice.Points = totalPoints;
            finalApprovedQuantity = totalApproved; // the single column keeps the across-group total
            finalApprovedQuantitiesJson = JsonSerializer.Serialize(
                approvedPerGroup.ToDictionary(kv => kv.Key.ToString(CultureInfo.InvariantCulture), kv => kv.Value));
            finalApprovedAmount = invoice.Amount; // amount is cross-check only for a quantity scheme
        }
        else
        {
            finalApprovedAmount = approvedAmount ?? invoice.Amount;
            if (finalApprovedAmount <= 0)
            {
                throw Http(LaravelStatusCodes.NoContentLikeValidation, new { approved_amount = new[] { "Approved invoice amount must be greater than 0." } });
            }
            // Amount schemes recompute points on read, so the column stays 0 until HO approves.
            if (toStatus != NewInvoice.StatusApprovedHo) invoice.Points = 0;
        }

        invoice.ApprovalStatus = toStatus;
        invoice.ApprovalRemark = NormalizeText(remark);
        var now = DateTime.UtcNow;
        if (toStatus == NewInvoice.StatusApprovedSs)
        {
            invoice.ApprovedSsBy = actorUserId;
            invoice.ApprovedSsAt = now;
        }
        if (toStatus == NewInvoice.StatusApprovedSales)
        {
            invoice.ApprovedSalesBy = actorUserId;
            invoice.ApprovedSalesAt = now;
        }
        if (toStatus == NewInvoice.StatusApprovedHo)
        {
            invoice.ApprovedHoBy = actorUserId;
            invoice.ApprovedHoAt = now;
        }

        var updated = await _repository.SaveInvoiceAsync(invoice, statusType, fromStatus, toStatus, actorUserId.Value, remark, finalApprovedAmount, finalApprovedQuantity, finalApprovedQuantitiesJson, cancellationToken);
        return LaravelApiResponse.Success("new_invoice", updated, "Invoice approved successfully.");
    }

    /// <summary>Parks an invoice while the reviewer queries it. Unlike an approval it
    /// carries no amount, and unlike a rejection it is not final: the stage the invoice
    /// had reached is kept in its approval timestamps, so releasing it resumes from
    /// there rather than starting the chain again.</summary>
    public async Task<LaravelApiResponse> HoldInvoiceAsync(ulong id, string? remark, ulong? actorUserId, CancellationToken cancellationToken)
    {
        if (!actorUserId.HasValue) throw Http(LaravelStatusCodes.Unauthorized, "Unauthenticated.");
        // A hold with no reason tells the dealer nothing about what to correct, which
        // is the whole point of holding rather than rejecting.
        if (string.IsNullOrWhiteSpace(remark)) throw Http(LaravelStatusCodes.NoContentLikeValidation, "Remark is required to put an invoice on hold.");

        var invoice = await FindOrThrowAsync(id, actorUserId, cancellationToken);
        if (!CanHold(invoice.ApprovalStatus))
        {
            throw Http(LaravelStatusCodes.NoContentLikeValidation, invoice.ApprovalStatus == NewInvoice.StatusHold
                ? "This invoice is already on hold."
                : "An approved or rejected invoice cannot be put on hold.");
        }

        var fromStatus = invoice.ApprovalStatus;
        invoice.ApprovalStatus = NewInvoice.StatusHold;
        // Keep a Quantity Slab invoice's stored points through a hold (releasing resumes the prior
        // stage); only non-quantity schemes recompute on read, so their column is cleared.
        if (!await IsQuantitySchemeInvoiceAsync(invoice, cancellationToken)) invoice.Points = 0;
        invoice.ApprovalRemark = NormalizeText(remark);

        var updated = await _repository.SaveInvoiceAsync(invoice, "hold", fromStatus, NewInvoice.StatusHold, actorUserId.Value, remark, null, null, null, cancellationToken);
        return LaravelApiResponse.Success("new_invoice", updated, "Invoice put on hold.");
    }

    public async Task<LaravelApiResponse> RejectInvoiceAsync(ulong id, string? remark, ulong? actorUserId, CancellationToken cancellationToken)
    {
        if (!actorUserId.HasValue) throw Http(LaravelStatusCodes.Unauthorized, "Unauthenticated.");
        if (string.IsNullOrWhiteSpace(remark)) throw Http(LaravelStatusCodes.NoContentLikeValidation, "Remark is required.");

        var invoice = await FindOrThrowAsync(id, actorUserId, cancellationToken);
        if (!CanMoveToStatus(invoice, NewInvoice.StatusRejected))
        {
            throw Http(LaravelStatusCodes.NoContentLikeValidation, "Invoice cannot be rejected from the current status.");
        }

        var fromStatus = invoice.ApprovalStatus;
        invoice.ApprovalStatus = NewInvoice.StatusRejected;
        invoice.Points = 0;
        invoice.ApprovalRemark = remark.Trim();
        invoice.RejectedBy = actorUserId;
        invoice.RejectedAt = DateTime.UtcNow;

        var updated = await _repository.SaveInvoiceAsync(invoice, "rejected", fromStatus, NewInvoice.StatusRejected, actorUserId.Value, remark, null, null, null, cancellationToken);
        return LaravelApiResponse.Success("new_invoice", updated, "Invoice rejected successfully.");
    }

    /// <summary>Invoice dates are entered and read in India, so "today" is decided there.</summary>
    private static readonly TimeZoneInfo IndiaTimeZone = ResolveIndiaTimeZone();

    private static TimeZoneInfo ResolveIndiaTimeZone()
    {
        foreach (var id in new[] { "India Standard Time", "Asia/Kolkata" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }

        return TimeZoneInfo.CreateCustomTimeZone("IST", TimeSpan.FromMinutes(330), "IST", "IST");
    }

    private async Task<bool> KeepsAnAttachmentAsync(NewInvoiceRequestDto request, ulong? exceptId, CancellationToken cancellationToken)
    {
        if ((request.Attachments?.Count ?? 0) > 0) return true;
        if (!string.IsNullOrWhiteSpace(request.Attachment)) return true;
        if (!exceptId.HasValue) return false;

        var held = await _repository.CountAttachmentsAsync(exceptId.Value, cancellationToken);
        var removed = request.RemovedAttachmentIds?.Distinct().Count() ?? 0;
        return held - removed > 0;
    }

    private sealed record ValidatedInvoice(string RetailerName, string SchemeName);

    private async Task<ValidatedInvoice> ValidateRequestAsync(NewInvoiceRequestDto request, ulong? exceptId, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.SecondaryCustomerId == 0) errors["secondary_customer_id"] = ["Customer is required."];
        if (!request.SchemeId.HasValue || request.SchemeId.Value == 0) errors["scheme_id"] = ["Scheme selection is required."];
        if (string.IsNullOrWhiteSpace(request.InvoiceNumber)) errors["invoice_number"] = ["Invoice number is required."];
        if (!request.InvoiceDate.HasValue) errors["invoice_date"] = ["Invoice date is required."];
        // An invoice cannot be dated into the future. The screens do not offer those dates,
        // and the rule belongs here as well so no caller can post one. India runs +05:30,
        // so "today" is read there rather than in UTC - a late evening entry is still today.
        else if (request.InvoiceDate.Value.Date > TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, IndiaTimeZone).Date)
        {
            errors["invoice_date"] = ["Invoice date cannot be in the future."];
        }
        // A Quantity Slab invoice derives its amount from the product lines (sum of quantity x
        // price), so the single Amount field is not required; its lines are validated instead.
        var hasItems = request.Items?.Any(x => x.ProductId > 0 && x.Quantity > 0) ?? false;
        if (!hasItems && (!request.Amount.HasValue || request.Amount.Value <= 0)) errors["amount"] = ["Amount must be greater than 0."];
        if (request.Points.HasValue && request.Points.Value < 0) errors["points"] = ["Points cannot be negative."];
        // An invoice must end up holding at least one file. On an edit that means counting
        // what it already has, minus what is being removed, plus what is being added - the
        // first attachment can be swapped out as long as another one takes its place.
        if (!await KeepsAnAttachmentAsync(request, exceptId, cancellationToken))
        {
            errors["attachment"] = ["Invoice attachment is required."];
        }

        if (errors.Count > 0) throw Http(LaravelStatusCodes.NoContentLikeValidation, errors);

        var retailer = await _repository.GetRetailerAsync(request.SecondaryCustomerId, actorUserId, cancellationToken);
        if (retailer is null) throw Http(LaravelStatusCodes.NoContentLikeValidation, new { secondary_customer_id = new[] { "Only a retailer or influencer within your access can be selected." } });
        // Two independent guards - a customer may be inactive, or rejected, or both - and an invoice
        // must not be raised in either case. This one place covers the CRM, the SFA app and the
        // Vriddhi app, on both create and edit, since all of them validate through here.
        if (!string.Equals(retailer.Active, "Y", StringComparison.OrdinalIgnoreCase))
            throw Http(LaravelStatusCodes.NoContentLikeValidation, new { secondary_customer_id = new[] { "This customer is inactive. An invoice cannot be created for an inactive customer." } });
        if (IsRejectedCustomer(retailer))
            throw Http(LaravelStatusCodes.NoContentLikeValidation, new { secondary_customer_id = new[] { "This customer is rejected. An invoice cannot be created for a rejected customer." } });

        if (await _repository.InvoiceNumberExistsAsync(request.InvoiceNumber!.Trim(), request.SecondaryCustomerId, request.DealerCustomerId, exceptId, cancellationToken))
        {
            throw Http(LaravelStatusCodes.NoContentLikeValidation, new { invoice_number = new[] { "This invoice number is already used for this dealer." } });
        }

        // On create the scheme must be switched on for invoices; on edit (exceptId set) an
        // existing invoice keeps working even if its scheme was later turned off.
        var eligibleSchemes = await _repository.GetEligibleSchemeOptionsAsync(request.SecondaryCustomerId, request.InvoiceDate!.Value, cancellationToken, includeInvoiceDisabled: exceptId.HasValue);
        var scheme = eligibleSchemes.FirstOrDefault(x => x.Id == request.SchemeId!.Value);
        if (scheme is null)
            throw Http(LaravelStatusCodes.NoContentLikeValidation, new { scheme_id = new[] { "The selected scheme was not published and active for the invoice date." } });

        return new ValidatedInvoice(retailer.Name, scheme.Name);
    }

    private async Task<NewInvoiceDto> GetOrThrowAsync(ulong id, ulong? actorUserId, CancellationToken cancellationToken) =>
        await _repository.GetInvoiceAsync(id, actorUserId, cancellationToken) ?? throw Http(LaravelStatusCodes.NotFound, "Invoice not found");

    private async Task<NewInvoice> FindOrThrowAsync(ulong id, ulong? actorUserId, CancellationToken cancellationToken) =>
        await _repository.FindInvoiceEntityAsync(id, actorUserId, cancellationToken) ?? throw Http(LaravelStatusCodes.NotFound, "Invoice not found");

    private static NewInvoiceSummaryDto BuildSummary(IReadOnlyCollection<NewInvoiceDto> invoices)
    {
        var distinctInvoices = invoices
            .GroupBy(x => x.Id)
            .Select(x => x.First())
            .ToList();

        return new NewInvoiceSummaryDto
        {
            TotalInvoices = distinctInvoices.Count,
            TotalRetailers = distinctInvoices.Select(x => x.SecondaryCustomerId).Distinct().Count(),
            ApprovedSs = distinctInvoices.Count(x => x.ApprovalStatus == NewInvoice.StatusApprovedSs),
            ApprovedSales = distinctInvoices.Count(x => x.ApprovalStatus == NewInvoice.StatusApprovedSales),
            ApprovedHo = distinctInvoices.Count(x => x.ApprovalStatus == NewInvoice.StatusApprovedHo),
            Pending = distinctInvoices.Count(x => x.ApprovalStatus == NewInvoice.StatusPending),
            Hold = distinctInvoices.Count(x => x.ApprovalStatus == NewInvoice.StatusHold),
            Rejected = distinctInvoices.Count(x => x.ApprovalStatus == NewInvoice.StatusRejected),
            TotalPoints = invoices.Sum(x => x.SchemePoints),
            // The dashboard must represent the invoice value at its current
            // workflow stage, not always the originally submitted amount.
            TotalAmount = distinctInvoices.Sum(CurrentStageAmount),
            SsApprovalAmount = distinctInvoices.Sum(x => x.SsApprovedAmount ?? 0),
            SalesApprovalAmount = distinctInvoices.Sum(x => x.SalesApprovedAmount ?? 0),
            HoApprovalAmount = distinctInvoices.Sum(x => x.HoApprovedAmount ?? 0),
            TotalDealerNos = distinctInvoices.Select(x => x.SecondaryCustomerId).Distinct().Count(),
            TotalDealerCount = distinctInvoices
                .Where(x => x.AssignedDistributorId.HasValue)
                .Select(x => x.AssignedDistributorId!.Value)
                .Distinct()
                .Count(),
            TotalRewardEarned = distinctInvoices
                .Where(x => x.ApprovalStatus == NewInvoice.StatusApprovedHo)
                .Sum(x => x.SchemePoints),
            TotalExpectedReward = distinctInvoices
                .Where(x => x.ApprovalStatus != NewInvoice.StatusApprovedHo)
                .Sum(x => x.ExpectedSchemePoints)
        };
    }

    private static decimal CurrentStageAmount(NewInvoiceDto invoice) => invoice.ApprovalStatus switch
    {
        NewInvoice.StatusPending => invoice.Amount,
        NewInvoice.StatusApprovedSs => invoice.SsApprovedAmount ?? invoice.Amount,
        NewInvoice.StatusApprovedSales => invoice.SalesApprovedAmount ?? invoice.SsApprovedAmount ?? invoice.Amount,
        NewInvoice.StatusApprovedHo => invoice.HoApprovedAmount ?? invoice.SalesApprovedAmount ?? invoice.SsApprovedAmount ?? invoice.Amount,
        // A rejected invoice retains the last amount reached before rejection
        // so the summary remains auditable at the stage where it stopped.
        NewInvoice.StatusRejected => invoice.HoApprovedAmount ?? invoice.SalesApprovedAmount ?? invoice.SsApprovedAmount ?? invoice.Amount,
        _ => invoice.Amount
    };

    private static Dictionary<int, string> ApprovalStatuses() => new()
    {
        [NewInvoice.StatusPending] = "Pending",
        [NewInvoice.StatusHold] = "Hold",
        [NewInvoice.StatusApprovedSs] = "Approved By SS",
        [NewInvoice.StatusApprovedSales] = "Approved By Sales",
        [NewInvoice.StatusApprovedHo] = "Approved By HO",
        [NewInvoice.StatusRejected] = "Rejected"
    };

    /// <summary>Hold is offered until the invoice is approved. A fully approved or a
    /// rejected invoice is finished, and one already on hold has nothing to hold.</summary>
    private static bool CanHold(int current) =>
        current is NewInvoice.StatusPending or NewInvoice.StatusApprovedSs or NewInvoice.StatusApprovedSales;

    /// <summary>The stage a held invoice resumes at. Holding does not undo the
    /// approvals already given, so the timestamps say how far it had got.</summary>
    private static int ResumeStatus(NewInvoice invoice) =>
        invoice.ApprovedSalesAt.HasValue ? NewInvoice.StatusApprovedHo
        : invoice.ApprovedSsAt.HasValue ? NewInvoice.StatusApprovedSales
        : NewInvoice.StatusApprovedSs;

    private static bool CanMoveToStatus(NewInvoice invoice, int next)
    {
        var current = invoice.ApprovalStatus;
        if (current is NewInvoice.StatusRejected or NewInvoice.StatusApprovedHo) return false;
        if (current == NewInvoice.StatusHold)
        {
            return next == NewInvoice.StatusRejected || next == ResumeStatus(invoice);
        }

        return next switch
        {
            NewInvoice.StatusApprovedSs => current == NewInvoice.StatusPending,
            NewInvoice.StatusApprovedSales => current == NewInvoice.StatusApprovedSs,
            NewInvoice.StatusApprovedHo => current == NewInvoice.StatusApprovedSales,
            NewInvoice.StatusRejected => true,
            _ => false
        };
    }

    private static DateTime IndiaToday() => DateTime.UtcNow.AddHours(5.5).Date;

    private static string? NormalizeText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return value.Trim();
    }

    /// <summary>The id column of the invoice export, named for the tab it came from: Retailer Id,
    /// Influencer Id, or Customer Id when the export is not split (customer view).</summary>
    private static string AudienceIdHeading(string? audience) => LoyaltyAudience.IsInfluencer(audience) switch
    {
        true => "influencer_id",
        false => "retailer_id",
        null => "customer_id"
    };

    private static MasterDataFileDto CreateWorkbook(string fileName, string[] headings, IEnumerable<object?[]> rows)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.AddWorksheet("Sheet1");
        worksheet.Style.Font.FontName = "Calibri";
        worksheet.Style.Font.FontSize = 9;
        for (var column = 0; column < headings.Length; column++)
        {
            worksheet.Cell(1, column + 1).Value = TitleCase(headings[column].Replace("_", " "));
            worksheet.Cell(1, column + 1).Style.Font.Bold = true;
        }

        var rowNumber = 2;
        foreach (var row in rows)
        {
            for (var column = 0; column < row.Length; column++)
            {
                SetCellValue(worksheet.Cell(rowNumber, column + 1), row[column]);
            }

            rowNumber++;
        }

        worksheet.Columns().AdjustToContents();
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return new MasterDataFileDto { FileName = fileName, Content = stream.ToArray() };
    }

    private static string TitleCase(string value) =>
        System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(value.Trim().ToLowerInvariant());

    private static void SetCellValue(IXLCell cell, object? value)
    {
        if (value is ExportHyperlink link)
        {
            cell.Value = link.Text;
            cell.SetHyperlink(new XLHyperlink(new Uri(link.Url)));
            return;
        }

        cell.Value = XLCellValue.FromObject(value);
    }

    private static LaravelHttpException Http(int statusCode, object message) => new(statusCode, message);

    // A customer counts as rejected when its approval status (custom_fields.status, stored upper
    // or lower case) reads "rejected" - rejecting it does not change its Active flag.
    private static bool IsRejectedCustomer(Customer customer) =>
        string.Equals(CustomFieldsJson.Read(customer.CustomFields).GetValueOrDefault("status")?.Trim(), "rejected", StringComparison.OrdinalIgnoreCase);
}
