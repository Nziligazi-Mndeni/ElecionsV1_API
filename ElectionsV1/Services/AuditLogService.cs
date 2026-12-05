using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace ElectionsV1.Services;

public sealed class AuditLogService
{
    public async Task WriteAsync(
        SqlConnection connection,
        SqlTransaction? transaction,
        string actorType,
        long? actorId,
        string action,
        object metadata,
        CancellationToken cancellationToken = default)
    {
        await using var command = new SqlCommand(
            """
            INSERT INTO dbo.audit_log (actor_type, actor_id, action, metadata)
            VALUES (@actor_type, @actor_id, @action, @metadata)
            """, connection, transaction);
        command.Parameters.AddWithValue("@actor_type", actorType);
        command.Parameters.AddWithValue("@actor_id", (object?)actorId ?? DBNull.Value);
        command.Parameters.AddWithValue("@action", action);
        command.Parameters.AddWithValue("@metadata", JsonSerializer.Serialize(metadata));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
