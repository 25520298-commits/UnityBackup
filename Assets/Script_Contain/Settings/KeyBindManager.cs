using System;
using System.Collections.Generic;
using UnityEngine;

public enum GameAction
{
    MoveForward = 0,
    MoveBackward = 1,
    MoveLeft = 2,
    MoveRight = 3,
    Sprint = 4,
    Jump = 5,
    Fire = 6,
    Aim = 7,
    Reload = 8,
    BuyMenu = 9,
    Scoreboard = 10,
    Chat = 11,
    ControlsHint = 12
}

/// <summary>
/// Singleton quản lý hệ thống tùy chỉnh phím bấm (Key Binding) xuyên suốt mọi Scene,
/// lưu bền vững bằng JsonUtility vào PlayerPrefs và tự hoán đổi khi trùng phím.
/// </summary>
public class KeyBindManager : MonoBehaviour
{
    public static KeyBindManager Instance { get; private set; }
    public static bool IsListeningForKey { get; private set; }
    public static GameAction ListeningAction { get; private set; }
    public static bool WasCancelledThisFrame => _lastCancelFrame == Time.frameCount;

    private static int _lastCancelFrame = -1;

    private const string PrefsKey = "Settings_KeyBindings_Json";

    private readonly Dictionary<GameAction, KeyCode> _bindings = new Dictionary<GameAction, KeyCode>();
    private readonly List<KeyCode> _bindableKeys = new List<KeyCode>();

    private int _listenStartFrame = -1;
    private Action<string> _onListenFeedback;

    public event Action OnBindingsChanged;

    [Serializable]
    private sealed class KeyBindEntryDto
    {
        public int action;
        public int keyCode;
    }

    [Serializable]
    private sealed class KeyBindSaveDto
    {
        public List<KeyBindEntryDto> entries = new List<KeyBindEntryDto>();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void BootstrapOnLoad()
    {
        EnsureInstance();
    }

    public static KeyBindManager EnsureInstance()
    {
        if (Instance != null)
            return Instance;

        var existing = FindFirstObjectByType<KeyBindManager>(FindObjectsInactive.Include);
        if (existing != null)
        {
            Instance = existing;
            return existing;
        }

        var go = new GameObject("KeyBindManager");
        return go.AddComponent<KeyBindManager>();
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

        BuildBindableKeyList();
        LoadBindings();
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            IsListeningForKey = false;
            Instance = null;
        }
    }

    private void Update()
    {
        if (!IsListeningForKey)
            return;

        if (Time.frameCount <= _listenStartFrame)
            return;

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            CancelListening();
            return;
        }

        for (int i = 0; i < _bindableKeys.Count; i++)
        {
            KeyCode k = _bindableKeys[i];
            if (!Input.GetKeyDown(k))
                continue;

            GameAction target = ListeningAction;
            IsListeningForKey = false;

            SetBinding(target, k, out GameAction? swappedWith);

            string msg = swappedWith.HasValue
                ? GameLocalization.T(
                    $"Đã gán [{GetKeyDisplayName(target)}] cho {GetActionDisplayName(target)} (hoán đổi với {GetActionDisplayName(swappedWith.Value)}).",
                    $"Bound [{GetKeyDisplayName(target)}] to {GetActionDisplayName(target)} (swapped with {GetActionDisplayName(swappedWith.Value)}).")
                : GameLocalization.T(
                    $"Đã gán [{GetKeyDisplayName(target)}] cho {GetActionDisplayName(target)}.",
                    $"Bound [{GetKeyDisplayName(target)}] to {GetActionDisplayName(target)}.");

            Action<string> cb = _onListenFeedback;
            _onListenFeedback = null;
            cb?.Invoke(msg);
            return;
        }
    }

    // ==================== STATIC INPUT HELPERS ====================

    public static KeyCode GetBoundKey(GameAction action)
    {
        if (Instance == null)
            EnsureInstance();
        return Instance != null ? Instance.GetKeyCode(action) : GetDefaultKey(action);
    }

    public static bool GetKey(GameAction action)
    {
        if (IsListeningForKey) return false;
        return Input.GetKey(GetBoundKey(action));
    }

    public static bool GetKeyDown(GameAction action)
    {
        if (IsListeningForKey) return false;
        return Input.GetKeyDown(GetBoundKey(action));
    }

    public static bool GetKeyUp(GameAction action)
    {
        if (IsListeningForKey) return false;
        return Input.GetKeyUp(GetBoundKey(action));
    }

    public static string GetKeyDisplayName(GameAction action)
    {
        return FormatKeyCode(GetBoundKey(action));
    }

    public static void GetMoveAxes(out float horizontal, out float vertical)
    {
        if (IsListeningForKey)
        {
            horizontal = 0f;
            vertical = 0f;
            return;
        }

        horizontal = (GetKey(GameAction.MoveRight) ? 1f : 0f) - (GetKey(GameAction.MoveLeft) ? 1f : 0f);
        vertical = (GetKey(GameAction.MoveForward) ? 1f : 0f) - (GetKey(GameAction.MoveBackward) ? 1f : 0f);
    }

    // ==================== BINDING API ====================

    public KeyCode GetKeyCode(GameAction action)
    {
        if (_bindings.TryGetValue(action, out KeyCode k) && k != KeyCode.None)
            return k;
        return GetDefaultKey(action);
    }

    public void SetBinding(GameAction action, KeyCode newKey, out GameAction? swappedWith)
    {
        swappedWith = null;
        if (newKey == KeyCode.None || newKey == KeyCode.Escape)
            return;

        KeyCode previousKey = GetKeyCode(action);
        if (previousKey == newKey)
            return;

        // Xử lý trùng phím bằng cách hoán đổi tự động
        GameAction? conflictAction = null;
        foreach (var kvp in _bindings)
        {
            if (kvp.Key != action && kvp.Value == newKey)
            {
                conflictAction = kvp.Key;
                break;
            }
        }

        if (conflictAction.HasValue)
        {
            _bindings[conflictAction.Value] = previousKey;
            swappedWith = conflictAction.Value;
        }

        _bindings[action] = newKey;
        SaveBindings();
        OnBindingsChanged?.Invoke();
    }

    public void BeginListening(GameAction action, Action<string> onCompletedFeedback = null)
    {
        ListeningAction = action;
        IsListeningForKey = true;
        _listenStartFrame = Time.frameCount;
        _onListenFeedback = onCompletedFeedback;
        OnBindingsChanged?.Invoke();
    }

    public void CancelListening()
    {
        if (!IsListeningForKey)
            return;

        IsListeningForKey = false;
        _lastCancelFrame = Time.frameCount;
        Action<string> cb = _onListenFeedback;
        _onListenFeedback = null;
        OnBindingsChanged?.Invoke();
        cb?.Invoke(GameLocalization.T("Đã hủy đổi phím.", "Key rebind cancelled."));
    }

    public void ResetToDefaults()
    {
        IsListeningForKey = false;
        _onListenFeedback = null;

        Array values = Enum.GetValues(typeof(GameAction));
        for (int i = 0; i < values.Length; i++)
        {
            var act = (GameAction)values.GetValue(i);
            _bindings[act] = GetDefaultKey(act);
        }

        SaveBindings();
        OnBindingsChanged?.Invoke();
    }

    public static KeyCode GetDefaultKey(GameAction action)
    {
        switch (action)
        {
            case GameAction.MoveForward: return KeyCode.W;
            case GameAction.MoveBackward: return KeyCode.S;
            case GameAction.MoveLeft: return KeyCode.A;
            case GameAction.MoveRight: return KeyCode.D;
            case GameAction.Sprint: return KeyCode.LeftShift;
            case GameAction.Jump: return KeyCode.Space;
            case GameAction.Fire: return KeyCode.Mouse0;
            case GameAction.Aim: return KeyCode.Mouse1;
            case GameAction.Reload: return KeyCode.R;
            case GameAction.BuyMenu: return KeyCode.B;
            case GameAction.Scoreboard: return KeyCode.Tab;
            case GameAction.Chat: return KeyCode.T;
            case GameAction.ControlsHint: return KeyCode.F1;
            default: return KeyCode.None;
        }
    }

    public static string GetActionDisplayName(GameAction action)
    {
        switch (action)
        {
            case GameAction.MoveForward: return GameLocalization.T("Tiến lên", "Move Forward");
            case GameAction.MoveBackward: return GameLocalization.T("Lùi lại", "Move Backward");
            case GameAction.MoveLeft: return GameLocalization.T("Sang trái", "Move Left");
            case GameAction.MoveRight: return GameLocalization.T("Sang phải", "Move Right");
            case GameAction.Sprint: return GameLocalization.T("Chạy nhanh", "Sprint");
            case GameAction.Jump: return GameLocalization.T("Nhảy", "Jump");
            case GameAction.Fire: return GameLocalization.T("Bắn", "Fire");
            case GameAction.Aim: return GameLocalization.T("Ngắm Zoom", "Aim Zoom");
            case GameAction.Reload: return GameLocalization.T("Nạp đạn", "Reload");
            case GameAction.BuyMenu: return GameLocalization.T("Mở cửa hàng", "Buy Menu");
            case GameAction.Scoreboard: return GameLocalization.T("Bảng điểm", "Scoreboard");
            case GameAction.Chat: return GameLocalization.T("Mở khung chat", "Open Chat");
            case GameAction.ControlsHint: return GameLocalization.T("Hiện hướng dẫn", "Toggle Controls Hint");
            default: return action.ToString();
        }
    }

    public static string FormatKeyCode(KeyCode k)
    {
        switch (k)
        {
            case KeyCode.Mouse0: return "LMB";
            case KeyCode.Mouse1: return "RMB";
            case KeyCode.Mouse2: return "MMB";
            case KeyCode.LeftShift: return "L-Shift";
            case KeyCode.RightShift: return "R-Shift";
            case KeyCode.LeftControl: return "L-Ctrl";
            case KeyCode.RightControl: return "R-Ctrl";
            case KeyCode.LeftAlt: return "L-Alt";
            case KeyCode.RightAlt: return "R-Alt";
            case KeyCode.Space: return "Space";
            case KeyCode.Return: return "Enter";
            case KeyCode.BackQuote: return "~";
            default:
                string raw = k.ToString();
                if (raw.StartsWith("Alpha", StringComparison.Ordinal) && raw.Length == 6)
                    return raw.Substring(5);
                return raw;
        }
    }

    // ==================== PERSISTENCE & VALID KEYS ====================

    private void LoadBindings()
    {
        Array values = Enum.GetValues(typeof(GameAction));
        for (int i = 0; i < values.Length; i++)
        {
            var act = (GameAction)values.GetValue(i);
            _bindings[act] = GetDefaultKey(act);
        }

        string raw = PlayerPrefs.GetString(PrefsKey, string.Empty);
        if (string.IsNullOrWhiteSpace(raw))
            return;

        try
        {
            var dto = JsonUtility.FromJson<KeyBindSaveDto>(raw);
            if (dto == null || dto.entries == null)
                return;

            for (int i = 0; i < dto.entries.Count; i++)
            {
                KeyBindEntryDto item = dto.entries[i];
                if (!Enum.IsDefined(typeof(GameAction), item.action))
                    continue;
                if (!Enum.IsDefined(typeof(KeyCode), item.keyCode))
                    continue;

                KeyCode loadedKey = (KeyCode)item.keyCode;
                if (loadedKey != KeyCode.None && loadedKey != KeyCode.Escape)
                    _bindings[(GameAction)item.action] = loadedKey;
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[KeyBindManager] Lỗi nạp KeyBindings: {ex.Message}");
        }
    }

    private void SaveBindings()
    {
        var dto = new KeyBindSaveDto();
        foreach (var kvp in _bindings)
        {
            dto.entries.Add(new KeyBindEntryDto
            {
                action = (int)kvp.Key,
                keyCode = (int)kvp.Value
            });
        }

        PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(dto));
        PlayerPrefs.Save();
    }

    private void BuildBindableKeyList()
    {
        _bindableKeys.Clear();
        Array all = Enum.GetValues(typeof(KeyCode));
        for (int i = 0; i < all.Length; i++)
        {
            KeyCode k = (KeyCode)all.GetValue(i);
            if (k == KeyCode.None || k == KeyCode.Escape)
                continue;
            if ((int)k >= (int)KeyCode.JoystickButton0)
                continue;
            _bindableKeys.Add(k);
        }
    }
}
