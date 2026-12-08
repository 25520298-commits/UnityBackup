using System.Security.Cryptography;
using System.Text;
using GameBackend.Configuration;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace GameBackend.Security;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class InternalServerKeyAttribute : Attribute, IAsyncActionFilter
{
    public const string HeaderName = "X-Server-Key";

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var options = context.HttpContext.RequestServices
            .GetRequiredService<IOptions<NakamaOptions>>().Value;

        if (string.IsNullOrWhiteSpace(options.InternalSyncKey))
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

        var expectedBytes = Encoding.UTF8.GetBytes(options.InternalSyncKey);
        var providedBytes = Encoding.UTF8.GetBytes(providedKey.ToString());

        if (expectedBytes.Length != providedBytes.Length ||
            !CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes))
        {
            context.Result = new ObjectResult(new { message = "Server key không hợp lệ." })
            {
                StatusCode = StatusCodes.Status403Forbidden
            };
            return;
        }

        await next();
    }
}