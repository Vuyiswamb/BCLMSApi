using BCLMSApi.Models;

namespace BCLMSApi.Data;

public sealed class CustomerAdministrationRepository(Datalayer datalayer)
{
    public async Task<List<AdminTraderResponse>> ListTradersAsync(CancellationToken cancellationToken)
    {
        await using var command = datalayer.CreateTextCommand("""
            SELECT users.UserId,
                   COALESCE(NULLIF(users.DisplayName, ''), users.Username) AS OwnerName,
                   NULLIF(users.EmailAddress, '') AS OwnerEmail,
                   NULLIF(users.TelephoneNumber, '') AS OwnerTelephone,
                   users.IsActive AS UserIsActive,
                   businesses.BusinessId, businesses.TelephoneNumber, businesses.BusinessName,
                   businesses.RegistrationNumber, businesses.TownshipId,
                   townships.TOWNSHIP AS TownshipName,
                   NULLIF(LTRIM(RTRIM(CONVERT(NVARCHAR(100), townships.REGION))), '') AS RegionName,
                   businesses.WardNumber, businesses.PhysicalAddress, businesses.Notes, businesses.IsActive
            FROM dbo.Users users
            INNER JOIN dbo.UserGroups userGroups ON userGroups.UserId = users.UserId
            INNER JOIN dbo.Groups groups ON groups.GroupId = userGroups.GroupId
            LEFT JOIN dbo.CustomerBusinesses businesses ON businesses.UserId = users.UserId AND businesses.IsActive = 1
            LEFT JOIN dbo.TOWNSHIPS townships ON townships.ID = businesses.TownshipId
            WHERE groups.GroupName = 'Customer' AND groups.IsActive = 1
            ORDER BY OwnerName, businesses.BusinessName;
            """);
        await command.Connection!.OpenAsync(cancellationToken);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var traders = new Dictionary<int, AdminTraderResponse>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var userId = reader.GetInt32(reader.GetOrdinal("UserId"));
            if (!traders.TryGetValue(userId, out var trader))
            {
                trader = new AdminTraderResponse
                {
                    UserId = userId,
                    Name = reader.GetString(reader.GetOrdinal("OwnerName")),
                    Email = NullableString(reader, "OwnerEmail"),
                    TelephoneNumber = NullableString(reader, "OwnerTelephone"),
                    IsActive = reader.GetBoolean(reader.GetOrdinal("UserIsActive"))
                };
                traders.Add(userId, trader);
            }

            if (!reader.IsDBNull(reader.GetOrdinal("BusinessId")))
                trader.Businesses.Add(MapBusiness(reader));
        }

        return traders.Values.OrderBy(item => item.Name).ToList();
    }

    public async Task<AdminCustomerBusinessResponse?> CreateBusinessAsync(int userId, AdminCustomerBusinessCreateRequest request, CancellationToken cancellationToken)
    {
        await using var command = datalayer.CreateTextCommand("""
            IF NOT EXISTS (
                SELECT 1 FROM dbo.Users users
                INNER JOIN dbo.UserGroups userGroups ON userGroups.UserId = users.UserId
                INNER JOIN dbo.Groups groups ON groups.GroupId = userGroups.GroupId
                WHERE users.UserId = @UserId AND users.IsActive = 1
                  AND groups.GroupName = 'Customer' AND groups.IsActive = 1
            )
                THROW 50021, 'The selected user is not an active trader.', 1;

            INSERT dbo.CustomerBusinesses
                (UserId, TelephoneNumber, BusinessName, RegistrationNumber, TownshipId, WardNumber, PhysicalAddress, Notes)
            VALUES
                (@UserId, NULLIF(@TelephoneNumber, ''), @BusinessName, NULLIF(@RegistrationNumber, ''), @TownshipId,
                 NULLIF(@WardNumber, ''), @PhysicalAddress, NULLIF(@Notes, ''));

            DECLARE @BusinessId INT = SCOPE_IDENTITY();
            SELECT businesses.BusinessId, businesses.UserId,
                   COALESCE(NULLIF(users.DisplayName, ''), users.Username) AS OwnerName,
                   NULLIF(users.EmailAddress, '') AS OwnerEmail,
                   businesses.TelephoneNumber, businesses.BusinessName, businesses.RegistrationNumber,
                   businesses.TownshipId, townships.TOWNSHIP AS TownshipName,
                   NULLIF(LTRIM(RTRIM(CONVERT(NVARCHAR(100), townships.REGION))), '') AS RegionName,
                   businesses.WardNumber, businesses.PhysicalAddress, businesses.Notes, businesses.IsActive
            FROM dbo.CustomerBusinesses businesses
            INNER JOIN dbo.Users users ON users.UserId = businesses.UserId
            LEFT JOIN dbo.TOWNSHIPS townships ON townships.ID = businesses.TownshipId
            WHERE businesses.BusinessId = @BusinessId;
            """);
        command.Parameters.AddWithValue("@UserId", userId);
        AddBusinessParameters(command, request);
        await command.Connection!.OpenAsync(cancellationToken);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Map(reader) : null;
    }

    public async Task<List<AdminTraderApplicationResponse>> ListTraderApplicationsAsync(int userId, int? businessId, CancellationToken cancellationToken)
    {
        await using var command = datalayer.CreateTextCommand("""
            SELECT applications.ApplicationId, applications.BusinessId, applications.TrackingNumber,
                   applications.BusinessName, COALESCE(businessTypes.BusinessTypeName, applications.LicenceType) AS LicenceType,
                   applications.CurrentStage, COALESCE(NULLIF(applications.Status, ''), statuses.StatusName) AS Status,
                   applications.SubmittedDate
            FROM dbo.Applications applications
            LEFT JOIN dbo.BusinessTypes businessTypes ON businessTypes.BusinessTypeId = applications.BusinessTypeId
            LEFT JOIN dbo.lu_application_status statuses ON statuses.Application_Status_id = applications.Application_Status_id
            WHERE applications.UserId = @UserId AND applications.Archive_Date IS NULL
              AND (@BusinessId IS NULL OR applications.BusinessId = @BusinessId)
            ORDER BY applications.SubmittedDate DESC;
            """);
        command.Parameters.AddWithValue("@UserId", userId);
        command.Parameters.AddWithValue("@BusinessId", businessId.HasValue ? businessId.Value : DBNull.Value);
        await command.Connection!.OpenAsync(cancellationToken);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var applications = new List<AdminTraderApplicationResponse>();
        while (await reader.ReadAsync(cancellationToken))
        {
            applications.Add(new AdminTraderApplicationResponse
            {
                ApplicationId = reader.GetInt32(reader.GetOrdinal("ApplicationId")),
                BusinessId = reader.IsDBNull(reader.GetOrdinal("BusinessId")) ? null : reader.GetInt32(reader.GetOrdinal("BusinessId")),
                TrackingNumber = reader.GetString(reader.GetOrdinal("TrackingNumber")),
                BusinessName = reader.GetString(reader.GetOrdinal("BusinessName")),
                LicenceType = reader.GetString(reader.GetOrdinal("LicenceType")),
                CurrentStage = reader.GetString(reader.GetOrdinal("CurrentStage")),
                Status = reader.GetString(reader.GetOrdinal("Status")),
                SubmittedDate = reader.GetDateTime(reader.GetOrdinal("SubmittedDate"))
            });
        }
        return applications;
    }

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
            LEFT JOIN dbo.TOWNSHIPS townships ON townships.ID = businesses.TownshipId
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
            LEFT JOIN dbo.TOWNSHIPS townships ON townships.ID = businesses.TownshipId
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

    private static AdminCustomerBusinessResponse MapBusiness(System.Data.Common.DbDataReader reader) => new()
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

    private static void AddBusinessParameters(Microsoft.Data.SqlClient.SqlCommand command, AdminCustomerBusinessCreateRequest request)
    {
        command.Parameters.AddWithValue("@TelephoneNumber", request.TelephoneNumber?.Trim() ?? string.Empty);
        command.Parameters.AddWithValue("@BusinessName", request.BusinessName.Trim());
        command.Parameters.AddWithValue("@RegistrationNumber", request.RegistrationNumber?.Trim() ?? string.Empty);
        command.Parameters.AddWithValue("@TownshipId", request.TownshipId.HasValue ? request.TownshipId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@WardNumber", request.WardNumber?.Trim() ?? string.Empty);
        command.Parameters.AddWithValue("@PhysicalAddress", request.PhysicalAddress.Trim());
        command.Parameters.AddWithValue("@Notes", request.Notes?.Trim() ?? string.Empty);
    }

    private static string? NullableString(System.Data.Common.DbDataReader reader, string column)
        => reader.IsDBNull(reader.GetOrdinal(column)) ? null : reader.GetString(reader.GetOrdinal(column));
}
