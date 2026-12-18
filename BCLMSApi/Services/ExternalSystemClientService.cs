using System.Security.Cryptography;
using System.Text;
using BCLMSApi.Data;
using BCLMSApi.Models;

namespace BCLMSApi.Services;

public sealed record ExternalSystemClientCredentials(
    string ClientId,
    byte[] SharedSecret,
    int ExternalSystemUserId,
    string ExternalUserName,
    string ExternalUserDisplayName);

public sealed class ExternalSystemClientService(Datalayer database, IConfiguration configuration)
{
    public async Task<IReadOnlyList<ExternalSystemClientResponse>> ListAsync()
    {
        await using var command = database.CreateTextCommand("""
            SELECT c.ExternalSystemClientId, c.ExternalSystemUserId, c.SystemName, c.ClientId,
                   eu.UserName, eu.DisplayName, c.IsActive, c.CreatedDate, u.DisplayName
            FROM dbo.ExternalSystemClients c
            INNER JOIN dbo.ExternalSystemUsers eu ON eu.ExternalSystemUserId = c.ExternalSystemUserId
            LEFT JOIN dbo.Users u ON u.UserId = c.CreatedByUserId
            ORDER BY c.SystemName;
            """);
        await command.Connection!.OpenAsync();
        await using var reader = await command.ExecuteReaderAsync();
        var result = new List<ExternalSystemClientResponse>();
        while (await reader.ReadAsync())
        {
            result.Add(new ExternalSystemClientResponse
            {
                ExternalSystemClientId = reader.GetInt32(0),
                ExternalSystemUserId = reader.GetInt32(1),
                SystemName = reader.GetString(2),
                ClientId = reader.GetString(3),
                ExternalUserName = reader.GetString(4),
                ExternalUserDisplayName = reader.GetString(5),
                IsActive = reader.GetBoolean(6),
                CreatedDate = reader.GetDateTime(7),
                CreatedBy = reader.IsDBNull(8) ? null : reader.GetString(8),
            });
        }
        return result;
    }

    public async Task<ExternalSystemClientCreatedResponse> CreateAsync(ExternalSystemClientCreateRequest request, int createdByUserId, string? createdBy)
    {
        var systemName = request.SystemName.Trim();
        if (systemName.Length is < 2 or > 150) throw new ArgumentException("System name must be between 2 and 150 characters.");
        var externalUserDisplayName = string.IsNullOrWhiteSpace(request.ExternalUserDisplayName)
            ? systemName
            : request.ExternalUserDisplayName.Trim();
        if (externalUserDisplayName.Length is < 2 or > 150)
            throw new ArgumentException("External user display name must be between 2 and 150 characters.");

        var clientId = $"bclms-{Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant()}";
        var secret = RandomNumberGenerator.GetBytes(32);
        var encryptedSecret = Protect(secret);

        try
        {
            await using var command = database.CreateTextCommand("""
                SET XACT_ABORT ON;
                BEGIN TRANSACTION;
                DECLARE @ExternalSystemUserId INT;
                INSERT dbo.ExternalSystemUsers (UserName, DisplayName, IsActive)
                VALUES (@UserName, @DisplayName, 1);
                SET @ExternalSystemUserId = CONVERT(INT, SCOPE_IDENTITY());
                INSERT dbo.ExternalSystemClients
                    (ExternalSystemUserId, SystemName, ClientId, EncryptedSharedSecret, IsActive, CreatedByUserId)
                OUTPUT INSERTED.ExternalSystemClientId, INSERTED.ExternalSystemUserId, INSERTED.CreatedDate
                VALUES (@ExternalSystemUserId, @SystemName, @ClientId, @EncryptedSharedSecret, 1, @CreatedByUserId);
                COMMIT;
                """);
            command.Parameters.AddWithValue("@UserName", $"external:{clientId}");
            command.Parameters.AddWithValue("@DisplayName", externalUserDisplayName);
            command.Parameters.AddWithValue("@SystemName", systemName);
            command.Parameters.AddWithValue("@ClientId", clientId);
            command.Parameters.AddWithValue("@EncryptedSharedSecret", encryptedSecret);
            command.Parameters.AddWithValue("@CreatedByUserId", createdByUserId);
            await command.Connection!.OpenAsync();
            await using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync()) throw new InvalidOperationException("The external system could not be created.");
            return new ExternalSystemClientCreatedResponse
            {
                ExternalSystemClientId = reader.GetInt32(0),
                ExternalSystemUserId = reader.GetInt32(1),
                CreatedDate = reader.GetDateTime(2),
                SystemName = systemName,
                ExternalUserName = $"external:{clientId}",
                ExternalUserDisplayName = externalUserDisplayName,
                ClientId = clientId,
                IsActive = true,
                CreatedBy = createdBy,
                SharedSecretBase64 = Convert.ToBase64String(secret),
            };
        }
        catch (Microsoft.Data.SqlClient.SqlException error) when (error.Number is 2601 or 2627)
        {
            throw new InvalidOperationException("An external system with these details already exists.", error);
        }
    }

    public async Task<ExternalSystemClientResponse?> SetActiveAsync(int id, bool isActive)
    {
        await using var command = database.CreateTextCommand("""
            UPDATE dbo.ExternalSystemClients SET IsActive=@IsActive WHERE ExternalSystemClientId=@Id;
            SELECT c.ExternalSystemClientId, c.ExternalSystemUserId, c.SystemName, c.ClientId,
                   eu.UserName, eu.DisplayName, c.IsActive, c.CreatedDate, u.DisplayName
            FROM dbo.ExternalSystemClients c
            INNER JOIN dbo.ExternalSystemUsers eu ON eu.ExternalSystemUserId = c.ExternalSystemUserId
            LEFT JOIN dbo.Users u ON u.UserId = c.CreatedByUserId
            WHERE c.ExternalSystemClientId=@Id;
            """);
        command.Parameters.AddWithValue("@Id", id);
        command.Parameters.AddWithValue("@IsActive", isActive);
        await command.Connection!.OpenAsync();
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;
        return Map(reader);
    }

    public async Task<ExternalSystemClientCredentials?> FindCredentialsAsync(string clientId)
    {
        await using var command = database.CreateTextCommand("""
            SELECT c.ClientId, c.EncryptedSharedSecret, c.ExternalSystemUserId, eu.UserName, eu.DisplayName
            FROM dbo.ExternalSystemClients c
            INNER JOIN dbo.ExternalSystemUsers eu ON eu.ExternalSystemUserId = c.ExternalSystemUserId
            WHERE c.ClientId=@ClientId AND c.IsActive=1 AND eu.IsActive=1;
            """);
        command.Parameters.AddWithValue("@ClientId", clientId);
        await command.Connection!.OpenAsync();
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;
        return new ExternalSystemClientCredentials(reader.GetString(0), Unprotect((byte[])reader[1]), reader.GetInt32(2), reader.GetString(3), reader.GetString(4));
    }

    private ExternalSystemClientResponse Map(Microsoft.Data.SqlClient.SqlDataReader reader) => new()
    {
        ExternalSystemClientId = reader.GetInt32(0),
        ExternalSystemUserId = reader.GetInt32(1),
        SystemName = reader.GetString(2),
        ClientId = reader.GetString(3),
        ExternalUserName = reader.GetString(4),
        ExternalUserDisplayName = reader.GetString(5),
        IsActive = reader.GetBoolean(6),
        CreatedDate = reader.GetDateTime(7),
        CreatedBy = reader.IsDBNull(8) ? null : reader.GetString(8),
    };

    private byte[] Protect(byte[] value)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[value.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(GetSecretKey(), 16);
        aes.Encrypt(nonce, value, cipher, tag);
        return nonce.Concat(tag).Concat(cipher).ToArray();
    }

    private byte[] Unprotect(byte[] payload)
    {
        if (payload.Length < 28) throw new InvalidOperationException("External system secret storage is invalid.");
        var plain = new byte[payload.Length - 28];
        using var aes = new AesGcm(GetSecretKey(), 16);
        aes.Decrypt(payload[..12], payload[28..], payload[12..28], plain);
        return plain;
    }

    private byte[] GetSecretKey()
    {
        var pepper = configuration["PasswordSecurity:Pepper"]
            ?? throw new InvalidOperationException("PasswordSecurity:Pepper is missing from configuration.");
        return SHA256.HashData(Convert.FromBase64String(pepper.Trim()));
    }
}
