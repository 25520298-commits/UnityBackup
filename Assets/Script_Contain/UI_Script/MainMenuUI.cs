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

    private readonly List<Button> _menuActionButtons = new List<Button>();
    private NakamaManager _subscribedNakama;
    private bool _isMatchmaking;
    private bool _isLoadingMatch;
    private bool _isCancelling;
    private float _searchElapsedSeconds;
    private float _nextAllowedRetryTime;
    private int _targetMinPlayers = 2;
    private int _lastDisplayedSecond = -1;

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

            usernameText.text = "Chào, " + nameToDisplay;
        }

        BuildLeagueBrand();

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
        UnsubscribeNakamaEvents();
    }

    // ==================== NÚT CHƠI GAME ====================
    public void OnPlayMatchClicked()
    {
        if (_isMatchmaking || _isLoadingMatch || _isCancelling)
            return;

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

        _ = StartMatchmakingAsync(2);
    }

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

        await StartMatchmakingAsync(1);
    }

    private async Task StartMatchmakingAsync(int minPlayers)
    {
        _targetMinPlayers = Mathf.Max(1, minPlayers);
        _isMatchmaking = true;
        _isLoadingMatch = false;
        _searchElapsedSeconds = 0f;
        _lastDisplayedSecond = -1;

        ShowMatchmakingPanel(true);
        SetMenuButtonsInteractable(false);
        SetPopupButtonsInteractable(true);
        UpdateTimerLabel(0);
        UpdatePlayersLabel(0, _targetMinPlayers);
        SetStatusText(_targetMinPlayers <= 1
            ? "Đang tạo trận chơi thử (map ngẫu nhiên)..."
            : "Đang tìm người chơi (map ngẫu nhiên)...");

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
                ? "Joining Solo Test (Random Map)..."
                : "Searching for players (Random Map)...");

            IMatch joined = await manager.FindAndJoinMatchAsync("deathmatch", "Random", _targetMinPlayers);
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
        label.text = $"<b>{UITheme.LeagueName}</b> · {UITheme.Tagline}\n<size=85%>{UITheme.IntroMenuTeams} {UITheme.IntroMenuGear}</size>";
        label.transform.SetAsFirstSibling(); // nằm dưới overlay ghép trận/bảng xếp hạng
    }

    /// <summary>Thẻ map: tên + mô tả + mẹo, hiện trong lúc tìm trận / tải map.</summary>
    private static string BuildMapCard(string sceneName, string headline)
    {
        string desc = UITheme.MapDescription(sceneName);
        string tip = UITheme.MapTip(sceneName);
        var sb = new StringBuilder(headline);
        if (!string.IsNullOrEmpty(desc)) sb.Append("\n<size=72%>").Append(desc).Append("</size>");
        if (!string.IsNullOrEmpty(tip)) sb.Append("\n<size=72%><color=#FFC85A>Mẹo:</color> ").Append(tip).Append("</size>");
        return sb.ToString();
    }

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

        if (string.Equals(sync.phase, "BuyPhase", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(sync.phase, "RoundEnd", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(sync.phase, "Countdown", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(sync.phase, "InProgress", StringComparison.OrdinalIgnoreCase))
        {
            _isLoadingMatch = true;
            _isMatchmaking = false;
            SetPopupButtonsInteractable(false);
            SetStatusText(BuildMapCard(resolvedMap, $"ĐÃ TÌM THẤY TRẬN! Đang tải {FormatMapDisplayName(resolvedMap)}..."));
            UnsubscribeNakamaEvents();
            GameAudioManager.EnsureInstance().PlayMatchFound();
            StartCoroutine(LoadMatchAfterSoundRoutine(resolvedMap));
        }
        else
        {
            SetStatusText(BuildMapCard(resolvedMap, $"Đang tìm người chơi · {FormatMapDisplayName(resolvedMap)}"));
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
            matchmakingPlayersText.text = $"{currentCount} / {requiredCount} người chơi";
    }

    // ==================== NÚT ĐĂNG XUẤT ====================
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
        public string mapName;
        public int minPlayers;
        public int maxPlayers;
        public MatchmakingPlayerDto[] players;
    }
}
