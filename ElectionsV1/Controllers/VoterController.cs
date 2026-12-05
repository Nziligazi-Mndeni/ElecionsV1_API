using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ElectionsV1.Data;
using ElectionsV1.Dtos;
using ElectionsV1.Security;
using ElectionsV1.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ElectionsV1.Controllers;

[ApiController]
[Route("api")]
public sealed class VoterController(
    SqlConnectionFactory connections,
    ElectionWindowService electionWindow,
    TokenService tokenService,
    AuditLogService auditLog) : ControllerBase
{
    [HttpPost("voter/login")]
    [AllowAnonymous]
    [EnableRateLimiting("voter-login")]
    public async Task<IActionResult> Login(VoterLoginRequest request, CancellationToken cancellationToken)
    {
        if (!SouthAfricanIdValidator.IsValid(request.IdNumber))
        {
            return BadRequest(new { message = "Enter a valid South African ID number." });
        }

        var election = await electionWindow.GetCurrentOpenElectionAsync(cancellationToken);
        if (election is null)
        {
            return Conflict(new { message = "Voting is currently closed" });
        }

        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        await using var command = new SqlCommand(
            "SELECT id, is_registered FROM dbo.voters WHERE id_number = @id_number",
            connection);
        command.Parameters.AddWithValue("@id_number", request.IdNumber);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return Unauthorized(new { message = "Voter not found or not registered." });
        }
        var voterId = reader.GetInt64(0);
        var isRegistered = reader.GetBoolean(1);
        await reader.CloseAsync();
        if (!isRegistered)
        {
            return Unauthorized(new { message = "Voter not found or not registered." });
        }

        await using (var voteCheck = new SqlCommand(
            "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.votes WHERE election_id = @election_id AND voter_id = @voter_id) THEN 1 ELSE 0 END",
            connection))
        {
            voteCheck.Parameters.AddWithValue("@election_id", election.Id);
            voteCheck.Parameters.AddWithValue("@voter_id", voterId);
            if (Convert.ToInt32(await voteCheck.ExecuteScalarAsync(cancellationToken)) == 1)
            {
                return Conflict(new { message = "You have already voted in this election." });
            }
        }

        await auditLog.WriteAsync(
            connection, null, "voter", voterId, "voter_login",
            new { electionId = election.Id }, cancellationToken);
        return Ok(new
        {
            token = tokenService.CreateVoterToken(voterId, election.Id),
            election = new { election.Id, election.Name, election.EndAt }
        });
    }

    [HttpPost("vote")]
    [Authorize(Policy = "Voter")]
    public async Task<IActionResult> Vote(CastVoteRequest request, CancellationToken cancellationToken)
    {
        var candidateId = request.CandidateId?.Trim();
        if (string.IsNullOrWhiteSpace(candidateId))
        {
            return BadRequest(new { message = "Candidate ID is required." });
        }

        var election = await electionWindow.GetCurrentOpenElectionAsync(cancellationToken);
        if (election is null)
        {
            return Conflict(new { message = "Voting is currently closed" });
        }
        if (!long.TryParse(User.FindFirstValue("election_id"), out var tokenElectionId) ||
            tokenElectionId != election.Id ||
            !long.TryParse(
                User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue(JwtRegisteredClaimNames.Sub),
                out var voterId))
        {
            return Unauthorized(new { message = "Voter token is not valid for the current election." });
        }

        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        try
        {
            await using (var voteCheck = new SqlCommand(
                "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.votes WHERE election_id = @election_id AND voter_id = @voter_id) THEN 1 ELSE 0 END",
                connection, transaction))
            {
                voteCheck.Parameters.AddWithValue("@election_id", election.Id);
                voteCheck.Parameters.AddWithValue("@voter_id", voterId);
                if (Convert.ToInt32(await voteCheck.ExecuteScalarAsync(cancellationToken)) == 1)
                {
                    return Conflict(new { message = "You have already voted in this election." });
                }
            }

            string region;
            await using (var voterCommand = new SqlCommand(
                "SELECT region FROM dbo.voters WHERE id = @voter_id AND is_registered = 1",
                connection, transaction))
            {
                voterCommand.Parameters.AddWithValue("@voter_id", voterId);
                var regionValue = await voterCommand.ExecuteScalarAsync(cancellationToken);
                if (regionValue is not string voterRegion)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return Unauthorized(new { message = "Voter is no longer registered." });
                }
                region = voterRegion;
            }

            await using (var insert = new SqlCommand(
                """
                INSERT INTO dbo.votes (election_id, voter_id, candidate_id, region)
                SELECT @election_id, @voter_id, @candidate_id, @region
                WHERE EXISTS (
                    SELECT 1 FROM dbo.elections
                    WHERE id = @election_id AND status = N'open'
                      AND SYSDATETIMEOFFSET() >= start_at AND SYSDATETIMEOFFSET() < end_at
                )
                """, connection, transaction))
            {
                insert.Parameters.AddWithValue("@election_id", election.Id);
                insert.Parameters.AddWithValue("@voter_id", voterId);
                insert.Parameters.AddWithValue("@candidate_id", candidateId);
                insert.Parameters.AddWithValue("@region", region);
                if (await insert.ExecuteNonQueryAsync(cancellationToken) == 0)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return Conflict(new { message = "Voting is currently closed" });
                }
            }
            await using (var updateVoter = new SqlCommand(
                "UPDATE dbo.voters SET last_voted_election_id = @election_id, updated_at = SYSDATETIMEOFFSET() WHERE id = @voter_id",
                connection, transaction))
            {
                updateVoter.Parameters.AddWithValue("@election_id", election.Id);
                updateVoter.Parameters.AddWithValue("@voter_id", voterId);
                await updateVoter.ExecuteNonQueryAsync(cancellationToken);
            }
            await auditLog.WriteAsync(
                connection, transaction, "voter", voterId, "vote_cast",
                new { electionId = election.Id }, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Ok(new { message = "Vote recorded successfully." });
        }
        catch (SqlException exception) when (exception.Number is 2601 or 2627)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict(new { message = "You have already voted in this election." });
        }
    }
}
