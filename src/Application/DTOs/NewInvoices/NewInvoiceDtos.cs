namespace Application.DTOs.NewInvoices;

public sealed class NewInvoiceDto
{
    public ulong Id { get; set; }
    public ulong SecondaryCustomerId { get; set; }
    public string RetailerCode { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public string ShopName { get; set; } = string.Empty;
    public string MobileNumber { get; set; } = string.Empty;
    public string? CityName { get; set; }
    public string? ZoneName { get; set; }
    public string? BranchName { get; set; }
    public ulong? AssignedDistributorId { get; set; }
    public string? AssignedDistributorName { get; set; }
    /// <summary>The assigned dealer's (distributor's) own customer code, for the export.</summary>
    public string? AssignedDistributorCode { get; set; }
    public string? AssignedEmployeeName { get; set; }
    public string? AssignedEmployeeMobile { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime InvoiceDate { get; set; }
    public decimal Amount { get; set; }
    public decimal Points { get; set; }
    public ulong? SchemeId { get; set; }
    public string? SchemeName { get; set; }
    public string? SchemeCode { get; set; }
    public string? SchemeNote { get; set; }
    public string? SchemeTag { get; set; }
    public string? SchemeBasedOn { get; set; }
    public decimal? SchemeRewardValue { get; set; }
    public decimal SchemePoints { get; set; }
    public decimal ExpectedSchemePoints { get; set; }
    public string? TierName { get; set; }
    public string? SchemeHintMessage { get; set; }
    public decimal RegularWalletPoints { get; set; }
    public decimal BoosterWalletPoints { get; set; }
    /// <summary>The first file, kept so older readers still work.</summary>
    public string? Attachment { get; set; }
    /// <summary>Every file on the invoice - photographs and PDFs.</summary>
    public List<InvoiceAttachmentDto> Attachments { get; set; } = [];
    /// <summary>The Quantity Slab product lines (product, quantity, price), for cross-checking
    /// against the attachment. Empty for other scheme types.</summary>
    public List<InvoiceItemDto> Items { get; set; } = [];
    public int ApprovalStatus { get; set; }
    public string ApprovalStatusLabel { get; set; } = string.Empty;
    public string? ApprovalRemark { get; set; }
    public decimal? SsApprovedAmount { get; set; }
    public decimal? SsApprovedQuantity { get; set; }
    public string? SsApprovalRemark { get; set; }
    public ulong? SsApprovedBy { get; set; }
    public string? SsApprovedByName { get; set; }
    public DateTime? SsApprovedAt { get; set; }
    public decimal? SalesApprovedAmount { get; set; }
    public decimal? SalesApprovedQuantity { get; set; }
    public string? SalesApprovalRemark { get; set; }
    public ulong? SalesApprovedBy { get; set; }
    public string? SalesApprovedByName { get; set; }
    public DateTime? SalesApprovedAt { get; set; }
    public decimal? HoApprovedAmount { get; set; }
    public decimal? HoApprovedQuantity { get; set; }
    public string? HoApprovalRemark { get; set; }
    public ulong? HoApprovedBy { get; set; }
    public string? HoApprovedByName { get; set; }
    public DateTime? HoApprovedAt { get; set; }
    /// <summary>True for a Quantity Slab invoice: the approve popup collects a quantity, not an amount.</summary>
    public bool IsQuantityScheme { get; set; }
    /// <summary>The invoice's total quantity (all product lines summed) - what the slab is read on.</summary>
    public decimal TotalQuantity { get; set; }

    /// <summary>Reason given the last time the invoice was put on hold. Kept even
    /// after the hold is released, so the export still explains the delay.</summary>
    public string? HoldRemark { get; set; }
    public ulong CreatedBy { get; set; }
    public string? CreatedByName { get; set; }

    /// <summary>Who filed the invoice, in words. An internal user is their own name;
    /// a dealer login reads as firm name (owner name), because on that side the firm
    /// is what everyone recognises, not the user row behind it.</summary>
    public string? CreatedByLabel { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public IReadOnlyCollection<NewInvoiceApprovalLogDto> ApprovalLogs { get; set; } = [];
}

public sealed class NewInvoiceApprovalLogDto
{
    public ulong Id { get; set; }
    public DateTime? LogDate { get; set; }
    public ulong? CreatedBy { get; set; }
    public string? CreatedByName { get; set; }
    public string? EmployeeCode { get; set; }
    public string StatusType { get; set; } = string.Empty;
    public int? FromStatus { get; set; }
    public int? ToStatus { get; set; }
    public decimal? ApprovedAmount { get; set; }
    public decimal? ApprovedQuantity { get; set; }
    /// <summary>Per-group approved quantity for a GROUP Quantity Slab invoice (group_no -> qty).
    /// Null for amount schemes and single-ladder quantity schemes.</summary>
    public Dictionary<int, decimal>? ApprovedQuantities { get; set; }
    public string? Remark { get; set; }
    public DateTime? CreatedAt { get; set; }
}

public sealed class NewInvoiceRequestDto
{
    public ulong SecondaryCustomerId { get; set; }
    /// <summary>Which of the retailer's dealers this invoice is for. Optional: the CRM does
    /// not ask, and a retailer with a single dealer does not need to be asked either.</summary>
    public ulong? DealerCustomerId { get; set; }
    public ulong? SchemeId { get; set; }
    public string? InvoiceNumber { get; set; }
    public DateTime? InvoiceDate { get; set; }
    public decimal? Amount { get; set; }
    public decimal? Points { get; set; }
    /// <summary>The first file, still written to the invoice row so older readers work.</summary>
    public string? Attachment { get; set; }
    /// <summary>Files added by this request. Null leaves whatever the invoice already has;
    /// an empty list is a deliberate "no new files".</summary>
    public List<InvoiceAttachmentInput>? Attachments { get; set; }
    /// <summary>Ids of attachments the caller removed while editing.</summary>
    public List<long>? RemovedAttachmentIds { get; set; }
    /// <summary>The product lines of a Quantity Slab invoice (product, quantity, price). Empty or
    /// null for every other scheme type, which carries a single amount instead.</summary>
    public List<InvoiceItemInput>? Items { get; set; }
}

public sealed class InvoiceAttachmentInput
{
    public string FilePath { get; set; } = string.Empty;
    public string? FileName { get; set; }
    public string? MimeType { get; set; }
    public long? FileSize { get; set; }
}

public sealed class InvoiceSchemeOptionDto
{
    public ulong Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    /// <summary>"Invoice" or "Quantity". A Quantity Slab scheme makes the invoice form show the
    /// product/quantity/price table instead of the single amount box.</summary>
    public string SchemeType { get; set; } = "Invoice";
}

public sealed class NewInvoiceFilterDto
{
    public ulong? DistributorCustomerId { get; set; }
    public IReadOnlyCollection<ulong>? SecondaryCustomerIds { get; set; }
    public ulong? SchemeId { get; set; }
    public string? RetailerSearch { get; set; }
    public string? InvoiceNumber { get; set; }
    public int? ApprovalStatus { get; set; }
    /// <summary>Several stages at once, used by the customer view where SS and Sales collapse into In Process.</summary>
    public IReadOnlyCollection<int>? ApprovalStatuses { get; set; }
    public ulong? BranchId { get; set; }
    public ulong[] DivisionIds { get; set; } = [];
    /// <summary>One employee: the invoices of the retailers assigned to them.</summary>
    public ulong? AssignedUserId { get; set; }
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }
    /// <summary>Jan-Dec year of the invoice date. Empty = all years.</summary>
    public int? FinancialYear { get; set; }
    /// <summary>Retailer / Influencer tab (scheme customer type) - see LoyaltyAudience. Empty = both.</summary>
    public string? Audience { get; set; }
    public string? Search { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public bool Unpaged { get; set; }
}

public sealed class NewInvoiceSummaryDto
{
    public int TotalInvoices { get; set; }
    public int TotalRetailers { get; set; }
    public int ApprovedSs { get; set; }
    public int ApprovedSales { get; set; }
    public int ApprovedHo { get; set; }
    public int Pending { get; set; }
    public int Hold { get; set; }
    public int Rejected { get; set; }
    public decimal TotalPoints { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal SsApprovalAmount { get; set; }
    public decimal SalesApprovalAmount { get; set; }
    public decimal HoApprovalAmount { get; set; }
    /// <summary>Distinct retailers on the matched invoices. Named "dealer nos" by the
    /// original screen; the card now shows it alongside TotalDealerCount.</summary>
    public int TotalDealerNos { get; set; }

    /// <summary>Distinct dealers behind those retailers.</summary>
    public int TotalDealerCount { get; set; }
    public decimal TotalRewardEarned { get; set; }
    public decimal TotalExpectedReward { get; set; }
}

public sealed class RetailerOptionDto
{
    public ulong Id { get; set; }
    /// <summary>"retailer" or "influencer".</summary>
    public string CustomerType { get; set; } = "retailer";
    public string OwnerName { get; set; } = string.Empty;
    public string ShopName { get; set; } = string.Empty;
    public string MobileNumber { get; set; } = string.Empty;
    public string? CityName { get; set; }
    public string? Address { get; set; }
}

public sealed class DealerOptionDto
{
    public ulong Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

/// <summary>A dealer one retailer is mapped to. The form asks which one only when there is
/// more than one; with a single dealer it just shows who it is.</summary>
public sealed class RetailerDealerOptionDto
{
    public ulong Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string FirmName { get; set; } = string.Empty;
    public string? Code { get; set; }
}

/// <summary>Which invoices a caller is allowed to delete. The CRM has always held that
/// only a pending invoice can go; the field app also lets a held one go, because a hold is
/// a correction asked for and the dealer may simply re-enter it. A superadmin deletes at
/// any stage.</summary>
public enum InvoiceDeletePolicy
{
    PendingOnly,
    PendingOrHold,
    AnyStatus
}

public sealed class NewInvoiceApprovalRequestDto
{
    public string? Remark { get; set; }
    public decimal? ApprovedAmount { get; set; }
    /// <summary>Quantity Slab invoices are approved on a total quantity instead of an amount.</summary>
    public decimal? ApprovedQuantity { get; set; }
    /// <summary>A GROUP Quantity Slab invoice is approved per group: { "&lt;group_no&gt;": &lt;qty&gt;, ... }.
    /// When present it overrides <see cref="ApprovedQuantity"/>.</summary>
    public Dictionary<int, decimal>? ApprovedQuantities { get; set; }
}

public sealed class InvoiceAttachmentDto
{
    public long Id { get; set; }
    public string FilePath { get; set; } = string.Empty;
    public string? FileName { get; set; }
    public string? MimeType { get; set; }
    public long? FileSize { get; set; }
}
