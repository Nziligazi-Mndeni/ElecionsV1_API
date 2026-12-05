using System.Security.Claims;
using ElectionsV1.Data;
using ElectionsV1.Dtos;
using ElectionsV1.Security;
using ElectionsV1.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Mvc;

namespace ElectionsV1.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize(Policy = "SystemsAdmin")]
public sealed class AdminController(
    SqlConnectionFactory connections,
    AuditLogService auditLog) : ControllerBase
{
    [HttpGet("staff")]
    public async Task<IActionResult> GetStaff([FromQuery] string status = "pending", CancellationToken cancellationToken = default)
    {
        if (status is not ("pending" or "active" or "disabled"))
        {
            return BadRequest(new { message = "Status must be pending, active, or disabled." });
        }
        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        await using var command = new SqlCommand(
            """
            SELECT id, email, role, region, status, created_at
            FROM dbo.staff WHERE status = @status ORDER BY created_at
            """, connection);
        command.Parameters.AddWithValue("@status", status);
        var staff = new List<object>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            staff.Add(new
            {
                id = reader.GetInt64(0),
                email = reader.GetString(1),
                role = reader.GetString(2),
                region = reader.IsDBNull(3) ? null : reader.GetString(3),
                status = reader.GetString(4),
                createdAt = reader.GetFieldValue<DateTimeOffset>(5)
            });
        }
        return Ok(staff);
    }

    [HttpPatch("staff/{id:long}/approve")]
    public Task<IActionResult> ApproveStaff(long id, CancellationToken cancellationToken) =>
        SetStaffStatusAsync(id, "active", "staff_approved", cancellationToken);

    [HttpPatch("staff/{id:long}/disable")]
    public Task<IActionResult> DisableStaff(long id, CancellationToken cancellationToken) =>
        SetStaffStatusAsync(id, "disabled", "staff_disabled", cancellationToken);

    [HttpPost("staff")]
    public async Task<IActionResult> CreateAdmin(CreateAdminRequest request, CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(email) || !System.Net.Mail.MailAddress.TryCreate(email, out _) ||
            string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
        {
            return BadRequest(new { message = "Provide a valid email and a password of at least 8 characters." });
        }
        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new SqlCommand(
            """
            IF EXISTS (SELECT 1 FROM dbo.staff WHERE email = @email)
                SELECT CAST(NULL AS BIGINT);
            ELSE
                INSERT INTO dbo.staff (email, password_hash, role, region, status)
                OUTPUT INSERTED.id
                VALUES (@email, @password_hash, N'systems_admin', NULL, N'active');
            """, connection, transaction);
        command.Parameters.AddWithValue("@email", email);
        command.Parameters.AddWithValue("@password_hash", BCrypt.Net.BCrypt.HashPassword(request.Password));
        var id = await command.ExecuteScalarAsync(cancellationToken);
        if (id is null or DBNull)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict(new { message = "An account with this email already exists." });
        }
        await auditLog.WriteAsync(
            connection, transaction, "staff", CurrentActorId(), "admin_created",
            new { staffId = (long)id }, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return StatusCode(StatusCodes.Status201Created, new { id = (long)id, email, role = "systems_admin" });
    }

    [HttpPost("voters")]
    public async Task<IActionResult> CreateVoter(CreateVoterRequest request, CancellationToken cancellationToken)
    {
        if (!SouthAfricanIdValidator.IsValid(request.IdNumber) || string.IsNullOrWhiteSpace(request.Region))
        {
            return BadRequest(new { message = "Provide a valid South African ID number and region." });
        }
        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        await using var command = new SqlCommand(
            """
            IF EXISTS (SELECT 1 FROM dbo.voters WHERE id_number = @id_number)
                SELECT CAST(NULL AS BIGINT);
            ELSE
                INSERT INTO dbo.voters (id_number, is_registered, region)
                OUTPUT INSERTED.id
                VALUES (@id_number, @is_registered, @region);
            """, connection);
        command.Parameters.AddWithValue("@id_number", request.IdNumber);
        command.Parameters.AddWithValue("@is_registered", request.IsRegistered);
        command.Parameters.AddWithValue("@region", request.Region.Trim());
        var id = await command.ExecuteScalarAsync(cancellationToken);
        return id is null or DBNull
            ? Conflict(new { message = "A voter with this ID number already exists." })
            : StatusCode(StatusCodes.Status201Created, new { id = (long)id });
    }

    [HttpPost("elections")]
    public async Task<IActionResult> CreateElection(CreateElectionRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.EndAt <= request.StartAt)
        {
            return BadRequest(new { message = "Election name and a valid start/end window are required." });
        }
        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        await using var command = new SqlCommand(
            """
            INSERT INTO dbo.elections (name, start_at, end_at, status)
            OUTPUT INSERTED.id
            VALUES (@name, @start_at, @end_at, N'scheduled')
            """, connection);
        command.Parameters.AddWithValue("@name", request.Name.Trim());
        command.Parameters.AddWithValue("@start_at", request.StartAt);
        command.Parameters.AddWithValue("@end_at", request.EndAt);
        var id = (long)(await command.ExecuteScalarAsync(cancellationToken))!;
        await using (var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken))
        {
            await auditLog.WriteAsync(connection, transaction, "staff", CurrentActorId(), "election_created",
                new { electionId = id }, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        return StatusCode(StatusCodes.Status201Created, new { id, status = "scheduled" });
    }

    [HttpGet("elections")]
    public async Task<IActionResult> GetElections(CancellationToken cancellationToken)
    {
        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        await using var command = new SqlCommand(
            """
            SELECT id, name, start_at, end_at, status
            FROM dbo.elections ORDER BY start_at DESC
            """, connection);
        var elections = new List<object>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            elections.Add(new
            {
                id = reader.GetInt64(0),
                name = reader.GetString(1),
                startAt = reader.GetFieldValue<DateTimeOffset>(2),
                endAt = reader.GetFieldValue<DateTimeOffset>(3),
                status = reader.GetString(4)
            });
        }
        return Ok(elections);
    }

    [HttpPatch("elections/{id:long}/status")]
    public async Task<IActionResult> SetElectionStatus(
        long id,
        ElectionStatusRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Status is not ("open" or "closed"))
        {
            return BadRequest(new { message = "Status must be open or closed." });
        }
        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new SqlCommand(
            """
            UPDATE dbo.elections SET status = @status, updated_at = SYSDATETIMEOFFSET()
            OUTPUT INSERTED.status
            WHERE id = @id
            """, connection, transaction);
        command.Parameters.AddWithValue("@status", request.Status);
        command.Parameters.AddWithValue("@id", id);
        var updatedStatus = await command.ExecuteScalarAsync(cancellationToken);
        if (updatedStatus is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound(new { message = "Election not found." });
        }
        await auditLog.WriteAsync(connection, transaction, "staff", CurrentActorId(), "election_status_override",
            new { electionId = id, status = request.Status }, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Ok(new { id, status = (string)updatedStatus });
    }

    [HttpGet("results")]
    public async Task<IActionResult> GetResults([FromQuery] long electionId, CancellationToken cancellationToken)
    {
        if (electionId <= 0)
        {
            return BadRequest(new { message = "A valid electionId is required." });
        }
        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        await using var command = new SqlCommand(
            """
            SELECT v.region, v.candidate_id, COUNT_BIG(*)
            FROM dbo.votes v
            WHERE v.election_id = @election_id
            GROUP BY v.region, v.candidate_id
            ORDER BY v.region, v.candidate_id
            """, connection);
        command.Parameters.AddWithValue("@election_id", electionId);
        var rows = new List<object>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new
            {
                region = reader.GetString(0),
                candidateId = reader.GetString(1),
                votes = reader.GetInt64(2)
            });
        }
        return Ok(new { electionId, results = rows });
    }

    [HttpGet("audit-log")]
    public async Task<IActionResult> GetAuditLog(CancellationToken cancellationToken)
    {
        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        await using var command = new SqlCommand(
            """
            SELECT TOP (500) id, actor_type, actor_id, action, metadata, created_at
            FROM dbo.audit_log ORDER BY created_at DESC
            """, connection);
        var rows = new List<object>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new
            {
                id = reader.GetInt64(0),
                actorType = reader.GetString(1),
                actorId = reader.IsDBNull(2) ? (long?)null : reader.GetInt64(2),
                action = reader.GetString(3),
                metadata = reader.GetString(4),
                createdAt = reader.GetFieldValue<DateTimeOffset>(5)
            });
        }
        return Ok(rows);
    }

    private async Task<IActionResult> SetStaffStatusAsync(
        long id,
        string status,
        string action,
        CancellationToken cancellationToken)
    {
        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new SqlCommand(
            """
            UPDATE dbo.staff SET status = @status, updated_at = SYSDATETIMEOFFSET()
            OUTPUT INSERTED.id
            WHERE id = @id
            """, connection, transaction);
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@id", id);
        var updated = await command.ExecuteScalarAsync(cancellationToken);
        if (updated is null or DBNull)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound(new { message = "Staff account not found." });
        }
        await auditLog.WriteAsync(connection, transaction, "staff", CurrentActorId(), action,
            new { staffId = id }, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Ok(new { id, status });
    }

    private long? CurrentActorId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var id)
            ? id
            : null;
}
