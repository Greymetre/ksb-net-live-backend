using Application.DTOs.NewInvoices;
using Application.DTOs.MasterData;
using Shared.Responses;

namespace Application.Interfaces.Services;

public interface INewInvoiceService
{
    Task<LaravelApiResponse> GetInvoicesAsync(NewInvoiceFilterDto filter, ulong? actorUserId, CancellationToken cancellationToken);
    Task<MasterDataFileDto> ExportInvoicesAsync(NewInvoiceFilterDto filter, ulong? actorUserId, string baseUrl, CancellationToken cancellationToken);
    Task<LaravelApiResponse> GetInvoiceAsync(ulong id, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> GetRetailersAsync(string? search, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> GetRetailersAsync(string? search, ulong? actorUserId, int page, int pageSize, CancellationToken cancellationToken, string? audience = null);
    Task<LaravelApiResponse> GetDealersAsync(ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> GetAssignedUsersAsync(ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> GetRetailerDealersAsync(ulong customerId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> GetSchemeOptionsAsync(ulong customerId, DateTime? invoiceDate, CancellationToken cancellationToken);
    Task<LaravelApiResponse> GetSchemeFilterOptionsAsync(CancellationToken cancellationToken, string? audience = null);
    Task<LaravelApiResponse> GetSchemeProductsAsync(ulong schemeId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> PreviewQuantityPointsAsync(Application.DTOs.NewInvoices.QuantityPointsPreviewRequest request, CancellationToken cancellationToken);
    Task<LaravelApiResponse> CreateInvoiceAsync(NewInvoiceRequestDto request, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> UpdateInvoiceAsync(ulong id, NewInvoiceRequestDto request, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> DeleteInvoiceAsync(ulong id, InvoiceDeletePolicy policy, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> ApproveInvoiceAsync(ulong id, string level, string? remark, decimal? approvedAmount, decimal? approvedQuantity, IReadOnlyDictionary<int, decimal>? approvedQuantities, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> HoldInvoiceAsync(ulong id, string? remark, ulong? actorUserId, CancellationToken cancellationToken);
    Task<LaravelApiResponse> RejectInvoiceAsync(ulong id, string? remark, ulong? actorUserId, CancellationToken cancellationToken);
}
