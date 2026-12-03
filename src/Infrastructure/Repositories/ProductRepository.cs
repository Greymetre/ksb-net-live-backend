using Application.Common;
using Application.DTOs.Products;
using Application.Interfaces.Repositories;
using Domain.Entities;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories;

public sealed class ProductRepository : IProductRepository
{
    private const int MaxRows = 50000;
    private readonly AppDbContext _dbContext;

    public ProductRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyCollection<ProductSegmentDto>> GetSegmentsAsync(string? search, bool includeInactive, CancellationToken cancellationToken, int? financialYear = null) =>
        await ProjectSegments(FilteredSegments(search, includeInactive).WhereFinancialYear(financialYear, x => x.CreatedAt).OrderByDescending(x => x.Id).Take(MaxRows)).ToListAsync(cancellationToken);

    public async Task<PagedResult<ProductSegmentDto>> GetSegmentsPagedAsync(string? search, bool includeInactive, int page, int pageSize, CancellationToken cancellationToken, int? financialYear = null)
    {
        var query = FilteredSegments(search, includeInactive).WhereFinancialYear(financialYear, x => x.CreatedAt).OrderByDescending(x => x.Id);
        var total = await query.LongCountAsync(cancellationToken);
        var items = await ProjectSegments(query.Skip((page - 1) * pageSize).Take(pageSize)).ToListAsync(cancellationToken);
        return new PagedResult<ProductSegmentDto>(items, total, page, pageSize);
    }

    private IQueryable<ProductCategory> FilteredSegments(string? search, bool includeInactive)
    {
        var query = SegmentQuery(includeInactive);
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => x.CategoryName.Contains(search.Trim()));
        return query;
    }

    public Task<ProductSegmentDto?> GetSegmentAsync(ulong id, CancellationToken cancellationToken) =>
        ProjectSegments(SegmentQuery(true).Where(x => x.Id == id)).FirstOrDefaultAsync(cancellationToken);

    public async Task<ProductSegmentDto> CreateSegmentAsync(ProductSegmentRequestDto request, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var segment = new ProductCategory
        {
            Active = NormalizeActive(request.Active),
            CategoryName = request.Name!.Trim(),
            CategoryImage = string.Empty,
            SapCode = NormalizeText(request.SapCode),
            CreatedBy = actorUserId,
            CreatedAt = now,
            UpdatedAt = now
        };
        await _dbContext.ProductCategories.AddAsync(segment, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return (await GetSegmentAsync(segment.Id, cancellationToken))!;
    }

    public async Task<ProductSegmentDto?> UpdateSegmentAsync(ulong id, ProductSegmentRequestDto request, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var segment = await _dbContext.ProductCategories.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (segment is null) return null;
        if (!string.IsNullOrWhiteSpace(request.Name)) segment.CategoryName = request.Name.Trim();
        if (request.SapCode is not null) segment.SapCode = NormalizeText(request.SapCode);
        segment.Active = NormalizeActive(request.Active, segment.Active);
        segment.UpdatedBy = actorUserId;
        segment.UpdatedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);
        return await GetSegmentAsync(id, cancellationToken);
    }

    public async Task<ProductSegmentDto?> SetSegmentActiveAsync(ulong id, string? active, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var segment = await _dbContext.ProductCategories.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (segment is null) return null;
        segment.Active = NormalizeActive(active, Toggle(segment.Active));
        segment.UpdatedBy = actorUserId;
        segment.UpdatedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);
        return await GetSegmentAsync(id, cancellationToken);
    }

    public async Task<bool> DeleteSegmentAsync(ulong id, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var segment = await _dbContext.ProductCategories.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (segment is null) return false;
        segment.Active = "N";
        segment.DeletedAt = DateTime.UtcNow;
        segment.UpdatedBy = actorUserId;
        segment.UpdatedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyCollection<ProductFamilyDto>> GetFamiliesAsync(ulong? segmentId, string? search, bool includeInactive, CancellationToken cancellationToken, int? financialYear = null) =>
        await ProjectFamilies(FilteredFamilies(segmentId, search, includeInactive).WhereFinancialYear(financialYear, x => x.CreatedAt).OrderByDescending(x => x.Id).Take(MaxRows)).ToListAsync(cancellationToken);

    public async Task<PagedResult<ProductFamilyDto>> GetFamiliesPagedAsync(ulong? segmentId, string? search, bool includeInactive, int page, int pageSize, CancellationToken cancellationToken, int? financialYear = null)
    {
        var query = FilteredFamilies(segmentId, search, includeInactive).WhereFinancialYear(financialYear, x => x.CreatedAt).OrderByDescending(x => x.Id);
        var total = await query.LongCountAsync(cancellationToken);
        var items = await ProjectFamilies(query.Skip((page - 1) * pageSize).Take(pageSize)).ToListAsync(cancellationToken);
        return new PagedResult<ProductFamilyDto>(items, total, page, pageSize);
    }

    private IQueryable<ProductFamily> FilteredFamilies(ulong? segmentId, string? search, bool includeInactive)
    {
        var query = FamilyQuery(includeInactive);
        if (segmentId.HasValue) query = query.Where(x => x.CategoryId == segmentId);
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => x.SubcategoryName.Contains(search.Trim()));
        return query;
    }

    public Task<ProductFamilyDto?> GetFamilyAsync(ulong id, CancellationToken cancellationToken) =>
        ProjectFamilies(FamilyQuery(true).Where(x => x.Id == id)).FirstOrDefaultAsync(cancellationToken);

    public async Task<ProductFamilyDto> CreateFamilyAsync(ProductFamilyRequestDto request, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var family = new ProductFamily
        {
            Active = NormalizeActive(request.Active),
            SubcategoryName = request.Name!.Trim(),
            SubcategoryImage = string.Empty,
            CategoryId = request.SegmentId,
            SapCode = NormalizeText(request.SapCode),
            CreatedBy = actorUserId,
            CreatedAt = now,
            UpdatedAt = now
        };
        await _dbContext.ProductFamilies.AddAsync(family, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return (await GetFamilyAsync(family.Id, cancellationToken))!;
    }

    public async Task<ProductFamilyDto?> UpdateFamilyAsync(ulong id, ProductFamilyRequestDto request, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var family = await _dbContext.ProductFamilies.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (family is null) return null;
        if (!string.IsNullOrWhiteSpace(request.Name)) family.SubcategoryName = request.Name.Trim();
        if (request.SegmentId.HasValue) family.CategoryId = request.SegmentId;
        if (request.SapCode is not null) family.SapCode = NormalizeText(request.SapCode);
        family.Active = NormalizeActive(request.Active, family.Active);
        family.UpdatedBy = actorUserId;
        family.UpdatedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);
        return await GetFamilyAsync(id, cancellationToken);
    }

    public async Task<ProductFamilyDto?> SetFamilyActiveAsync(ulong id, string? active, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var family = await _dbContext.ProductFamilies.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (family is null) return null;
        family.Active = NormalizeActive(active, Toggle(family.Active));
        family.UpdatedBy = actorUserId;
        family.UpdatedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);
        return await GetFamilyAsync(id, cancellationToken);
    }

    public async Task<bool> DeleteFamilyAsync(ulong id, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var family = await _dbContext.ProductFamilies.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (family is null) return false;
        family.Active = "N";
        family.DeletedAt = DateTime.UtcNow;
        family.UpdatedBy = actorUserId;
        family.UpdatedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyCollection<ProductDto>> GetProductsAsync(ulong? segmentId, ulong? familyId, string? search, bool includeInactive, CancellationToken cancellationToken, int? financialYear = null) =>
        await ProjectProducts(FilteredProducts(segmentId, familyId, search, includeInactive).WhereFinancialYear(financialYear, x => x.CreatedAt).OrderByDescending(x => x.Id).Take(MaxRows)).ToListAsync(cancellationToken);

    // Real database paging: only one page is projected and materialized, so the
    // listing cost no longer grows with the size of the catalogue.
    public async Task<PagedResult<ProductDto>> GetProductsPagedAsync(ulong? segmentId, ulong? familyId, string? search, bool includeInactive, int page, int pageSize, CancellationToken cancellationToken, int? financialYear = null)
    {
        var query = FilteredProducts(segmentId, familyId, search, includeInactive).WhereFinancialYear(financialYear, x => x.CreatedAt).OrderByDescending(x => x.Id);
        var total = await query.LongCountAsync(cancellationToken);
        var items = await ProjectProducts(query.Skip((page - 1) * pageSize).Take(pageSize)).ToListAsync(cancellationToken);
        return new PagedResult<ProductDto>(items, total, page, pageSize);
    }

    private IQueryable<Product> FilteredProducts(ulong? segmentId, ulong? familyId, string? search, bool includeInactive)
    {
        var query = ProductQuery(includeInactive);
        if (segmentId.HasValue) query = query.Where(x => x.CategoryId == segmentId);
        if (familyId.HasValue) query = query.Where(x => x.SubcategoryId == familyId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var value = search.Trim();
            // Part numbers are spread across three columns in the imported catalogue:
            // part_no is a placeholder dot on legacy rows, while the real material code
            // sits in product_code / sap_code. Search all of them plus the model series.
            query = query.Where(x =>
                x.ProductName.Contains(value)
                || x.Description.Contains(value)
                || x.PartNo.Contains(value)
                || (x.ProductCode != null && x.ProductCode.Contains(value))
                || (x.SapCode != null && x.SapCode.Contains(value))
                || x.ModelNo.Contains(value));
        }
        return query;
    }

    /// <summary>Is this part number already on another live product? Compared without case or
    /// surrounding spaces, against part_no and product_code (kept equal to it).</summary>
    public Task<bool> PartNoExistsAsync(string partNo, ulong? excludeId, CancellationToken cancellationToken)
    {
        var value = partNo.Trim().ToLower();
        return _dbContext.Products.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(x => x.DeletedAt == null
                && (excludeId == null || x.Id != excludeId)
                && ((x.PartNo != null && x.PartNo.Trim().ToLower() == value) || (x.ProductCode != null && x.ProductCode.Trim().ToLower() == value)), cancellationToken);
    }

    public Task<ProductDto?> GetProductAsync(ulong id, CancellationToken cancellationToken) =>
        ProjectProducts(ProductQuery(true).Where(x => x.Id == id)).FirstOrDefaultAsync(cancellationToken);

    public async Task<ProductDto> CreateProductAsync(ProductRequestDto request, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var product = new Product
        {
            Active = NormalizeActive(request.Active),
            CategoryId = request.SegmentId,
            SubcategoryId = request.FamilyId,
            ProductName = request.ProductName!.Trim(),
            DisplayName = request.ProductName.Trim(),
            PartNo = request.PartNo!.Trim(),
            // Kept equal to part_no: the export, the order screens and the SFA read product_code.
            ProductCode = request.PartNo.Trim(),
            ProductImage = NormalizeText(request.Attachment) ?? string.Empty,
            Description = NormalizeText(request.Description) ?? string.Empty,
            CreatedBy = actorUserId,
            CreatedAt = now,
            UpdatedAt = now
        };
        await _dbContext.Products.AddAsync(product, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await SaveProductDetailAsync(product.Id, request.Mrp, cancellationToken);
        return (await GetProductAsync(product.Id, cancellationToken))!;
    }

    public async Task<ProductDto?> UpdateProductAsync(ulong id, ProductRequestDto request, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var product = await _dbContext.Products.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (product is null) return null;
        if (request.SegmentId.HasValue) product.CategoryId = request.SegmentId;
        if (request.FamilyId.HasValue) product.SubcategoryId = request.FamilyId;
        if (!string.IsNullOrWhiteSpace(request.ProductName))
        {
            product.ProductName = request.ProductName.Trim();
            product.DisplayName = product.ProductName;
        }
        if (!string.IsNullOrWhiteSpace(request.PartNo))
        {
            product.PartNo = request.PartNo.Trim();
            product.ProductCode = product.PartNo;
        }
        if (request.Attachment is not null) product.ProductImage = NormalizeText(request.Attachment) ?? string.Empty;
        if (request.Description is not null) product.Description = NormalizeText(request.Description) ?? string.Empty;
        product.Active = NormalizeActive(request.Active, product.Active);
        product.UpdatedBy = actorUserId;
        product.UpdatedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);
        // No MRP sent = keep the stored price. An explicit 0 is a price like any other.
        if (request.Mrp.HasValue) await SaveProductDetailAsync(product.Id, request.Mrp, cancellationToken);
        return await GetProductAsync(id, cancellationToken);
    }

    public async Task<ProductDto?> SetProductActiveAsync(ulong id, string? active, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var product = await _dbContext.Products.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (product is null) return null;
        product.Active = NormalizeActive(active, Toggle(product.Active));
        product.UpdatedBy = actorUserId;
        product.UpdatedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);
        return await GetProductAsync(id, cancellationToken);
    }

    public async Task<bool> DeleteProductAsync(ulong id, ulong? actorUserId, CancellationToken cancellationToken)
    {
        var product = await _dbContext.Products.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (product is null) return false;
        product.Active = "N";
        product.DeletedAt = DateTime.UtcNow;
        product.UpdatedBy = actorUserId;
        product.UpdatedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    private IQueryable<ProductCategory> SegmentQuery(bool includeInactive)
    {
        var query = includeInactive ? _dbContext.ProductCategories.IgnoreQueryFilters().Where(x => x.DeletedAt == null) : _dbContext.ProductCategories.AsQueryable();
        return includeInactive ? query : query.Where(x => x.Active == "Y");
    }

    private IQueryable<ProductFamily> FamilyQuery(bool includeInactive)
    {
        // DeletedAt is filtered by hand on both paths: the name joins in ProjectFamilies use
        // IgnoreQueryFilters, which switches the soft-delete filter off for the whole query.
        var query = _dbContext.ProductFamilies.IgnoreQueryFilters().Where(x => x.DeletedAt == null);
        return includeInactive ? query : query.Where(x => x.Active == "Y");
    }

    private IQueryable<Product> ProductQuery(bool includeInactive)
    {
        // See FamilyQuery: filtered by hand, since ProjectProducts ignores query filters.
        var query = _dbContext.Products.IgnoreQueryFilters().Where(x => x.DeletedAt == null);
        return includeInactive ? query : query.Where(x => x.Active == "Y");
    }

    private IQueryable<ProductSegmentDto> ProjectSegments(IQueryable<ProductCategory> query) =>
        from segment in query.AsNoTracking()
        join createdBy in _dbContext.Users.AsNoTracking() on segment.CreatedBy equals createdBy.Id into userJoin
        from createdBy in userJoin.DefaultIfEmpty()
        select new ProductSegmentDto
        {
            Id = segment.Id,
            Active = segment.Active,
            Name = segment.CategoryName,
            SapCode = segment.SapCode,
            CreatedBy = segment.CreatedBy,
            CreatedByName = createdBy == null ? null : createdBy.Name,
            CreatedAt = segment.CreatedAt
        };

    private IQueryable<ProductFamilyDto> ProjectFamilies(IQueryable<ProductFamily> query) =>
        from family in query.AsNoTracking()
        join segment in _dbContext.ProductCategories.IgnoreQueryFilters().AsNoTracking() on family.CategoryId equals segment.Id into segmentJoin
        from segment in segmentJoin.DefaultIfEmpty()
        join createdBy in _dbContext.Users.AsNoTracking() on family.CreatedBy equals createdBy.Id into userJoin
        from createdBy in userJoin.DefaultIfEmpty()
        select new ProductFamilyDto
        {
            Id = family.Id,
            Active = family.Active,
            Name = family.SubcategoryName,
            SegmentId = family.CategoryId,
            SegmentName = segment == null ? null : segment.CategoryName,
            SapCode = family.SapCode,
            CreatedBy = family.CreatedBy,
            CreatedByName = createdBy == null ? null : createdBy.Name,
            CreatedAt = family.CreatedAt
        };

    private IQueryable<ProductDto> ProjectProducts(IQueryable<Product> query) =>
        from product in query.AsNoTracking()
        join segment in _dbContext.ProductCategories.IgnoreQueryFilters().AsNoTracking() on product.CategoryId equals segment.Id into segmentJoin
        from segment in segmentJoin.DefaultIfEmpty()
        join family in _dbContext.ProductFamilies.IgnoreQueryFilters().AsNoTracking() on product.SubcategoryId equals family.Id into familyJoin
        from family in familyJoin.DefaultIfEmpty()
        join createdBy in _dbContext.Users.AsNoTracking() on product.CreatedBy equals createdBy.Id into userJoin
        from createdBy in userJoin.DefaultIfEmpty()
        let detail = _dbContext.ProductDetails.AsNoTracking().Where(x => x.ProductId == product.Id && x.DeletedAt == null).OrderByDescending(x => x.Id).FirstOrDefault()
        select new ProductDto
        {
            Id = product.Id,
            Active = product.Active,
            SegmentId = product.CategoryId,
            SegmentName = segment == null ? null : segment.CategoryName,
            FamilyId = product.SubcategoryId,
            FamilyName = family == null ? null : family.SubcategoryName,
            // Part No and product code are one number. The catalogue carries it in product_code
            // (part_no is a placeholder "." on imported rows), so product_code is what is shown.
            PartNo = product.ProductCode != null && product.ProductCode.Trim() != "" ? product.ProductCode : product.PartNo,
            ProductName = product.ProductName,
            ProductCode = product.ProductCode,
            DisplayName = product.DisplayName,
            Description = product.Description,
            ProductImage = product.ProductImage,
            Specification = product.Specification,
            ProductNo = product.ProductNo,
            ModelNo = product.ModelNo,
            SapCode = product.SapCode,
            HsnSac = product.HsnSac,
            Mrp = detail == null ? null : detail.Mrp,
            Price = detail == null ? null : detail.Price,
            SellingPrice = detail == null ? null : detail.SellingPrice,
            Attachment = product.ProductImage,
            CreatedBy = product.CreatedBy,
            CreatedByName = createdBy == null ? null : createdBy.Name,
            CreatedAt = product.CreatedAt
        };

    private async Task SaveProductDetailAsync(ulong productId, decimal? mrp, CancellationToken cancellationToken)
    {
        mrp ??= 0;
        var detail = await _dbContext.ProductDetails.FirstOrDefaultAsync(x => x.ProductId == productId, cancellationToken);
        if (detail is null)
        {
            detail = new ProductDetail { ProductId = productId, Active = "Y", CreatedAt = DateTime.UtcNow };
            await _dbContext.ProductDetails.AddAsync(detail, cancellationToken);
        }
        detail.Mrp = mrp;
        detail.Price = mrp;
        detail.SellingPrice = mrp;
        detail.UpdatedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    private static string NormalizeActive(string? active, string fallback = "Y") =>
        string.IsNullOrWhiteSpace(active) ? fallback : active.Trim().Equals("N", StringComparison.OrdinalIgnoreCase) ? "N" : "Y";

    private static string Toggle(string active) => active.Equals("Y", StringComparison.OrdinalIgnoreCase) ? "N" : "Y";

    private static string? NormalizeText(string? value)
    {
        if (value is null) return null;
        var trimmed = value.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
}
