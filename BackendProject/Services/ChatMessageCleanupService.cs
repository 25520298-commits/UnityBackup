using GameBackend.Data;
using Microsoft.EntityFrameworkCore;

namespace GameBackend.Services;

/// <summary>
/// Background worker định kỳ dọn các bản ghi ChatMessages đã quá hạn ExpiresAt (hoặc đã đánh dấu IsDeleted)
/// bằng ExecuteDeleteAsync() nhằm tối ưu dung lượng lưu trữ PostgreSQL và bộ nhớ truy vấn.
/// </summary>
public sealed class ChatMessageCleanupService : BackgroundService
{
    private const int DefaultCleanupIntervalHours = 6;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ChatMessageCleanupService> _logger;
    private readonly TimeSpan _cleanupInterval;

    public ChatMessageCleanupService(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<ChatMessageCleanupService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;

        var configuredHours = configuration.GetValue<int?>("Chat:CleanupIntervalHours");
        var hours = configuredHours is > 0 and <= 168 ? configuredHours.Value : DefaultCleanupIntervalHours;
        _cleanupInterval = TimeSpan.FromHours(hours);
    }

    /// <summary>Vòng lặp nền: định kỳ (mặc định 6 giờ) xóa hàng loạt tin nhắn đã hết hạn ExpiresAt hoặc IsDeleted trực tiếp trên SQL.</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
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
                var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();

                var now = DateTime.UtcNow;
                var deletedCount = await db.ChatMessages
                    .Where(m => m.ExpiresAt <= now || m.IsDeleted)
                    .ExecuteDeleteAsync(stoppingToken);

                if (deletedCount > 0)
                {
                    _logger.LogInformation("ChatMessageCleanupService đã dọn {Count} tin nhắn hết hạn/đã xóa.", deletedCount);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Lỗi khi dọn tin nhắn hết hạn trong bảng ChatMessages.");
            }

            try
            {
                await Task.Delay(_cleanupInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
