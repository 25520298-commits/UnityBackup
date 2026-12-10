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
    private static readonly Color ColRowEvenBg = new Color(1f, 1f, 1f, 0.06f);
    private static readonly Color ColRowOddBg = new Color(1f, 1f, 1f, 0.02f);

    private bool _isSubscribed;
    private float _vignetteTimer;
    private float _armorBrokenBannerTimer;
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
            int curRound = Mathf.Max(1, bridge.CurrentRound);
            int ft = Mathf.Max(1, bridge.RoundsToWin);

            if (string.Equals(phase, "BuyPhase", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(phase, "Countdown", StringComparison.OrdinalIgnoreCase))
            {
                int cdSec = Mathf.Max(1, Mathf.CeilToInt(bridge.CountdownSeconds));
                matchPillText.text = $"ROUND {curRound} (FT{ft}) • BUY PHASE 00:{cdSec:00}";
            }
            else if (string.Equals(phase, "RoundEnd", StringComparison.OrdinalIgnoreCase))
            {
                int reSec = Mathf.Max(1, Mathf.CeilToInt(bridge.RoundEndSeconds));
                matchPillText.text = $"ROUND {curRound} ENDED • NEXT IN {reSec}s";
            }
            else if (string.Equals(phase, "Waiting", StringComparison.OrdinalIgnoreCase))
            {
                matchPillText.text = $"{bridge.MapName.ToUpperInvariant()} • WAITING ({bridge.OnlinePlayerCount}/{bridge.MinPlayers})";
            }
            else
            {
                int secLeft = Mathf.Max(0, Mathf.CeilToInt(bridge.RemainingSeconds));
                int mm = secLeft / 60;
                int ss = secLeft % 60;
                string phaseDisplay = string.Equals(phase, "InProgress", StringComparison.OrdinalIgnoreCase)
                    ? "LIVE"
                    : phase.ToUpperInvariant();
                matchPillText.text = $"R{curRound} (FT{ft}) • {mm:00}:{ss:00} • {phaseDisplay}";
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
                cg.alpha = Mathf.Clamp01(remaining / 1.2f);
                if (txt != null)
                    txt.text = entries[i].text;
            }
            else
            {
                if (cg.gameObject.activeSelf) cg.gameObject.SetActive(false);
            }
        }
    }

    private void RefreshCenterBanner()
    {
        if (centerBannerPanel == null || centerBannerText == null || bridge == null)
            return;

        if (bridge.MatchEnded)
        {
            if (centerBannerPanel.activeSelf) centerBannerPanel.SetActive(false);
            return;
        }

        string phase = bridge.CurrentPhase ?? string.Empty;
        if (string.Equals(phase, "BuyPhase", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(phase, "Countdown", StringComparison.OrdinalIgnoreCase))
        {
            int sec = Mathf.Max(1, Mathf.CeilToInt(bridge.CountdownSeconds));
            string buyKey = KeyBindManager.GetKeyDisplayName(GameAction.BuyMenu);
            centerBannerText.text = $"ROUND {Mathf.Max(1, bridge.CurrentRound)} • BUY PHASE ({sec}s) • [{buyKey}] SHOP";
            if (!centerBannerPanel.activeSelf) centerBannerPanel.SetActive(true);
        }
        else if (string.Equals(phase, "RoundEnd", StringComparison.OrdinalIgnoreCase))
        {
            string winNm = string.IsNullOrWhiteSpace(bridge.LastRoundWinnerName) ? "DRAW" : bridge.LastRoundWinnerName.ToUpperInvariant();
            string reason = string.IsNullOrWhiteSpace(bridge.LocalLastRewardReason) ? bridge.LastRoundReason : bridge.LocalLastRewardReason;
            int reward = bridge.LocalLastRoundReward;
            centerBannerText.text = reward > 0
                ? $"ROUND {Mathf.Max(1, bridge.CurrentRound)} WINNER: {winNm}  •  +${reward:N0} ({reason})"
                : $"ROUND {Mathf.Max(1, bridge.CurrentRound)} WINNER: {winNm}";
            if (!centerBannerPanel.activeSelf) centerBannerPanel.SetActive(true);
        }
        else if (string.Equals(phase, "Waiting", StringComparison.OrdinalIgnoreCase))
        {
            centerBannerText.text = $"WAITING FOR PLAYERS ({bridge.OnlinePlayerCount}/{bridge.MinPlayers})...";
            if (!centerBannerPanel.activeSelf) centerBannerPanel.SetActive(true);
        }
        else if (bridge.IsLocalPlayerDead)
        {
            centerBannerText.text = "ELIMINATED — WAITING FOR NEXT ROUND...";
            if (!centerBannerPanel.activeSelf) centerBannerPanel.SetActive(true);
        }
        else if (_armorBrokenBannerTimer > 0f)
        {
            centerBannerText.text = "ARMOR BROKEN! (0/50 AP)";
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
            scoreboardTitleText.text = matchEnded ? "MATCH ENDED" : "SCOREBOARD";

        if (scoreboardSubtitleText != null)
        {
            if (matchEnded)
            {
                string winnerName = bridge.GetDisplayUsername(bridge.WinnerUserId, null);
                bool forfeitWin = string.Equals(bridge.EndReason, "OpponentLeft", StringComparison.OrdinalIgnoreCase);
                if (string.IsNullOrEmpty(bridge.WinnerUserId))
                {
                    scoreboardSubtitleText.text = $"{bridge.GameMode.ToUpperInvariant()} • {bridge.MapName.ToUpperInvariant()}";
                }
                else
                {
                    scoreboardSubtitleText.text = forfeitWin
                        ? $"WINNER: {winnerName.ToUpperInvariant()} • OPPONENT LEFT (FORFEIT)"
                        : $"WINNER: {winnerName.ToUpperInvariant()}";
                }
            }
            else
            {
                scoreboardSubtitleText.text = $"{bridge.GameMode.ToUpperInvariant()} • {bridge.MapName.ToUpperInvariant()}";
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
                mmrSyncStatusText.text = bridge.MmrSynced ? "MMR Synced" : "MMR Syncing...";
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

                ApplyRowStyling(slot, i, isLocal);

                if (slot.nameText != null)
                {
                    string baseNm = bridge.GetDisplayUsername(r.nakamaUserId, r.username);
                    slot.nameText.text = r.roundWins > 0 ? $"[R:{r.roundWins}] {baseNm}" : baseNm;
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

            ApplyRowStyling(slot, i, isLocal);

            if (slot.nameText != null)
            {
                string baseNm = bridge.GetDisplayUsername(p.userId, p.username);
                slot.nameText.text = $"[R:{p.roundWins}] {baseNm}  (${p.money:N0})";
            }
            if (slot.killsText != null) slot.killsText.text = p.kills.ToString();
            if (slot.deathsText != null) slot.deathsText.text = p.deaths.ToString();
            if (slot.assistsText != null) slot.assistsText.text = p.assists.ToString();
            if (slot.scoreText != null) slot.scoreText.text = p.score.ToString();

            if (slot.mmrText != null)
                slot.mmrText.gameObject.SetActive(false);
        }
    }

    private void ApplyRowStyling(ScoreboardRowRefs slot, int index, bool isLocal)
    {
        if (slot.rowBg != null)
            slot.rowBg.color = isLocal ? ColRowLocalBg : (index % 2 == 0 ? ColRowEvenBg : ColRowOddBg);

        Color textCol = isLocal ? ColCoral : ColTextPrimary;
        if (slot.nameText != null) slot.nameText.color = textCol;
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
