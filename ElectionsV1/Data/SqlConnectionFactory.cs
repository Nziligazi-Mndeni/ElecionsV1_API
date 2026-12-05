using Microsoft.Data.SqlClient;

namespace ElectionsV1.Data;

public sealed class SqlConnectionFactory(string connectionString)
{
    public async Task<SqlConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqlConnection(connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }
}
