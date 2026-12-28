using System.Security.Cryptography;
using System.Text;
using GameBackend.Configuration;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace GameBackend.Security;

/// <summary>
/// Filter xác thực các request nội bộ từ Nakama sang GameBackend bằng header X-Server-Key
/// (so sánh constant-time bằng CryptographicOperations.FixedTimeEquals chống timing attack).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class InternalServerKeyAttribute : Attribute, IAsyncActionFilter
{
    public const string HeaderName = "X-Server-Key";

    /// <summary>Chặn request nếu thiếu hoặc sai header X-Server-Key (dùng FixedTimeEquals chống tấn công đo thời gian).</summary>
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var services = context.HttpContext.RequestServices;
        var options = services.GetRequiredService<IOptions<NakamaOptions>>().Value;
        var configuration = services.GetRequiredService<IConfiguration>();

        var expectedKey = !string.IsNullOrWhiteSpace(options.InternalSyncKey)
            ? options.InternalSyncKey
            : configuration["InternalSyncKey"] ?? Environment.GetEnvironmentVariable("INTERNAL_SYNC_KEY");

        if (string.IsNullOrWhiteSpace(expectedKey))
        {
            context.Result = new ObjectResult(new { message = "InternalSyncKey chưa được cấu hình trên server." })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
            return;
        }

        if (!context.HttpContext.Request.Headers.TryGetValue(HeaderName, out var providedKey) ||
            string.IsNullOrWhiteSpace(providedKey))
        {
            context.Result = new UnauthorizedObjectResult(new { message = $"Thiếu header {HeaderName}." });
            return;
        }

        var expectedBytes = Encoding.UTF8.GetBytes(expectedKey);
        var providedBytes = Encoding.UTF8.GetBytes(providedKey.ToString());

        if (expectedBytes.Length != providedBytes.Length ||
            !CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes))
        {
            context.Result = new UnauthorizedObjectResult(new { message = "Invalid X-Server-Key." });
            return;
        }

        await next();
    }
}
