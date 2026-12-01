namespace Application.DTOs.Customers;

public sealed class CustomerDto
{
    public ulong Id { get; set; }
    public string Active { get; set; } = "Y";
    public string Name { get; set; } = string.Empty;
    public string? Mobile { get; set; }
    public string? ContactNumber { get; set; }
    public string? Email { get; set; }
    public string? CustomerCode { get; set; }
    public string? ProfileImage { get; set; }
    public string? ShopImage { get; set; }
    public string? Latitude { get; set; }
    public string? Longitude { get; set; }
    public ulong? CustomerType { get; set; }
    public string CustomerTypeName { get; set; } = string.Empty;
    public string? SapCode { get; set; }
    public ulong? ParentId { get; set; }
    public string? ParentName { get; set; }
    public ulong? CountryId { get; set; }
    public string? CountryName { get; set; }
    public ulong? StateId { get; set; }
    public string? StateName { get; set; }
    public ulong? DistrictId { get; set; }
    public string? DistrictName { get; set; }
    public ulong? CityId { get; set; }
    public string? CityName { get; set; }
    public ulong? PincodeId { get; set; }
    public string? Pincode { get; set; }
    public ulong? CreatedBy { get; set; }
    public string? CreatedByName { get; set; }
    /// <summary>Whether the current user may change this retailer's approval. False for the
    /// creator or the assigned employee (a field user), so the screen can hide the buttons
    /// the server would refuse anyway. Always true for an admin.</summary>
    public bool CanReviewApproval { get; set; } = true;
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public decimal TotalPoints { get; set; }
    public decimal TotalRegularPoints { get; set; }
    public decimal TotalBoosterPoints { get; set; }
    public decimal TotalRedeemPoints { get; set; }
    public decimal TotalRejectedPoints { get; set; }
    public decimal TotalBalancePoints { get; set; }

    /// <summary>Points from invoices still moving through approval - what the customer stands
    /// to earn, kept apart from what is already banked. Rejected invoices count towards
    /// neither.</summary>
    public decimal TotalExpectedPoints { get; set; }
    public decimal TotalExpectedRegularPoints { get; set; }
    public decimal TotalExpectedBoosterPoints { get; set; }
    public Dictionary<string, string?> CustomFields { get; set; } = [];
}

public sealed class CustomerRequestDto
{
    public string? Active { get; set; }
    public string? Name { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? Mobile { get; set; }
    public string? MobileNumber { get; set; }
    public string? ContactNumber { get; set; }
    public string? WhatsappNumber { get; set; }
    public string? AlternateMobile { get; set; }
    public string? Email { get; set; }
    public string? CustomerCode { get; set; }
    public string? ProfileImage { get; set; }
    public string? ShopImage { get; set; }
    public ulong? CustomerType { get; set; }
    public ulong? FirmType { get; set; }
    public ulong? ParentId { get; set; }
    public string? SapCode { get; set; }
    public string? ManagerName { get; set; }
    public string? ManagerPhone { get; set; }
    public IReadOnlyCollection<ulong>? AssignedUserIds { get; set; }
    public Dictionary<string, string?>? CustomFields { get; set; }
}

public sealed class CustomerListFilterDto
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public bool Unpaged { get; set; }
    public ulong? CustomerType { get; set; }
    public string? Search { get; set; }
    public string? Active { get; set; }
    public ulong? StateId { get; set; }
    public ulong? CityId { get; set; }
    public ulong? PincodeId { get; set; }
    public ulong? UserId { get; set; }
    public string? OwnerName { get; set; }
    public string? ShopName { get; set; }
    public string? Mobile { get; set; }
    public ulong? BeatId { get; set; }
    public string? Status { get; set; }
    public ulong[]? DesignationIds { get; set; }
    /// <summary>Customers of this dealer: mapped to it as domestic or agri dealer, or its children.</summary>
    public ulong? DealerId { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    /// <summary>Jan-Dec year the customer was created in. Empty = all years.</summary>
    public int? FinancialYear { get; set; }
    public ulong? ActorUserId { get; set; }
}

public sealed class CustomerKycApprovalRequestDto
{
    public string? Remark { get; set; }
}

public sealed class CustomerApprovalStatusRequestDto
{
    public string? Status { get; set; }
    public string? Remark { get; set; }
}
