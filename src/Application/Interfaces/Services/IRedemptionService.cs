using Application.DTOs.Redemptions;
using Application.DTOs.MasterData;
using Shared.Responses;

namespace Application.Interfaces.Services;

public interface IRedemptionService
{
    Task<LaravelApiResponse> GetRedemptionsAsync(RedemptionFilterDto filter, CancellationToken cancellationToken);
    Task<MasterDataFileDto> ExportRedemptionsAsync(RedemptionFilterDto filter, CancellationToken cancellationToken);
    Task<LaravelApiResponse> GetCustomerOptionsAsync(string? search, ulong? actorUserId, CancellationToken cancellationToken, string? audience = null);
    Task<LaravelApiResponse> CreateRedemptionAsync(RedemptionCreateRequestDto request, ulong? actorUserId, CancellationToken cancellationToken, bool scopeInvoicesToActor = true, bool isAppChannel = false);
    Task<LaravelApiResponse> UpdateRedemptionAsync(ulong id, RedemptionCreateRequestDto request, ulong? actorUserId, bool actorIsSuperAdmin, CancellationToken cancellationToken);
    Task<RedemptionImportResultDto> ImportRedemptionsAsync(Stream fileStream, ulong? actorUserId, bool scopeInvoicesToActor, CancellationToken cancellationToken);
    Task<RedemptionImportResultDto> UpdateRedemptionsImportAsync(Stream fileStream, string fileName, ulong? actorUserId, CancellationToken cancellationToken);
    MasterDataFileDto GetImportTemplate();
}
