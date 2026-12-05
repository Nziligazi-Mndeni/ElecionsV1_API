using System.IdentityModel.Tokens.Jwt;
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
[Route("api/staff")]
public sealed class StaffController(
    SqlConnectionFactory connections,
    TokenService tokenService,
    AuditLogService auditLog) : ControllerBase
{
    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<IActionResult> Register(StaffRegisterRequest request, CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(email) || !System.Net.Mail.MailAddress.TryCreate(email, out _))
        {
            return BadRequest(new { message = "A valid email address is required." });
        }
        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
        {
            return BadRequest(new { message = "Password must contain at least 8 characters." });
        }
        if (!string.Equals(request.Role, "regional_counter", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(request.Region))
        {
            return BadRequest(new { message = "Self-registration is limited to regional_counter staff with a region." });
        }

        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        await using var command = new SqlCommand(
            """
            IF EXISTS (SELECT 1 FROM dbo.staff WHERE email = @email)
                SELECT CAST(NULL AS BIGINT);
            ELSE
                INSERT INTO dbo.staff (email, password_hash, role, region, status)
                OUTPUT INSERTED.id
                VALUES (@email, @password_hash, N'regional_counter', @region, N'pending');
            """, connection);
        command.Parameters.AddWithValue("@email", email);
        command.Parameters.AddWithValue("@password_hash", BCrypt.Net.BCrypt.HashPassword(request.Password));
        command.Parameters.AddWithValue("@region", request.Region.Trim());
        var id = await command.ExecuteScalarAsync(cancellationToken);
        if (id is null or DBNull)
        {
            return Conflict(new { message = "An account with this email already exists." });
        }
        await auditLog.WriteAsync(
            connection, null, "staff", (long)id, "staff_registered",
            new { email }, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, new
        {
            id = (long)id,
            email,
            status = "pending",
            message = "Registration submitted. An administrator must approve your account."
        });
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login(StaffLoginRequest request, CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(request.Password))
        {
            return Unauthorized(new { message = "Invalid email or password." });
        }

        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        await using var command = new SqlCommand(
            "SELECT id, email, password_hash, role, region, status FROM dbo.staff WHERE email = @email",
            connection);
        command.Parameters.AddWithValue("@email", email);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return Unauthorized(new { message = "Invalid email or password." });
        }
        var staffId = reader.GetInt64(0);
        var staffEmail = reader.GetString(1);
        var passwordHash = reader.GetString(2);
        var role = reader.GetString(3);
        var region = reader.IsDBNull(4) ? null : reader.GetString(4);
        var status = reader.GetString(5);
        await reader.CloseAsync();

        if (!BCrypt.Net.BCrypt.Verify(request.Password, passwordHash))
        {
            return Unauthorized(new { message = "Invalid email or password." });
        }
        if (status == "pending")
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "Account pending approval" });
        }
        if (status != "active")
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "Account disabled" });
        }
        return Ok(new
        {
            token = tokenService.CreateStaffToken(staffId, staffEmail, role, region),
            role,
            region
        });
    }
}
