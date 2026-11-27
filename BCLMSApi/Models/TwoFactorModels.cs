namespace BCLMSApi.Models;

public sealed class LoginStartResponse
{
    public bool RequiresTwoFactor { get; set; }
    public string? ChallengeId { get; set; }
    public string? MaskedEmail { get; set; }
    public LoginResponse? User { get; set; }
}

public sealed class VerifyTwoFactorRequest
{
    public string ChallengeId { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
}
