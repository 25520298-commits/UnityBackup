using GameBackend.Models;

namespace GameBackend.Services;

public interface INakamaService
{
    Task<NakamaSessionResult?> EnsureNakamaAccountAsync(User user, CancellationToken cancellationToken = default);

    Task<bool> SyncAccountStatusAsync(
        string userId,
        Guid? nakamaUserId,
        bool isActive,
        int tokenVersion,
        CancellationToken cancellationToken = default);

    Task<string?> CallServerRpcAsync(
        string rpcId,
        object payload,
        CancellationToken cancellationToken = default);
}