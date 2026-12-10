using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Singleton quản lý phát toàn bộ Sound Effect (2D & 3D Pool) xuyên suốt mọi Scene,
/// đồng bộ âm lượng thời gian thực theo GameSettingsManager.EffectiveSfxVolume.
/// </summary>
public class GameAudioManager : MonoBehaviour
{
    public static GameAudioManager Instance { get; private set; }

    private const string LibraryResourcePath = "GameAudioLibrary";
    private const int Pool2DSize = 6;
    private const int Pool3DSize = 16;

    [Header("Audio Library (tự nạp từ Resources/GameAudioLibrary)")]
    [SerializeField] private GameAudioLibrary audioLibrary;

    private AudioSource[] _pool2D;
    private AudioSource[] _pool3D;
    private int _next2DIndex;
    private int _next3DIndex;
    private GameSettingsManager _subscribedSettings;

    public GameAudioLibrary Library => audioLibrary;

    public float CurrentSfxVolume
    {
        get
        {
            if (GameSettingsManager.Instance != null)
                return Mathf.Clamp01(GameSettingsManager.Instance.EffectiveSfxVolume);
            return 1f;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void BootstrapOnLoad()
    {
        EnsureInstance();
    }

    public static GameAudioManager EnsureInstance()
    {
        if (Instance != null)
            return Instance;

        var existing = FindFirstObjectByType<GameAudioManager>(FindObjectsInactive.Include);
        if (existing != null)
        {
            Instance = existing;
            return existing;
        }

        var go = new GameObject("GameAudioManager");
        return go.AddComponent<GameAudioManager>();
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

        if (audioLibrary == null)
            audioLibrary = Resources.Load<GameAudioLibrary>(LibraryResourcePath);

        BuildAudioPools();
        BindSettingsManager();
        SceneManager.sceneLoaded += HandleSceneLoaded;
    }

    private void Start()
    {
        BindSettingsManager();
        HandleSettingsChanged();
        BindAllButtonsInActiveScenes();
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        UnbindSettingsManager();
        if (Instance == this)
            Instance = null;
    }

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        BindAllButtonsInActiveScenes();
    }

    public static void BindAllButtonsInActiveScenes()
    {
        Button[] buttons = FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < buttons.Length; i++)
        {
            if (buttons[i] == null) continue;
            UIButtonSoundBinder binder = buttons[i].GetComponent<UIButtonSoundBinder>();
            if (binder == null)
                binder = buttons[i].gameObject.AddComponent<UIButtonSoundBinder>();
            else
                binder.EnsureBound();
        }
    }

    public static void BindButtonsInHierarchy(GameObject root)
    {
        if (root == null) return;
        Button[] buttons = root.GetComponentsInChildren<Button>(true);
        for (int i = 0; i < buttons.Length; i++)
        {
            if (buttons[i] == null) continue;
            UIButtonSoundBinder binder = buttons[i].GetComponent<UIButtonSoundBinder>();
            if (binder == null)
                binder = buttons[i].gameObject.AddComponent<UIButtonSoundBinder>();
            else
                binder.EnsureBound();
        }
    }

    private void BuildAudioPools()
    {
        if (_pool2D == null)
        {
            _pool2D = new AudioSource[Pool2DSize];
            for (int i = 0; i < Pool2DSize; i++)
            {
                var src = gameObject.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.loop = false;
                src.spatialBlend = 0f;
                src.volume = 1f;
                _pool2D[i] = src;
            }
        }

        if (_pool3D == null)
        {
            _pool3D = new AudioSource[Pool3DSize];
            for (int i = 0; i < Pool3DSize; i++)
            {
                var child = new GameObject($"Sfx3D_{i}");
                child.transform.SetParent(transform, false);
                var src = child.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.loop = false;
                src.spatialBlend = 1f;
                src.rolloffMode = AudioRolloffMode.Logarithmic;
                src.dopplerLevel = 0f;
                src.minDistance = 4f;
                src.maxDistance = 45f;
                src.volume = 1f;
                _pool3D[i] = src;
            }
        }
    }

    private void BindSettingsManager()
    {
        var settings = GameSettingsManager.EnsureInstance();
        if (_subscribedSettings == settings)
            return;

        UnbindSettingsManager();
        _subscribedSettings = settings;
        if (_subscribedSettings != null)
            _subscribedSettings.OnSettingsChanged += HandleSettingsChanged;
    }

    private void UnbindSettingsManager()
    {
        if (_subscribedSettings != null)
        {
            _subscribedSettings.OnSettingsChanged -= HandleSettingsChanged;
            _subscribedSettings = null;
        }
    }

    private void HandleSettingsChanged()
    {
        // AudioSource dùng PlayOneShot nhân volumeScale trên từng phát bắn;
        // đồng bộ sẵn AudioListener.volume & kích hoạt lại thư viện nếu cần.
        if (audioLibrary == null)
            audioLibrary = Resources.Load<GameAudioLibrary>(LibraryResourcePath);
    }

    public void PlaySfx2D(AudioClip clip, float volumeScale = 1f, float pitchMin = 0.96f, float pitchMax = 1.04f)
    {
        if (clip == null) return;
        float effectiveVol = Mathf.Clamp01(volumeScale * CurrentSfxVolume);
        if (effectiveVol <= 0.0001f) return;

        if (_pool2D == null || _pool2D.Length == 0)
            BuildAudioPools();

        AudioSource src = PickBest2DSource();
        src.pitch = Mathf.Approximately(pitchMin, pitchMax)
            ? pitchMin
            : Random.Range(Mathf.Min(pitchMin, pitchMax), Mathf.Max(pitchMin, pitchMax));
        src.PlayOneShot(clip, effectiveVol);
    }

    public void PlaySfx3D(AudioClip clip, Vector3 worldPos, float volumeScale = 1f, float minDistance = 4f, float maxDistance = 45f)
    {
        if (clip == null) return;
        float effectiveVol = Mathf.Clamp01(volumeScale * CurrentSfxVolume);
        if (effectiveVol <= 0.0001f) return;

        if (_pool3D == null || _pool3D.Length == 0)
            BuildAudioPools();

        AudioSource src = PickBest3DSource();
        src.transform.position = worldPos;
        src.minDistance = Mathf.Max(0.5f, minDistance);
        src.maxDistance = Mathf.Max(src.minDistance + 1f, maxDistance);
        src.pitch = Random.Range(0.95f, 1.05f);
        src.PlayOneShot(clip, effectiveVol);
    }

    public void PlayWeaponFire3D(string serverWeaponId, Vector3 worldPos)
    {
        AudioClip clip = GetWeaponFireClip(serverWeaponId);
        if (clip == null) return;
        PlaySfx3D(clip, worldPos, 0.9f, 6f, 55f);
    }

    public void PlayDeathAt(Vector3 worldPos, bool isLocal)
    {
        AudioClip clip = audioLibrary != null ? audioLibrary.deathClip : null;
        if (clip == null) return;

        if (isLocal)
            PlaySfx2D(clip, 0.95f, 0.98f, 1.02f);
        else
            PlaySfx3D(clip, worldPos, 0.95f, 5f, 50f);
    }

    public void PlayUiClick()
    {
        AudioClip clip = (audioLibrary != null && audioLibrary.uiClickClip != null)
            ? audioLibrary.uiClickClip
            : ProceduralAudioFallback.GetUiClick();
        PlaySfx2D(clip, 0.65f, 0.98f, 1.02f);
    }

    public void PlayUiHover()
    {
        AudioClip clip = (audioLibrary != null && audioLibrary.uiHoverClip != null)
            ? audioLibrary.uiHoverClip
            : ProceduralAudioFallback.GetUiHover();
        PlaySfx2D(clip, 0.30f, 0.98f, 1.02f);
    }

    public void PlayMatchmakingStart()
    {
        AudioClip clip = (audioLibrary != null && audioLibrary.matchmakingStartClip != null)
            ? audioLibrary.matchmakingStartClip
            : ProceduralAudioFallback.GetMatchmakingStart();
        PlaySfx2D(clip, 0.80f, 1.0f, 1.0f);
    }

    public void PlayMatchmakingCancel()
    {
        AudioClip clip = (audioLibrary != null && audioLibrary.matchmakingCancelClip != null)
            ? audioLibrary.matchmakingCancelClip
            : ProceduralAudioFallback.GetMatchmakingCancel();
        PlaySfx2D(clip, 0.72f, 1.0f, 1.0f);
    }

    public void PlayMatchFound()
    {
        AudioClip clip = (audioLibrary != null && audioLibrary.matchFoundClip != null)
            ? audioLibrary.matchFoundClip
            : ProceduralAudioFallback.GetMatchFound();
        PlaySfx2D(clip, 0.90f, 1.0f, 1.0f);
    }

    public void PlayArmorBreak()
    {
        PlaySfx2D(ProceduralAudioFallback.GetArmorBreak(), 0.85f, 0.96f, 1.04f);
    }

    public AudioClip GetWeaponFireClip(string weaponIdOrServerKey)
    {
        return audioLibrary != null ? audioLibrary.GetWeaponFireClip(weaponIdOrServerKey) : null;
    }

    public AudioClip GetWeaponReloadClip(string weaponIdOrServerKey)
    {
        return audioLibrary != null ? audioLibrary.GetWeaponReloadClip(weaponIdOrServerKey) : null;
    }

    public AudioClip GetRunClip()
    {
        return audioLibrary != null ? audioLibrary.runClip : null;
    }

    private AudioSource PickBest2DSource()
    {
        for (int i = 0; i < _pool2D.Length; i++)
        {
            if (!_pool2D[i].isPlaying)
                return _pool2D[i];
        }

        AudioSource fallback = _pool2D[_next2DIndex];
        _next2DIndex = (_next2DIndex + 1) % _pool2D.Length;
        return fallback;
    }

    private AudioSource PickBest3DSource()
    {
        for (int i = 0; i < _pool3D.Length; i++)
        {
            if (!_pool3D[i].isPlaying)
                return _pool3D[i];
        }

        AudioSource fallback = _pool3D[_next3DIndex];
        _next3DIndex = (_next3DIndex + 1) % _pool3D.Length;
        return fallback;
    }
}
