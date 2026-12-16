using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace BCLMSApi.Services;

public sealed class ExternalHomeAffairsAuthenticator(IConfiguration configuration, ILogger<ExternalHomeAffairsAuthenticator> logger)
{
    private const string ClientIdHeader = "X-Bclms-Client-Id";
    private const string TimestampHeader = "X-Bclms-Timestamp";
    private const string NonceHeader = "X-Bclms-Nonce";
    private const string SignatureHeader = "X-Bclms-Signature";
    private const int DefaultClockSkewSeconds = 300;
    private readonly ConcurrentDictionary<string, long> usedNonces = new(StringComparer.Ordinal);
    private readonly object nonceLock = new();

    public bool TryAuthenticate(HttpRequest request)
    {
        var clientId = request.Headers[ClientIdHeader].FirstOrDefault();
        var timestampText = request.Headers[TimestampHeader].FirstOrDefault();
        var nonce = request.Headers[NonceHeader].FirstOrDefault();
        var signatureText = request.Headers[SignatureHeader].FirstOrDefault();
        var configuredClientId = configuration["ExternalHomeAffairs:ClientId"];
        var secretText = configuration["ExternalHomeAffairs:SharedSecretBase64"];

        if (string.IsNullOrWhiteSpace(configuredClientId) || string.IsNullOrWhiteSpace(secretText)
            || string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(timestampText)
            || string.IsNullOrWhiteSpace(nonce) || string.IsNullOrWhiteSpace(signatureText)
            || !FixedEquals(clientId, configuredClientId))
            return Reject(request, "missing_or_invalid_credentials");

        if (nonce.Length is < 16 or > 128 || nonce.Any(char.IsWhiteSpace) || nonce.Any(char.IsControl))
            return Reject(request, "invalid_nonce");

        if (!long.TryParse(timestampText, NumberStyles.None, CultureInfo.InvariantCulture, out var timestamp))
            return Reject(request, "invalid_timestamp");

        var skewSeconds = configuration.GetValue("ExternalHomeAffairs:ClockSkewSeconds", DefaultClockSkewSeconds);
        skewSeconds = Math.Clamp(skewSeconds, 30, 900);
        var currentTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (Math.Abs(currentTimestamp - timestamp) > skewSeconds)
            return Reject(request, "timestamp_outside_allowed_window");

        byte[] secret;
        try
        {
            secret = Convert.FromBase64String(secretText);
        }
        catch (FormatException)
        {
            logger.LogError("External Home Affairs shared secret is not valid Base64 configuration.");
            return false;
        }

        var canonical = string.Join('\n',
            request.Method.ToUpperInvariant(),
            request.Path.Value ?? string.Empty,
            request.QueryString.Value ?? string.Empty,
            timestampText,
            nonce);
        var expectedSignature = Hmac(secret, canonical);

        byte[] suppliedSignature;
        try
        {
            suppliedSignature = Base64UrlDecode(signatureText);
        }
        catch (FormatException)
        {
            return Reject(request, "invalid_signature_encoding");
        }

        if (!CryptographicOperations.FixedTimeEquals(expectedSignature, suppliedSignature))
            return Reject(request, "signature_mismatch");

        var nonceKey = $"{clientId}:{nonce}";
        lock (nonceLock)
        {
            PurgeExpiredNonces(currentTimestamp - skewSeconds);
            if (!usedNonces.TryAdd(nonceKey, timestamp))
                return Reject(request, "replayed_nonce");
        }

        return true;
    }

    private bool Reject(HttpRequest request, string reason)
    {
        logger.LogWarning("External Home Affairs request rejected: {Reason}; trace {TraceId}; method {Method}; path {Path}",
            reason, request.HttpContext.TraceIdentifier, request.Method, request.Path);
        return false;
    }

    private void PurgeExpiredNonces(long oldestAcceptedTimestamp)
    {
        foreach (var entry in usedNonces)
        {
            if (entry.Value < oldestAcceptedTimestamp)
                usedNonces.TryRemove(entry.Key, out _);
        }
    }

    private static byte[] Hmac(byte[] secret, string canonical)
    {
        using var hmac = new HMACSHA256(secret);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(canonical));
    }

    private static bool FixedEquals(string left, string right)
    {
        var leftBytes = Encoding.UTF8.GetBytes(left);
        var rightBytes = Encoding.UTF8.GetBytes(right);
        return leftBytes.Length == rightBytes.Length
            && CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }

    private static byte[] Base64UrlDecode(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '=');
        return Convert.FromBase64String(padded);
    }
}
