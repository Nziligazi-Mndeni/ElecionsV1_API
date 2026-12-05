using System.Reflection;
using Microsoft.Data.SqlClient;

namespace ElectionsV1.Data;

public sealed class DatabaseMigrator(SqlConnectionFactory connections)
{
    private const string MigrationId = "001_initial_schema";

    public async Task ApplyAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        await using (var createHistory = new SqlCommand(
            """
            IF OBJECT_ID(N'dbo.schema_migrations', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.schema_migrations (
                    migration_id NVARCHAR(200) NOT NULL PRIMARY KEY,
                    applied_at DATETIMEOFFSET NOT NULL DEFAULT SYSDATETIMEOFFSET()
                );
            END
            """, connection))
        {
            await createHistory.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var check = new SqlCommand(
            "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.schema_migrations WHERE migration_id = @id) THEN 1 ELSE 0 END",
            connection))
        {
            check.Parameters.AddWithValue("@id", MigrationId);
            if (Convert.ToInt32(await check.ExecuteScalarAsync(cancellationToken)) == 1)
            {
                return;
            }
        }

        var resourceName = Assembly.GetExecutingAssembly().GetManifestResourceNames()
            .Single(name => name.EndsWith("001_initial_schema.sql", StringComparison.Ordinal));
        await using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded migration resource '{resourceName}' was not found.");
        using var reader = new StreamReader(resource);
        var sql = await reader.ReadToEndAsync(cancellationToken);

        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using (var migration = new SqlCommand(sql, connection, transaction))
        {
            await migration.ExecuteNonQueryAsync(cancellationToken);
        }
        await using (var record = new SqlCommand(
            "INSERT INTO dbo.schema_migrations (migration_id) VALUES (@id)", connection, transaction))
        {
            record.Parameters.AddWithValue("@id", MigrationId);
            await record.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }
}
