using GameClient.Networking;
using TMPro;
using UnityEngine;

/// <summary>
/// [Vòng 4 — T11] Phản hồi trúng đạn ĐÃ ĐƯỢC SERVER XÁC NHẬN.
/// - Hitmarker cũ (Bullet.OnBulletImpact) vẫn giữ: phản hồi tức thì nhưng chỉ là dự đoán phía client.
/// - Component này chỉ phản ứng khi server gửi OP_DAMAGE với attacker = mình, nên số hiện ra là damage thật
///   (đã trừ giáp, đã qua kiểm tra line-of-sight). Bắn trượt/bị server từ chối sẽ không hiện số.
/// - Số damage cộng dồn trong 0.7s (bắn liên thanh thấy tổng), màu: thường = kem, headshot = mật ong,
///   có giáp đỡ = xám xanh, hạ gục = coral + "HẠ GỤC +$tiền".
/// - Âm thanh "tách" tự tổng hợp bằng code, không cần thêm file âm thanh.
/// Tự được MatchHUDController gắn lúc chạy, không cần sửa scene.
/// </summary>
public class HitConfirmFeedback : MonoBehaviour
{
    private const float StackWindow = 0.7f;
    private const float FadeTime = 0.9f;
    private const float KillHoldTime = 1.6f;

    private static readonly Color ArmorTint = new Color(0.66f, 0.78f, 0.88f, 1f);

    private MatchGameplayBridge _bridge;
    private TMP_FontAsset _font;
    private bool _subscribed;

    private RectTransform _root;
    private TMP_Text _damageText;
    private TMP_Text _killText;

    private int _stackedDamage;
    private float _lastHitTime = -10f;
    private float _damageTimer;
    private float _killTimer;
    private Color _damageColor = Color.white;

    private static AudioClip _hitClip, _headshotClip, _killClip;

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
            _bridge.OnLocalHitConfirmed -= HandleHitConfirmed;
            _subscribed = false;
        }
    }

    private void Subscribe()
    {
        if (_bridge == null) _bridge = FindFirstObjectByType<MatchGameplayBridge>();
        if (_bridge != null && !_subscribed)
        {
            _bridge.OnLocalHitConfirmed += HandleHitConfirmed;
            _subscribed = true;
        }
    }

    private void HandleHitConfirmed(int damage, bool headshot, bool killed, int armorAbsorbed, int moneyGained)
    {
        EnsureUI();
        if (_root == null) return;

        // Cộng dồn nếu trúng liên tiếp trong cửa sổ ngắn
        if (Time.unscaledTime - _lastHitTime > StackWindow) _stackedDamage = 0;
        _stackedDamage += Mathf.Max(0, damage);
        _lastHitTime = Time.unscaledTime;

        _damageColor = killed ? UITheme.AccentCoral
                     : headshot ? UITheme.AccentHoney
                     : armorAbsorbed > 0 ? ArmorTint
                     : UITheme.TextCream;
        _damageText.text = headshot ? $"{_stackedDamage} <size=70%>HS</size>" : _stackedDamage.ToString();
        _damageTimer = FadeTime;
        _damageText.rectTransform.localScale = Vector3.one * (headshot || killed ? 1.35f : 1.15f);

        if (killed)
        {
            string money = moneyGained > 0 ? $"  <color=#{ColorUtility.ToHtmlStringRGB(UITheme.AccentHoney)}>+${moneyGained:N0}</color>" : string.Empty;
            string killTxt = headshot
                ? GameLocalization.T("HẠ GỤC · CHÍ MẠNG", "ELIMINATION · HEADSHOT")
                : GameLocalization.T("HẠ GỤC", "ELIMINATION");
            _killText.text = killTxt + money;
            _killTimer = KillHoldTime;
            _killText.rectTransform.localScale = Vector3.one * 1.25f;
        }

        PlaySound(killed ? KillClip() : headshot ? HeadshotClip() : HitClip());
    }

    private void Update()
    {
        if (_root == null) return;

        if (_damageTimer > 0f)
        {
            _damageTimer -= Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(_damageTimer / FadeTime);
            var c = _damageColor; c.a = Mathf.Clamp01(t * 2f); // giữ rõ nửa đầu rồi mờ dần
            _damageText.color = c;
            var rt = _damageText.rectTransform;
            rt.localScale = Vector3.Lerp(rt.localScale, Vector3.one, Time.unscaledDeltaTime * 14f);
            rt.anchoredPosition = new Vector2(52f, 22f + (1f - t) * 18f); // trôi nhẹ lên
            if (_damageTimer <= 0f) _damageText.text = string.Empty;
        }

        if (_killTimer > 0f)
        {
            _killTimer -= Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(_killTimer / KillHoldTime);
            var c = UITheme.TextCream; c.a = Mathf.Clamp01(t * 3f);
            _killText.color = c;
            var rt = _killText.rectTransform;
            rt.localScale = Vector3.Lerp(rt.localScale, Vector3.one, Time.unscaledDeltaTime * 10f);
            if (_killTimer <= 0f) _killText.text = string.Empty;
        }
    }

    // ---------- UI ----------
    private void EnsureUI()
    {
        if (_root != null) return;

        Canvas canvas = null;
        GameObject hud = GameObject.Find("PvPHUDCanvas");
        if (hud != null) canvas = hud.GetComponent<Canvas>();
        if (canvas == null) canvas = GetComponentInParent<Canvas>();
        if (canvas == null) return;

        var go = new GameObject("HitConfirmRoot", typeof(RectTransform));
        go.transform.SetParent(canvas.transform, false);
        _root = go.GetComponent<RectTransform>();
        _root.anchorMin = _root.anchorMax = new Vector2(0.5f, 0.5f); // tâm màn hình = tâm ngắm
        _root.pivot = new Vector2(0.5f, 0.5f);
        _root.anchoredPosition = Vector2.zero;
        _root.sizeDelta = Vector2.zero;

        _damageText = CreateText("HitDamage", new Vector2(52f, 22f), new Vector2(160f, 40f), 26f, TextAlignmentOptions.Left);
        _killText = CreateText("HitKill", new Vector2(0f, -86f), new Vector2(520f, 40f), 24f, TextAlignmentOptions.Center);
    }

    private TMP_Text CreateText(string name, Vector2 pos, Vector2 size, float fontSize, TextAlignmentOptions align)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(_root, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = align == TextAlignmentOptions.Left ? new Vector2(0f, 0.5f) : new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        var tmp = go.GetComponent<TextMeshProUGUI>();
        if (_font != null) tmp.font = _font;
        tmp.fontSize = fontSize;
        tmp.fontStyle = FontStyles.Bold;
        tmp.alignment = align;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.richText = true;
        tmp.raycastTarget = false;
        tmp.outlineWidth = 0.22f;
        tmp.outlineColor = new Color32(18, 11, 7, 220);
        tmp.text = string.Empty;
        return tmp;
    }

    // ---------- Âm thanh tự tổng hợp ----------
    private static void PlaySound(AudioClip clip)
    {
        if (clip == null) return;
        var audio = GameAudioManager.EnsureInstance();
        if (audio != null) audio.PlaySfx2D(clip, 0.55f, 0.98f, 1.02f);
    }

    private static AudioClip HitClip() => _hitClip != null ? _hitClip : (_hitClip = Tone("hit_tick", new[] { 1900f }, 0.045f));
    private static AudioClip HeadshotClip() => _headshotClip != null ? _headshotClip : (_headshotClip = Tone("hit_headshot", new[] { 2600f, 3400f }, 0.07f));
    private static AudioClip KillClip() => _killClip != null ? _killClip : (_killClip = Tone("hit_kill", new[] { 1400f, 2100f }, 0.16f, twoStep: true));

    private static AudioClip Tone(string name, float[] freqs, float seconds, bool twoStep = false)
    {
        const int rate = 44100;
        int n = Mathf.Max(1, Mathf.RoundToInt(rate * seconds));
        var data = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / rate;
            float env = Mathf.Exp(-t * (twoStep ? 22f : 60f)) * Mathf.Clamp01(i / 40f); // tấn công nhanh, tắt nhanh
            float s = 0f;
            if (twoStep)
            {
                // Hai nốt nối nhau: nốt thấp rồi nốt cao
                float f = t < seconds * 0.45f ? freqs[0] : freqs[freqs.Length - 1];
                s = Mathf.Sin(2f * Mathf.PI * f * t);
            }
            else
            {
                for (int k = 0; k < freqs.Length; k++) s += Mathf.Sin(2f * Mathf.PI * freqs[k] * t);
                s /= freqs.Length;
            }
            data[i] = s * env * 0.6f;
        }
        var clip = AudioClip.Create(name, n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
