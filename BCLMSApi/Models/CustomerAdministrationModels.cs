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

public sealed class AdminCustomerBusinessUpdateRequest
{
    public string? TelephoneNumber { get; set; }
    public string BusinessName { get; set; } = string.Empty;
    public string? RegistrationNumber { get; set; }
    public int? TownshipId { get; set; }
    public string? WardNumber { get; set; }
    public string PhysicalAddress { get; set; } = string.Empty;
    public string? Notes { get; set; }
}
