using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class HealthBar : MonoBehaviour
{
    [Header("UI References")]
    public Slider slider;
    public TextMeshProUGUI healthText;

    [Header("Runtime Armor & Money Strip")]
    [SerializeField] private bool showArmorAndMoneyStrip = true;

    public float currentHealth { get; private set; }
    public int CurrentArmor { get; private set; }
    public int MaxArmor { get; private set; } = 50;

    private float maxHealth;
    private RectTransform _stripRect;
    private Image _armorFillImg;
    private TextMeshProUGUI _armorText;
    private TextMeshProUGUI _moneyText;
    private TextMeshProUGUI _brokenFlashText;
    private float _brokenFlashTimer;
    private int _currentMoney = -1;
    private bool _hasExplicitMoney;

    private void Awake()
    {
        EnsureArmorAndMoneyStrip();
    }

    private void OnEnable()
    {
        GameSettingsManager.EnsureInstance().OnSettingsChanged += RefreshMoneyDisplay;
        KeyBindManager.EnsureInstance().OnBindingsChanged += RefreshMoneyDisplay;
    }

    private void OnDisable()
    {
        if (GameSettingsManager.Instance != null)
            GameSettingsManager.Instance.OnSettingsChanged -= RefreshMoneyDisplay;
        if (KeyBindManager.Instance != null)
            KeyBindManager.Instance.OnBindingsChanged -= RefreshMoneyDisplay;
    }

    private void RefreshMoneyDisplay()
    {
        if (_hasExplicitMoney)
            SetMoney(_currentMoney);
    }

    // [UI/UX FIX] Ẩn khung máu/giáp/tiền khi Buy menu mở (trước đây bị chữ "[B/ESC] Close" đè lên)
    private CanvasGroup _hudGroup;

    private void UpdateVisibilityUnderBuyMenu()
    {
        if (_hudGroup == null)
        {
            Transform host = transform.parent != null ? transform.parent : transform;
            _hudGroup = host.GetComponent<CanvasGroup>();
            if (_hudGroup == null) _hudGroup = host.gameObject.AddComponent<CanvasGroup>();
        }
        float target = BuyMenuController.IsBuyMenuOpen ? 0f : 1f;
        _hudGroup.alpha = Mathf.MoveTowards(_hudGroup.alpha, target, Time.unscaledDeltaTime * 8f);
    }

    private void Update()
    {
        UpdateVisibilityUnderBuyMenu();
        if (_brokenFlashText != null && _brokenFlashTimer > 0f)
        {
            _brokenFlashTimer -= Time.unscaledDeltaTime;
            if (_brokenFlashTimer <= 0f)
            {
                _brokenFlashText.gameObject.SetActive(false);
            }
            else
            {
                Color c = _brokenFlashText.color;
                c.a = Mathf.Clamp01(_brokenFlashTimer / 0.45f);
                _brokenFlashText.color = c;
            }
        }
    }

    // Hàm khởi tạo thanh máu (Gọi 1 lần khi bắt đầu game)
    public void SetMaxHealth(float maxHealth)
    {
        this.maxHealth = maxHealth;
        this.currentHealth = maxHealth;

        if (slider != null)
        {
            slider.maxValue = maxHealth;
            slider.value = maxHealth;
        }

        UpdateHealthText();
    }

    // Hàm trừ máu khi bị bắn
    public void TakeDamage(float damage)
    {
        if (currentHealth <= 0) return;

        currentHealth -= damage;
        if (currentHealth < 0) currentHealth = 0;

        if (slider != null)
        {
            slider.value = currentHealth;
        }

        UpdateHealthText();
    }

    // Đặt trực tiếp giá trị máu chuẩn từ Server (PvP Multiplayer)
    public void SetHealth(float health)
    {
        if (maxHealth <= 0f)
            maxHealth = Mathf.Max(100f, health);

        currentHealth = Mathf.Clamp(health, 0f, maxHealth);
        if (slider != null)
        {
            slider.maxValue = maxHealth;
            slider.value = currentHealth;
        }

        UpdateHealthText();
    }

    public void SetArmor(int armor, int maxArmor = 50)
    {
        MaxArmor = Mathf.Max(1, maxArmor);
        CurrentArmor = Mathf.Clamp(armor, 0, MaxArmor);
        EnsureArmorAndMoneyStrip();

        if (_armorFillImg != null)
        {
            _armorFillImg.fillAmount = Mathf.Clamp01((float)CurrentArmor / MaxArmor);
            _armorFillImg.color = CurrentArmor > 0
                ? new Color(0.220f, 0.741f, 0.973f, 1f) // #38BDF8
                : new Color(1f, 1f, 1f, 0.14f);
        }

        if (_armorText != null)
        {
            _armorText.text = CurrentArmor > 0 ? $"AP {CurrentArmor}/{MaxArmor}" : "AP 0";
            _armorText.color = CurrentArmor > 0
                ? new Color(0.49f, 0.85f, 1f, 1f)
                : new Color(1f, 1f, 1f, 0.45f);
        }
    }

    public void SetMoney(int money)
    {
        _hasExplicitMoney = true;
        _currentMoney = Mathf.Max(0, money);
        EnsureArmorAndMoneyStrip();

        if (_moneyText != null)
        {
            string buyKey = KeyBindManager.GetKeyDisplayName(GameAction.BuyMenu);
            string shopWord = GameLocalization.T("MUA ĐỒ", "SHOP");
            _moneyText.text = $"${_currentMoney:N0}  ·  [{buyKey}] {shopWord}";
            _moneyText.color = UITheme.AccentHoney; // [T6] tiền = vàng mật (design token)
        }
    }

    public void TriggerArmorBrokenBanner()
    {
        EnsureArmorAndMoneyStrip();
        if (_brokenFlashText == null)
            return;

        _brokenFlashTimer = 1.65f;
        _brokenFlashText.color = new Color(0.973f, 0.443f, 0.443f, 1f);
        _brokenFlashText.gameObject.SetActive(true);
    }

    private void UpdateHealthText()
    {
        if (healthText != null)
        {
            healthText.text = $"{Mathf.CeilToInt(currentHealth)} / {Mathf.CeilToInt(maxHealth)}";
        }
    }

    private void EnsureArmorAndMoneyStrip()
    {
        if (!showArmorAndMoneyStrip || _stripRect != null)
            return;

        RectTransform healthPanel = transform.parent as RectTransform;
        if (healthPanel == null)
            return;

        TMP_FontAsset fontRef = healthText != null ? healthText.font : null;

        var stripGo = new GameObject("ArmorAndMoneyStrip", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        stripGo.transform.SetParent(healthPanel, false);
        _stripRect = stripGo.GetComponent<RectTransform>();
        _stripRect.anchorMin = new Vector2(0.5f, 1f);
        _stripRect.anchorMax = new Vector2(0.5f, 1f);
        _stripRect.pivot = new Vector2(0.5f, 0f);
        _stripRect.anchoredPosition = new Vector2(0f, 6f);
        _stripRect.sizeDelta = new Vector2(healthPanel.rect.width > 50f ? healthPanel.rect.width : 360f, 40f);

        Image panelImg = healthPanel.GetComponent<Image>();
        Image stripBg = stripGo.GetComponent<Image>();
        if (panelImg != null && panelImg.sprite != null)
        {
            stripBg.sprite = panelImg.sprite;
            stripBg.type = Image.Type.Sliced;
            stripBg.pixelsPerUnitMultiplier = 2.0f;
            stripBg.color = panelImg.color;
        }
        else
        {
            stripBg.color = new Color(0.08f, 0.06f, 0.05f, 0.78f);
        }
        stripBg.raycastTarget = false;

        // Armor Fill Bar (Left half)
        var trackGo = new GameObject("ArmorTrack", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        trackGo.transform.SetParent(_stripRect, false);
        var trackRect = trackGo.GetComponent<RectTransform>();
        trackRect.anchorMin = new Vector2(0f, 0.5f);
        trackRect.anchorMax = new Vector2(0f, 0.5f);
        trackRect.pivot = new Vector2(0f, 0.5f);
        trackRect.anchoredPosition = new Vector2(14f, -8f);
        trackRect.sizeDelta = new Vector2(150f, 8f);
        var trackImg = trackGo.GetComponent<Image>();
        trackImg.color = new Color(1f, 1f, 1f, 0.14f);
        trackImg.raycastTarget = false;

        var fillGo = new GameObject("ArmorFill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        fillGo.transform.SetParent(trackRect, false);
        var fillRect = fillGo.GetComponent<RectTransform>();
        fillRect.anchorMin = Vector2.zero;
        fillRect.anchorMax = Vector2.one;
        fillRect.offsetMin = Vector2.zero;
        fillRect.offsetMax = Vector2.zero;
        _armorFillImg = fillGo.GetComponent<Image>();
        _armorFillImg.sprite = CreateWhiteSprite();
        _armorFillImg.type = Image.Type.Filled;
        _armorFillImg.fillMethod = Image.FillMethod.Horizontal;
        _armorFillImg.fillOrigin = (int)Image.OriginHorizontal.Left;
        _armorFillImg.fillAmount = 0f;
        _armorFillImg.color = new Color(0.220f, 0.741f, 0.973f, 1f);
        _armorFillImg.raycastTarget = false;

        _armorText = CreateStripLabel(_stripRect, "ArmorLabel", "AP 0", fontRef, 13f, TextAlignmentOptions.Left,
            new Vector2(14f, 8f), new Vector2(155f, 18f), new Color(1f, 1f, 1f, 0.55f));

        _moneyText = CreateStripLabel(_stripRect, "MoneyLabel", _hasExplicitMoney ? $"${_currentMoney:N0}" : "$1,000", fontRef, 14f, TextAlignmentOptions.Right,
            new Vector2(174f, 0f), new Vector2(172f, 26f), new Color(0.431f, 0.906f, 0.718f, 1f));

        _brokenFlashText = CreateStripLabel(_stripRect, "ArmorBrokenFlash", "ARMOR BROKEN!", fontRef, 14f, TextAlignmentOptions.Center,
            new Vector2(0f, 34f), new Vector2(260f, 22f), new Color(0.973f, 0.443f, 0.443f, 1f));
        _brokenFlashText.gameObject.SetActive(false);

        SetArmor(CurrentArmor, MaxArmor);
    }

    private static TextMeshProUGUI CreateStripLabel(
        RectTransform parent,
        string name,
        string initialText,
        TMP_FontAsset font,
        float fontSize,
        TextAlignmentOptions align,
        Vector2 anchoredPos,
        Vector2 size,
        Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        bool centered = align == TextAlignmentOptions.Center;
        rect.anchorMin = centered ? new Vector2(0.5f, 0.5f) : new Vector2(0f, 0.5f);
        rect.anchorMax = rect.anchorMin;
        rect.pivot = centered ? new Vector2(0.5f, 0.5f) : new Vector2(0f, 0.5f);
        rect.anchoredPosition = anchoredPos;
        rect.sizeDelta = size;

        var tmp = go.GetComponent<TextMeshProUGUI>();
        if (font != null) tmp.font = font;
        tmp.fontSize = fontSize;
        tmp.fontStyle = FontStyles.Bold;
        tmp.alignment = align;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Truncate;
        tmp.color = color;
        tmp.text = initialText;
        tmp.raycastTarget = false;
        return tmp;
    }

    private static Sprite _cachedWhiteSprite;
    private static Sprite CreateWhiteSprite()
    {
        if (_cachedWhiteSprite != null) return _cachedWhiteSprite;
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        tex.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
        tex.Apply();
        _cachedWhiteSprite = Sprite.Create(tex, new Rect(0f, 0f, 2f, 2f), new Vector2(0.5f, 0.5f));
        return _cachedWhiteSprite;
    }
}