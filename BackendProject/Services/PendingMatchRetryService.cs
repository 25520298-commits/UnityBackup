using GameBackend.Configuration;
using Microsoft.Extensions.Options;

namespace GameBackend.Services;

/// <summary>
/// Background worker định kỳ gọi Nakama RPC retry_pending_match_results để đồng bộ lại
/// các kết quả trận đấu nằm trong hàng đợi Outbox (Storage) khi GameBackend từng tạm gián đoạn.
/// </summary>
public sealed class PendingMatchRetryService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<NakamaOptions> _nakamaOptions;
    private readonly ILogger<PendingMatchRetryService> _logger;

    public PendingMatchRetryService(
        IServiceScopeFactory scopeFactory,
        IOptions<NakamaOptions> nakamaOptions,
        ILogger<PendingMatchRetryService> logger)
    {
        _scopeFactory = scopeFactory;
        _nakamaOptions = nakamaOptions;
        _logger = logger;
    }

    /// <summary>Vòng lặp nền: đợi 15s sau khi khởi động rồi định kỳ mỗi 60s gọi Nakama đồng bộ lại các trận đấu nằm trong Outbox.</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var opts = _nakamaOptions.Value;
                if (!string.IsNullOrWhiteSpace(opts.BaseUrl) && !string.IsNullOrWhiteSpace(opts.HttpKey))
                {
                    using var scope = _scopeFactory.CreateScope();
                    var nakamaService = scope.ServiceProvider.GetRequiredService<INakamaService>();
                    await nakamaService.TriggerPendingMatchRetryAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Lỗi khi chạy vòng lặp đồng bộ lại trận đấu từ Nakama Outbox.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(60), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
