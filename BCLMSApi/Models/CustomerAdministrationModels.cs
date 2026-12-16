namespace BCLMSApi.Models;

public sealed class AdminCustomerBusinessResponse
{
    public int BusinessId { get; set; }
    public int UserId { get; set; }
    public string OwnerName { get; set; } = string.Empty;
    public string? OwnerEmail { get; set; }
    public string? TelephoneNumber { get; set; }
    public string BusinessName { get; set; } = string.Empty;
    public string? RegistrationNumber { get; set; }
    public int? TownshipId { get; set; }
    public string? TownshipName { get; set; }
    public string? RegionName { get; set; }
    public string? WardNumber { get; set; }
    public string PhysicalAddress { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public bool IsActive { get; set; }
}

public class AdminCustomerBusinessUpdateRequest
{
    public string? TelephoneNumber { get; set; }
    public string BusinessName { get; set; } = string.Empty;
    public string? RegistrationNumber { get; set; }
    public int? TownshipId { get; set; }
    public string? WardNumber { get; set; }
    public string PhysicalAddress { get; set; } = string.Empty;
    public string? Notes { get; set; }
}

public sealed class AdminCustomerBusinessCreateRequest : AdminCustomerBusinessUpdateRequest
{
}

public sealed class AdminTraderResponse
{
    public int UserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? TelephoneNumber { get; set; }
    public bool IsActive { get; set; }
    public List<AdminCustomerBusinessResponse> Businesses { get; set; } = [];
}

public sealed class AdminTraderApplicationResponse
{
    public int ApplicationId { get; set; }
    public int? BusinessId { get; set; }
    public string TrackingNumber { get; set; } = string.Empty;
    public string BusinessName { get; set; } = string.Empty;
    public string LicenceType { get; set; } = string.Empty;
    public string CurrentStage { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime SubmittedDate { get; set; }
}
