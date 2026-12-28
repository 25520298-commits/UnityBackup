using Microsoft.EntityFrameworkCore;

namespace GameBackend.Services;

/// <summary>
/// Background worker định kỳ dọn các ResetToken (OTP) và RefreshTokenHash đã hết hạn trong bảng Users
/// bằng ExecuteUpdateAsync() trực tiếp trên PostgreSQL, không tải entity lên RAM.
/// </summary>
public sealed class AuthTokenCleanupService : BackgroundService
{
    private const int DefaultCleanupIntervalMinutes = 30;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AuthTokenCleanupService> _logger;
    private readonly TimeSpan _interval;

    public AuthTokenCleanupService(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<AuthTokenCleanupService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;

        var minutes = configuration.GetValue<int?>("Auth:TokenCleanupIntervalMinutes");
        var resolvedMinutes = minutes is >= 5 and <= 1440 ? minutes.Value : DefaultCleanupIntervalMinutes;
        _interval = TimeSpan.FromMinutes(resolvedMinutes);
    }

    /// <summary>Vòng lặp nền: định kỳ (mặc định 30 phút) xóa trắng OTP và RefreshToken đã hết hạn trong bảng Users trực tiếp trên SQL.</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(45), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var now = DateTime.UtcNow;

                var clearedResetTokens = await db.Users
                    .Where(u => u.ResetToken != null &&
                                (u.ResetTokenExpiry == null || u.ResetTokenExpiry <= now))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(u => u.ResetToken, (string?)null)
                        .SetProperty(u => u.ResetTokenExpiry, (DateTime?)null)
                        .SetProperty(u => u.ResetTokenFailedAttempts, 0),
                        stoppingToken);

                var clearedRefreshTokens = await db.Users
                    .Where(u => u.RefreshTokenHash != null &&
                                (u.RefreshTokenExpiresAt == null || u.RefreshTokenExpiresAt <= now))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(u => u.RefreshTokenHash, (string?)null)
                        .SetProperty(u => u.RefreshTokenExpiresAt, (DateTime?)null),
                        stoppingToken);

                if (clearedResetTokens > 0 || clearedRefreshTokens > 0)
                {
                    _logger.LogInformation(
                        "AuthTokenCleanupService đã dọn {ResetCount} OTP hết hạn và {RefreshCount} RefreshToken hết hạn.",
                        clearedResetTokens, clearedRefreshTokens);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Lỗi khi dọn token hết hạn trong bảng Users.");
            }

            try
            {
                await Task.Delay(_interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
