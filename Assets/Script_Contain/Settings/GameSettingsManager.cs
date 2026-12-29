using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Nakama;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;

public enum GameLanguage
{
    Vietnamese = 0,
    English = 1
}

/// <summary>
/// Singleton persistent settings manager (DontDestroyOnLoad) across all scenes.
/// Persists Controls, Audio, and Video (local-only) in PlayerPrefs, auto-applies
/// sensitivity and volume on every Scene load, and optionally syncs gameplay
/// settings JSON to Nakama Storage without touching PostgreSQL DB schemas.
/// </summary>
public class GameSettingsManager : MonoBehaviour
{
    public static GameSettingsManager Instance { get; private set; }

    public const float MinSensitivity = 0.1f;
    public const float MaxSensitivity = 5.0f;
    public const float DefaultSensitivity = 1.0f;
    public const bool DefaultInvertY = true;
    public const float DefaultMasterVolume = 1.0f;
    public const float DefaultSfxVolume = 1.0f;
    public const float DefaultBgmVolume = 0.8f;
    public const GameLanguage DefaultLanguage = GameLanguage.Vietnamese;

    private const string KeySensitivity = "MouseSensitivity";
    private const string KeyInvertY = "Settings_InvertY";
    private const string KeyMasterVolume = "Settings_MasterVolume";
    private const string KeySfxVolume = "Settings_SfxVolume";
    private const string KeyBgmVolume = "Settings_BgmVolume";
    private const string KeyLanguage = "Settings_Language";
    private const string KeyResWidth = "Settings_ResWidth";
    private const string KeyResHeight = "Settings_ResHeight";
    private const string KeyRefreshRate = "Settings_RefreshRate";
    private const string KeyDisplayMode = "Settings_DisplayMode";

    private const string NakamaSettingsCollection = "player_data";
    private const string NakamaSettingsKey = "settings";

    [Header("Optional Audio Mixer")]
    [SerializeField] private AudioMixer masterAudioMixer;

    public float MouseSensitivity { get; private set; } = DefaultSensitivity;
    public bool InvertY { get; private set; } = DefaultInvertY;
    public float MasterVolume { get; private set; } = DefaultMasterVolume;
    public float SfxVolume { get; private set; } = DefaultSfxVolume;
    public float BgmVolume { get; private set; } = DefaultBgmVolume;
    public GameLanguage Language { get; private set; } = DefaultLanguage;
    public bool IsEnglish => Language == GameLanguage.English;

    public float EffectiveSfxVolume => MasterVolume * SfxVolume;
    public float EffectiveBgmVolume => MasterVolume * BgmVolume;
    public float AimSensitivityScale { get; private set; } = 1f;

    // Video settings (local-only, never synced to remote DB)
    public int ResolutionWidth { get; private set; }
    public int ResolutionHeight { get; private set; }
    public int RefreshRate { get; private set; }
    public FullScreenMode DisplayMode { get; private set; } = FullScreenMode.FullScreenWindow;

    public event Action OnSettingsChanged;
    public event Action<GameLanguage> OnLanguageChanged;

    public struct ResolutionOption
    {
        public int width;
        public int height;
        public int refreshRate;

        public string Label => $"{width} x {height} ({refreshRate}Hz)";
    }

    [Serializable]
    private sealed class GameplaySettingsDto
    {
        public float mouseSensitivity = DefaultSensitivity;
        public bool invertY = DefaultInvertY;
        public float masterVolume = DefaultMasterVolume;
        public float sfxVolume = DefaultSfxVolume;
        public float bgmVolume = DefaultBgmVolume;
        public int language = (int)DefaultLanguage;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void BootstrapOnLoad()
    {
        EnsureInstance();
    }

    public static GameSettingsManager EnsureInstance()
    {
        if (Instance != null)
            return Instance;

        var existing = FindFirstObjectByType<GameSettingsManager>(FindObjectsInactive.Include);
        if (existing != null)
        {
            Instance = existing;
            return existing;
        }

        var go = new GameObject("GameSettingsManager");
        return go.AddComponent<GameSettingsManager>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);

        LoadFromPlayerPrefs();
        ApplyAudioSettings();
        ApplyVideoSettingsInternal(applyScreen: true);

        SceneManager.sceneLoaded += HandleSceneLoaded;
    }

    private void Start()
    {
        ApplyAllToActiveScene();
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            Instance = null;
        }
    }

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        AimSensitivityScale = 1f;
        ApplyAllToActiveScene();
    }

    // ==================== PERSISTENCE ====================

    public void LoadFromPlayerPrefs()
    {
        MouseSensitivity = Mathf.Clamp(
            PlayerPrefs.GetFloat(KeySensitivity, DefaultSensitivity),
            MinSensitivity,
            MaxSensitivity);
        InvertY = PlayerPrefs.GetInt(KeyInvertY, DefaultInvertY ? 1 : 0) == 1;

        MasterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(KeyMasterVolume, DefaultMasterVolume));
        SfxVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(KeySfxVolume, DefaultSfxVolume));
        BgmVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(KeyBgmVolume, DefaultBgmVolume));
        int langInt = PlayerPrefs.GetInt(KeyLanguage, (int)DefaultLanguage);
        Language = Enum.IsDefined(typeof(GameLanguage), langInt) ? (GameLanguage)langInt : DefaultLanguage;

        Resolution native = Screen.currentResolution;
        int nativeRefresh = Mathf.Max(30, Mathf.RoundToInt((float)native.refreshRateRatio.value));
        ResolutionWidth = PlayerPrefs.GetInt(KeyResWidth, native.width > 0 ? native.width : 1920);
        ResolutionHeight = PlayerPrefs.GetInt(KeyResHeight, native.height > 0 ? native.height : 1080);
        RefreshRate = Mathf.Max(30, PlayerPrefs.GetInt(KeyRefreshRate, nativeRefresh));

        int modeInt = PlayerPrefs.GetInt(KeyDisplayMode, (int)FullScreenMode.FullScreenWindow);
        DisplayMode = Enum.IsDefined(typeof(FullScreenMode), modeInt)
            ? (FullScreenMode)modeInt
            : FullScreenMode.FullScreenWindow;
    }

    public void SaveToPlayerPrefs()
    {
        PlayerPrefs.SetFloat(KeySensitivity, MouseSensitivity);
        PlayerPrefs.SetInt(KeyInvertY, InvertY ? 1 : 0);
        PlayerPrefs.SetFloat(KeyMasterVolume, MasterVolume);
        PlayerPrefs.SetFloat(KeySfxVolume, SfxVolume);
        PlayerPrefs.SetFloat(KeyBgmVolume, BgmVolume);
        PlayerPrefs.SetInt(KeyLanguage, (int)Language);

        PlayerPrefs.SetInt(KeyResWidth, ResolutionWidth);
        PlayerPrefs.SetInt(KeyResHeight, ResolutionHeight);
        PlayerPrefs.SetInt(KeyRefreshRate, RefreshRate);
        PlayerPrefs.SetInt(KeyDisplayMode, (int)DisplayMode);
        PlayerPrefs.Save();
    }

    // ==================== SETTERS ====================

    public void SetMouseSensitivity(float value, bool save = true)
    {
        MouseSensitivity = Mathf.Clamp(value, MinSensitivity, MaxSensitivity);
        if (save)
        {
            PlayerPrefs.SetFloat(KeySensitivity, MouseSensitivity);
            PlayerPrefs.Save();
        }
        ApplySensitivityToActiveScene();
        OnSettingsChanged?.Invoke();
    }

    public void SetInvertY(bool value, bool save = true)
    {
        InvertY = value;
        if (save)
        {
            PlayerPrefs.SetInt(KeyInvertY, InvertY ? 1 : 0);
            PlayerPrefs.Save();
        }
        ApplySensitivityToActiveScene();
        OnSettingsChanged?.Invoke();
    }

    public void SetMasterVolume(float value, bool save = true)
    {
        MasterVolume = Mathf.Clamp01(value);
        if (save)
        {
            PlayerPrefs.SetFloat(KeyMasterVolume, MasterVolume);
            PlayerPrefs.Save();
        }
        ApplyAudioSettings();
        OnSettingsChanged?.Invoke();
    }

    public void SetSfxVolume(float value, bool save = true)
    {
        SfxVolume = Mathf.Clamp01(value);
        if (save)
        {
            PlayerPrefs.SetFloat(KeySfxVolume, SfxVolume);
            PlayerPrefs.Save();
        }
        ApplyAudioSettings();
        OnSettingsChanged?.Invoke();
    }

    public void SetBgmVolume(float value, bool save = true)
    {
        BgmVolume = Mathf.Clamp01(value);
        if (save)
        {
            PlayerPrefs.SetFloat(KeyBgmVolume, BgmVolume);
            PlayerPrefs.Save();
        }
        ApplyAudioSettings();
        OnSettingsChanged?.Invoke();
    }

    public void SetLanguage(GameLanguage language, bool save = true)
    {
        if (!Enum.IsDefined(typeof(GameLanguage), language))
            language = DefaultLanguage;

        if (Language == language)
            return;

        Language = language;
        if (save)
        {
            PlayerPrefs.SetInt(KeyLanguage, (int)Language);
            PlayerPrefs.Save();
        }
        OnLanguageChanged?.Invoke(Language);
        OnSettingsChanged?.Invoke();
    }

    public void ApplyVideoSettings(int width, int height, int refreshRate, FullScreenMode mode, bool save = true)
    {
        ResolutionWidth = Mathf.Max(640, width);
        ResolutionHeight = Mathf.Max(360, height);
        RefreshRate = Mathf.Max(30, refreshRate);
        DisplayMode = mode;

        if (save)
        {
            PlayerPrefs.SetInt(KeyResWidth, ResolutionWidth);
            PlayerPrefs.SetInt(KeyResHeight, ResolutionHeight);
            PlayerPrefs.SetInt(KeyRefreshRate, RefreshRate);
            PlayerPrefs.SetInt(KeyDisplayMode, (int)DisplayMode);
            PlayerPrefs.Save();
        }

        ApplyVideoSettingsInternal(applyScreen: true);
        OnSettingsChanged?.Invoke();
    }

    public void ResetToDefaults()
    {
        MouseSensitivity = DefaultSensitivity;
        InvertY = DefaultInvertY;
        MasterVolume = DefaultMasterVolume;
        SfxVolume = DefaultSfxVolume;
        BgmVolume = DefaultBgmVolume;

        Resolution native = Screen.currentResolution;
        ResolutionWidth = native.width > 0 ? native.width : 1920;
        ResolutionHeight = native.height > 0 ? native.height : 1080;
        RefreshRate = Mathf.Max(30, Mathf.RoundToInt((float)native.refreshRateRatio.value));
        DisplayMode = FullScreenMode.FullScreenWindow;

        SaveToPlayerPrefs();
        ApplyAudioSettings();
        ApplyVideoSettingsInternal(applyScreen: true);
        ApplySensitivityToActiveScene();
        OnSettingsChanged?.Invoke();

        _ = TrySyncSettingsToNakamaAsync();
    }

    // ==================== RESOLUTION HELPERS ====================

    public List<ResolutionOption> GetAvailableResolutions()
    {
        var bySize = new Dictionary<long, ResolutionOption>();
        Resolution current = Screen.currentResolution;
        int currentRefresh = Mathf.Max(30, Mathf.RoundToInt((float)current.refreshRateRatio.value));
        int maxW = Mathf.Max(current.width, Display.main != null ? Display.main.systemWidth : current.width);
        int maxH = Mathf.Max(current.height, Display.main != null ? Display.main.systemHeight : current.height);

        Resolution[] raw = Screen.resolutions;
        if (raw != null)
        {
            for (int i = 0; i < raw.Length; i++)
            {
                Resolution r = raw[i];
                if (r.width < 800 || r.height < 600) continue;
                int hz = Mathf.Max(30, Mathf.RoundToInt((float)r.refreshRateRatio.value));
                long key = ((long)r.width << 16) | (uint)r.height;

                if (!bySize.TryGetValue(key, out ResolutionOption existing) || hz > existing.refreshRate)
                {
                    bySize[key] = new ResolutionOption
                    {
                        width = r.width,
                        height = r.height,
                        refreshRate = hz
                    };
                }
            }
        }

        // Guarantee standard presets that fit within native display bounds
        int[,] presets = new int[,]
        {
            { 1920, 1080 },
            { 1600, 900 },
            { 1280, 720 }
        };
        for (int i = 0; i < presets.GetLength(0); i++)
        {
            int pw = presets[i, 0];
            int ph = presets[i, 1];
            if (pw <= maxW && ph <= maxH)
            {
                long key = ((long)pw << 16) | (uint)ph;
                if (!bySize.ContainsKey(key))
                {
                    bySize[key] = new ResolutionOption
                    {
                        width = pw,
                        height = ph,
                        refreshRate = currentRefresh
                    };
                }
            }
        }

        // Always include current resolution
        if (current.width > 0 && current.height > 0)
        {
            long curKey = ((long)current.width << 16) | (uint)current.height;
            if (!bySize.ContainsKey(curKey))
            {
                bySize[curKey] = new ResolutionOption
                {
                    width = current.width,
                    height = current.height,
                    refreshRate = currentRefresh
                };
            }
        }

        var list = new List<ResolutionOption>(bySize.Values);
        list.Sort((a, b) =>
        {
            int areaCmp = (b.width * b.height).CompareTo(a.width * a.height);
            return areaCmp != 0 ? areaCmp : b.width.CompareTo(a.width);
        });
        return list;
    }

    // ==================== APPLY TO SCENE ====================

    public void ApplyAllToActiveScene()
    {
        ApplyAudioSettings();
        ApplySensitivityToActiveScene();
        OnSettingsChanged?.Invoke();
    }

    public void ApplyAudioSettings()
    {
        AudioListener.volume = MasterVolume;

        if (masterAudioMixer != null)
        {
            masterAudioMixer.SetFloat("MasterVolume", LinearToDecibel(MasterVolume));
            masterAudioMixer.SetFloat("SfxVolume", LinearToDecibel(SfxVolume));
            masterAudioMixer.SetFloat("BgmVolume", LinearToDecibel(BgmVolume));
        }
    }

    public void SetAimSensitivityScale(float scale)
    {
        float clamped = Mathf.Clamp(scale, 0.15f, 1.0f);
        if (Mathf.Approximately(AimSensitivityScale, clamped))
            return;

        AimSensitivityScale = clamped;
        ApplySensitivityToActiveScene();
    }

    public void ApplySensitivityToActiveScene()
    {
        float multiplier = 50f;
        var gm = FindFirstObjectByType<GameManager>(FindObjectsInactive.Include);
        if (gm != null)
        {
            multiplier = gm.sensitivityMultiplier;
            gm.mouseSensitivity = MouseSensitivity;
            gm.invertY = InvertY;
        }

        var axisControllers = FindObjectsByType<CinemachineInputAxisController>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        float finalGain = MouseSensitivity * multiplier * AimSensitivityScale;

        for (int i = 0; i < axisControllers.Length; i++)
        {
            var ctrl = axisControllers[i];
            if (ctrl == null || ctrl.Controllers == null) continue;

            if (ctrl.Controllers.Count > 0 && ctrl.Controllers[0] != null)
                ctrl.Controllers[0].Input.Gain = finalGain;

            if (ctrl.Controllers.Count > 1 && ctrl.Controllers[1] != null)
                ctrl.Controllers[1].Input.Gain = finalGain * (InvertY ? -1f : 1f);
        }
    }

    private void ApplyVideoSettingsInternal(bool applyScreen)
    {
        if (!applyScreen) return;

        var refresh = new RefreshRate
        {
            numerator = (uint)Mathf.Max(30, RefreshRate),
            denominator = 1u
        };
        Screen.SetResolution(ResolutionWidth, ResolutionHeight, DisplayMode, refresh);
    }

    private static float LinearToDecibel(float linear)
    {
        return Mathf.Log10(Mathf.Clamp(linear, 0.0001f, 1f)) * 20f;
    }

    // ==================== JSON & OPTIONAL NAKAMA STORAGE SYNC ====================

    /// <summary>
    /// Serializes gameplay & audio settings ONLY (excludes local-only Video/Resolution).
    /// </summary>
    public string ToGameplaySettingsJson()
    {
        var dto = new GameplaySettingsDto
        {
            mouseSensitivity = MouseSensitivity,
            invertY = InvertY,
            masterVolume = MasterVolume,
            sfxVolume = SfxVolume,
            bgmVolume = BgmVolume,
            language = (int)Language
        };
        return JsonUtility.ToJson(dto);
    }

    /// <summary>
    /// Applies gameplay & audio settings from JSON (excludes Video/Resolution).
    /// </summary>
    public bool ApplyFromGameplaySettingsJson(string json, bool saveLocal = true)
    {
        if (string.IsNullOrWhiteSpace(json))
            return false;

        try
        {
            var dto = JsonUtility.FromJson<GameplaySettingsDto>(json);
            if (dto == null)
                return false;

            MouseSensitivity = Mathf.Clamp(dto.mouseSensitivity, MinSensitivity, MaxSensitivity);
            InvertY = dto.invertY;
            MasterVolume = Mathf.Clamp01(dto.masterVolume);
            SfxVolume = Mathf.Clamp01(dto.sfxVolume);
            BgmVolume = Mathf.Clamp01(dto.bgmVolume);
            if (Enum.IsDefined(typeof(GameLanguage), dto.language))
                Language = (GameLanguage)dto.language;

            if (saveLocal)
                SaveToPlayerPrefs();

            ApplyAudioSettings();
            ApplySensitivityToActiveScene();
            OnSettingsChanged?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[GameSettingsManager] Không parse được JSON settings: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> TrySyncSettingsToNakamaAsync()
    {
        try
        {
            var nakama = NakamaManager.Instance;
            if (nakama == null || nakama.Session == null)
                return false;

            IClient client = GetNakamaClient(nakama);
            if (client == null)
                return false;

            var writeObj = new WriteStorageObject
            {
                Collection = NakamaSettingsCollection,
                Key = NakamaSettingsKey,
                Value = ToGameplaySettingsJson(),
                PermissionRead = 1,
                PermissionWrite = 1
            };

            await client.WriteStorageObjectsAsync(nakama.Session, new IApiWriteStorageObject[] { writeObj });
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[GameSettingsManager] Bỏ qua đồng bộ settings lên Nakama: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> TryLoadSettingsFromNakamaAsync()
    {
        try
        {
            var nakama = NakamaManager.Instance;
            if (nakama == null || nakama.Session == null)
                return false;

            IClient client = GetNakamaClient(nakama);
            if (client == null)
                return false;

            var objId = new StorageObjectId
            {
                Collection = NakamaSettingsCollection,
                Key = NakamaSettingsKey,
                UserId = nakama.Session.UserId
            };

            IApiStorageObjects result = await client.ReadStorageObjectsAsync(
                nakama.Session,
                new IApiReadStorageObjectId[] { objId });

            if (result != null && result.Objects != null)
            {
                foreach (IApiStorageObject item in result.Objects)
                {
                    if (item != null && !string.IsNullOrWhiteSpace(item.Value))
                        return ApplyFromGameplaySettingsJson(item.Value, saveLocal: true);
                }
            }

            return false;
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[GameSettingsManager] Bỏ qua tải settings từ Nakama: {ex.Message}");
            return false;
        }
    }

    private static IClient GetNakamaClient(NakamaManager nakama)
    {
        FieldInfo field = typeof(NakamaManager).GetField("_client", BindingFlags.NonPublic | BindingFlags.Instance);
        return field != null ? field.GetValue(nakama) as IClient : null;
    }
}
