using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Nakama;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class MainMenuUI : MonoBehaviour
{
    [Header("--- UI References ---")]
    [Tooltip("Kéo object Text hiển thị tên người chơi vào đây")]
    public TextMeshProUGUI usernameText;

    [Header("--- MATCHMAKING OVERLAY ---")]
    public GameObject matchmakingPanel;
    public TextMeshProUGUI matchmakingStatusText;
    public TextMeshProUGUI matchmakingTimerText;
    public TextMeshProUGUI matchmakingPlayersText;
    public Button cancelMatchmakingButton;
    public Button soloTestButton;

    [Header("--- LEADERBOARD OVERLAY ---")]
    public LeaderboardPanelController leaderboardPanelController;

    [Header("--- SETTINGS OVERLAY ---")]
    public SettingsMenuController settingsMenuController;

    [Header("--- MATCHMAKING LIMITS ---")]
    [Tooltip("Giới hạn thời gian chờ ghép trận tối đa (giây) trước khi tự hủy để tránh treo phòng.")]
    public float matchmakingTimeoutSeconds = 45f;
    [Tooltip("Thời gian chờ tối thiểu giữa 2 lần bấm tìm trận liên tiếp (giây).")]
    public float retryCooldownSeconds = 3f;

    public enum MatchModeOption
    {
        Mode1v1 = 0,
        Mode2v2 = 1,
        ModePvE = 2
    }

    private const string PrefSelectedModeKey = "HarvestLeague_SelectedMode";

    private readonly List<Button> _menuActionButtons = new List<Button>();
    private NakamaManager _subscribedNakama;
    private bool _isMatchmaking;
    private bool _isLoadingMatch;
    private bool _isCancelling;
    private float _searchElapsedSeconds;
    private float _nextAllowedRetryTime;
    private MatchModeOption _selectedMode = MatchModeOption.Mode1v1;
    private string _activeQueueMode = "1v1";
    private int _targetMinPlayers = 2;
    private int _targetMaxPlayers = 2;
    private int _lastDisplayedSecond = -1;

    private Button _mode1v1Button;
    private Button _mode2v2Button;
    private Button _modePveButton;
    private Image _mode1v1Bg;
    private Image _mode2v2Bg;
    private Image _modePveBg;
    private TMP_Text _mode1v1Label;
    private TMP_Text _mode2v2Label;
    private TMP_Text _modePveLabel;
    private TMP_Text _modeSummaryText;
    private TMP_Text _playMatchButtonLabel;
    private static Sprite _runtimePillSprite;

    public MatchModeOption SelectedMode => _selectedMode;

    void Start()
    {
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;

        // 1. Kiểm tra bảo mật: Nếu chưa đăng nhập thì đá về Login
        if (AuthManager.Instance == null || !AuthManager.Instance.IsLoggedIn)
        {
            Debug.LogWarning("Chưa đăng nhập! Chuyển về màn hình Login.");

            if (Application.CanStreamedLevelBeLoaded("LoginUI"))
            {
                SceneManager.LoadScene("LoginUI");
            }
            else
            {
                Debug.LogError("LỖI: Scene 'LoginUI' chưa được thêm vào Build Settings!");
            }
            return;
        }

        // 2. Hiển thị tên người chơi
        if (usernameText != null)
        {
            string nameToDisplay = AuthManager.Instance.PlayerDisplayName;

            if (string.IsNullOrEmpty(nameToDisplay) && !string.IsNullOrEmpty(AuthManager.Instance.PlayFabId))
            {
                string shortId = AuthManager.Instance.PlayFabId.Length > 5
                    ? AuthManager.Instance.PlayFabId.Substring(0, 5)
                    : AuthManager.Instance.PlayFabId;
                nameToDisplay = "Player_" + shortId;
            }
            else if (string.IsNullOrEmpty(nameToDisplay))
            {
                nameToDisplay = "Guest";
            }

            _cachedMenuGreetingName = nameToDisplay;
            usernameText.text = GameLocalization.T("Chào, ", "Welcome, ") + nameToDisplay;
        }

        BuildLeagueBrand();
        LoadSavedModePreference();
        BuildModeSelectorUI();
        GameSettingsManager.EnsureInstance().OnSettingsChanged += RefreshMenuLanguage;
        RefreshMenuLanguage();

        // 3. Khởi tạo Matchmaking Overlay
        CacheBackgroundMenuButtons();

        if (cancelMatchmakingButton != null)
        {
            cancelMatchmakingButton.onClick.RemoveListener(OnCancelMatchmakingClicked);
            cancelMatchmakingButton.onClick.AddListener(OnCancelMatchmakingClicked);
        }

        if (soloTestButton != null)
        {
            soloTestButton.onClick.RemoveListener(OnSoloTestClicked);
            soloTestButton.onClick.AddListener(OnSoloTestClicked);
        }

        if (matchmakingPanel != null)
            matchmakingPanel.SetActive(false);

        if (leaderboardPanelController != null)
            leaderboardPanelController.Close();

        if (settingsMenuController != null)
            settingsMenuController.ClosePanel();
    }

    void Update()
    {
        if (_isMatchmaking && !_isLoadingMatch)
        {
            _searchElapsedSeconds += Time.unscaledDeltaTime;
            int totalSec = Mathf.FloorToInt(_searchElapsedSeconds);
            if (totalSec != _lastDisplayedSecond)
            {
                _lastDisplayedSecond = totalSec;
                UpdateTimerLabel(totalSec);
            }

            if (_targetMinPlayers >= 2 && matchmakingTimeoutSeconds > 0f && _searchElapsedSeconds >= matchmakingTimeoutSeconds)
            {
                _ = HandleMatchmakingTimeoutAsync();
            }
        }
    }

    void OnDestroy()
    {
        if (GameSettingsManager.Instance != null)
            GameSettingsManager.Instance.OnSettingsChanged -= RefreshMenuLanguage;
        UnsubscribeNakamaEvents();
    }

    // ==================== CHỌN CHẾ ĐỘ CHƠI (1v1 / 2v2 / PvE) ====================
    public void SelectMode1v1() => SelectMode(MatchModeOption.Mode1v1);
    public void SelectMode2v2() => SelectMode(MatchModeOption.Mode2v2);
    public void SelectModePvE() => SelectMode(MatchModeOption.ModePvE);

    /// <summary>Chọn chế độ chơi trên MainMenu (1v1, 2v2 hoặc PvE), lưu vào PlayerPrefs và cập nhật giao diện thanh chế độ.</summary>
    public void SelectMode(MatchModeOption mode)
    {
        if (_isMatchmaking || _isLoadingMatch || _isCancelling)
            return;

        _selectedMode = mode;
        PlayerPrefs.SetInt(PrefSelectedModeKey, (int)mode);
        PlayerPrefs.Save();
        RefreshModeSelectorVisuals();
    }

    private void LoadSavedModePreference()
    {
        int saved = PlayerPrefs.GetInt(PrefSelectedModeKey, (int)MatchModeOption.Mode1v1);
        if (saved >= 0 && saved <= (int)MatchModeOption.ModePvE)
            _selectedMode = (MatchModeOption)saved;
        else
            _selectedMode = MatchModeOption.Mode1v1;
    }

    /// <summary>Khởi tạo thanh chọn chế độ Warm Sunset Glass (1v1 | 2v2 | PvE) ngay phía trên nút Play Match lúc runtime.</summary>
    private void BuildModeSelectorUI()
    {
        Transform menuContainer = FindMenuContainer();
        if (menuContainer == null)
            return;

        // Điều chỉnh khoảng cách dọc gọn gàng để chèn thanh chọn chế độ ngay phía trên nút PLAY MATCH
        SetChildY(menuContainer, "TitleText", 312f);
        SetChildY(menuContainer, "PlayerBadge", 240f);
        SetChildY(menuContainer, "PlayMatchButton", 58f);
        SetChildY(menuContainer, "TestSceneButton", -12f);
        SetChildY(menuContainer, "LeaderboardButton", -78f);
        SetChildY(menuContainer, "SettingsButton", -144f);
        SetChildY(menuContainer, "LogOutButton", -208f);
        SetChildY(menuContainer, "ExitButton", -270f);

        Transform playBtnTr = menuContainer.Find("PlayMatchButton");
        if (playBtnTr != null)
            _playMatchButtonLabel = playBtnTr.GetComponentInChildren<TMP_Text>(true);

        Transform existing = menuContainer.Find("ModeSelectorGroup");
        if (existing != null)
            Destroy(existing.gameObject);

        TMP_FontAsset menuFont = usernameText != null ? usernameText.font : null;
        if (menuFont == null && _playMatchButtonLabel != null)
            menuFont = _playMatchButtonLabel.font;

        Sprite pillSprite = GetRuntimePillSprite();

        var groupGo = new GameObject("ModeSelectorGroup", typeof(RectTransform));
        groupGo.transform.SetParent(menuContainer, false);
        var groupRt = groupGo.GetComponent<RectTransform>();
        groupRt.anchorMin = new Vector2(0.5f, 0.5f);
        groupRt.anchorMax = new Vector2(0.5f, 0.5f);
        groupRt.pivot = new Vector2(0.5f, 0.5f);
        groupRt.anchoredPosition = new Vector2(0f, 152f);
        groupRt.sizeDelta = new Vector2(480f, 82f);

        // Nền glass mờ bao quanh 3 tab chế độ
        var barBgGo = new GameObject("SelectorGlassBar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        barBgGo.transform.SetParent(groupRt, false);
        var barBgRt = barBgGo.GetComponent<RectTransform>();
        barBgRt.anchorMin = new Vector2(0.5f, 1f);
        barBgRt.anchorMax = new Vector2(0.5f, 1f);
        barBgRt.pivot = new Vector2(0.5f, 1f);
        barBgRt.anchoredPosition = Vector2.zero;
        barBgRt.sizeDelta = new Vector2(480f, 50f);
        var barBgImg = barBgGo.GetComponent<Image>();
        barBgImg.sprite = pillSprite;
        barBgImg.type = Image.Type.Sliced;
        barBgImg.color = new Color(0.07f, 0.04f, 0.03f, 0.52f);
        barBgImg.raycastTarget = false;

        _mode1v1Button = CreateModePill(barBgRt, "Mode1v1Pill", "1v1", -156f, pillSprite, menuFont, out _mode1v1Bg, out _mode1v1Label);
        _mode2v2Button = CreateModePill(barBgRt, "Mode2v2Pill", "2v2", 0f, pillSprite, menuFont, out _mode2v2Bg, out _mode2v2Label);
        _modePveButton = CreateModePill(barBgRt, "ModePvEPill", "PvE", 156f, pillSprite, menuFont, out _modePveBg, out _modePveLabel);

        _mode1v1Button.onClick.AddListener(SelectMode1v1);
        _mode2v2Button.onClick.AddListener(SelectMode2v2);
        _modePveButton.onClick.AddListener(SelectModePvE);

        // Dòng mô tả chế độ đang chọn ngay bên dưới 3 nút
        _modeSummaryText = UITheme.CreateRuntimeLabel(
            groupRt,
            "ModeSummaryText",
            new Vector2(0.5f, 0f),
            new Vector2(0f, 12f),
            new Vector2(520f, 24f),
            15f,
            UITheme.TextCream,
            menuFont,
            FontStyles.Normal);
        _modeSummaryText.richText = true;

        RefreshModeSelectorVisuals();
    }

    private static Button CreateModePill(
        RectTransform parent,
        string name,
        string label,
        float posX,
        Sprite sprite,
        TMP_FontAsset font,
        out Image bgImg,
        out TMP_Text labelTmp)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = new Vector2(posX, 0f);
        rt.sizeDelta = new Vector2(148f, 40f);

        bgImg = go.GetComponent<Image>();
        bgImg.sprite = sprite;
        bgImg.type = Image.Type.Sliced;
        bgImg.color = new Color(1f, 1f, 1f, 0.14f);

        var btn = go.GetComponent<Button>();
        btn.targetGraphic = bgImg;
        var colors = btn.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1f, 0.96f, 0.92f, 1f);
        colors.pressedColor = new Color(0.88f, 0.80f, 0.76f, 1f);
        colors.disabledColor = new Color(0.75f, 0.75f, 0.75f, 0.5f);
        btn.colors = colors;

        var lblGo = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        lblGo.transform.SetParent(rt, false);
        var lblRt = lblGo.GetComponent<RectTransform>();
        lblRt.anchorMin = Vector2.zero;
        lblRt.anchorMax = Vector2.one;
        lblRt.offsetMin = Vector2.zero;
        lblRt.offsetMax = Vector2.zero;

        labelTmp = lblGo.GetComponent<TextMeshProUGUI>();
        if (font != null) labelTmp.font = font;
        labelTmp.text = label;
        labelTmp.fontSize = 18f;
        labelTmp.fontStyle = FontStyles.Bold;
        labelTmp.alignment = TextAlignmentOptions.Center;
        labelTmp.color = Color.white;
        labelTmp.raycastTarget = false;

        return btn;
    }

    private void RefreshModeSelectorVisuals()
    {
        Color activeBg = new Color(0.965f, 0.580f, 0.463f, 0.95f);
        Color inactiveBg = new Color(1f, 1f, 1f, 0.10f);
        Color activeTxt = new Color(0.11f, 0.06f, 0.05f, 1f);
        Color inactiveTxt = new Color(1f, 0.95f, 0.90f, 0.88f);

        ApplyPillVisual(_mode1v1Bg, _mode1v1Label, _selectedMode == MatchModeOption.Mode1v1, activeBg, inactiveBg, activeTxt, inactiveTxt);
        ApplyPillVisual(_mode2v2Bg, _mode2v2Label, _selectedMode == MatchModeOption.Mode2v2, activeBg, inactiveBg, activeTxt, inactiveTxt);
        ApplyPillVisual(_modePveBg, _modePveLabel, _selectedMode == MatchModeOption.ModePvE, activeBg, inactiveBg, activeTxt, inactiveTxt);

        if (_modeSummaryText != null)
        {
            switch (_selectedMode)
            {
                case MatchModeOption.Mode2v2:
                    _modeSummaryText.text = GameLocalization.T(
                        "<color=#F69476><b>2v2 ĐẤU ĐỘI</b></color> · 4 người chơi · Đất Đỏ vs Kênh Xanh (FT5)",
                        "<color=#F69476><b>2v2 TEAM</b></color> · 4 Players · Red Soil vs Blue Canal (FT5)");
                    break;
                case MatchModeOption.ModePvE:
                    _modeSummaryText.text = GameLocalization.T(
                        "<color=#61D2C6><b>PvE PHÒNG TẬP</b></color> · Đấu Bot AI · Luyện ngắm & thử vũ khí",
                        "<color=#61D2C6><b>PvE TRAINING</b></color> · AI Bots · Aim & Weapon Practice");
                    break;
                default:
                    _modeSummaryText.text = GameLocalization.T(
                        "<color=#FFC85A><b>1v1 ĐẤU ĐƠN</b></color> · 2 người chơi · Thắng 5 vòng (Map ngẫu nhiên)",
                        "<color=#FFC85A><b>1v1 DUEL</b></color> · 2 Players · First to 5 Rounds (Random Map)");
                    break;
            }
        }

        if (_playMatchButtonLabel != null)
        {
            switch (_selectedMode)
            {
                case MatchModeOption.Mode2v2:
                    _playMatchButtonLabel.text = GameLocalization.T("CHƠI ĐẤU ĐỘI 2V2", "PLAY 2V2 MATCH");
                    break;
                case MatchModeOption.ModePvE:
                    _playMatchButtonLabel.text = GameLocalization.T("VÀO PHÒNG TẬP PvE", "PLAY PvE TRAINING");
                    break;
                default:
                    _playMatchButtonLabel.text = GameLocalization.T("CHƠI ĐẤU ĐƠN 1V1", "PLAY 1V1 MATCH");
                    break;
            }
        }
    }

    private string _cachedMenuGreetingName = "Player";
    private TMP_Text _leagueBrandMenuLabel;

    private void RefreshMenuLanguage()
    {
        if (usernameText != null)
            usernameText.text = GameLocalization.T("Chào, ", "Welcome, ") + _cachedMenuGreetingName;

        if (_leagueBrandMenuLabel != null)
            _leagueBrandMenuLabel.text = $"<b>{UITheme.LeagueName}</b> · {UITheme.Tagline}\n<size=85%>{UITheme.IntroMenuTeams} {UITheme.IntroMenuGear}</size>";

        RefreshModeSelectorVisuals();

        SetMenuButtonText("LeaderboardButton", GameLocalization.T("BẢNG XẾP HẠNG", "LEADERBOARD"));
        SetMenuButtonText("SettingsButton", GameLocalization.T("CÀI ĐẶT", "SETTINGS"));
        SetMenuButtonText("LogOutButton", GameLocalization.T("ĐĂNG XUẤT", "LOG OUT"));
        SetMenuButtonText("ExitButton", GameLocalization.T("THOÁT", "EXIT"));
    }

    private void SetMenuButtonText(string buttonObjName, string label)
    {
        GameObject go = GameObject.Find(buttonObjName);
        if (go == null) return;
        TMP_Text tmp = go.GetComponentInChildren<TMP_Text>(true);
        if (tmp != null) tmp.text = label;
    }

    private static void ApplyPillVisual(Image bg, TMP_Text lbl, bool selected, Color activeBg, Color inactiveBg, Color activeTxt, Color inactiveTxt)
    {
        if (bg != null) bg.color = selected ? activeBg : inactiveBg;
        if (lbl != null) lbl.color = selected ? activeTxt : inactiveTxt;
    }

    private Transform FindMenuContainer()
    {
        Canvas canvas = usernameText != null ? usernameText.GetComponentInParent<Canvas>() : FindFirstObjectByType<Canvas>();
        if (canvas == null) return null;
        canvas = canvas.rootCanvas;
        Transform mc = canvas.transform.Find("MenuContainer");
        return mc != null ? mc : canvas.transform;
    }

    private static void SetChildY(Transform parent, string childName, float newY)
    {
        Transform tr = parent.Find(childName);
        if (tr == null) return;
        if (tr is RectTransform rt)
        {
            Vector2 p = rt.anchoredPosition;
            p.y = newY;
            rt.anchoredPosition = p;
        }
    }

    private static Sprite GetRuntimePillSprite()
    {
        if (_runtimePillSprite != null) return _runtimePillSprite;
        const int sz = 32;
        const int r = 12;
        var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        var pixels = new Color32[sz * sz];
        for (int y = 0; y < sz; y++)
        {
            for (int x = 0; x < sz; x++)
            {
                float dx = x < r ? (r - x) : (x >= sz - r ? (x - (sz - r - 1)) : 0f);
                float dy = y < r ? (r - y) : (y >= sz - r ? (y - (sz - r - 1)) : 0f);
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(r - dist + 0.5f);
                pixels[y * sz + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply();
        _runtimePillSprite = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(r, r, r, r));
        return _runtimePillSprite;
    }

    // ==================== NÚT CHƠI GAME ====================
    /// <summary>Xử lý bấm nút Play Match: vào thẳng TestPlace nếu chọn PvE, hoặc bắt đầu ghép trận Nakama 1v1 (2P) / 2v2 (4P).</summary>
    public void OnPlayMatchClicked()
    {
        if (_isMatchmaking || _isLoadingMatch || _isCancelling)
            return;

        if (_selectedMode == MatchModeOption.ModePvE)
        {
            OnPlayGameClicked();
            return;
        }

        if (Time.realtimeSinceStartup < _nextAllowedRetryTime)
        {
            int waitSec = Mathf.CeilToInt(_nextAllowedRetryTime - Time.realtimeSinceStartup);
            Debug.LogWarning($"[MainMenuUI] Vui lòng đợi {waitSec}s trước khi tìm trận lại.");
            return;
        }

        if (!Application.CanStreamedLevelBeLoaded("Map1") && !Application.CanStreamedLevelBeLoaded("Map_DesertArena"))
        {
            Debug.LogError("LỖI: Chưa có Scene PvP ('Map1' hoặc 'Map_DesertArena') trong Build Settings!");
            return;
        }

        if (matchmakingPanel == null)
        {
            Debug.LogWarning("[MainMenuUI] matchmakingPanel chưa được gán trong MainMenuUI.unity! Hãy chạy menu Tools/UI/Apply MainMenuUI Theme Only.");
        }

        if (_selectedMode == MatchModeOption.Mode2v2)
        {
            _ = StartMatchmakingAsync("2v2", 4, 4);
        }
        else
        {
            _ = StartMatchmakingAsync("1v1", 2, 2);
        }
    }

    /// <summary>Chuyển vào phòng tập PvE (Scene TestPlace) với Bot AI.</summary>
    public void OnPlayGameClicked()
    {
        if (_isMatchmaking || _isLoadingMatch)
            return;

        if (Application.CanStreamedLevelBeLoaded("TestPlace"))
        {
            SceneManager.LoadScene("TestPlace");
        }
        else
        {
            Debug.LogError("LỖI: Scene 'TestPlace' chưa được thêm vào Build Settings!");
        }
    }

    /// <summary>Mở bảng xếp hạng (LeaderboardPanelController) truy vấn Top 20 MMR 1v1/2v2 từ GameBackend.</summary>
    public void OnLeaderboardClicked()
    {
        if (_isMatchmaking || _isLoadingMatch || _isCancelling)
            return;

        if (leaderboardPanelController == null)
            leaderboardPanelController = FindFirstObjectByType<LeaderboardPanelController>(FindObjectsInactive.Include);

        if (leaderboardPanelController != null)
            leaderboardPanelController.Open();
        else
            Debug.LogWarning("[MainMenuUI] leaderboardPanelController chưa được gán trong MainMenuUI.unity! Hãy chạy menu Tools/UI/Apply MainMenuUI Theme Only.");
    }

    public void OnSettingsClicked()
    {
        if (_isMatchmaking || _isLoadingMatch || _isCancelling)
            return;

        if (settingsMenuController == null)
            settingsMenuController = FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);

        if (settingsMenuController != null)
            settingsMenuController.OpenPanel();
        else
            Debug.LogWarning("[MainMenuUI] settingsMenuController chưa được gán trong MainMenuUI.unity! Hãy chạy menu Tools/UI/Apply MainMenuUI Theme Only.");
    }

    // ==================== MATCHMAKING OVERLAY LOGIC ====================
    public void OnCancelMatchmakingClicked()
    {
        if (_isLoadingMatch || _isCancelling)
            return;

        _ = CancelMatchmakingAsync();
    }

    public void OnSoloTestClicked()
    {
        if (_isLoadingMatch || _isCancelling)
            return;

        if (!Application.CanStreamedLevelBeLoaded("Map1") && !Application.CanStreamedLevelBeLoaded("Map_DesertArena"))
        {
            Debug.LogError("LỖI: Chưa có Scene PvP ('Map1' hoặc 'Map_DesertArena') trong Build Settings!");
            return;
        }

        _ = SwitchToSoloTestAsync();
    }

    private async Task SwitchToSoloTestAsync()
    {
        _isCancelling = true;
        SetPopupButtonsInteractable(false);
        SetStatusText("Đang chuyển sang chơi thử 1 người...");

        try
        {
            UnsubscribeNakamaEvents();
            if (NakamaManager.Instance != null && NakamaManager.Instance.IsInMatch)
            {
                await NakamaManager.Instance.LeaveMatchAsync();
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[MainMenuUI] Lỗi rời phòng chờ khi chuyển sang Solo Test: {ex.Message}");
        }
        finally
        {
            _isCancelling = false;
            _isMatchmaking = false;
        }

        await StartMatchmakingAsync(_activeQueueMode, 1, _targetMaxPlayers);
    }

    private Task StartMatchmakingAsync(int minPlayers)
    {
        string mode = _selectedMode == MatchModeOption.Mode2v2 ? "2v2" : "1v1";
        int maxP = _selectedMode == MatchModeOption.Mode2v2 ? 4 : 2;
        return StartMatchmakingAsync(mode, minPlayers, maxP);
    }

    /// <summary>Bắt đầu luồng tìm trận Nakama theo mode (1v1/2v2) và min/maxPlayers: đảm bảo WebSocket đã kết nối, gọi RPC và hiện MatchmakingPanel.</summary>
    private async Task StartMatchmakingAsync(string queueMode, int minPlayers, int maxPlayers)
    {
        _activeQueueMode = string.IsNullOrWhiteSpace(queueMode) ? "1v1" : queueMode.Trim();
        _targetMaxPlayers = Mathf.Clamp(maxPlayers > 0 ? maxPlayers : (string.Equals(_activeQueueMode, "2v2", StringComparison.OrdinalIgnoreCase) ? 4 : 2), 2, 16);
        _targetMinPlayers = Mathf.Clamp(minPlayers, 1, _targetMaxPlayers);
        _isMatchmaking = true;
        _isLoadingMatch = false;
        _searchElapsedSeconds = 0f;
        _lastDisplayedSecond = -1;

        string modeLabel = UITheme.ModeDisplayName(_activeQueueMode);
        ShowMatchmakingPanel(true);
        SetMenuButtonsInteractable(false);
        SetPopupButtonsInteractable(true);
        UpdateTimerLabel(0);
        UpdatePlayersLabel(0, _targetMinPlayers);
        SetStatusText(_targetMinPlayers <= 1
            ? $"Đang tạo phòng chơi thử {modeLabel} (map ngẫu nhiên)..."
            : $"Đang tìm trận {modeLabel} ({_targetMinPlayers} người chơi)...");

        GameAudioManager.EnsureInstance().PlayMatchmakingStart();

        try
        {
            var manager = NakamaManager.EnsureInstance();

            if (!manager.IsConnected)
            {
                if (AuthManager.Instance != null &&
                    AuthManager.Instance.IsLoggedIn &&
                    !string.IsNullOrEmpty(AuthManager.Instance.NakamaToken))
                {
                    SetStatusText("Đang kết nối máy chủ...");
                    bool connected = await manager.ConnectWithBackendTokensAsync(
                        AuthManager.Instance.NakamaToken,
                        AuthManager.Instance.NakamaRefreshToken);

                    if (!_isMatchmaking) return;

                    if (!connected)
                    {
                        SetStatusText(string.IsNullOrWhiteSpace(manager.LastErrorMessage)
                            ? "Cannot connect to Nakama Server."
                            : manager.LastErrorMessage);
                        _isMatchmaking = false;
                        SetPopupButtonsInteractable(true);
                        return;
                    }
                }
                else
                {
                    SetStatusText("Phiên đăng nhập máy chủ trận đã hết. Vui lòng đăng nhập lại.");
                    _isMatchmaking = false;
                    return;
                }
            }

            if (manager.IsInMatch)
            {
                await manager.LeaveMatchAsync();
            }

            if (!_isMatchmaking) return;

            SubscribeNakamaEvents(manager);
            SetStatusText(_targetMinPlayers <= 1
                ? $"Đang vào chơi thử {modeLabel} (Map ngẫu nhiên)..."
                : $"Đang ghép trận {modeLabel} (Map ngẫu nhiên)...");

            IMatch joined = await manager.FindAndJoinMatchAsync(_activeQueueMode, "Random", _targetMinPlayers, _targetMaxPlayers);
            if (!_isMatchmaking) return;

            if (joined == null)
            {
                UnsubscribeNakamaEvents();
                _isMatchmaking = false;
                SetStatusText(string.IsNullOrWhiteSpace(manager.LastErrorMessage)
                    ? "Failed to find or create match."
                    : manager.LastErrorMessage);
                return;
            }

            // Nếu gói OP_STATE_SYNC đầu tiên về ngay lúc JoinMatchAsync, xử lý luôn để không bị trễ
            if (!string.IsNullOrEmpty(manager.LastStateSyncJson))
            {
                ProcessStateSyncJson(manager.LastStateSyncJson);
            }
            else
            {
                UpdatePlayersLabel(1, _targetMinPlayers);
            }
        }
        catch (Exception ex)
        {
            Debug.LogError($"[MainMenuUI] Lỗi Matchmaking: {ex}");
            UnsubscribeNakamaEvents();
            _isMatchmaking = false;
            SetStatusText($"Lỗi tìm trận: {ex.Message}");
        }
    }

    /// <summary>Hủy ghép trận đang chờ: rời phòng Nakama, đóng MatchmakingPanel và bật cooldown 3s tránh spam request.</summary>
    private async Task CancelMatchmakingAsync()
    {
        _isCancelling = true;
        _isMatchmaking = false;
        SetPopupButtonsInteractable(false);
        SetStatusText("Đang huỷ tìm trận...");
        GameAudioManager.EnsureInstance().PlayMatchmakingCancel();

        try
        {
            UnsubscribeNakamaEvents();
            if (NakamaManager.Instance != null && NakamaManager.Instance.IsInMatch)
            {
                await NakamaManager.Instance.LeaveMatchAsync();
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[MainMenuUI] Lỗi LeaveMatchAsync khi Cancel: {ex.Message}");
        }
        finally
        {
            _isCancelling = false;
            _isLoadingMatch = false;
            _nextAllowedRetryTime = Time.realtimeSinceStartup + Mathf.Max(0.5f, retryCooldownSeconds);
            ShowMatchmakingPanel(false);
            SetMenuButtonsInteractable(true);
        }
    }

    /// <summary>Tự động rời phòng chờ nếu quá thời gian giới hạn matchmakingTimeoutSeconds (45s) để tránh treo phòng.</summary>
    private async Task HandleMatchmakingTimeoutAsync()
    {
        if (!_isMatchmaking || _isLoadingMatch || _isCancelling)
            return;

        _isCancelling = true;
        _isMatchmaking = false;
        SetPopupButtonsInteractable(false);
        SetStatusText($"Không tìm thấy đối thủ sau {Mathf.RoundToInt(matchmakingTimeoutSeconds)}s. Đang rời phòng chờ...");

        try
        {
            UnsubscribeNakamaEvents();
            if (NakamaManager.Instance != null && NakamaManager.Instance.IsInMatch)
            {
                await NakamaManager.Instance.LeaveMatchAsync();
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[MainMenuUI] Lỗi LeaveMatchAsync khi Timeout: {ex.Message}");
        }
        finally
        {
            _isCancelling = false;
            _nextAllowedRetryTime = Time.realtimeSinceStartup + Mathf.Max(0.5f, retryCooldownSeconds);
            SetStatusText($"Hết {Mathf.RoundToInt(matchmakingTimeoutSeconds)}s chờ. Bấm Huỷ hoặc Chơi thử.");
            SetPopupButtonsInteractable(true);
            if (matchmakingPanel == null)
                SetMenuButtonsInteractable(true);
        }
    }

    private void SubscribeNakamaEvents(NakamaManager manager)
    {
        if (manager == null || _subscribedNakama == manager)
            return;

        UnsubscribeNakamaEvents();
        _subscribedNakama = manager;
        _subscribedNakama.OnMatchStateReceived += HandleNakamaMatchState;
        _subscribedNakama.OnSocketClosed += HandleNakamaSocketClosed;
        _subscribedNakama.OnError += HandleNakamaError;
    }

    private void UnsubscribeNakamaEvents()
    {
        if (_subscribedNakama == null)
            return;

        _subscribedNakama.OnMatchStateReceived -= HandleNakamaMatchState;
        _subscribedNakama.OnSocketClosed -= HandleNakamaSocketClosed;
        _subscribedNakama.OnError -= HandleNakamaError;
        _subscribedNakama = null;
    }

    private void HandleNakamaMatchState(IMatchState matchState)
    {
        if (!_isMatchmaking || _isLoadingMatch || matchState == null)
            return;

        if (matchState.OpCode != NakamaManager.OP_STATE_SYNC ||
            matchState.State == null ||
            matchState.State.Length == 0)
            return;

        string json = Encoding.UTF8.GetString(matchState.State);
        ProcessStateSyncJson(json);
    }

    private void HandleNakamaSocketClosed(string reason)
    {
        if (!_isMatchmaking) return;
        UnsubscribeNakamaEvents();
        _isMatchmaking = false;
        _isLoadingMatch = false;
        SetStatusText(string.IsNullOrWhiteSpace(reason) ? "Mất kết nối máy chủ." : $"Mất kết nối: {reason}");
        SetPopupButtonsInteractable(true);
    }

    private void HandleNakamaError(string errorMessage)
    {
        if (!_isMatchmaking) return;
        SetStatusText(string.IsNullOrWhiteSpace(errorMessage) ? "Máy chủ báo lỗi." : errorMessage);
    }

    // [Vòng 4 — T12] Dòng giới thiệu Harvest League ở đáy menu chính (nội dung ChatGPT T8).
    private void BuildLeagueBrand()
    {
        Canvas canvas = usernameText != null ? usernameText.GetComponentInParent<Canvas>() : FindFirstObjectByType<Canvas>();
        if (canvas == null) return;
        canvas = canvas.rootCanvas;
        if (canvas.transform.Find("LeagueBrand_Menu") != null) return;

        var label = UITheme.CreateRuntimeLabel(canvas.transform, "LeagueBrand_Menu", new Vector2(0.5f, 0f),
            new Vector2(0f, 46f), new Vector2(1200f, 64f), 17f, new Color(1f, 0.953f, 0.859f, 0.8f),
            usernameText != null ? usernameText.font : null);
        label.richText = true;
        _leagueBrandMenuLabel = label;
        label.text = $"<b>{UITheme.LeagueName}</b> · {UITheme.Tagline}\n<size=85%>{UITheme.IntroMenuTeams} {UITheme.IntroMenuGear}</size>";
        label.transform.SetAsFirstSibling(); // nằm dưới overlay ghép trận/bảng xếp hạng
    }

    /// <summary>Thẻ map: tên + mô tả + mẹo, hiện trong lúc tìm trận / tải map.</summary>
    private static string BuildMapCard(string sceneName, string headline)
    {
        string desc = UITheme.MapDescription(sceneName);
        string tip = UITheme.MapTip(sceneName);
        string tipPrefix = GameLocalization.T("Mẹo:", "Tip:");
        var sb = new StringBuilder(headline);
        if (!string.IsNullOrEmpty(desc)) sb.Append("\n<size=72%>").Append(desc).Append("</size>");
        if (!string.IsNullOrEmpty(tip)) sb.Append("\n<size=72%><color=#FFC85A>").Append(tipPrefix).Append("</color> ").Append(tip).Append("</size>");
        return sb.ToString();
    }

    /// <summary>Phân tích gói OP_STATE_SYNC trong lúc chờ ghép trận: cập nhật sĩ số (x/2 hoặc x/4) và tự tải Scene bản đồ khi trận bắt đầu.</summary>
    private void ProcessStateSyncJson(string json)
    {
        if (!_isMatchmaking || _isLoadingMatch || string.IsNullOrWhiteSpace(json))
            return;

        var sync = JsonUtility.FromJson<MatchmakingStateSyncDto>(json);
        if (sync == null)
            return;

        int minReq = sync.minPlayers > 0 ? sync.minPlayers : _targetMinPlayers;
        int onlineCount = 0;
        if (sync.players != null)
        {
            for (int i = 0; i < sync.players.Length; i++)
            {
                if (sync.players[i] != null && sync.players[i].isOnline)
                    onlineCount++;
            }
        }
        if (onlineCount <= 0)
            onlineCount = 1;

        UpdatePlayersLabel(onlineCount, minReq);

        string resolvedMap = ResolvePlayableMapScene(sync.mapName);
        string modeLabel = UITheme.ModeDisplayName(!string.IsNullOrWhiteSpace(sync.gameMode) ? sync.gameMode : _activeQueueMode);

        if (string.Equals(sync.phase, "BuyPhase", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(sync.phase, "RoundEnd", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(sync.phase, "Countdown", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(sync.phase, "InProgress", StringComparison.OrdinalIgnoreCase))
        {
            _isLoadingMatch = true;
            _isMatchmaking = false;
            SetPopupButtonsInteractable(false);
            SetStatusText(BuildMapCard(resolvedMap, $"ĐÃ TÌM THẤY TRẬN {modeLabel.ToUpperInvariant()}! Đang tải {FormatMapDisplayName(resolvedMap)}..."));
            UnsubscribeNakamaEvents();
            GameAudioManager.EnsureInstance().PlayMatchFound();
            StartCoroutine(LoadMatchAfterSoundRoutine(resolvedMap));
        }
        else
        {
            SetStatusText(BuildMapCard(resolvedMap, $"Đang ghép {modeLabel} · {FormatMapDisplayName(resolvedMap)}"));
        }
    }

    private IEnumerator LoadMatchAfterSoundRoutine(string sceneName)
    {
        // [T12] Giữ thẻ map lâu hơn chút để kịp đọc mẹo (trận vẫn đang ở buy phase)
        yield return new WaitForSecondsRealtime(1.2f);
        SceneManager.LoadScene(sceneName);
    }

    private static string ResolvePlayableMapScene(string serverMapName)
    {
        string candidate = !string.IsNullOrWhiteSpace(serverMapName)
            ? serverMapName.Trim()
            : (NakamaManager.Instance != null ? NakamaManager.Instance.CurrentMatchMapName : string.Empty);

        if (!string.IsNullOrWhiteSpace(candidate) && Application.CanStreamedLevelBeLoaded(candidate))
            return candidate;

        if (Application.CanStreamedLevelBeLoaded("Map1"))
            return "Map1";
        if (Application.CanStreamedLevelBeLoaded("Map_DesertArena"))
            return "Map_DesertArena";

        return "Map1";
    }

    private static string FormatMapDisplayName(string sceneName)
    {
        // [T6] Tên map theo Harvest League (UITheme)
        return UITheme.MapDisplayName(string.IsNullOrWhiteSpace(sceneName) ? "Map1" : sceneName);
    }

    private void ShowMatchmakingPanel(bool visible)
    {
        if (matchmakingPanel == null) return;
        matchmakingPanel.SetActive(visible);
        if (visible)
            matchmakingPanel.transform.SetAsLastSibling();
    }

    private void CacheBackgroundMenuButtons()
    {
        _menuActionButtons.Clear();
        Button[] allButtons = FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < allButtons.Length; i++)
        {
            Button btn = allButtons[i];
            if (btn == null) continue;
            if (btn == cancelMatchmakingButton || btn == soloTestButton) continue;
            if (matchmakingPanel != null && btn.transform.IsChildOf(matchmakingPanel.transform)) continue;
            if (leaderboardPanelController != null && btn.transform.IsChildOf(leaderboardPanelController.transform)) continue;
            if (settingsMenuController != null && btn.transform.IsChildOf(settingsMenuController.transform)) continue;
            _menuActionButtons.Add(btn);
        }
    }

    private void SetMenuButtonsInteractable(bool interactable)
    {
        if (_menuActionButtons.Count == 0)
            CacheBackgroundMenuButtons();

        for (int i = 0; i < _menuActionButtons.Count; i++)
        {
            if (_menuActionButtons[i] != null)
                _menuActionButtons[i].interactable = interactable;
        }
    }

    private void SetPopupButtonsInteractable(bool interactable)
    {
        if (cancelMatchmakingButton != null)
            cancelMatchmakingButton.interactable = interactable;
        if (soloTestButton != null)
            soloTestButton.interactable = interactable;
    }

    private void SetStatusText(string text)
    {
        if (matchmakingStatusText != null)
        {
            // [T12] Thẻ map nhiều dòng (tên + mô tả + mẹo) cần rich text và tự co chữ
            matchmakingStatusText.richText = true;
            if (!matchmakingStatusText.enableAutoSizing && text != null && text.Contains("\n"))
            {
                matchmakingStatusText.fontSizeMax = matchmakingStatusText.fontSize;
                matchmakingStatusText.fontSizeMin = Mathf.Max(10f, matchmakingStatusText.fontSize * 0.55f);
                matchmakingStatusText.enableAutoSizing = true;
            }
            matchmakingStatusText.text = text;
        }
    }

    private void UpdateTimerLabel(int totalSeconds)
    {
        if (matchmakingTimerText == null) return;
        int sec = Mathf.Max(0, totalSeconds);
        int mm = sec / 60;
        int ss = sec % 60;
        if (_targetMinPlayers >= 2 && matchmakingTimeoutSeconds > 0f)
        {
            int maxSec = Mathf.RoundToInt(matchmakingTimeoutSeconds);
            int maxMm = maxSec / 60;
            int maxSs = maxSec % 60;
            matchmakingTimerText.text = $"{mm:00}:{ss:00} / {maxMm:00}:{maxSs:00}";
        }
        else
        {
            matchmakingTimerText.text = $"{mm:00}:{ss:00}";
        }
    }

    private void UpdatePlayersLabel(int currentCount, int requiredCount)
    {
        if (matchmakingPlayersText != null)
            matchmakingPlayersText.text = GameLocalization.T(
                $"{currentCount} / {requiredCount} người chơi ({_activeQueueMode.ToUpperInvariant()})",
                $"{currentCount} / {requiredCount} players ({_activeQueueMode.ToUpperInvariant()})");
    }

    // ==================== NÚT ĐĂNG XUẤT ====================
    /// <summary>Ngắt WebSocket Nakama, xóa phiên đăng nhập ở AuthManager và quay về màn hình LoginUI.</summary>
    public async void OnLogoutClicked()
    {
        UnsubscribeNakamaEvents();
        _isMatchmaking = false;
        _isLoadingMatch = false;

        if (NakamaManager.Instance != null)
        {
            try
            {
                await NakamaManager.Instance.DisconnectAsync();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MainMenuUI] Lỗi DisconnectAsync khi đăng xuất: {ex.Message}");
            }
        }

        if (AuthManager.Instance != null)
        {
            AuthManager.Instance.Logout();

            if (Application.CanStreamedLevelBeLoaded("LoginUI"))
            {
                SceneManager.LoadScene("LoginUI");
            }
        }
    }

    // ==================== NÚT THOÁT GAME ====================
    public void OnExitClicked()
    {
        Debug.Log("Đang thoát game...");

#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    [Serializable]
    private sealed class MatchmakingPlayerDto
    {
        public string userId;
        public bool isOnline;
    }

    [Serializable]
    private sealed class MatchmakingStateSyncDto
    {
        public string phase;
        public string gameMode;
        public string mapName;
        public int minPlayers;
        public int maxPlayers;
        public MatchmakingPlayerDto[] players;
    }
}
