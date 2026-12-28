using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace GameBackend.Services;

public sealed record CachedUserAuthState(bool IsActive, int TokenVersion);

/// <summary>
/// Cache ngắn hạn trạng thái IsActive & TokenVersion của tài khoản để giảm tải truy vấn bảng Users
/// trong JwtBearerEvents.OnTokenValidated. Cache bị xóa ngay lập tức khi đổi mật khẩu, đặt lại mật khẩu hoặc đăng xuất.
/// </summary>
public sealed class UserAuthStateCache
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(45);
    private readonly IMemoryCache _cache;

    public UserAuthStateCache(IMemoryCache cache)
    {
        _cache = cache;
    }

    private static string BuildKey(string userId) => $"auth_state:{userId}";

    /// <summary>Lấy trạng thái IsActive & TokenVersion từ IMemoryCache (TTL 45s); nếu miss thì truy vấn nhẹ từ bảng Users.</summary>
    public async Task<CachedUserAuthState?> GetOrFetchAsync(
        string userId,
        AppDbContext db,
        CancellationToken ct = default)
    {
        var key = BuildKey(userId);
        if (_cache.TryGetValue(key, out CachedUserAuthState? cached))
            return cached;

        var state = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new CachedUserAuthState(u.IsActive, u.TokenVersion))
            .FirstOrDefaultAsync(ct);

        if (state != null)
        {
            _cache.Set(key, state, CacheTtl);
        }

        return state;
    }

    /// <summary>Xóa ngay cache trạng thái xác thực của User khi đổi mật khẩu, reset mật khẩu hoặc đăng xuất để thu hồi JWT tức thì.</summary>
    public void Invalidate(string userId)
    {
        if (!string.IsNullOrWhiteSpace(userId))
        {
            _cache.Remove(BuildKey(userId));
        }
    }
}
