using BCLMSApi.Models;

namespace BCLMSApi.Data;

public sealed class CustomerAdministrationRepository(Datalayer datalayer)
{
    public async Task<List<AdminCustomerBusinessResponse>> ListBusinessesAsync(CancellationToken cancellationToken)
    {
        await using var command = datalayer.CreateTextCommand("""
            SELECT businesses.BusinessId, businesses.UserId,
                   COALESCE(NULLIF(users.DisplayName, ''), users.Username) AS OwnerName,
                   NULLIF(users.EmailAddress, '') AS OwnerEmail,
                   businesses.TelephoneNumber, businesses.BusinessName, businesses.RegistrationNumber,
                   businesses.TownshipId, townships.TOWNSHIP AS TownshipName,
                   NULLIF(LTRIM(RTRIM(CONVERT(NVARCHAR(100), townships.REGION))), '') AS RegionName,
                   businesses.WardNumber, businesses.PhysicalAddress, businesses.Notes, businesses.IsActive
            FROM dbo.CustomerBusinesses businesses
            INNER JOIN dbo.Users users ON users.UserId = businesses.UserId
            LEFT JOIN dbo.TOWNSHIPS townships ON townships.TOWNSHIP_ID = businesses.TownshipId
            WHERE businesses.IsActive = 1
              AND users.IsActive = 1
              AND EXISTS (
                  SELECT 1 FROM dbo.UserGroups userGroups
                  INNER JOIN dbo.Groups groups ON groups.GroupId = userGroups.GroupId
                  WHERE userGroups.UserId = users.UserId
                    AND groups.IsActive = 1
                    AND groups.GroupName = 'Customer'
              )
            ORDER BY OwnerName, businesses.BusinessName;
            """);
        await command.Connection!.OpenAsync(cancellationToken);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var businesses = new List<AdminCustomerBusinessResponse>();
        while (await reader.ReadAsync(cancellationToken)) businesses.Add(Map(reader));
        return businesses;
    }

    public async Task<AdminCustomerBusinessResponse?> UpdateBusinessAsync(int businessId, AdminCustomerBusinessUpdateRequest request, CancellationToken cancellationToken)
    {
        await using var command = datalayer.CreateTextCommand("""
            UPDATE dbo.CustomerBusinesses
            SET TelephoneNumber = NULLIF(@TelephoneNumber, ''),
                BusinessName = @BusinessName,
                RegistrationNumber = NULLIF(@RegistrationNumber, ''),
                TownshipId = @TownshipId,
                WardNumber = NULLIF(@WardNumber, ''),
                PhysicalAddress = @PhysicalAddress,
                Notes = NULLIF(@Notes, '')
            WHERE BusinessId = @BusinessId AND IsActive = 1;

            SELECT businesses.BusinessId, businesses.UserId,
                   COALESCE(NULLIF(users.DisplayName, ''), users.Username) AS OwnerName,
                   NULLIF(users.EmailAddress, '') AS OwnerEmail,
                   businesses.TelephoneNumber, businesses.BusinessName, businesses.RegistrationNumber,
                   businesses.TownshipId, townships.TOWNSHIP AS TownshipName,
                   NULLIF(LTRIM(RTRIM(CONVERT(NVARCHAR(100), townships.REGION))), '') AS RegionName,
                   businesses.WardNumber, businesses.PhysicalAddress, businesses.Notes, businesses.IsActive
            FROM dbo.CustomerBusinesses businesses
            INNER JOIN dbo.Users users ON users.UserId = businesses.UserId
            LEFT JOIN dbo.TOWNSHIPS townships ON townships.TOWNSHIP_ID = businesses.TownshipId
            WHERE businesses.BusinessId = @BusinessId AND businesses.IsActive = 1;
            """);
        command.Parameters.AddWithValue("@BusinessId", businessId);
        command.Parameters.AddWithValue("@TelephoneNumber", request.TelephoneNumber?.Trim() ?? string.Empty);
        command.Parameters.AddWithValue("@BusinessName", request.BusinessName.Trim());
        command.Parameters.AddWithValue("@RegistrationNumber", request.RegistrationNumber?.Trim() ?? string.Empty);
        command.Parameters.AddWithValue("@TownshipId", request.TownshipId.HasValue ? request.TownshipId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@WardNumber", request.WardNumber?.Trim() ?? string.Empty);
        command.Parameters.AddWithValue("@PhysicalAddress", request.PhysicalAddress.Trim());
        command.Parameters.AddWithValue("@Notes", request.Notes?.Trim() ?? string.Empty);
        await command.Connection!.OpenAsync(cancellationToken);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Map(reader) : null;
    }

    private static AdminCustomerBusinessResponse Map(System.Data.Common.DbDataReader reader) => new()
    {
        BusinessId = reader.GetInt32(reader.GetOrdinal("BusinessId")),
        UserId = reader.GetInt32(reader.GetOrdinal("UserId")),
        OwnerName = reader.GetString(reader.GetOrdinal("OwnerName")),
        OwnerEmail = NullableString(reader, "OwnerEmail"),
        TelephoneNumber = NullableString(reader, "TelephoneNumber"),
        BusinessName = reader.GetString(reader.GetOrdinal("BusinessName")),
        RegistrationNumber = NullableString(reader, "RegistrationNumber"),
        TownshipId = reader.IsDBNull(reader.GetOrdinal("TownshipId")) ? null : reader.GetInt32(reader.GetOrdinal("TownshipId")),
        TownshipName = NullableString(reader, "TownshipName"),
        RegionName = NullableString(reader, "RegionName"),
        WardNumber = NullableString(reader, "WardNumber"),
        PhysicalAddress = reader.GetString(reader.GetOrdinal("PhysicalAddress")),
        Notes = NullableString(reader, "Notes"),
        IsActive = reader.GetBoolean(reader.GetOrdinal("IsActive"))
    };

    private static string? NullableString(System.Data.Common.DbDataReader reader, string column)
        => reader.IsDBNull(reader.GetOrdinal(column)) ? null : reader.GetString(reader.GetOrdinal(column));
}
