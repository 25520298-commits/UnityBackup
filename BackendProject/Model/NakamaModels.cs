using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace GameBackend.Models;

public sealed class NakamaSessionResult
{
    public Guid NakamaUserId { get; init; }
    public string Token { get; init; } = string.Empty;
    public string RefreshToken { get; init; } = string.Empty;
    public bool Created { get; init; }
}

public sealed class NakamaAuthApiResponse
{
    [JsonPropertyName("token")]
    public string Token { get; set; } = string.Empty;

    [JsonPropertyName("refresh_token")]
    public string RefreshToken { get; set; } = string.Empty;

    [JsonPropertyName("created")]
    public bool Created { get; set; }
}

public sealed class NakamaRpcResponse
{
    [JsonPropertyName("payload")]
    public string? Payload { get; set; }
}

public sealed class SyncPlayerStateRequest
{
    [Required]
    [MaxLength(16)]
    public string UserId { get; set; } = string.Empty;

    public Guid? NakamaUserId { get; set; }

    [MaxLength(64)]
    public string? StorageVersion { get; set; }

    public DateTime? SyncedAtUtc { get; set; }

    public Dictionary<string, object?>? ProfileSnapshot { get; set; }
}