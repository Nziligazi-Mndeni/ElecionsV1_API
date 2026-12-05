using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ElectionsV1.Security;

public sealed class VoterLoginRateLimitKeyMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (HttpMethods.IsPost(context.Request.Method) &&
            string.Equals(context.Request.Path, "/api/voter/login", StringComparison.OrdinalIgnoreCase))
        {
            context.Request.EnableBuffering(bufferThreshold: 1024, bufferLimit: 8192);
            try
            {
                using var reader = new StreamReader(
                    context.Request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false,
                        bufferSize: 1024, leaveOpen: true);
                var body = await reader.ReadToEndAsync(context.RequestAborted);
                using var document = JsonDocument.Parse(body);
                if (document.RootElement.ValueKind == JsonValueKind.Object &&
                    document.RootElement.TryGetProperty("idNumber", out var idNumber) &&
                    idNumber.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrEmpty(idNumber.GetString()))
                {
                    var hash = SHA256.HashData(Encoding.UTF8.GetBytes(idNumber.GetString()!));
                    context.Items["VoterLoginRateLimitKey"] = Convert.ToHexString(hash);
                }
            }
            catch (JsonException)
            {
                context.Items["VoterLoginRateLimitKey"] = "invalid";
            }
            catch (IOException)
            {
                context.Items["VoterLoginRateLimitKey"] = "oversized";
            }
            finally
            {
                if (context.Request.Body.CanSeek)
                {
                    context.Request.Body.Position = 0;
                }
            }
        }

        await next(context);
    }
}
