using Application.DTOs.Customers;

namespace Application.Interfaces.Repositories;

public interface ICustomerRepository
{
    Task<Application.Common.PagedResult<CustomerDto>> GetCustomersAsync(CustomerListFilterDto filter, CancellationToken cancellationToken);
    Task<CustomerKycListResultDto> GetKycListAsync(CustomerKycFilterDto filter, CancellationToken cancellationToken);
    Task<IReadOnlyDictionary<ulong, CustomerKycExportStateDto>> GetKycExportStatesAsync(IReadOnlyCollection<ulong> customerIds, CancellationToken cancellationToken);

    /// <summary>The wallet point figures for one customer - earned/expected (total, regular,
    /// booster), redeemed (approved only), rejected and balance - computed exactly as the
    /// customer detail page's point cards. Used by the Wallet Report so its numbers match.</summary>
    Task<CustomerDto> GetPointSummaryAsync(ulong customerId, CancellationToken cancellationToken, int? financialYear = null);

    /// <summary>Each retailer's most recent invoice's scheme name, for the retailer export's
    /// Last Scheme column. A retailer with no invoice, or whose last invoice carries no
    /// scheme, is absent.</summary>
    Task<IReadOnlyDictionary<ulong, string>> GetLastInvoiceSchemeNamesAsync(IReadOnlyCollection<ulong> retailerIds, CancellationToken cancellationToken);
    Task<IReadOnlyCollection<CustomerKycDealerOptionDto>> GetKycDealerOptionsAsync(ulong? actorUserId, CancellationToken cancellationToken);
    /// <summary>Of the given customers, the ones this user is allowed to see. The caller
    /// supplies a small candidate set - the customers that have actually signed in on the
    /// app - so the whole customer table is never materialised to answer it.</summary>
    Task<IReadOnlyCollection<ulong>> FilterVisibleCustomerIdsAsync(ulong? actorUserId, IReadOnlyCollection<ulong> candidateIds, CancellationToken cancellationToken);
    Task<CustomerDto?> GetCustomerAsync(ulong id, ulong? actorUserId, CancellationToken cancellationToken);
    Task<CustomerDto> CreateCustomerAsync(CustomerRequestDto request, ulong? actorUserId, CancellationToken cancellationToken);
    Task<CustomerDto?> UpdateCustomerAsync(ulong id, CustomerRequestDto request, ulong? actorUserId, CancellationToken cancellationToken);
    Task<CustomerDto?> UpdateKycStatusAsync(ulong id, string documentKey, string status, string? remark, ulong actorUserId, CancellationToken cancellationToken);
    Task<CustomerDto?> SetRetailerApprovalStatusAsync(ulong id, string status, string? remark, ulong actorUserId, CancellationToken cancellationToken);
    Task<CustomerDto?> SetCustomerActiveAsync(ulong id, string? active, ulong? actorUserId, CancellationToken cancellationToken);
    Task<bool> DeleteCustomerAsync(ulong id, ulong? actorUserId, CancellationToken cancellationToken);
    Task EnsureDistributorLoginUserAsync(ulong customerId, ulong? actorUserId, CancellationToken cancellationToken);
    Task<bool> MobileExistsAsync(string mobile, ulong? exceptId, CancellationToken cancellationToken);
    Task<bool> EmailExistsAsync(string email, ulong? exceptId, CancellationToken cancellationToken);
    Task<IReadOnlyDictionary<string, ulong>> GetUserIdsByEmployeeCodesAsync(IEnumerable<string> employeeCodes, CancellationToken cancellationToken);
}
