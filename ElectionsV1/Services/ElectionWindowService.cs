using Microsoft.Data.SqlClient;
using ElectionsV1.Data;
using ElectionsV1.Models;

namespace ElectionsV1.Services;

public sealed class ElectionWindowService(SqlConnectionFactory connections)
{
    public async Task<Election?> GetCurrentOpenElectionAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        await using var command = new SqlCommand(
            """
            SELECT id, name, start_at, end_at, status, created_at, updated_at
            FROM dbo.elections
            WHERE status = N'open' AND SYSDATETIMEOFFSET() >= start_at AND SYSDATETIMEOFFSET() < end_at
            ORDER BY start_at, id
            OFFSET 0 ROWS FETCH NEXT 1 ROWS ONLY
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new Election
        {
            Id = reader.GetInt64(0),
            Name = reader.GetString(1),
            StartAt = reader.GetFieldValue<DateTimeOffset>(2),
            EndAt = reader.GetFieldValue<DateTimeOffset>(3),
            Status = reader.GetString(4),
            CreatedAt = reader.GetFieldValue<DateTimeOffset>(5),
            UpdatedAt = reader.GetFieldValue<DateTimeOffset>(6)
        };
    }
}
