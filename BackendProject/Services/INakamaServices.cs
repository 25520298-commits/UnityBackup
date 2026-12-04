using GameBackend.Models;

namespace GameBackend.Services;

public sealed record NakamaSessionResult(
    string NakamaUserId,
    string Token,
    string RefreshToken);

public interface INakamaService
{
    Task<NakamaSessionResult?> EnsureNakamaAccountAsync(User user, CancellationToken ct = default);

    Task<bool> SyncAccountStatusAsync(
        string userId,
        string? nakamaUserId,
        bool isActive,
        int tokenVersion,
        bool revokeSessions = false,
        CancellationToken ct = default);

    Task<bool> TriggerPendingMatchRetryAsync(CancellationToken ct = default);

    Task<string?> CallRpcAsync(string rpcId, object payload, CancellationToken ct = default);
}