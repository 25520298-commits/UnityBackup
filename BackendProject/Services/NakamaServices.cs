using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GameBackend.Configuration;
using GameBackend.Models;
using Microsoft.Extensions.Options;

namespace GameBackend.Services;

/// <summary>
/// Service giao tiếp từ GameBackend sang Nakama HTTP API:
/// 1) EnsureNakamaAccountAsync: xác thực / tạo tài khoản Nakama qua Custom ID (gb_{UserId}) bằng ServerKey.
/// 2) SyncAccountStatusAsync: đẩy trạng thái IsActive/TokenVersion sang RPC sync_account_status bằng HttpKey.
/// </summary>
public sealed class NakamaService : INakamaService
{
    public const string HttpClientName = "Nakama";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly NakamaOptions _options;
    private readonly ILogger<NakamaService> _logger;

    public NakamaService(
        IHttpClientFactory httpClientFactory,
        IOptions<NakamaOptions> options,
        ILogger<NakamaService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// Gọi Nakama /v2/account/authenticate/custom với Basic Auth (ServerKey) và chữ ký HMAC-SHA256 (backend_sig, backend_ts)
    /// để tạo/đăng nhập tài khoản Nakama cho User và trả về bộ NakamaUserId + Token + RefreshToken.
    /// </summary>
    public async Task<NakamaSessionResult?> EnsureNakamaAccountAsync(User user, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl) || string.IsNullOrWhiteSpace(_options.ServerKey))
        {
            _logger.LogWarning("Bỏ qua đồng bộ Nakama do thiếu Nakama:BaseUrl hoặc Nakama:ServerKey.");
            return null;
        }

        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"/v2/account/authenticate/custom?create=true&username={Uri.EscapeDataString(user.Username)}");

            // Nakama REST API authenticate dùng Basic Auth với username = ServerKey và password rỗng
            var basicCredentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_options.ServerKey}:"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", basicCredentials);

            var customId = $"gb_{user.Id}";
            var vars = new Dictionary<string, string>
            {
                ["game_backend_user_id"] = user.Id,
                ["token_version"] = user.TokenVersion.ToString()
            };

            if (!string.IsNullOrWhiteSpace(_options.InternalSyncKey))
            {
                var authTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
                var msgBytes = Encoding.UTF8.GetBytes($"{customId}|{user.Id}|{authTs}");
                var keyBytes = Encoding.UTF8.GetBytes(_options.InternalSyncKey);
                var authSig = Convert.ToHexStringLower(HMACSHA256.HashData(keyBytes, msgBytes));
                vars["backend_ts"] = authTs;
                vars["backend_sig"] = authSig;
            }

            var payload = JsonSerializer.Serialize(new
            {
                id = customId,
                vars
            });
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

            using var response = await client.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Nakama authenticate thất bại ({StatusCode}) cho User {UserId}: {Body}",
                    (int)response.StatusCode, user.Id, body);
                return null;
            }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            var token = root.TryGetProperty("token", out var tokenProp) ? tokenProp.GetString() : null;
            var refreshToken = root.TryGetProperty("refresh_token", out var refProp) ? refProp.GetString() : null;

            if (string.IsNullOrWhiteSpace(token))
            {
                _logger.LogWarning("Phản hồi Nakama thiếu token cho User {UserId}", user.Id);
                return null;
            }

            // Trích xuất claim "uid" (UUID người dùng trên Nakama) từ token trả về
            var nakamaUserId = ExtractUserIdFromNakamaJwt(token) ?? user.NakamaUserId?.ToString();
            if (string.IsNullOrWhiteSpace(nakamaUserId))
            {
                _logger.LogWarning("Không trích xuất được NakamaUserId từ token cho User {UserId}", user.Id);
                return null;
            }

            return new NakamaSessionResult(nakamaUserId, token, refreshToken ?? string.Empty);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _logger.LogError(ex, "Lỗi kết nối/parse JSON từ Nakama khi đăng nhập User {UserId}", user.Id);
            return null;
        }
    }

    /// <summary>Gọi RPC sync_account_status sang Nakama để đồng bộ trạng thái khóa/mở tài khoản và thu hồi phiên (có retry 1 lần).</summary>
    public async Task<bool> SyncAccountStatusAsync(
        string userId,
        string? nakamaUserId,
        bool isActive,
        int tokenVersion,
        bool revokeSessions = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(nakamaUserId))
        {
            _logger.LogInformation("User {UserId} chưa có NakamaUserId, bỏ qua RPC sync_account_status.", userId);
            return false;
        }

        var payload = new
        {
            userId,
            nakamaUserId,
            isActive,
            tokenVersion,
            revokeSessions,
            syncedAtUtc = DateTime.UtcNow
        };

        var result = await CallRpcAsync("sync_account_status", payload, ct);
        if (result == null && !ct.IsCancellationRequested)
        {
            await Task.Delay(300, ct);
            result = await CallRpcAsync("sync_account_status", payload, ct);
        }

        return result != null;
    }

    /// <summary>Kích hoạt RPC retry_pending_match_results trên Nakama để đồng bộ lại tối đa 20 trận còn tồn trong Outbox.</summary>
    public async Task<bool> TriggerPendingMatchRetryAsync(CancellationToken ct = default)
    {
        var result = await CallRpcAsync("retry_pending_match_results", new { maxBatch = 20 }, ct);
        return result != null;
    }

    /// <summary>Gửi yêu cầu HTTP POST tới Server-to-Server RPC của Nakama (/v2/rpc/{rpcId}?http_key=...) với payload JSON bọc 2 lớp.</summary>
    public async Task<string?> CallRpcAsync(string rpcId, object payload, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl) || string.IsNullOrWhiteSpace(_options.HttpKey))
        {
            _logger.LogWarning("Thiếu BaseUrl hoặc HttpKey để gọi Nakama RPC {RpcId}.", rpcId);
            return null;
        }

        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            var url = $"/v2/rpc/{Uri.EscapeDataString(rpcId)}?http_key={Uri.EscapeDataString(_options.HttpKey)}";

            // Nakama HTTP RPC nhận payload dạng JSON string bọc 2 lớp để Lua runtime decode_payload() đọc ổn định
            var innerJson = JsonSerializer.Serialize(payload);
            var wrappedJson = JsonSerializer.Serialize(innerJson);

            using var content = new StringContent(wrappedJson, Encoding.UTF8, "application/json");
            using var response = await client.PostAsync(url, content, ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Gọi Nakama RPC {RpcId} thất bại ({StatusCode}): {Body}",
                    rpcId, (int)response.StatusCode, body);
                return null;
            }

            return body;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogError(ex, "Lỗi mạng/timeout khi gọi Nakama RPC {RpcId}.", rpcId);
            return null;
        }
    }

    /// <summary>Giải mã phần payload của Nakama JWT để trích xuất claim "uid" (UUID định danh người chơi trên Nakama).</summary>
    private static string? ExtractUserIdFromNakamaJwt(string jwt)
    {
        try
        {
            var handler = new JwtSecurityTokenHandler();
            if (!handler.CanReadToken(jwt))
                return null;

            var parsed = handler.ReadJwtToken(jwt);
            return parsed.Claims.FirstOrDefault(c => c.Type == "uid")?.Value;
        }
        catch
        {
            return null;
        }
    }
}
