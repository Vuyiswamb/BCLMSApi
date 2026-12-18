using BCLMSApi.Data;

namespace BCLMSApi.Services;

public sealed class ExternalHomeAffairsAuditStore(Datalayer database)
{
    public async Task RecordAsync(
        int externalSystemUserId,
        string idNumber,
        string applicantName,
        bool idExists,
        bool nameMatches,
        bool isAlive,
        bool isVerified,
        string? failureReason,
        string? transactionId)
    {
        await using var command = database.CreateTextCommand("""
            INSERT dbo.ExternalHomeAffairsLookupAudit
                (ExternalSystemUserId,IdNumber,ApplicantName,IdExists,NameMatches,IsAlive,IsVerified,FailureReason,HanisTransactionId)
            VALUES
                (@ExternalSystemUserId,@IdNumber,@ApplicantName,@IdExists,@NameMatches,@IsAlive,@IsVerified,@FailureReason,@HanisTransactionId);
            """);
        command.Parameters.AddWithValue("@ExternalSystemUserId", externalSystemUserId);
        command.Parameters.AddWithValue("@IdNumber", idNumber);
        command.Parameters.AddWithValue("@ApplicantName", (object?)applicantName ?? DBNull.Value);
        command.Parameters.AddWithValue("@IdExists", idExists);
        command.Parameters.AddWithValue("@NameMatches", nameMatches);
        command.Parameters.AddWithValue("@IsAlive", isAlive);
        command.Parameters.AddWithValue("@IsVerified", isVerified);
        command.Parameters.AddWithValue("@FailureReason", (object?)failureReason ?? DBNull.Value);
        command.Parameters.AddWithValue("@HanisTransactionId", (object?)transactionId ?? DBNull.Value);
        await command.Connection!.OpenAsync();
        await command.ExecuteNonQueryAsync();
    }
}
