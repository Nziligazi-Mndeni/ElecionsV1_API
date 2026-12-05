using Microsoft.Data.SqlClient;

namespace ElectionsV1.Data;

public sealed class InitialAdminSeeder(SqlConnectionFactory connections, IConfiguration configuration)
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var email = (configuration["SeedAdmin:Email"]
            ?? configuration["SEED_ADMIN:EMAIL"])?.Trim().ToLowerInvariant();
        var password = configuration["SeedAdmin:Password"]
            ?? configuration["SEED_ADMIN:PASSWORD"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException(
                "Set SEED_ADMIN__EMAIL and SEED_ADMIN__PASSWORD before running the migration/seed command.");
        }

        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        await using var command = new SqlCommand(
            """
            IF NOT EXISTS (SELECT 1 FROM dbo.staff WHERE email = @email)
            BEGIN
                INSERT INTO dbo.staff (email, password_hash, role, region, status)
                VALUES (@email, @password_hash, N'systems_admin', NULL, N'active');
            END
            """, connection);
        command.Parameters.AddWithValue("@email", email);
        command.Parameters.AddWithValue("@password_hash", BCrypt.Net.BCrypt.HashPassword(password));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
