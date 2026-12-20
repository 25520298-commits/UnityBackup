using System;
using System.IO;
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

    public static ServerConfigData Load()
    {
        if (_loaded)
            return _cached;

        _loaded = true;

        try
        {
            string rootPath = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
            string externalPath = string.IsNullOrEmpty(rootPath)
                ? string.Empty
                : Path.Combine(rootPath, ConfigFileName);

            string streamingPath = Path.Combine(Application.streamingAssetsPath, ConfigFileName);

            string chosenPath = null;
            if (!string.IsNullOrEmpty(externalPath) && File.Exists(externalPath))
                chosenPath = externalPath;
            else if (File.Exists(streamingPath))
                chosenPath = streamingPath;

            if (string.IsNullOrEmpty(chosenPath))
            {
                Debug.Log("[ServerConfig] No server_config.json found; using Inspector defaults.");
                return null;
            }

            string json = File.ReadAllText(chosenPath);
            if (string.IsNullOrWhiteSpace(json))
                return null;

            _cached = JsonUtility.FromJson<ServerConfigData>(json);
            if (_cached != null)
            {
                Debug.Log($"[ServerConfig] Loaded config from '{chosenPath}' -> Auth='{_cached.authBackendUrl}', Nakama='{_cached.nakamaScheme}://{_cached.nakamaHost}:{_cached.nakamaPort}'.");
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[ServerConfig] Failed to load server_config.json, using defaults: {ex.Message}");
            _cached = null;
        }

        return _cached;
    }

    public static string ApplyToAuthUrl(string fallbackUrl)
    {
        ServerConfigData cfg = Load();
        if (cfg != null && !string.IsNullOrWhiteSpace(cfg.authBackendUrl))
            return cfg.authBackendUrl.Trim().TrimEnd('/');
        return fallbackUrl;
    }

    public static void ApplyToNakama(ref string scheme, ref string host, ref int port)
    {
        ServerConfigData cfg = Load();
        if (cfg == null)
            return;

        if (!string.IsNullOrWhiteSpace(cfg.nakamaScheme))
            scheme = cfg.nakamaScheme.Trim();
        if (!string.IsNullOrWhiteSpace(cfg.nakamaHost))
            host = cfg.nakamaHost.Trim();
        if (cfg.nakamaPort > 0 && cfg.nakamaPort <= 65535)
            port = cfg.nakamaPort;
    }
}
