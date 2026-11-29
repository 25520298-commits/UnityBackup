using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GameBackend.Configuration;
using GameBackend.Models;
using Microsoft.Extensions.Options;

namespace GameBackend.Services;

public sealed class NakamaService : INakamaService
{
    public const string HttpClientName = "Nakama";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly NakamaOptions _options;
    private readonly ILogger<NakamaService> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public NakamaService(
        IHttpClientFactory httpClientFactory,
        IOptions<NakamaOptions> options,
        ILogger<NakamaService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<NakamaSessionResult?> EnsureNakamaAccountAsync(
        User user,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl) || string.IsNullOrWhiteSpace(_options.ServerKey))
        {
            _logger.LogWarning("Nakama BaseUrl hoặc ServerKey chưa được cấu hình. Bỏ qua liên kết Nakama cho UserId={UserId}.", user.Id);
            return null;
        }

        // Dùng định danh cố định gắn với UserId 6 chữ số trên GameAuthDB
        var customId = $"gb_{user.Id}";
        var encodedUsername = Uri.EscapeDataString(user.Username);
        var requestUri = $"/v2/account/authenticate/custom?create=true&username={encodedUsername}";

        using var request = new HttpRequestMessage(HttpMethod.Post, requestUri);
        request.Headers.Authorization = CreateBasicServerAuthHeader(_options.ServerKey);
        request.Content = JsonContent.Create(new
        {
            id = customId,
            vars = new Dictionary<string, string>
            {
                ["game_backend_user_id"] = user.Id,
                ["email"] = user.Email
            }
        });

        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogError(
                    "Nakama authenticate thất bại cho UserId={UserId}. Status={StatusCode}, Body={Body}",
                    user.Id,
                    (int)response.StatusCode,
                    errorBody);
                return null;
            }

            var authData = await response.Content.ReadFromJsonAsync<NakamaAuthApiResponse>(JsonOptions, cancellationToken);
            if (authData == null || string.IsNullOrWhiteSpace(authData.Token))
            {
                _logger.LogError("Nakama trả về token rỗng cho UserId={UserId}.", user.Id);
                return null;
            }

            var nakamaUserId = ExtractUserIdFromNakamaJwt(authData.Token) ?? user.NakamaUserId;
            if (!nakamaUserId.HasValue || nakamaUserId.Value == Guid.Empty)
            {
                _logger.LogError("Không trích xuất được NakamaUserId (sub) từ Nakama JWT cho UserId={UserId}.", user.Id);
                return null;
            }

            return new NakamaSessionResult
            {
                NakamaUserId = nakamaUserId.Value,
                Token = authData.Token,
                RefreshToken = authData.RefreshToken,
                Created = authData.Created
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError("Timeout khi gọi Nakama authenticate cho UserId={UserId}.", user.Id);
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            _logger.LogError(ex, "Lỗi kết nối/parse JSON từ Nakama khi authenticate cho UserId={UserId}.", user.Id);
            return null;
        }
    }

    public async Task<bool> SyncAccountStatusAsync(
        string userId,
        Guid? nakamaUserId,
        bool isActive,
        int tokenVersion,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.HttpKey))
        {
            _logger.LogDebug("Chưa cấu hình Nakama:HttpKey, bỏ qua RPC sync_account_status cho UserId={UserId}.", userId);
            return false;
        }

        var result = await CallServerRpcAsync(
            "sync_account_status",
            new
            {
                userId,
                nakamaUserId,
                isActive,
                tokenVersion,
                updatedAtUtc = DateTime.UtcNow
            },
            cancellationToken);

        return result != null;
    }

    public async Task<string?> CallServerRpcAsync(
        string rpcId,
        object payload,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl) || string.IsNullOrWhiteSpace(_options.HttpKey))
        {
            _logger.LogWarning("Thiếu Nakama BaseUrl hoặc HttpKey khi gọi RPC {RpcId}.", rpcId);
            return null;
        }

        var encodedRpcId = Uri.EscapeDataString(rpcId);
        var encodedHttpKey = Uri.EscapeDataString(_options.HttpKey);
        var requestUri = $"/v2/rpc/{encodedRpcId}?http_key={encodedHttpKey}&unwrap";

        using var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
        {
            Content = JsonContent.Create(payload, options: JsonOptions)
        };

        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "Nakama RPC {RpcId} thất bại. Status={StatusCode}, Body={Body}",
                    rpcId,
                    (int)response.StatusCode,
                    body);
                return null;
            }

            return body;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError("Timeout khi gọi Nakama RPC {RpcId}.", rpcId);
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            _logger.LogError(ex, "Lỗi khi gọi Nakama RPC {RpcId}.", rpcId);
            return null;
        }
    }

    private static AuthenticationHeaderValue CreateBasicServerAuthHeader(string serverKey)
    {
        var raw = Encoding.UTF8.GetBytes($"{serverKey}:");
        return new AuthenticationHeaderValue("Basic", Convert.ToBase64String(raw));
    }

    private static Guid? ExtractUserIdFromNakamaJwt(string jwt)
    {
        var parts = jwt.Split('.');
        if (parts.Length < 2)
            return null;

        try
        {
            var payloadBase64 = parts[1]
                .Replace('-', '+')
                .Replace('_', '/');

            switch (payloadBase64.Length % 4)
            {
                case 2: payloadBase64 += "=="; break;
                case 3: payloadBase64 += "="; break;
            }

            var bytes = Convert.FromBase64String(payloadBase64);
            using var doc = JsonDocument.Parse(bytes);

            if (doc.RootElement.TryGetProperty("uid", out var uidProp) &&
                Guid.TryParse(uidProp.GetString(), out var uid))
            {
                return uid;
            }

            if (doc.RootElement.TryGetProperty("sub", out var subProp) &&
                Guid.TryParse(subProp.GetString(), out var sub))
            {
                return sub;
            }
        }
        catch
        {
            return null;
        }

        return null;
    }
}