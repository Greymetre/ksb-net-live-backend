using System.Security.Claims;
using Api.Extensions;
using Api.Filters;
using Application.DTOs.Products;
using Application.Interfaces.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Authorize]
[Route("api")]
public sealed class ProductsController : ControllerBase
{
    private readonly IProductService _service;
    private readonly IWebHostEnvironment _environment;

    public ProductsController(IProductService service, IWebHostEnvironment environment)
    {
        _service = service;
        _environment = environment;
    }

    [RequirePermission("segment.view")]
    [HttpGet("segments")]
    public async Task<IActionResult> Segments([FromQuery] string? search, [FromQuery] int? page, [FromQuery(Name = "page_size")] int? pageSize, [FromQuery] int? financialYear, CancellationToken cancellationToken) =>
        Ok(await _service.GetSegmentsAsync(search, includeInactive: true, page, pageSize, cancellationToken, financialYear));

    [HttpGet("getsegments")]
    public async Task<IActionResult> SegmentOptions([FromQuery] string? search, CancellationToken cancellationToken) =>
        Ok(await _service.GetSegmentsAsync(search, includeInactive: false, null, null, cancellationToken));

    [RequirePermission("segment.export")]
    [HttpGet("segments/export")]
    public async Task<IActionResult> ExportSegments([FromQuery] string? search, [FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var file = await _service.ExportSegmentsAsync(search, cancellationToken, financialYear);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [RequirePermission("segment.template")]
    [HttpGet("segments/template")]
    public async Task<IActionResult> SegmentTemplate(CancellationToken cancellationToken)
    {
        var file = await _service.GetSegmentTemplateAsync(cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [RequirePermission("segment.import")]
    [HttpPost("segments/upload")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadSegments(IFormFile import_file, CancellationToken cancellationToken)
    {
        await using var stream = import_file.OpenReadStream();
        return Ok(await _service.UploadSegmentsAsync(stream, CurrentUserId(), cancellationToken));
    }

    [RequirePermission("segment.create")]
    [HttpPost("segments")]
    public async Task<IActionResult> CreateSegment([FromBody] ProductSegmentRequestDto request, CancellationToken cancellationToken) =>
        StatusCode(StatusCodes.Status201Created, await _service.CreateSegmentAsync(request, CurrentUserId(), cancellationToken));

    [RequirePermission("segment.edit")]
    [HttpPut("segments/{id}")]
    [HttpPatch("segments/{id}")]
    public async Task<IActionResult> UpdateSegment(ulong id, [FromBody] ProductSegmentRequestDto request, CancellationToken cancellationToken) =>
        Ok(await _service.UpdateSegmentAsync(id, request, CurrentUserId(), cancellationToken));

    [RequirePermission("segment.active")]
    [HttpPatch("segments/{id}/status")]
    public async Task<IActionResult> SegmentStatus(ulong id, [FromBody] ActiveRequest request, CancellationToken cancellationToken) =>
        Ok(await _service.SetSegmentActiveAsync(id, request.Active, CurrentUserId(), cancellationToken));

    [RequirePermission("segment.delete")]
    [HttpDelete("segments/{id}")]
    public async Task<IActionResult> DeleteSegment(ulong id, CancellationToken cancellationToken) =>
        Ok(await _service.DeleteSegmentAsync(id, CurrentUserId(), cancellationToken));

    [RequirePermission("family.view")]
    [HttpGet("families")]
    public async Task<IActionResult> Families([FromQuery(Name = "segment_id")] ulong? segmentId, [FromQuery] string? search, [FromQuery] int? page, [FromQuery(Name = "page_size")] int? pageSize, [FromQuery] int? financialYear, CancellationToken cancellationToken) =>
        Ok(await _service.GetFamiliesAsync(segmentId, search, includeInactive: true, page, pageSize, cancellationToken, financialYear));

    [HttpGet("getfamilies")]
    public async Task<IActionResult> FamilyOptions([FromQuery(Name = "segment_id")] ulong? segmentId, [FromQuery] string? search, CancellationToken cancellationToken) =>
        Ok(await _service.GetFamiliesAsync(segmentId, search, includeInactive: false, null, null, cancellationToken));

    [RequirePermission("family.export")]
    [HttpGet("families/export")]
    public async Task<IActionResult> ExportFamilies([FromQuery(Name = "segment_id")] ulong? segmentId, [FromQuery] string? search, [FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var file = await _service.ExportFamiliesAsync(segmentId, search, cancellationToken, financialYear);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [RequirePermission("family.template")]
    [HttpGet("families/template")]
    public async Task<IActionResult> FamilyTemplate(CancellationToken cancellationToken)
    {
        var file = await _service.GetFamilyTemplateAsync(cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [RequirePermission("family.import")]
    [HttpPost("families/upload")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadFamilies(IFormFile import_file, CancellationToken cancellationToken)
    {
        await using var stream = import_file.OpenReadStream();
        return Ok(await _service.UploadFamiliesAsync(stream, CurrentUserId(), cancellationToken));
    }

    [RequirePermission("family.create")]
    [HttpPost("families")]
    public async Task<IActionResult> CreateFamily([FromBody] ProductFamilyRequestDto request, CancellationToken cancellationToken) =>
        StatusCode(StatusCodes.Status201Created, await _service.CreateFamilyAsync(request, CurrentUserId(), cancellationToken));

    [RequirePermission("family.edit")]
    [HttpPut("families/{id}")]
    [HttpPatch("families/{id}")]
    public async Task<IActionResult> UpdateFamily(ulong id, [FromBody] ProductFamilyRequestDto request, CancellationToken cancellationToken) =>
        Ok(await _service.UpdateFamilyAsync(id, request, CurrentUserId(), cancellationToken));

    [RequirePermission("family.active")]
    [HttpPatch("families/{id}/status")]
    public async Task<IActionResult> FamilyStatus(ulong id, [FromBody] ActiveRequest request, CancellationToken cancellationToken) =>
        Ok(await _service.SetFamilyActiveAsync(id, request.Active, CurrentUserId(), cancellationToken));

    [RequirePermission("family.delete")]
    [HttpDelete("families/{id}")]
    public async Task<IActionResult> DeleteFamily(ulong id, CancellationToken cancellationToken) =>
        Ok(await _service.DeleteFamilyAsync(id, CurrentUserId(), cancellationToken));

    [RequirePermission("product.view")]
    [HttpGet("products")]
    public async Task<IActionResult> Products([FromQuery(Name = "segment_id")] ulong? segmentId, [FromQuery(Name = "family_id")] ulong? familyId, [FromQuery] string? search, [FromQuery] int? page, [FromQuery(Name = "page_size")] int? pageSize, [FromQuery] int? financialYear, CancellationToken cancellationToken) =>
        Ok(await _service.GetProductsAsync(segmentId, familyId, search, includeInactive: true, page, pageSize, cancellationToken, financialYear));

    // The invoice-detail product lookup is a read-only, active-only search that any
    // signed-in user may run, so it stays outside the product_access gate that guards
    // the full master listing.
    [HttpGet("products/lookup")]
    public async Task<IActionResult> ProductLookup([FromQuery] string? search, [FromQuery(Name = "page_size")] int? pageSize, CancellationToken cancellationToken) =>
        Ok(await _service.GetProductsAsync(null, null, search, includeInactive: false, 1, pageSize is > 0 and <= 50 ? pageSize : 15, cancellationToken));

    [RequirePermission("product.export")]
    [HttpGet("products/export")]
    public async Task<IActionResult> ExportProducts([FromQuery(Name = "segment_id")] ulong? segmentId, [FromQuery(Name = "family_id")] ulong? familyId, [FromQuery] string? search, [FromQuery] int? financialYear, CancellationToken cancellationToken)
    {
        var file = await _service.ExportProductsAsync(segmentId, familyId, search, BackendBaseUrl(), cancellationToken, financialYear);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [RequirePermission("product.template")]
    [HttpGet("products/template")]
    public async Task<IActionResult> ProductTemplate(CancellationToken cancellationToken)
    {
        var file = await _service.GetProductTemplateAsync(cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [RequirePermission("product.import")]
    [HttpPost("products/upload")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadProducts(IFormFile import_file, CancellationToken cancellationToken)
    {
        await using var stream = import_file.OpenReadStream();
        return Ok(await _service.UploadProductsAsync(stream, CurrentUserId(), cancellationToken));
    }

    [RequirePermission("product.create")]
    [HttpPost("products")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> CreateProduct([FromForm] ProductFormRequest form, CancellationToken cancellationToken) =>
        StatusCode(StatusCodes.Status201Created, await _service.CreateProductAsync(await ToProductRequestAsync(form, cancellationToken), CurrentUserId(), cancellationToken));

    [RequirePermission("product.edit")]
    [HttpPut("products/{id}")]
    [HttpPatch("products/{id}")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UpdateProduct(ulong id, [FromForm] ProductFormRequest form, CancellationToken cancellationToken) =>
        Ok(await _service.UpdateProductAsync(id, await ToProductRequestAsync(form, cancellationToken), CurrentUserId(), cancellationToken));

    [RequirePermission("product.active")]
    [HttpPatch("products/{id}/status")]
    public async Task<IActionResult> ProductStatus(ulong id, [FromBody] ActiveRequest request, CancellationToken cancellationToken) =>
        Ok(await _service.SetProductActiveAsync(id, request.Active, CurrentUserId(), cancellationToken));

    [RequirePermission("product.delete")]
    [HttpDelete("products/{id}")]
    public async Task<IActionResult> DeleteProduct(ulong id, CancellationToken cancellationToken) =>
        Ok(await _service.DeleteProductAsync(id, CurrentUserId(), cancellationToken));

    private async Task<ProductRequestDto> ToProductRequestAsync(ProductFormRequest form, CancellationToken cancellationToken)
    {
        var attachment = await SaveFileAsync(form.AttachmentFile, cancellationToken);
        return new ProductRequestDto
        {
            Active = form.Active,
            SegmentId = form.SegmentId,
            FamilyId = form.FamilyId,
            PartNo = form.PartNo,
            ProductName = form.ProductName,
            Mrp = form.Mrp,
            Attachment = attachment ?? form.Attachment,
            // Sent by the CRM popup (empty clears it). A client that leaves the field out keeps the
            // stored description, as before.
            Description = Request.HasFormContentType && Request.Form.ContainsKey("description") ? form.Description ?? string.Empty : null
        };
    }

    private async Task<string?> SaveFileAsync(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0) return null;
        var root = Path.Combine(_environment.WebRootPath ?? Path.Combine(_environment.ContentRootPath, "wwwroot"), "uploads", "products");
        Directory.CreateDirectory(root);
        var fileName = $"{Guid.NewGuid():N}{Path.GetExtension(file.FileName)}";
        var fullPath = Path.Combine(root, fileName);
        await using var stream = System.IO.File.Create(fullPath);
        await file.CopyToAsync(stream, cancellationToken);
        return $"/uploads/products/{fileName}";
    }

    private ulong? CurrentUserId()
    {
        var subject = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return ulong.TryParse(subject, out var userId) ? userId : null;
    }

    private string BackendBaseUrl() => Request.PublicBaseUrl();
}

public sealed class ActiveRequest
{
    public string? Active { get; set; }
}

public sealed class ProductFormRequest
{
    [FromForm(Name = "active")] public string? Active { get; set; }
    [FromForm(Name = "segment_id")] public ulong? SegmentId { get; set; }
    [FromForm(Name = "family_id")] public ulong? FamilyId { get; set; }
    [FromForm(Name = "part_no")] public string? PartNo { get; set; }
    [FromForm(Name = "product_name")] public string? ProductName { get; set; }
    [FromForm(Name = "mrp")] public decimal? Mrp { get; set; }
    [FromForm(Name = "attachment")] public string? Attachment { get; set; }
    [FromForm(Name = "description")] public string? Description { get; set; }
    [FromForm(Name = "attachment_file")] public IFormFile? AttachmentFile { get; set; }
}
