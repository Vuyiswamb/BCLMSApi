using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BCLMSApi.Data;
using BCLMSApi.Models;

namespace BCLMSApi.Services;

public sealed class BankMeOptions
{
    public string AuthUrl { get; set; } = "https://www.uat.e-tshwane.co.za/bl-bankme/payment/secure/auth";
    public string IframeUrl { get; set; } = "https://www.uat.e-tshwane.co.za/bl-bankme/payment/index.html";
    public string Origin { get; set; } = "https://www.uat.e-tshwane.co.za";
    public string? ThemeUrl { get; set; }
    public string? AuthKeyBase64 { get; set; }
    public string? WebhookSecret { get; set; }
}

public sealed record BankMeTokenResponse(string Token, string IframeUrl, string Origin, string? ThemeUrl);
public sealed record BankMeDiagnostics(string AuthUrl, string IframeUrl, bool AuthKeyConfigured, int AuthKeyLength, string? AuthKeyFingerprint, string Environment, string? AssemblyVersion, DateTime? BuildUtc);
public sealed record BankMeRequestSummary(string Method, string Url, string ContentType, string BodyEncoding, int BodyLength, string BodySha256, string GroupReference, string UniqueReference, decimal TotalAmount, int ItemCount, bool OnlyCard);
public sealed class BankMeRequestException(int statusCode, string reason, string responseBody) : InvalidOperationException("The payment service could not start this payment.")
{
    public int StatusCode { get; } = statusCode;
    public string Reason { get; } = reason;
    public string ResponseBody { get; } = responseBody.Length > 500 ? responseBody[..500] : responseBody;
}

public sealed class BankMePaymentService(HttpClient http, IConfiguration configuration, InvoiceRepository invoices, ILogger<BankMePaymentService> logger)
{
    private readonly BankMeOptions options = configuration.GetSection("BankMe").Get<BankMeOptions>() ?? new();

    public string IframeUrl => options.IframeUrl;
    public string Origin => options.Origin;
    public string? ThemeUrl => options.ThemeUrl;
    public BankMeRequestSummary? LastRequestSummary { get; private set; }

    public BankMeDiagnostics GetDiagnostics()
    {
        var key = options.AuthKeyBase64?.Trim();
        string? fingerprint = null;
        var length = 0;
        if (!string.IsNullOrWhiteSpace(key))
        {
            length = key.Length;
            try { fingerprint = Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(key)))[..16]; }
            catch (FormatException) { fingerprint = "INVALID_BASE64"; }
        }

        var assembly = typeof(BankMePaymentService).Assembly;
        var path = assembly.Location;
        return new BankMeDiagnostics(options.AuthUrl, options.IframeUrl, !string.IsNullOrWhiteSpace(key), length, fingerprint,
            Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Unknown",
            assembly.GetName().Version?.ToString(), string.IsNullOrWhiteSpace(path) || !File.Exists(path) ? null : File.GetLastWriteTimeUtc(path));
    }

    public async Task<BankMeTokenResponse> CreateTokenAsync(InternalApplicationDetailResponse application, InvoiceData invoice, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.AuthKeyBase64))
            throw new InvalidOperationException("BankME AuthKeyBase64 is not configured.");
        if (invoice.Lines.Count == 0 || invoice.PaymentStatus.Equals("Confirmed", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("This invoice is not available for payment.");

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var groupReference = CreateGroupReference(application.ApplicationId, now);
        var uniqueReference = Guid.NewGuid().ToString();
        var total = invoice.Lines.Sum(line => line.Amount);
        var items = invoice.Lines.Select(line => new
        {
            amount = line.Amount,
            currency = "ZAR",
            name = string.IsNullOrWhiteSpace(application.LicenceType) ? line.Description : $"{application.LicenceType} - {line.Description}",
            reference = invoice.PaymentReference,
            mr = invoice.PaymentReference,
            dr = invoice.PaymentReference,
            cr = groupReference,
            paymentGUID = Guid.NewGuid().ToString(),
            dueDate = now,
        }).ToArray();
        var authRecord = new
        {
            groupReference,
            uniqueReference,
            onlyCard = true,
            user = new
            {
                tenantUserId = application.IdOrPassportNumber,
                idNumber = application.IdOrPassportNumber,
                username = application.ApplicantName,
                initials = Initials(application.ApplicantName),
                surname = Surname(application.ApplicantName),
                passport = application.IdOrPassportNumber,
                country = "South Africa",
            },
            items,
        };

        var body = Encrypt(JsonSerializer.Serialize(authRecord), options.AuthKeyBase64);
        using var content = new StringContent(body, Encoding.UTF8);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain");
        using var request = new HttpRequestMessage(HttpMethod.Post, options.AuthUrl)
        {
            Content = content,
        };
        LastRequestSummary = new BankMeRequestSummary(
            request.Method.Method,
            request.RequestUri?.ToString() ?? options.AuthUrl,
            content.Headers.ContentType?.ToString() ?? "",
            "AES-256-GCM; Base64(IV + ciphertext + tag)",
            body.Length,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body))),
            groupReference,
            uniqueReference,
            total,
            items.Length,
            true);
        logger.LogWarning(
            "BankME auth request prepared: Method={Method}; Url={Url}; ContentType={ContentType}; BodyLength={BodyLength}",
            request.Method.Method,
            request.RequestUri,
            request.Content.Headers.ContentType?.ToString(),
            body.Length);
        using var response = await http.SendAsync(request, cancellationToken);
        var token = (await response.Content.ReadAsStringAsync(cancellationToken)).Trim();
        if (!response.IsSuccessStatusCode || string.IsNullOrWhiteSpace(token))
        {
            logger.LogWarning("BankME token request failed with status {StatusCode}.", response.StatusCode);
            throw new BankMeRequestException((int)response.StatusCode, response.ReasonPhrase ?? "Unknown", token);
        }

        await invoices.SaveBankMeAttemptAsync(application.ApplicationId, groupReference, uniqueReference, total);
        return new BankMeTokenResponse(token, IframeUrl, Origin, ThemeUrl);
    }

    public bool IsValidWebhook(byte[] rawBody, string? signature)
    {
        if (string.IsNullOrWhiteSpace(options.WebhookSecret) || string.IsNullOrWhiteSpace(signature)) return false;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(options.WebhookSecret));
        var expected = Convert.ToHexString(hmac.ComputeHash(rawBody)).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(signature.Trim().ToLowerInvariant()));
    }

    public Task CompleteWebhookAsync(string groupReference, string? paymentUuid, string status, decimal? totalAmount) => invoices.CompleteBankMeAttemptAsync(groupReference, paymentUuid, status, totalAmount);

    private static string Encrypt(string json, string base64Key)
    {
        var key = Convert.FromBase64String(base64Key);
        if (key.Length != 32) throw new InvalidOperationException("BankME AuthKeyBase64 must decode to 32 bytes.");
        var iv = RandomNumberGenerator.GetBytes(12);
        var plain = Encoding.UTF8.GetBytes(json);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(iv, plain, cipher, tag);
        return Convert.ToBase64String(iv.Concat(cipher).Concat(tag).ToArray());
    }

    private static string CreateGroupReference(int applicationId, long timestamp)
    {
        // BankME limits groupReference and item.cr to 20 characters.
        // Keep four application digits, ten timestamp digits, and three random
        // characters so every payment attempt gets a short unique reference.
        var applicationPart = (applicationId % 10000).ToString("D4");
        var timestampPart = timestamp.ToString()[^10..];
        var randomPart = Guid.NewGuid().ToString("N")[..3].ToUpperInvariant();
        return $"BL{applicationPart}-{timestampPart}{randomPart}";
    }

    private static string Initials(string name) => string.Join(string.Empty, name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(part => part[0])).ToUpperInvariant();
    private static string Surname(string name) => name.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? name;
}

public sealed record BankMeWebhookPayload(string? GroupReference, string? PaymentUuid, string? Status, decimal? TotalAmount);
