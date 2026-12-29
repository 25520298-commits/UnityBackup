using System;
using System.Collections.Generic;
using GameClient.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Warm Sunset Minimalist Glass PvP Match HUD on Map1.unity:
/// Top-center Match Pill + Reconnect/Menu controls, Top-right Kill Feed,
/// Damage Vignette flash, Respawn / Countdown Banner, Tab Scoreboard & End-Match MMR summary.
/// </summary>
public class MatchHUDController : MonoBehaviour
{
    [Serializable]
    public sealed class ScoreboardRowRefs
    {
        public GameObject root;
        public Image rowBg;
        public TMP_Text nameText;
        public TMP_Text killsText;
        public TMP_Text deathsText;
        public TMP_Text assistsText;
        public TMP_Text scoreText;
        public TMP_Text mmrText;
    }

    [Header("Bridge")]
    [SerializeField] private MatchGameplayBridge bridge;

    [Header("Top-Center Match Pill")]
    [SerializeField] private TMP_Text matchPillText;
    [SerializeField] private GameObject statusContainer;
    [SerializeField] private TMP_Text statusText;
    [SerializeField] private GameObject disconnectButtonsRow;
    [SerializeField] private Button reconnectButton;
    [SerializeField] private Button disconnectMenuButton;

    [Header("Top-Right Kill Feed (5 Slots)")]
    [SerializeField] private CanvasGroup[] killFeedGroups;
    [SerializeField] private TMP_Text[] killFeedTexts;

    [Header("Damage Vignette")]
    [SerializeField] private Image damageVignetteImage;
    [SerializeField] private float vignetteDuration = 0.35f;
    [SerializeField] private float vignetteMaxAlpha = 0.42f;

    [Header("Center Banner")]
    [SerializeField] private GameObject centerBannerPanel;
    [SerializeField] private TMP_Text centerBannerText;

    [Header("Scoreboard & End-Match Modal")]
    [SerializeField] private GameObject scoreboardPanel;
    [SerializeField] private TMP_Text scoreboardTitleText;
    [SerializeField] private TMP_Text scoreboardSubtitleText;
    [SerializeField] private TMP_Text mmrHeaderText;
    [SerializeField] private TMP_Text mmrSyncStatusText;
    [SerializeField] private GameObject endMatchFooter;
    [SerializeField] private Button returnToMenuButton;
    [SerializeField] private ScoreboardRowRefs[] rowSlots;

    private static readonly Color ColTextPrimary = Color.white;
    private static readonly Color ColCoral = new Color(0.965f, 0.580f, 0.463f, 1f);
    private static readonly Color ColRowLocalBg = new Color(0.965f, 0.580f, 0.463f, 0.22f);
    private static readonly Color ColRowRedBg = new Color(0.949f, 0.478f, 0.404f, 0.14f);
    private static readonly Color ColRowBlueBg = new Color(0.380f, 0.824f, 0.776f, 0.14f);
    private static readonly Color ColRowEvenBg = new Color(1f, 1f, 1f, 0.06f);
    private static readonly Color ColRowOddBg = new Color(1f, 1f, 1f, 0.02f);

    private bool _isSubscribed;
    private float _vignetteTimer;
    private float _armorBrokenBannerTimer;
    private float _roundFlashTimer;
    private string _roundFlashMessage = string.Empty;
    private bool _roundFlashAccent;
    private string _lastAnnouncedPhase = string.Empty;
    private int _lastAnnouncedRound = -1;
    private Sprite _runtimeVignetteSprite;
    private GameManager _gameManager;

    private void Awake()
    {
        ResolveBridge();
        EnsureVignetteReady();
        WireButtons();
    }

    private void OnEnable()
    {
        ResolveBridge();
        SubscribeBridgeEvents();
        RefreshAllHUD();
    }

    private void Start()
    {
        ResolveBridge();
        // [T9] Overlay bị hạ gục (thiết kế T7 của Gemini) - gắn lúc chạy, không cần sửa scene
        // Dùng TryGetComponent: trong Editor, GetComponent trả "fake null" nên toán tử ?? không chạy AddComponent.
        TMPro.TMP_FontAsset hudFont = centerBannerText != null ? centerBannerText.font : null;
        if (!TryGetComponent(out DeathOverlayController overlay))
            overlay = gameObject.AddComponent<DeathOverlayController>();
        overlay.Configure(bridge, hudFont);
        // [T11] Số damage / HẠ GỤC xác nhận từ server cạnh tâm ngắm
        if (!TryGetComponent(out HitConfirmFeedback hitFeedback))
            hitFeedback = gameObject.AddComponent<HitConfirmFeedback>();
        hitFeedback.Configure(bridge, hudFont);
        SubscribeBridgeEvents();
        EnsureVignetteReady();
        RefreshAllHUD();
    }

    private void OnDisable()
    {
        UnsubscribeBridgeEvents();
    }

    private void OnDestroy()
    {
        UnsubscribeBridgeEvents();
        if (_runtimeVignetteSprite != null)
        {
            if (_runtimeVignetteSprite.texture != null)
                Destroy(_runtimeVignetteSprite.texture);
            Destroy(_runtimeVignetteSprite);
            _runtimeVignetteSprite = null;
        }
    }

    private void Update()
    {
        if (bridge == null)
            ResolveBridge();

        UpdateDamageVignette();
        if (_armorBrokenBannerTimer > 0f)
            _armorBrokenBannerTimer = Mathf.Max(0f, _armorBrokenBannerTimer - Time.unscaledDeltaTime);
        if (_roundFlashTimer > 0f)
            _roundFlashTimer = Mathf.Max(0f, _roundFlashTimer - Time.unscaledDeltaTime);
        RefreshTopMatchBar();
        RefreshKillFeed();
        RefreshCenterBanner();
        RefreshScoreboard();
    }

    private void ResolveBridge()
    {
        if (bridge == null)
            bridge = FindFirstObjectByType<MatchGameplayBridge>();
        if (_gameManager == null)
            _gameManager = FindFirstObjectByType<GameManager>();
    }

    private void WireButtons()
    {
        if (reconnectButton != null)
        {
            reconnectButton.onClick.RemoveListener(HandleReconnectClicked);
            reconnectButton.onClick.AddListener(HandleReconnectClicked);
        }

        if (disconnectMenuButton != null)
        {
            disconnectMenuButton.onClick.RemoveListener(HandleReturnToMenuClicked);
            disconnectMenuButton.onClick.AddListener(HandleReturnToMenuClicked);
        }

        if (returnToMenuButton != null)
        {
            returnToMenuButton.onClick.RemoveListener(HandleReturnToMenuClicked);
            returnToMenuButton.onClick.AddListener(HandleReturnToMenuClicked);
        }
    }

    private void SubscribeBridgeEvents()
    {
        if (_isSubscribed || bridge == null)
            return;

        bridge.OnLocalPlayerDamaged += HandleLocalPlayerDamaged;
        bridge.OnMatchEndedUpdated += HandleMatchEndedUpdated;
        bridge.OnKillFeedChanged += RefreshKillFeed;
        bridge.OnStateUpdated += RefreshAllHUD;
        bridge.OnArmorBrokenLocal += HandleArmorBrokenLocal;
        _isSubscribed = true;
    }

    private void UnsubscribeBridgeEvents()
    {
        if (!_isSubscribed || bridge == null)
        {
            _isSubscribed = false;
            return;
        }

        bridge.OnLocalPlayerDamaged -= HandleLocalPlayerDamaged;
        bridge.OnMatchEndedUpdated -= HandleMatchEndedUpdated;
        bridge.OnKillFeedChanged -= RefreshKillFeed;
        bridge.OnStateUpdated -= RefreshAllHUD;
        bridge.OnArmorBrokenLocal -= HandleArmorBrokenLocal;
        _isSubscribed = false;
    }

    private void HandleReconnectClicked()
    {
        if (bridge != null)
            _ = bridge.EnsureConnectedAndJoinMatchAsync();
    }

    private void HandleReturnToMenuClicked()
    {
        if (bridge != null)
            _ = bridge.LeaveMatchAndReturnToMenuAsync();
    }

    private void HandleLocalPlayerDamaged(int damage, int newHp, bool killed)
    {
        if (damageVignetteImage == null)
            return;

        EnsureVignetteReady();
        _vignetteTimer = Mathf.Max(0.05f, vignetteDuration);
        SetVignetteAlpha(vignetteMaxAlpha);
    }

    private void HandleMatchEndedUpdated()
    {
        RefreshAllHUD();
    }

    private void HandleArmorBrokenLocal()
    {
        _armorBrokenBannerTimer = 1.65f;
        RefreshCenterBanner();
    }

    private void RefreshAllHUD()
    {
        RefreshTopMatchBar();
        RefreshKillFeed();
        RefreshCenterBanner();
        RefreshScoreboard();
    }

    private void EnsureVignetteReady()
    {
        if (damageVignetteImage == null)
            return;

        damageVignetteImage.raycastTarget = false;
        if (damageVignetteImage.sprite == null)
        {
            _runtimeVignetteSprite = BuildRuntimeVignetteSprite();
            damageVignetteImage.sprite = _runtimeVignetteSprite;
        }

        SetVignetteAlpha(0f);
    }

    private void UpdateDamageVignette()
    {
        if (damageVignetteImage == null || _vignetteTimer <= 0f)
            return;

        _vignetteTimer = Mathf.Max(0f, _vignetteTimer - Time.unscaledDeltaTime);
        float normalized = vignetteDuration > 0f ? (_vignetteTimer / vignetteDuration) : 0f;
        SetVignetteAlpha(vignetteMaxAlpha * normalized);
    }

    private void SetVignetteAlpha(float alpha)
    {
        if (damageVignetteImage == null)
            return;

        Color c = damageVignetteImage.color;
        c.a = Mathf.Clamp01(alpha);
        damageVignetteImage.color = c;
    }

    private void RefreshTopMatchBar()
    {
        if (bridge == null)
            return;

        string phase = bridge.CurrentPhase ?? string.Empty;
        if (matchPillText != null)
        {
            matchPillText.richText = true;
            int curRound = Mathf.Max(1, bridge.CurrentRound);
            int ft = Mathf.Max(1, bridge.RoundsToWin);
            string redName = UITheme.TeamDisplayName("Red").ToUpperInvariant();
            string blueName = UITheme.TeamDisplayName("Blue").ToUpperInvariant();
            string teamScorePrefix = bridge.IsTeamMode
                ? $"<color=#F27A67>{redName} {bridge.RedRoundWins}</color> - <color=#61D2C6>{bridge.BlueRoundWins} {blueName}</color> · "
                : string.Empty;

            if (string.Equals(phase, "BuyPhase", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(phase, "Countdown", StringComparison.OrdinalIgnoreCase))
            {
                int cdSec = Mathf.Max(1, Mathf.CeilToInt(bridge.CountdownSeconds));
                string pillBuyKey = KeyBindManager.GetKeyDisplayName(GameAction.BuyMenu);
                string matchPoint = (ft > 1 && bridge.MaxRoundWins == ft - 1)
                    ? GameLocalization.T(" · ĐIỂM QUYẾT ĐỊNH", " · MATCH POINT")
                    : string.Empty;
                string buyWord = GameLocalization.T("MUA", "BUY");
                matchPillText.text = $"{teamScorePrefix}R{curRound} (FT{ft}){matchPoint} · {buyWord} [{pillBuyKey}] · 00:{cdSec:00}";
            }
            else if (string.Equals(phase, "RoundEnd", StringComparison.OrdinalIgnoreCase))
            {
                int reSec = Mathf.Max(1, Mathf.CeilToInt(bridge.RoundEndSeconds));
                matchPillText.text = GameLocalization.T(
                    $"{teamScorePrefix}VÒNG {curRound} KẾT THÚC · VÒNG SAU {reSec}s",
                    $"{teamScorePrefix}ROUND {curRound} ENDED · NEXT IN {reSec}s");
            }
            else if (string.Equals(phase, "Waiting", StringComparison.OrdinalIgnoreCase))
            {
                string waitWord = GameLocalization.T("CHỜ", "WAIT");
                matchPillText.text = $"{UITheme.ModeDisplayName(bridge.GameMode).ToUpperInvariant()} · {UITheme.MapDisplayName(bridge.MapName).ToUpperInvariant()} · {waitWord} ({bridge.OnlinePlayerCount}/{bridge.MinPlayers})";
            }
            else
            {
                int secLeft = Mathf.Max(0, Mathf.CeilToInt(bridge.RemainingSeconds));
                int mm = secLeft / 60;
                int ss = secLeft % 60;
                string phaseDisplay = string.Equals(phase, "InProgress", StringComparison.OrdinalIgnoreCase)
                    ? GameLocalization.T("ĐANG ĐẤU", "LIVE")
                    : phase.ToUpperInvariant();
                matchPillText.text = $"{teamScorePrefix}R{curRound} (FT{ft}) • {mm:00}:{ss:00} • {phaseDisplay}";
            }
        }

        bool hasStatus = !string.IsNullOrEmpty(bridge.StatusMessage);
        if (statusContainer != null && statusContainer.activeSelf != hasStatus)
            statusContainer.SetActive(hasStatus);
        if (hasStatus && statusText != null)
            statusText.text = bridge.StatusMessage;

        bool showDisconnectActions = !bridge.MatchEnded &&
            (string.Equals(phase, "Disconnected", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(phase, "Error", StringComparison.OrdinalIgnoreCase));

        if (disconnectButtonsRow != null && disconnectButtonsRow.activeSelf != showDisconnectActions)
            disconnectButtonsRow.SetActive(showDisconnectActions);
    }

    private void RefreshKillFeed()
    {
        if (killFeedGroups == null || killFeedTexts == null || bridge == null)
            return;

        IReadOnlyList<MatchGameplayBridge.KillFeedEntry> entries = bridge.KillFeed;
        int count = entries != null ? entries.Count : 0;

        for (int i = 0; i < killFeedGroups.Length; i++)
        {
            CanvasGroup cg = killFeedGroups[i];
            TMP_Text txt = i < killFeedTexts.Length ? killFeedTexts[i] : null;
            if (cg == null)
                continue;

            if (i < count && entries[i] != null)
            {
                float remaining = entries[i].expiresAt - Time.time;
                if (remaining <= 0f)
                {
                    if (cg.gameObject.activeSelf) cg.gameObject.SetActive(false);
                    continue;
                }

                if (!cg.gameObject.activeSelf) cg.gameObject.SetActive(true);
                cg.alpha = remaining > 1.2f ? 1f : Mathf.Clamp01(remaining / 1.2f);
                if (txt != null)
                    txt.text = entries[i].text;
            }
            else
            {
                if (cg.gameObject.activeSelf) cg.gameObject.SetActive(false);
            }
        }
    }

    // [UI/UX FIX] Banner giữa màn hình: nền tối + chữ trắng (chữ cam trên nền xám rất khó đọc),
    // tự co chữ để không bị cắt, và CanvasScaler tự chọn khớp chiều cao/rộng theo tỉ lệ màn hình.
    private bool _bannerStyled;
    private CanvasScaler[] _hudScalers;
    private int _lastScreenW, _lastScreenH;

    private void EnsureBannerStyle()
    {
        if (_bannerStyled || centerBannerText == null) return;
        _bannerStyled = true;

        centerBannerText.color = Color.white;
        centerBannerText.enableAutoSizing = true;
        centerBannerText.fontSizeMax = Mathf.Max(18f, centerBannerText.fontSize);
        centerBannerText.fontSizeMin = 12f;
        centerBannerText.textWrappingMode = TextWrappingModes.NoWrap;
        centerBannerText.overflowMode = TextOverflowModes.Ellipsis;

        if (centerBannerPanel != null)
        {
            var bg = centerBannerPanel.GetComponent<Image>();
            if (bg != null)
                bg.color = UITheme.BgHudDark;
        }
    }

    private bool _bannerEliminatedTone;

    private void SetBannerTone(bool eliminated)
    {
        if (_bannerEliminatedTone == eliminated || centerBannerPanel == null) return;
        _bannerEliminatedTone = eliminated;
        var bg = centerBannerPanel.GetComponent<Image>();
        if (bg != null) bg.color = eliminated ? UITheme.BgEliminated : UITheme.BgHudDark;
        if (centerBannerText != null) centerBannerText.color = eliminated ? new Color(1f, 0.88f, 0.88f, 1f) : UITheme.TextPrimary;
    }

    private void UpdateAdaptiveScaling()
    {
        if (Screen.width == _lastScreenW && Screen.height == _lastScreenH) return;
        _lastScreenW = Screen.width;
        _lastScreenH = Screen.height;

        if (_hudScalers == null || _hudScalers.Length == 0)
            _hudScalers = FindObjectsByType<CanvasScaler>(FindObjectsInactive.Include, FindObjectsSortMode.None);

        float aspect = _lastScreenH > 0 ? (float)_lastScreenW / _lastScreenH : 16f / 9f;
        // Màn rộng hơn 16:9 -> khớp theo chiều cao (không bị cắt trên/dưới); hẹp hơn -> khớp chiều rộng.
        float match = aspect >= 16f / 9f ? 1f : 0f;
        for (int i = 0; i < _hudScalers.Length; i++)
        {
            var sc = _hudScalers[i];
            if (sc != null && sc.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize)
                sc.matchWidthOrHeight = match;
        }
    }

    private void RefreshCenterBanner()
    {
        if (centerBannerPanel == null || centerBannerText == null || bridge == null)
            return;

        EnsureBannerStyle();
        UpdateAdaptiveScaling();

        // Buy menu đang mở thì không để banner xuyên qua menu
        if (BuyMenuController.IsBuyMenuOpen)
        {
            if (centerBannerPanel.activeSelf) centerBannerPanel.SetActive(false);
            return;
        }

        if (bridge.MatchEnded)
        {
            if (centerBannerPanel.activeSelf) centerBannerPanel.SetActive(false);
            return;
        }

        string phase = bridge.CurrentPhase ?? string.Empty;
        int curRound = Mathf.Max(1, bridge.CurrentRound);
        int ft = Mathf.Max(1, bridge.RoundsToWin);
        bool isMatchPoint = ft > 1 && bridge.MaxRoundWins == ft - 1;

        if (!string.Equals(phase, _lastAnnouncedPhase, StringComparison.OrdinalIgnoreCase) || curRound != _lastAnnouncedRound)
        {
            if (string.Equals(phase, "BuyPhase", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(phase, "Countdown", StringComparison.OrdinalIgnoreCase))
            {
                string buyKey = KeyBindManager.GetKeyDisplayName(GameAction.BuyMenu);
                _roundFlashMessage = isMatchPoint
                    ? GameLocalization.T($"ĐIỂM QUYẾT ĐỊNH · VÒNG {curRound} · MUA TRANG BỊ [{buyKey}]", $"MATCH POINT · ROUND {curRound} · BUY PHASE [{buyKey}]")
                    : GameLocalization.T($"VÒNG {curRound} · MUA TRANG BỊ [{buyKey}]", $"ROUND {curRound} · BUY PHASE [{buyKey}]");
                _roundFlashAccent = isMatchPoint;
                _roundFlashTimer = 2.2f;
            }
            else if (string.Equals(phase, "InProgress", StringComparison.OrdinalIgnoreCase) &&
                     (string.Equals(_lastAnnouncedPhase, "BuyPhase", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(_lastAnnouncedPhase, "Countdown", StringComparison.OrdinalIgnoreCase)))
            {
                _roundFlashMessage = isMatchPoint
                    ? GameLocalization.T($"ĐIỂM QUYẾT ĐỊNH · VÀO TRẬN! (VÒNG {curRound})", $"MATCH POINT · FIGHT! (ROUND {curRound})")
                    : GameLocalization.T($"VÀO TRẬN! · VÒNG {curRound}", $"FIGHT! · ROUND {curRound}");
                _roundFlashAccent = true;
                _roundFlashTimer = 1.8f;
            }

            _lastAnnouncedPhase = phase;
            _lastAnnouncedRound = curRound;
        }

        if (bridge.IsSpectating)
        {
            SetBannerTone(false);
            centerBannerText.text = GameLocalization.T(
                $"ĐANG THEO DÕI ĐỒNG ĐỘI: {bridge.SpectatingPlayerName.ToUpperInvariant()}",
                $"SPECTATING TEAMMATE: {bridge.SpectatingPlayerName.ToUpperInvariant()}");
            if (!centerBannerPanel.activeSelf) centerBannerPanel.SetActive(true);
            return;
        }

        if (string.Equals(phase, "BuyPhase", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(phase, "Countdown", StringComparison.OrdinalIgnoreCase))
        {
            if (_roundFlashTimer > 0f)
            {
                SetBannerTone(_roundFlashAccent);
                centerBannerText.text = _roundFlashMessage;
                if (!centerBannerPanel.activeSelf) centerBannerPanel.SetActive(true);
            }
            else if (bridge.CurrentRound <= 1)
            {
                SetBannerTone(false);
                string tipKey = KeyBindManager.GetKeyDisplayName(GameAction.BuyMenu);
                int rWin = Mathf.Max(1, bridge.RoundsToWin);
                string[] tips =
                {
                    GameLocalization.T($"Bên nào thắng {rWin} vòng trước sẽ thắng trận.", $"First side to {rWin} rounds wins the match."),
                    GameLocalization.T("Hạ hết đối thủ để thắng vòng.", "Eliminate all opponents to win the round."),
                    GameLocalization.T($"Đầu vòng, nhấn [{tipKey}] để mua súng và Giáp Vỏ trước khi hết giờ.", $"Press [{tipKey}] during buy phase to buy weapons and Armor.")
                };
                centerBannerText.text = tips[(int)(Time.unscaledTime / 3f) % tips.Length];
                if (!centerBannerPanel.activeSelf) centerBannerPanel.SetActive(true);
            }
            else if (centerBannerPanel.activeSelf) centerBannerPanel.SetActive(false);
        }
        else if (string.Equals(phase, "RoundEnd", StringComparison.OrdinalIgnoreCase))
        {
            SetBannerTone(true);
            int roundNo = Mathf.Max(1, bridge.CurrentRound);
            string winNm = string.IsNullOrWhiteSpace(bridge.LastRoundWinnerName) ? null : bridge.LastRoundWinnerName;
            string reason = string.IsNullOrWhiteSpace(bridge.LocalLastRewardReason) ? bridge.LastRoundReason : bridge.LocalLastRewardReason;
            int reward = bridge.LocalLastRoundReward;
            string head = winNm == null
                ? GameLocalization.T($"VÒNG {roundNo} HÒA", $"ROUND {roundNo} DRAW")
                : GameLocalization.T($"{winNm.ToUpperInvariant()} THẮNG VÒNG {roundNo}", $"{winNm.ToUpperInvariant()} WINS ROUND {roundNo}");
            string why = UITheme.RewardReason(reason);
            centerBannerText.text = reward > 0
                ? $"{head} · +${reward:N0}{(string.IsNullOrEmpty(why) ? string.Empty : " " + why)}"
                : head;
            if (!centerBannerPanel.activeSelf) centerBannerPanel.SetActive(true);
        }
        else if (string.Equals(phase, "Waiting", StringComparison.OrdinalIgnoreCase))
        {
            SetBannerTone(false);
            centerBannerText.text = GameLocalization.T(
                $"ĐANG CHỜ NGƯỜI CHƠI ({bridge.OnlinePlayerCount}/{bridge.MinPlayers})...",
                $"WAITING FOR PLAYERS ({bridge.OnlinePlayerCount}/{bridge.MinPlayers})...");
            if (!centerBannerPanel.activeSelf) centerBannerPanel.SetActive(true);
        }
        else if (bridge.IsLocalPlayerDead)
        {
            // [T9] DeathOverlayController hiện thông tin bị hạ (ai hạ, súng, hồi sinh) -> không hiện banner trùng
            if (centerBannerPanel.activeSelf) centerBannerPanel.SetActive(false);
        }
        else if (_roundFlashTimer > 0f)
        {
            SetBannerTone(_roundFlashAccent);
            centerBannerText.text = _roundFlashMessage;
            if (!centerBannerPanel.activeSelf) centerBannerPanel.SetActive(true);
        }
        else if (_armorBrokenBannerTimer > 0f)
        {
            SetBannerTone(false);
            centerBannerText.text = GameLocalization.T("Giáp Vỏ đã vỡ! (0/50 AP)", "Armor Broken! (0/50 AP)");
            if (!centerBannerPanel.activeSelf) centerBannerPanel.SetActive(true);
        }
        else
        {
            if (centerBannerPanel.activeSelf) centerBannerPanel.SetActive(false);
        }
    }

    private void RefreshScoreboard()
    {
        if (scoreboardPanel == null || bridge == null)
            return;

        bool matchEnded = bridge.MatchEnded;
        bool tabHeld = !matchEnded &&
                       !InMatchChatController.IsChatOpen &&
                       !KeyBindManager.IsListeningForKey &&
                       (_gameManager == null || !_gameManager.IsGameplayPaused) &&
                       KeyBindManager.GetKey(GameAction.Scoreboard);

        bool shouldShow = matchEnded || tabHeld;
        if (scoreboardPanel.activeSelf != shouldShow)
            scoreboardPanel.SetActive(shouldShow);

        if (!shouldShow)
            return;

        if (scoreboardTitleText != null)
            scoreboardTitleText.text = matchEnded
                ? GameLocalization.T("KẾT THÚC TRẬN", "MATCH ENDED")
                : GameLocalization.T("BẢNG ĐIỂM", "SCOREBOARD");

        if (scoreboardSubtitleText != null)
        {
            if (matchEnded)
            {
                bool forfeitWin = string.Equals(bridge.EndReason, "OpponentLeft", StringComparison.OrdinalIgnoreCase);
                if (bridge.IsTeamMode && !string.IsNullOrEmpty(bridge.WinningTeam))
                {
                    string winTeamLabel = UITheme.TeamDisplayName(bridge.WinningTeam).ToUpperInvariant();
                    if (string.IsNullOrEmpty(winTeamLabel)) winTeamLabel = bridge.WinningTeam.ToUpperInvariant();
                    scoreboardSubtitleText.text = forfeitWin
                        ? GameLocalization.T(
                            $"KẾT THÚC TRẬN 2v2 · ĐỘI {winTeamLabel} THẮNG (ĐỐI THỦ RỜI TRẬN)",
                            $"2v2 MATCH ENDED · {winTeamLabel} WINS (OPPONENT LEFT)")
                        : GameLocalization.T(
                            $"KẾT THÚC TRẬN 2v2 · ĐỘI {winTeamLabel} THẮNG ({bridge.RedRoundWins} - {bridge.BlueRoundWins})",
                            $"2v2 MATCH ENDED · {winTeamLabel} WINS ({bridge.RedRoundWins} - {bridge.BlueRoundWins})");
                }
                else
                {
                    string winnerName = bridge.GetDisplayUsername(bridge.WinnerUserId, null);
                    if (string.IsNullOrEmpty(bridge.WinnerUserId))
                    {
                        scoreboardSubtitleText.text = $"{UITheme.ModeDisplayName(bridge.GameMode).ToUpperInvariant()} · {UITheme.MapDisplayName(bridge.MapName).ToUpperInvariant()}";
                    }
                    else
                    {
                        scoreboardSubtitleText.text = forfeitWin
                            ? GameLocalization.T(
                                $"KẾT THÚC TRẬN · {winnerName.ToUpperInvariant()} THẮNG (ĐỐI THỦ RỜI TRẬN)",
                                $"MATCH ENDED · {winnerName.ToUpperInvariant()} WINS (OPPONENT LEFT)")
                            : GameLocalization.T(
                                $"KẾT THÚC TRẬN · {winnerName.ToUpperInvariant()} THẮNG CHUNG CUỘC",
                                $"MATCH ENDED · {winnerName.ToUpperInvariant()} WINS THE MATCH");
                    }
                }
            }
            else
            {
                string redNm = UITheme.TeamDisplayName("Red").ToUpperInvariant();
                string blueNm = UITheme.TeamDisplayName("Blue").ToUpperInvariant();
                string scoreSuffix = bridge.IsTeamMode
                    ? $" • {redNm} {bridge.RedRoundWins} - {bridge.BlueRoundWins} {blueNm}"
                    : string.Empty;
                scoreboardSubtitleText.text = $"{UITheme.ModeDisplayName(bridge.GameMode).ToUpperInvariant()} • {UITheme.MapDisplayName(bridge.MapName).ToUpperInvariant()}{scoreSuffix}";
            }
        }

        if (mmrHeaderText != null && mmrHeaderText.gameObject.activeSelf != matchEnded)
            mmrHeaderText.gameObject.SetActive(matchEnded);

        if (endMatchFooter != null && endMatchFooter.activeSelf != matchEnded)
            endMatchFooter.SetActive(matchEnded);

        if (mmrSyncStatusText != null)
        {
            if (matchEnded)
            {
                mmrSyncStatusText.gameObject.SetActive(true);
                mmrSyncStatusText.text = bridge.MmrSynced
                    ? GameLocalization.T("Đã đồng bộ MMR", "MMR Synced")
                    : GameLocalization.T("Đang đồng bộ MMR...", "MMR Syncing...");
                mmrSyncStatusText.color = bridge.MmrSynced
                    ? new Color(0.431f, 0.906f, 0.718f, 1f)
                    : new Color(1f, 0.894f, 0.839f, 0.9f);
            }
            else
            {
                mmrSyncStatusText.gameObject.SetActive(false);
            }
        }

        PopulateScoreboardRows(matchEnded);
    }

    private void PopulateScoreboardRows(bool matchEnded)
    {
        if (rowSlots == null || rowSlots.Length == 0)
            return;

        string localUid = bridge.LocalUserId;

        if (matchEnded && bridge.FinalScoreboard != null && bridge.FinalScoreboard.Length > 0)
        {
            var finalRows = bridge.FinalScoreboard;
            for (int i = 0; i < rowSlots.Length; i++)
            {
                ScoreboardRowRefs slot = rowSlots[i];
                if (slot == null || slot.root == null) continue;

                if (i >= finalRows.Length || finalRows[i] == null)
                {
                    slot.root.SetActive(false);
                    continue;
                }

                var r = finalRows[i];
                slot.root.SetActive(true);

                bool isLocal = !string.IsNullOrEmpty(localUid) &&
                               string.Equals(r.nakamaUserId, localUid, StringComparison.Ordinal);

                ApplyRowStyling(slot, i, isLocal, r.team);

                if (slot.nameText != null)
                {
                    string baseNm = bridge.GetDisplayUsername(r.nakamaUserId, r.username);
                    string teamTag = FormatTeamBadge(r.team);
                    slot.nameText.text = r.roundWins > 0 ? $"{teamTag}[R:{r.roundWins}] {baseNm}" : $"{teamTag}{baseNm}";
                }
                if (slot.killsText != null) slot.killsText.text = r.kills.ToString();
                if (slot.deathsText != null) slot.deathsText.text = r.deaths.ToString();
                if (slot.assistsText != null) slot.assistsText.text = r.assists.ToString();
                if (slot.scoreText != null) slot.scoreText.text = r.score.ToString();

                if (slot.mmrText != null)
                {
                    slot.mmrText.gameObject.SetActive(true);
                    MatchGameplayBridge.MmrResultDto mmr = FindMmrResult(r.nakamaUserId);
                    if (bridge.MmrSynced && mmr != null)
                    {
                        int delta = mmr.EffectiveRatingDelta;
                        int ratingAfter = mmr.EffectiveNewRating;
                        string sign = delta >= 0 ? "+" : string.Empty;
                        string hex = delta >= 0 ? "#6EE7B7" : "#F87171";
                        slot.mmrText.text = $"<color={hex}>{sign}{delta} MMR</color> ({ratingAfter})";
                    }
                    else
                    {
                        slot.mmrText.text = "-";
                    }
                }
            }
            return;
        }

        IReadOnlyList<MatchGameplayBridge.StatePlayerDto> liveRows = bridge.ScoreboardPlayers;
        int liveCount = liveRows != null ? liveRows.Count : 0;

        for (int i = 0; i < rowSlots.Length; i++)
        {
            ScoreboardRowRefs slot = rowSlots[i];
            if (slot == null || slot.root == null) continue;

            if (i >= liveCount || liveRows[i] == null)
            {
                slot.root.SetActive(false);
                continue;
            }

            var p = liveRows[i];
            slot.root.SetActive(true);

            bool isLocal = !string.IsNullOrEmpty(localUid) &&
                           string.Equals(p.userId, localUid, StringComparison.Ordinal);

            ApplyRowStyling(slot, i, isLocal, p.team);

            if (slot.nameText != null)
            {
                string baseNm = bridge.GetDisplayUsername(p.userId, p.username);
                string teamTag = FormatTeamBadge(p.team);
                slot.nameText.text = $"{teamTag}[R:{p.roundWins}] {baseNm}  (${p.money:N0})";
            }
            if (slot.killsText != null) slot.killsText.text = p.kills.ToString();
            if (slot.deathsText != null) slot.deathsText.text = p.deaths.ToString();
            if (slot.assistsText != null) slot.assistsText.text = p.assists.ToString();
            if (slot.scoreText != null) slot.scoreText.text = p.score.ToString();

            if (slot.mmrText != null)
                slot.mmrText.gameObject.SetActive(false);
        }
    }

    private string FormatTeamBadge(string team)
    {
        if (bridge == null || !bridge.IsTeamMode || string.IsNullOrEmpty(team))
            return string.Empty;
        if (string.Equals(team, "Red", StringComparison.OrdinalIgnoreCase))
            return "<color=#F27A67>[Đỏ]</color> ";
        if (string.Equals(team, "Blue", StringComparison.OrdinalIgnoreCase))
            return "<color=#61D2C6>[Xanh]</color> ";
        return string.Empty;
    }

    private void ApplyRowStyling(ScoreboardRowRefs slot, int index, bool isLocal, string team = null)
    {
        if (slot.rowBg != null)
        {
            if (isLocal)
                slot.rowBg.color = ColRowLocalBg;
            else if (bridge != null && bridge.IsTeamMode && string.Equals(team, "Red", StringComparison.OrdinalIgnoreCase))
                slot.rowBg.color = ColRowRedBg;
            else if (bridge != null && bridge.IsTeamMode && string.Equals(team, "Blue", StringComparison.OrdinalIgnoreCase))
                slot.rowBg.color = ColRowBlueBg;
            else
                slot.rowBg.color = index % 2 == 0 ? ColRowEvenBg : ColRowOddBg;
        }

        Color textCol = isLocal ? ColCoral : ColTextPrimary;
        if (slot.nameText != null)
        {
            slot.nameText.richText = true;
            slot.nameText.color = textCol;
        }
        if (slot.killsText != null) slot.killsText.color = textCol;
        if (slot.deathsText != null) slot.deathsText.color = textCol;
        if (slot.assistsText != null) slot.assistsText.color = textCol;
        if (slot.scoreText != null) slot.scoreText.color = textCol;
    }

    private MatchGameplayBridge.MmrResultDto FindMmrResult(string nakamaUserId)
    {
        var results = bridge.FinalMmrResults;
        if (results == null || string.IsNullOrEmpty(nakamaUserId))
            return null;

        for (int i = 0; i < results.Length; i++)
        {
            if (results[i] != null &&
                string.Equals(results[i].nakamaUserId, nakamaUserId, StringComparison.OrdinalIgnoreCase))
            {
                return results[i];
            }
        }
        return null;
    }

    private static Sprite BuildRuntimeVignetteSprite()
    {
        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;

        float half = (size - 1) * 0.5f;
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = (x - half) / half;
                float ny = (y - half) / half;
                float dist = Mathf.Sqrt(nx * nx + ny * ny);
                float edge = Mathf.InverseLerp(0.45f, 1.05f, dist);
                float alpha = Mathf.Pow(Mathf.Clamp01(edge), 1.65f);
                pixels[y * size + x] = new Color32(225, 42, 42, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f));
    }
}
