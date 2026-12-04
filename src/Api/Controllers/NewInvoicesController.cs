using System.Security.Claims;
using Api.Extensions;
using Api.Filters;
using Application.DTOs.NewInvoices;
using Application.Interfaces.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shared.Responses;

namespace Api.Controllers;

[ApiController]
[Authorize]
[Route("api/new-invoices")]
public sealed class NewInvoicesController : ControllerBase
{
    private readonly INewInvoiceService _newInvoiceService;
    private readonly IWebHostEnvironment _environment;

    private readonly Api.Services.InvoiceAttachmentStore _attachments;

    public NewInvoicesController(INewInvoiceService newInvoiceService, IWebHostEnvironment environment, Api.Services.InvoiceAttachmentStore attachments)
    {
        _newInvoiceService = newInvoiceService;
        _environment = environment;
        _attachments = attachments;
    }

    [RequirePermission("invoice_transaction.view")]
    [HttpGet]
    public async Task<IActionResult> GetInvoices(
        [FromQuery] NewInvoiceFilterDto filter,
        [FromQuery(Name = "retailer_search")] string? retailerSearch,
        [FromQuery(Name = "invoice_number")] string? invoiceNumber,
        [FromQuery(Name = "approval_status")] int? approvalStatus,
        [FromQuery(Name = "approval_statuses")] int[]? approvalStatuses,
        [FromQuery(Name = "scheme_id")] ulong? schemeId,
        [FromQuery(Name = "branch_id")] ulong? branchId,
        [FromQuery(Name = "zone_id")] ulong[] zoneIds,
        [FromQuery(Name = "user_id")] ulong? userId,
        [FromQuery(Name = "dealer_id")] ulong? dealerId,
        [FromQuery(Name = "from_date")] DateTime? fromDate,
        [FromQuery(Name = "to_date")] DateTime? toDate,
        [FromQuery] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        filter.RetailerSearch ??= retailerSearch;
        filter.InvoiceNumber ??= invoiceNumber;
        filter.ApprovalStatus ??= approvalStatus;
        filter.ApprovalStatuses ??= approvalStatuses is { Length: > 0 } ? approvalStatuses : null;
        filter.SchemeId ??= schemeId;
        filter.BranchId ??= branchId;
        if (filter.DivisionIds.Length == 0) filter.DivisionIds = zoneIds;
        filter.AssignedUserId ??= userId;
        filter.DistributorCustomerId ??= dealerId;
        filter.FromDate ??= fromDate;
        filter.ToDate ??= toDate;
        filter.Page = page;
        filter.PageSize = pageSize;
        var response = await _newInvoiceService.GetInvoicesAsync(filter, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [RequirePermission("invoice_transaction.export")]
    [HttpGet("export")]
    public async Task<IActionResult> ExportInvoices(
        [FromQuery] NewInvoiceFilterDto filter,
        [FromQuery(Name = "retailer_search")] string? retailerSearch,
        [FromQuery(Name = "invoice_number")] string? invoiceNumber,
        [FromQuery(Name = "approval_status")] int? approvalStatus,
        [FromQuery(Name = "approval_statuses")] int[]? approvalStatuses,
        [FromQuery(Name = "scheme_id")] ulong? schemeId,
        [FromQuery(Name = "branch_id")] ulong? branchId,
        [FromQuery(Name = "zone_id")] ulong[] zoneIds,
        [FromQuery(Name = "user_id")] ulong? userId,
        [FromQuery(Name = "dealer_id")] ulong? dealerId,
        [FromQuery(Name = "from_date")] DateTime? fromDate,
        [FromQuery(Name = "to_date")] DateTime? toDate,
        CancellationToken cancellationToken)
    {
        filter.RetailerSearch ??= retailerSearch;
        filter.InvoiceNumber ??= invoiceNumber;
        filter.ApprovalStatus ??= approvalStatus;
        filter.ApprovalStatuses ??= approvalStatuses is { Length: > 0 } ? approvalStatuses : null;
        filter.SchemeId ??= schemeId;
        filter.BranchId ??= branchId;
        if (filter.DivisionIds.Length == 0) filter.DivisionIds = zoneIds;
        filter.AssignedUserId ??= userId;
        filter.DistributorCustomerId ??= dealerId;
        filter.FromDate ??= fromDate;
        filter.ToDate ??= toDate;
        var file = await _newInvoiceService.ExportInvoicesAsync(filter, CurrentUserId(), BackendBaseUrl(), cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [HttpGet("dealers")]
    public async Task<IActionResult> GetDealers(CancellationToken cancellationToken)
    {
        var response = await _newInvoiceService.GetDealersAsync(CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    /// <summary>The User filter's options - dropdown values only, so no permission gate.</summary>
    [HttpGet("users")]
    public async Task<IActionResult> GetAssignedUsers(CancellationToken cancellationToken)
    {
        var response = await _newInvoiceService.GetAssignedUsersAsync(CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    /// <summary>The retailer picker, a page at a time. Unpaged this is two megabytes and
    /// thousands of rows for anyone senior, which no dropdown can use and no phone can draw.
    /// The search runs in SQL; page_size 0 still returns everything for any caller that
    /// genuinely needs the whole list.</summary>
    [HttpGet("retailers")]
    public async Task<IActionResult> GetRetailers(
        [FromQuery] string? search,
        [FromQuery] string? audience,
        [FromQuery] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 0,
        CancellationToken cancellationToken = default)
    {
        var response = pageSize > 0
            ? await _newInvoiceService.GetRetailersAsync(search, CurrentUserId(), page, pageSize, cancellationToken, audience)
            : await _newInvoiceService.GetRetailersAsync(search, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    /// <summary>The dealers behind the retailer just chosen on the form. Like the other
    /// option endpoints it carries no permission of its own - the create call it feeds does.</summary>
    [HttpGet("retailer-dealers")]
    public async Task<IActionResult> GetRetailerDealers([FromQuery(Name = "customer_id")] ulong customerId, CancellationToken cancellationToken)
    {
        return Ok(await _newInvoiceService.GetRetailerDealersAsync(customerId, cancellationToken));
    }

    [HttpGet("schemes")]
    public async Task<IActionResult> GetSchemes([FromQuery(Name = "customer_id")] ulong customerId, [FromQuery(Name = "invoice_date")] DateTime? invoiceDate, CancellationToken cancellationToken)
    {
        return Ok(await _newInvoiceService.GetSchemeOptionsAsync(customerId, invoiceDate, cancellationToken));
    }

    [HttpGet("filter-schemes")]
    public async Task<IActionResult> GetSchemeFilters([FromQuery] string? audience, CancellationToken cancellationToken)
    {
        return Ok(await _newInvoiceService.GetSchemeFilterOptionsAsync(cancellationToken, audience));
    }

    /// <summary>The products a Quantity Slab scheme covers, for the invoice table's product dropdown.</summary>
    [HttpGet("scheme-products")]
    public async Task<IActionResult> GetSchemeProducts([FromQuery(Name = "scheme_id")] ulong schemeId, CancellationToken cancellationToken)
    {
        return Ok(await _newInvoiceService.GetSchemeProductsAsync(schemeId, cancellationToken));
    }

    /// <summary>Live preview of the points the entered quantities would earn on a Quantity Slab scheme.</summary>
    [HttpPost("quantity-points")]
    public async Task<IActionResult> PreviewQuantityPoints([FromBody] Application.DTOs.NewInvoices.QuantityPointsPreviewRequest request, CancellationToken cancellationToken)
    {
        return Ok(await _newInvoiceService.PreviewQuantityPointsAsync(request, cancellationToken));
    }

    [RequirePermission("invoice_transaction.detail")]
    [HttpGet("{id}")]
    public async Task<IActionResult> GetInvoice(ulong id, CancellationToken cancellationToken)
    {
        var response = await _newInvoiceService.GetInvoiceAsync(id, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [RequirePermission("invoice_transaction.create")]
    [HttpPost]
    public async Task<IActionResult> CreateInvoice([FromForm] NewInvoiceFormRequest form, CancellationToken cancellationToken)
    {
        if (IncomingFiles(form).Count == 0)
        {
            return UnprocessableEntity(new { status = "error", message = new { attachment = new[] { "Invoice attachment is required." } } });
        }
        var request = await ToRequestAsync(form, cancellationToken);
        var response = await WithoutOrphanUploadAsync(request, form,
            () => _newInvoiceService.CreateInvoiceAsync(request, CurrentUserId(), cancellationToken));
        return StatusCode(StatusCodes.Status201Created, response);
    }

    [RequirePermission("invoice_transaction.edit")]
    [HttpPut("{id}")]
    [HttpPatch("{id}")]
    public async Task<IActionResult> UpdateInvoice(ulong id, [FromForm] NewInvoiceFormRequest form, CancellationToken cancellationToken)
    {
        var request = await ToRequestAsync(form, cancellationToken);
        var response = await WithoutOrphanUploadAsync(request, form,
            () => _newInvoiceService.UpdateInvoiceAsync(id, request, CurrentUserId(), cancellationToken));

        // Files the edit took off the invoice are only cleared once the database change
        // has stuck, so a failed update never loses an attachment it kept.
        if (response.Extra.TryGetValue("removed_files", out var removed) && removed is IEnumerable<string> files)
        {
            foreach (var file in files) DeleteStoredFile(file);
            response.Extra.Remove("removed_files");
        }

        return Ok(response);
    }

    [RequirePermission("invoice_transaction.delete")]
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteInvoice(ulong id, CancellationToken cancellationToken)
    {
        var response = await _newInvoiceService.DeleteInvoiceAsync(id,
            IsSuperAdmin() ? InvoiceDeletePolicy.AnyStatus : InvoiceDeletePolicy.PendingOnly,
            CurrentUserId(), cancellationToken);

        if (response.Extra.TryGetValue("removed_files", out var removed) && removed is IEnumerable<string> files)
        {
            foreach (var file in files) DeleteStoredFile(file);
            response.Extra.Remove("removed_files");
        }

        return Ok(response);
    }

    private bool IsSuperAdmin() =>
        User.Claims.Any(claim => claim.Type == ClaimTypes.Role
            && string.Equals(claim.Value, "superadmin", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Clears an attachment this API stored. Legacy files served from the read-only
    /// media mount are left alone; only their database rows go.
    /// </summary>
    private void DeleteStoredFile(string storedPath)
    {
        const string uploadPrefix = "/uploads/new-invoices/";
        if (string.IsNullOrWhiteSpace(storedPath) || !storedPath.StartsWith(uploadPrefix, StringComparison.OrdinalIgnoreCase)) return;

        var fileName = Path.GetFileName(storedPath);
        if (string.IsNullOrWhiteSpace(fileName)) return;

        var root = Path.Combine(_environment.WebRootPath ?? Path.Combine(_environment.ContentRootPath, "wwwroot"), "uploads", "new-invoices");
        var path = Path.Combine(root, fileName);
        try
        {
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        }
        catch (IOException)
        {
            // The row is gone either way; a locked file must not fail the request.
        }
    }

    [RequirePermission("invoice_transaction.approve_ss")]
    [HttpPost("{id}/approve/ss")]
    public async Task<IActionResult> ApproveSs(ulong id, [FromBody] NewInvoiceApprovalRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _newInvoiceService.ApproveInvoiceAsync(id, "ss", request.Remark, request.ApprovedAmount, request.ApprovedQuantity, request.ApprovedQuantities, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [RequirePermission("invoice_transaction.approve_sales")]
    [HttpPost("{id}/approve/sales")]
    public async Task<IActionResult> ApproveSales(ulong id, [FromBody] NewInvoiceApprovalRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _newInvoiceService.ApproveInvoiceAsync(id, "sales", request.Remark, request.ApprovedAmount, request.ApprovedQuantity, request.ApprovedQuantities, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [RequirePermission("invoice_transaction.approve_ho")]
    [HttpPost("{id}/approve/ho")]
    public async Task<IActionResult> ApproveHo(ulong id, [FromBody] NewInvoiceApprovalRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _newInvoiceService.ApproveInvoiceAsync(id, "ho", request.Remark, request.ApprovedAmount, request.ApprovedQuantity, request.ApprovedQuantities, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [RequirePermission("invoice_transaction.hold")]
    [HttpPost("{id}/hold")]
    public async Task<IActionResult> Hold(ulong id, [FromBody] NewInvoiceApprovalRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _newInvoiceService.HoldInvoiceAsync(id, request.Remark, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    [RequirePermission("invoice_transaction.reject")]
    [HttpPost("{id}/reject")]
    public async Task<IActionResult> Reject(ulong id, [FromBody] NewInvoiceApprovalRequestDto request, CancellationToken cancellationToken)
    {
        var response = await _newInvoiceService.RejectInvoiceAsync(id, request.Remark, CurrentUserId(), cancellationToken);
        return Ok(response);
    }

    private ulong? CurrentUserId()
    {
        var subject = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return ulong.TryParse(subject, out var userId) ? userId : null;
    }

    private string BackendBaseUrl() => Request.PublicBaseUrl();

    private async Task<NewInvoiceRequestDto> ToRequestAsync(NewInvoiceFormRequest form, CancellationToken cancellationToken)
    {
        var files = IncomingFiles(form);
        var saved = files.Count > 0 ? await _attachments.SaveAsync(files, cancellationToken) : [];

        return new NewInvoiceRequestDto
        {
            SecondaryCustomerId = form.SecondaryCustomerId,
            DealerCustomerId = form.DealerCustomerId,
            SchemeId = form.SchemeId,
            InvoiceNumber = form.InvoiceNumber,
            InvoiceDate = form.InvoiceDate,
            Amount = form.Amount,
            Points = form.Points,
            Attachment = saved.Count > 0 ? saved[0].FilePath : form.Attachment,
            Attachments = saved.Select(x => new InvoiceAttachmentInput
            {
                FilePath = x.FilePath, FileName = x.FileName, MimeType = x.MimeType, FileSize = x.FileSize
            }).ToList(),
            RemovedAttachmentIds = form.RemovedAttachmentIds ?? [],
            Items = ParseItems(form.Items)
        };
    }

    private static List<InvoiceItemInput>? ParseItems(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<List<InvoiceItemInput>>(json, new System.Text.Json.JsonSerializerOptions
            {
                PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.SnakeCaseLower,
                PropertyNameCaseInsensitive = true
            }) ?? [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    /// <summary>Whatever the caller sent, as one list, so the old single-file shape and the
    /// current multi-file one both work.</summary>
    private static List<IFormFile> IncomingFiles(NewInvoiceFormRequest form)
    {
        var files = new List<IFormFile>();
        if (form.AttachmentFile is { Length: > 0 }) files.Add(form.AttachmentFile);
        if (form.AttachmentFiles is not null) files.AddRange(form.AttachmentFiles.Where(x => x.Length > 0));
        return files;
    }

    /// <summary>The attachment is written to disk before the service validates the rest
    /// of the request, so a rejected invoice (duplicate number, ineligible scheme) would
    /// otherwise leave the uploaded file behind on every retry.</summary>
    private async Task<LaravelApiResponse> WithoutOrphanUploadAsync(
        NewInvoiceRequestDto request,
        NewInvoiceFormRequest form,
        Func<Task<LaravelApiResponse>> action)
    {
        try
        {
            return await action();
        }
        catch
        {
            _attachments.DeleteAll((request.Attachments ?? []).Select(x => x.FilePath));
            throw;
        }
    }

    private void DeleteUpload(string? storedPath)
    {
        if (string.IsNullOrWhiteSpace(storedPath) || !storedPath.StartsWith("/uploads/new-invoices/", StringComparison.Ordinal)) return;

        var root = _environment.WebRootPath ?? Path.Combine(_environment.ContentRootPath, "wwwroot");
        var path = Path.Combine(root, storedPath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));

        try
        {
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        }
        catch (IOException)
        {
            // A file left behind is noise, not a failure - never mask the real error.
        }
    }

    private async Task<string?> SaveFileAsync(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0) return null;
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (extension is not (".pdf" or ".jpg" or ".jpeg" or ".png" or ".webp")
            && !file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            throw new Shared.Exceptions.LaravelHttpException(422, "Only PDF and image invoice attachments are allowed.");
        }
        var root = Path.Combine(_environment.WebRootPath ?? Path.Combine(_environment.ContentRootPath, "wwwroot"), "uploads", "new-invoices");
        Directory.CreateDirectory(root);
        var fileName = $"{Guid.NewGuid():N}{extension}";
        var path = Path.Combine(root, fileName);
        await using var stream = System.IO.File.Create(path);
        await file.CopyToAsync(stream, cancellationToken);
        return $"/uploads/new-invoices/{fileName}";
    }
}

public sealed class NewInvoiceFormRequest
{
    [FromForm(Name = "secondary_customer_id")] public ulong SecondaryCustomerId { get; set; }
    [FromForm(Name = "dealer_id")] public ulong? DealerCustomerId { get; set; }
    [FromForm(Name = "scheme_id")] public ulong? SchemeId { get; set; }
    [FromForm(Name = "invoice_number")] public string? InvoiceNumber { get; set; }
    [FromForm(Name = "invoice_date")] public DateTime? InvoiceDate { get; set; }
    [FromForm(Name = "amount")] public decimal? Amount { get; set; }
    [FromForm(Name = "points")] public decimal? Points { get; set; }
    [FromForm(Name = "attachment")] public string? Attachment { get; set; }
    [FromForm(Name = "attachment_file")] public IFormFile? AttachmentFile { get; set; }
    /// <summary>Several files at once. The single attachment_file field is still read, so
    /// nothing that posts the old shape breaks.</summary>
    [FromForm(Name = "attachment_files")] public List<IFormFile>? AttachmentFiles { get; set; }
    [FromForm(Name = "removed_attachment_ids")] public List<long>? RemovedAttachmentIds { get; set; }
    /// <summary>The Quantity Slab product lines, as a JSON array string:
    /// [{"product_id":1,"quantity":3,"price":100}, ...]. Empty for other scheme types.</summary>
    [FromForm(Name = "items")] public string? Items { get; set; }
}
