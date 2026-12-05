using System.Security.Claims;
using ElectionsV1.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Mvc;

namespace ElectionsV1.Controllers;

[ApiController]
[Route("api/results")]
[Authorize(Policy = "RegionalCounter")]
public sealed class ResultsController(SqlConnectionFactory connections) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var region = User.FindFirstValue("region");
        if (string.IsNullOrWhiteSpace(region))
        {
            return Forbid();
        }

        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        await using var command = new SqlCommand(
            """
            SELECT e.id, e.name, v.candidate_id, COUNT_BIG(*) AS vote_count
            FROM dbo.elections e
            JOIN dbo.votes v ON v.election_id = e.id
            WHERE e.status = N'open' AND SYSDATETIMEOFFSET() >= e.start_at AND SYSDATETIMEOFFSET() < e.end_at
              AND v.region = @region
            GROUP BY e.id, e.name, v.candidate_id
            ORDER BY v.candidate_id
            """, connection);
        command.Parameters.AddWithValue("@region", region);
        var rows = new List<object>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new
            {
                electionId = reader.GetInt64(0),
                electionName = reader.GetString(1),
                candidateId = reader.GetString(2),
                votes = reader.GetInt64(3)
            });
        }
        return Ok(new { region, results = rows });
    }
}
