namespace BCLMSApi.Models;

public class ExternalSystemClientResponse
{
    public int ExternalSystemClientId { get; set; }
    public int ExternalSystemUserId { get; set; }
    public string SystemName { get; set; } = string.Empty;
    public string ExternalUserName { get; set; } = string.Empty;
    public string ExternalUserDisplayName { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTime CreatedDate { get; set; }
    public string? CreatedBy { get; set; }
}

public sealed class ExternalSystemClientCreatedResponse : ExternalSystemClientResponse
{
    public string SharedSecretBase64 { get; set; } = string.Empty;
}

public sealed class ExternalSystemClientCreateRequest
{
    public string SystemName { get; set; } = string.Empty;
    public string ExternalUserDisplayName { get; set; } = string.Empty;
}

public sealed class ExternalPersonLookupRequest
{
    public string FirstName { get; init; } = string.Empty;
    public string LastName { get; init; } = string.Empty;
}
