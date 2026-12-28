using System;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// Loads server connection settings from an external server_config.json file
/// so builds can target a local VM or remote host without recompiling.
/// Priority:
/// 1) &lt;ExeOrProjectRoot&gt;/server_config.json
/// 2) &lt;StreamingAssets&gt;/server_config.json
/// Falls back to inspector defaults if neither file exists or parsing fails.
/// </summary>
public static class ServerConfigLoader
{
    [Serializable]
    public sealed class ServerConfigData
    {
        public string authBackendUrl;
        public string nakamaScheme;
        public string nakamaHost;
        public int nakamaPort;
    }

    private const string ConfigFileName = "server_config.json";
    private static bool _loaded;
    private static ServerConfigData _cached;

    /// <summary>Xóa cache cấu hình mỗi khi vào PlayMode mới (hỗ trợ Enter Play Mode không reload domain).</summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetCache()
    {
        _loaded = false;
        _cached = null;
    }

    /// <summary>Đọc file server_config.json theo thứ tự ưu tiên (thư mục gốc/.exe trước, StreamingAssets sau) để đổi server không cần build lại.</summary>
    public static ServerConfigData Load()
    {
        if (_loaded)
            return _cached;

        _loaded = true;

        string rootPath = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
        string externalPath = string.IsNullOrEmpty(rootPath)
            ? string.Empty
            : Path.Combine(rootPath, ConfigFileName);
        string streamingPath = Path.Combine(Application.streamingAssetsPath, ConfigFileName);

        string[] candidates = new[] { externalPath, streamingPath };
        for (int i = 0; i < candidates.Length; i++)
        {
            string path = candidates[i];
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                continue;

            try
            {
                string raw = File.ReadAllText(path, Encoding.UTF8);
                string json = string.IsNullOrEmpty(raw) ? string.Empty : raw.TrimStart('\uFEFF').Trim();
                if (string.IsNullOrEmpty(json))
                {
                    Debug.LogWarning($"[ServerConfig] '{path}' is empty; checking next candidate.");
                    continue;
                }

                ServerConfigData parsed = JsonUtility.FromJson<ServerConfigData>(json);
                if (parsed == null)
                {
                    Debug.LogError($"[ServerConfig] JsonUtility returned null for '{path}'.");
                    continue;
                }

                _cached = parsed;
                Debug.Log($"[ServerConfig] Loaded '{path}' -> Auth='{_cached.authBackendUrl}', Nakama='{_cached.nakamaScheme}://{_cached.nakamaHost}:{_cached.nakamaPort}'.");
                return _cached;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[ServerConfig] Failed to parse '{path}': {ex.Message}");
            }
        }

        Debug.Log("[ServerConfig] No valid server_config.json found; using Inspector defaults.");
        return null;
    }

    /// <summary>Áp dụng URL Auth Backend từ server_config.json cho AuthManager (giữ nguyên fallbackUrl nếu không có file).</summary>
    public static string ApplyToAuthUrl(string fallbackUrl)
    {
        ServerConfigData cfg = Load();
        string resolved = (cfg != null && !string.IsNullOrWhiteSpace(cfg.authBackendUrl))
            ? cfg.authBackendUrl.Trim().TrimEnd('/')
            : fallbackUrl;
        Debug.Log($"[ServerConfig] Active Auth URL: '{resolved}'");
        return resolved;
    }

    /// <summary>Áp dụng scheme (http/https), host và port (tự mặc định 443 với https) từ server_config.json cho NakamaManager.</summary>
    public static void ApplyToNakama(ref string scheme, ref string host, ref int port)
    {
        ServerConfigData cfg = Load();
        if (cfg != null)
        {
            if (!string.IsNullOrWhiteSpace(cfg.nakamaScheme))
                scheme = cfg.nakamaScheme.Trim();
            if (!string.IsNullOrWhiteSpace(cfg.nakamaHost))
                host = cfg.nakamaHost.Trim();
            if (cfg.nakamaPort > 0 && cfg.nakamaPort <= 65535)
                port = cfg.nakamaPort;
            else if (string.Equals(scheme, "https", StringComparison.OrdinalIgnoreCase))
                port = 443;
        }
        Debug.Log($"[ServerConfig] Active Nakama Endpoint: '{scheme}://{host}:{port}'");
    }
}
