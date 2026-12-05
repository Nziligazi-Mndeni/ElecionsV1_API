using ElectionsV1.Data;
using Microsoft.Data.SqlClient;

namespace ElectionsV1.Services;

public sealed class ElectionScheduler(
    SqlConnectionFactory connections,
    ILogger<ElectionScheduler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await UpdateElectionStatusesAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
        catch (SqlException exception)
        {
            logger.LogError(exception, "Could not update election statuses.");
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await UpdateElectionStatusesAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (SqlException exception)
            {
                logger.LogError(exception, "Could not update election statuses.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task UpdateElectionStatusesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        await using var command = new SqlCommand(
            """
            UPDATE dbo.elections
            SET status = N'open', updated_at = SYSDATETIMEOFFSET()
            WHERE status = N'scheduled' AND SYSDATETIMEOFFSET() >= start_at AND SYSDATETIMEOFFSET() < end_at;

            UPDATE dbo.elections
            SET status = N'closed', updated_at = SYSDATETIMEOFFSET()
            WHERE status = N'open' AND SYSDATETIMEOFFSET() >= end_at;
            """, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
