using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace ElectionsV1.Security;

public sealed class TokenService(IConfiguration configuration)
{
    private readonly SigningCredentials credentials = CreateCredentials(configuration);
    private const string Issuer = "elections-api";

    public string CreateVoterToken(long voterId, long electionId)
    {
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, voterId.ToString()),
            new Claim("token_type", "voter"),
            new Claim("election_id", electionId.ToString())
        };
        return CreateToken(claims, "elections-voter", TimeSpan.FromMinutes(10));
    }

    public string CreateStaffToken(long staffId, string email, string role, string? region)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, staffId.ToString()),
            new(JwtRegisteredClaimNames.Email, email),
            new(ClaimTypes.Role, role),
            new("token_type", "staff")
        };
        if (region is not null)
        {
            claims.Add(new Claim("region", region));
        }
        return CreateToken(claims, "elections-staff", TimeSpan.FromHours(8));
    }

    private string CreateToken(IEnumerable<Claim> claims, string audience, TimeSpan lifetime)
    {
        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: DateTime.UtcNow.Add(lifetime),
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static SigningCredentials CreateCredentials(IConfiguration configuration)
    {
        var secret = configuration["Jwt:Secret"]
            ?? configuration["JWT:SECRET"];
        if (string.IsNullOrWhiteSpace(secret) || Encoding.UTF8.GetByteCount(secret) < 32)
        {
            throw new InvalidOperationException(
                "Set JWT__SECRET to a secret containing at least 32 UTF-8 bytes.");
        }
        return new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
            SecurityAlgorithms.HmacSha256);
    }
}
