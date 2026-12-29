using System;
using GameClient.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Overlay "bị hạ gục" kiểu trọng tài (vòng 3 — T7).
/// Thiết kế: Gemini (_agents/gemini/T7_death_overlay.md), nội dung theo góp ý T4 của ChatGPT.
/// Claude sửa so với bản mẫu của Gemini:
///   - Bridge phát sự kiện OnLocalPlayerKilledBy để overlay biết ai hạ mình (bản mẫu không có nguồn dữ liệu).
///   - Chỉ hiện kết quả round khi đang ở pha RoundEnd (LastRoundWinnerName giữ giá trị của round trước).
///   - Dùng font của HUD (Montserrat, atlas động) để hiện được tiếng Việt.
/// Tự được MatchHUDController gắn vào lúc chạy, không cần sửa scene.
/// </summary>
public class DeathOverlayController : MonoBehaviour
{
    private MatchGameplayBridge _bridge;
    private GameObject _rootPanel;
    private TMP_Text _killerLineText;
    private TMP_Text _statusLineText;
    private TMP_FontAsset _font;

    private string _lastAttackerName = string.Empty;
    private string _lastWeaponLabel = string.Empty;
    private bool _lastHeadshot;
    private bool _subscribed;

    public void Configure(MatchGameplayBridge bridge, TMP_FontAsset font)
    {
        _bridge = bridge;
        _font = font;
        Subscribe();
    }

    private void OnEnable() => Subscribe();

    private void OnDisable()
    {
        if (_bridge != null && _subscribed)
        {
            _bridge.OnLocalPlayerKilledBy -= HandleKilledBy;
            _subscribed = false;
        }
    }

    private void Subscribe()
    {
        if (_bridge == null) _bridge = FindFirstObjectByType<MatchGameplayBridge>();
        if (_bridge != null && !_subscribed)
        {
            _bridge.OnLocalPlayerKilledBy += HandleKilledBy;
            _subscribed = true;
        }
    }

    private void HandleKilledBy(string attackerUserId, string weaponId, bool isHeadshot)
    {
        _lastHeadshot = isHeadshot;
        _lastAttackerName = (_bridge != null && !string.IsNullOrEmpty(attackerUserId))
            ? _bridge.GetDisplayUsername(attackerUserId, null)
            : string.Empty;
        _lastWeaponLabel = UITheme.WeaponClassLabel(weaponId);
    }

    private void Update()
    {
        if (_bridge == null) { Subscribe(); if (_bridge == null) return; }

        bool show = _bridge.IsLocalPlayerDead && !_bridge.MatchEnded && !BuyMenuController.IsBuyMenuOpen;
        if (!show)
        {
            if (_rootPanel != null && _rootPanel.activeSelf) _rootPanel.SetActive(false);
            if (!_bridge.IsLocalPlayerDead) { _lastAttackerName = string.Empty; _lastWeaponLabel = string.Empty; _lastHeadshot = false; }
            return;
        }

        EnsureUI();
        if (_rootPanel == null) return;
        if (!_rootPanel.activeSelf) _rootPanel.SetActive(true);

        // Dòng 1: ai hạ mình
        if (!string.IsNullOrWhiteSpace(_lastAttackerName))
        {
            string coral = ColorUtility.ToHtmlStringRGB(UITheme.AccentCoral);
            string honey = ColorUtility.ToHtmlStringRGB(UITheme.AccentHoney);
            string wep = string.IsNullOrWhiteSpace(_lastWeaponLabel) ? string.Empty : $" · {_lastWeaponLabel}";
            string hs = _lastHeadshot ? $"  <color=#{honey}>· {GameLocalization.T("CHÍ MẠNG", "HEADSHOT")}</color>" : string.Empty;
            // <noparse> để tên người chơi không chèn được thẻ định dạng
            string safeAttacker = _lastAttackerName.Replace("<", "‹");
            _killerLineText.text = GameLocalization.T(
                $"Bị <color=#{coral}><noparse>{safeAttacker}</noparse></color> hạ{wep}{hs}",
                $"Eliminated by <color=#{coral}><noparse>{safeAttacker}</noparse></color>{wep}{hs}");
        }
        else
        {
            _killerLineText.text = GameLocalization.T("Bạn đã bị hạ gục", "You were eliminated");
        }

        // Dòng 2: quay lại khi nào / kết quả round
        int round = Math.Max(1, _bridge.CurrentRound);
        bool roundEnd = string.Equals(_bridge.CurrentPhase, "RoundEnd", StringComparison.OrdinalIgnoreCase);
        if (roundEnd && !string.IsNullOrWhiteSpace(_bridge.LastRoundWinnerName))
        {
            string safeWin = _bridge.LastRoundWinnerName.Replace("<", "‹");
            _statusLineText.text = GameLocalization.T(
                $"Kết quả vòng {round}: <noparse>{safeWin}</noparse> thắng",
                $"Round {round} Result: <noparse>{safeWin}</noparse> wins");
        }
        else if (_bridge.RespawnCountdownSeconds > 0.05f)
        {
            int sec = Mathf.CeilToInt(_bridge.RespawnCountdownSeconds);
            _statusLineText.text = GameLocalization.T($"Hồi sinh sau {sec}s", $"Respawning in {sec}s");
        }
        else
        {
            _statusLineText.text = GameLocalization.T($"Chờ vòng mới (vòng {round})", $"Waiting for next round (Round {round})");
        }
    }

    private void EnsureUI()
    {
        if (_rootPanel != null) return;

        Canvas canvas = null;
        GameObject hud = GameObject.Find("PvPHUDCanvas");
        if (hud != null) canvas = hud.GetComponent<Canvas>();
        if (canvas == null) canvas = GetComponentInParent<Canvas>();
        if (canvas == null) return;

        _rootPanel = new GameObject("DeathOverlayPanel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        _rootPanel.transform.SetParent(canvas.transform, false);
        var rect = _rootPanel.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.72f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(680f, 132f);

        var bg = _rootPanel.GetComponent<Image>();
        bg.color = UITheme.BgEliminated;
        bg.raycastTarget = false;

        var outline = _rootPanel.AddComponent<Outline>();
        outline.effectColor = new Color(UITheme.AccentCoral.r, UITheme.AccentCoral.g, UITheme.AccentCoral.b, 0.55f);
        outline.effectDistance = new Vector2(1.5f, -1.5f);

        _killerLineText = CreateLine("KillerLine", rect, new Vector2(0f, 22f), 30f, FontStyles.Bold, UITheme.TextCream);
        _statusLineText = CreateLine("StatusLine", rect, new Vector2(0f, -26f), 20f, FontStyles.Normal, UITheme.SandMuted);
        _rootPanel.SetActive(false);
    }

    private TMP_Text CreateLine(string name, RectTransform parent, Vector2 pos, float size, FontStyles style, Color col)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(640f, 44f);

        var tmp = go.GetComponent<TextMeshProUGUI>();
        if (_font != null) tmp.font = _font;          // font HUD có tiếng Việt
        tmp.fontSize = size;
        tmp.enableAutoSizing = true;
        tmp.fontSizeMax = size;
        tmp.fontSizeMin = Mathf.Max(12f, size * 0.6f);
        tmp.fontStyle = style;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Ellipsis;
        tmp.color = col;
        tmp.richText = true;
        tmp.raycastTarget = false;
        return tmp;
    }
}
