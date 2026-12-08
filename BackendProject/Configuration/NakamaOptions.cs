namespace GameBackend.Configuration;

public sealed class NakamaOptions
{
    public const string SectionName = "Nakama";

    /// <summary>
    /// URL của Nakama HTTP API (ví dụ: http://127.0.0.1:7350)
    /// </summary>
    public string BaseUrl { get; set; } = "http://127.0.0.1:7350";

    /// <summary>
    /// Server key của Nakama (dùng Basic Auth với username = ServerKey, password = "")
    /// </summary>
    public string ServerKey { get; set; } = string.Empty;

    /// <summary>
    /// HTTP key dùng cho Server-to-Server RPC (/v2/rpc/{id}?http_key=...)
    /// </summary>
    public string HttpKey { get; set; } = string.Empty;

    /// <summary>
    /// Timeout cho mỗi request tới Nakama (giây)
    /// </summary>
    public int TimeoutSeconds { get; set; } = 10;

    /// <summary>
    /// API key nội bộ để Nakama gọi ngược về endpoint đồng bộ/chốt trận của GameBackend
    /// </summary>
    public string InternalSyncKey { get; set; } = string.Empty;
}