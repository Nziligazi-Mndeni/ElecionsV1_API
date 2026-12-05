using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using ElectionsV1.Data;
using ElectionsV1.Security;
using ElectionsV1.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Data.SqlClient;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Configure SQL Server with ConnectionStrings:Default and database ElectionsV1_DB (environment: ConnectionStrings__Default).");
}
var jwtSecret = builder.Configuration["Jwt:Secret"]
    ?? builder.Configuration["JWT:SECRET"];
if (string.IsNullOrWhiteSpace(jwtSecret) || Encoding.UTF8.GetByteCount(jwtSecret) < 32)
{
    throw new InvalidOperationException("Set JWT__SECRET to a secret containing at least 32 UTF-8 bytes.");
}

builder.Services.AddSingleton(new SqlConnectionFactory(connectionString));
builder.Services.AddSingleton<TokenService>();
builder.Services.AddSingleton<AuditLogService>();
builder.Services.AddSingleton<ElectionWindowService>();
builder.Services.AddSingleton<DatabaseMigrator>();
builder.Services.AddSingleton<InitialAdminSeeder>();
builder.Services.AddHostedService<ElectionScheduler>();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:8100"])
    .AllowAnyHeader()
    .AllowAnyMethod()));

var jwtKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret));
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = "elections-api",
            ValidateAudience = true,
            ValidAudiences = ["elections-voter", "elections-staff"],
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = jwtKey,
            RoleClaimType = ClaimTypes.Role,
            NameClaimType = ClaimTypes.NameIdentifier,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("Voter", policy => policy
        .RequireAuthenticatedUser()
        .RequireClaim("token_type", "voter"));
    options.AddPolicy("RegionalCounter", policy => policy
        .RequireAuthenticatedUser()
        .RequireClaim("token_type", "staff")
        .RequireRole("regional_counter"));
    options.AddPolicy("SystemsAdmin", policy => policy
        .RequireAuthenticatedUser()
        .RequireClaim("token_type", "staff")
        .RequireRole("systems_admin"));
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        if (!string.Equals(context.Request.Path, "/api/voter/login", StringComparison.OrdinalIgnoreCase))
        {
            return RateLimitPartition.GetNoLimiter("not-voter-login");
        }

        var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });
    options.AddPolicy("voter-login", context =>
    {
        var idKey = context.Items["VoterLoginRateLimitKey"] as string ?? "missing";
        return RateLimitPartition.GetFixedWindowLimiter(idKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 5,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });
});

var app = builder.Build();
if (args.Contains("--migrate", StringComparer.Ordinal))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<DatabaseMigrator>().ApplyAsync();
    await scope.ServiceProvider.GetRequiredService<InitialAdminSeeder>().SeedAsync();
    Console.WriteLine("Database migrations applied and initial systems_admin seed ensured.");
    return;
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseCors();
app.UseMiddleware<VoterLoginRateLimitKeyMiddleware>();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.MapControllers();
app.Run();
