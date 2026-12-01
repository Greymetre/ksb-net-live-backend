using Application.DTOs.MasterData;
using Application.DTOs.Products;
using Shared.Responses;

namespace Application.Interfaces.Services;

public interface IProductService
{
    Task<LaravelApiResponse> GetSegmentsAsync(string? search, bool includeInactive, int? page, int? pageSize, CancellationToken cancellationToken, int? financialYear = null);
    Task<MasterDataFileDto> ExportSegmentsAsync(string? search, CancellationToken cancellationToken, int? financialYear = null);
    Task<MasterDataFileDto> GetSegmentTemplateAsync(CancellationToken cancellationToken);
    Task<LaravelApiResponse> UploadSegmentsAsync(Stream fileStream, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> CreateSegmentAsync(ProductSegmentRequestDto request, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> UpdateSegmentAsync(ulong id, ProductSegmentRequestDto request, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> SetSegmentActiveAsync(ulong id, string? active, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> DeleteSegmentAsync(ulong id, ulong? actorUserId, CancellationToken cancellationToken);

    Task<LaravelApiResponse> GetFamiliesAsync(ulong? segmentId, string? search, bool includeInactive, int? page, int? pageSize, CancellationToken cancellationToken, int? financialYear = null);
    Task<MasterDataFileDto> ExportFamiliesAsync(ulong? segmentId, string? search, CancellationToken cancellationToken, int? financialYear = null);
    Task<MasterDataFileDto> GetFamilyTemplateAsync(CancellationToken cancellationToken);
    Task<LaravelApiResponse> UploadFamiliesAsync(Stream fileStream, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> CreateFamilyAsync(ProductFamilyRequestDto request, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> UpdateFamilyAsync(ulong id, ProductFamilyRequestDto request, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> SetFamilyActiveAsync(ulong id, string? active, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> DeleteFamilyAsync(ulong id, ulong? actorUserId, CancellationToken cancellationToken);

    Task<LaravelApiResponse> GetProductsAsync(ulong? segmentId, ulong? familyId, string? search, bool includeInactive, int? page, int? pageSize, CancellationToken cancellationToken, int? financialYear = null);
    Task<MasterDataFileDto> ExportProductsAsync(ulong? segmentId, ulong? familyId, string? search, string baseUrl, CancellationToken cancellationToken, int? financialYear = null);
    Task<MasterDataFileDto> GetProductTemplateAsync(CancellationToken cancellationToken);
    Task<LaravelApiResponse> UploadProductsAsync(Stream fileStream, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> CreateProductAsync(ProductRequestDto request, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> UpdateProductAsync(ulong id, ProductRequestDto request, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> SetProductActiveAsync(ulong id, string? active, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> DeleteProductAsync(ulong id, ulong? actorUserId, CancellationToken cancellationToken);
}
