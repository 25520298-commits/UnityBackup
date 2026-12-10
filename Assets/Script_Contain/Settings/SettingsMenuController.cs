using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Reusable controller for SettingsMenuPanel.prefab across Training Ground, MainMenuUI, and future Online scenes.
/// Handles 3 tabs (Controls / Audio / Video), optional Training Bot controls when TrainingManager is present,
/// and double-listener protection with TrainingManager & GameManager.
/// </summary>
public class SettingsMenuController : MonoBehaviour
{
    [Header("Tabs")]
    [SerializeField] private Button controlsTabButton;
    [SerializeField] private Button keybindsTabButton;
    [SerializeField] private Button audioTabButton;
    [SerializeField] private Button videoTabButton;
    [SerializeField] private GameObject controlsTabContent;
    [SerializeField] private GameObject keybindsTabContent;
    [SerializeField] private GameObject audioTabContent;
    [SerializeField] private GameObject videoTabContent;

    [Header("Keybinds Tab")]
    [SerializeField] private RectTransform keybindRowsContainer;
    [SerializeField] private TextMeshProUGUI keybindFeedbackText;
    [SerializeField] private Button resetKeybindsButton;
    [SerializeField] private TMP_FontAsset keybindFontAsset;

    [Header("Controls Tab")]
    [SerializeField] private Slider sensitivitySlider;
    [SerializeField] private TextMeshProUGUI sensitivityValueText;
    [SerializeField] private Toggle invertYToggle;

    [Header("Training Controls (Auto-shown only when TrainingManager exists)")]
    [SerializeField] private GameObject trainingSectionRoot;
    [SerializeField] private Toggle moveBotsToggle;
    [SerializeField] private Toggle shootBotsToggle;
    [SerializeField] private Button spawnBotButton;
    [SerializeField] private Button clearBotsButton;

    [Header("Audio Tab")]
    [SerializeField] private Slider masterSlider;
    [SerializeField] private TextMeshProUGUI masterValueText;
    [SerializeField] private Slider sfxSlider;
    [SerializeField] private TextMeshProUGUI sfxValueText;
    [SerializeField] private Slider bgmSlider;
    [SerializeField] private TextMeshProUGUI bgmValueText;

    [Header("Video Tab")]
    [SerializeField] private TMP_Dropdown resolutionDropdown;
    [SerializeField] private TMP_Dropdown displayModeDropdown;
    [SerializeField] private Button applyVideoButton;
    [SerializeField] private TextMeshProUGUI videoFeedbackText;

    [Header("Bottom Actions")]
    [SerializeField] private Button resumeButton;
    [SerializeField] private Button resetDefaultsButton;
    [SerializeField] private Button mainMenuButton;
    [SerializeField] private string mainMenuSceneName = "MainMenuUI";

    private static readonly Color TabActiveBg = new Color(0.965f, 0.580f, 0.463f, 0.28f);
    private static readonly Color TabInactiveBg = new Color(1f, 1f, 1f, 0.08f);
    private static readonly Color TabActiveText = new Color(1f, 1f, 1f, 1f);
    private static readonly Color TabInactiveText = new Color(1f, 1f, 1f, 0.68f);

    private readonly Dictionary<GameAction, TextMeshProUGUI> _keybindValueTexts = new Dictionary<GameAction, TextMeshProUGUI>();
    private readonly Dictionary<GameAction, Image> _keybindButtonBgs = new Dictionary<GameAction, Image>();
    private List<GameSettingsManager.ResolutionOption> _resolutions = new List<GameSettingsManager.ResolutionOption>();
    private CanvasGroup _canvasGroup;
    private GameManager _gameManager;
    private TrainingManager _trainingManager;
    private bool _isRefreshingUI;
    private bool _listenersBound;
    private bool _keybindRowsBuilt;

    private void Awake()
    {
        _canvasGroup = GetComponent<CanvasGroup>();
    }

    private void Start()
    {
        _gameManager = FindFirstObjectByType<GameManager>();
        _trainingManager = FindFirstObjectByType<TrainingManager>();

        SetupSceneContextVisibility();
        BindUIListeners();
        BuildKeybindRowsIfNeeded();
        SelectTab(0);
        RefreshUIFromSettings();

        if (GameSettingsManager.Instance != null)
            GameSettingsManager.Instance.OnSettingsChanged += HandleExternalSettingsChanged;
        if (KeyBindManager.EnsureInstance() != null)
            KeyBindManager.Instance.OnBindingsChanged += RefreshKeybindLabels;
    }

    private void OnDestroy()
    {
        if (GameSettingsManager.Instance != null)
            GameSettingsManager.Instance.OnSettingsChanged -= HandleExternalSettingsChanged;
        if (KeyBindManager.Instance != null)
            KeyBindManager.Instance.OnBindingsChanged -= RefreshKeybindLabels;
    }

    private void Update()
    {
        // Khi mở Settings trên MainMenu (không có GameManager), hỗ trợ bấm ESC để đóng
        if (_gameManager == null && _canvasGroup != null && _canvasGroup.alpha > 0.5f)
        {
            if (Input.GetKeyDown(KeyCode.Escape) && !KeyBindManager.IsListeningForKey && !KeyBindManager.WasCancelledThisFrame)
                ClosePanel();
        }
    }

    public void OpenPanel()
    {
        RefreshUIFromSettings();

        if (_gameManager != null)
        {
            _gameManager.PauseGame();
            return;
        }

        if (_canvasGroup == null) _canvasGroup = GetComponent<CanvasGroup>();
        if (_canvasGroup != null)
        {
            _canvasGroup.alpha = 1f;
            _canvasGroup.interactable = true;
            _canvasGroup.blocksRaycasts = true;
        }
        transform.SetAsLastSibling();
    }

    public void ClosePanel()
    {
        if (KeyBindManager.IsListeningForKey && KeyBindManager.Instance != null)
            KeyBindManager.Instance.CancelListening();

        if (GameSettingsManager.Instance != null)
            _ = GameSettingsManager.Instance.TrySyncSettingsToNakamaAsync();

        if (_gameManager != null)
        {
            _gameManager.ResumeGame();
            return;
        }

        if (_canvasGroup == null) _canvasGroup = GetComponent<CanvasGroup>();
        if (_canvasGroup != null)
        {
            _canvasGroup.alpha = 0f;
            _canvasGroup.interactable = false;
            _canvasGroup.blocksRaycasts = false;
        }
    }

    public void SelectTab(int tabIndex)
    {
        if (controlsTabContent != null) controlsTabContent.SetActive(tabIndex == 0);
        if (keybindsTabContent != null) keybindsTabContent.SetActive(tabIndex == 1);
        if (audioTabContent != null) audioTabContent.SetActive(tabIndex == 2);
        if (videoTabContent != null) videoTabContent.SetActive(tabIndex == 3);

        SetTabVisual(controlsTabButton, tabIndex == 0);
        SetTabVisual(keybindsTabButton, tabIndex == 1);
        SetTabVisual(audioTabButton, tabIndex == 2);
        SetTabVisual(videoTabButton, tabIndex == 3);

        if (tabIndex == 1)
            RefreshKeybindLabels();

        if (tabIndex == 3 && videoFeedbackText != null)
            videoFeedbackText.text = string.Empty;
    }

    public void RefreshUIFromSettings()
    {
        var settings = GameSettingsManager.EnsureInstance();
        _isRefreshingUI = true;
        try
        {
            if (sensitivitySlider != null)
            {
                sensitivitySlider.minValue = GameSettingsManager.MinSensitivity;
                sensitivitySlider.maxValue = GameSettingsManager.MaxSensitivity;
                sensitivitySlider.SetValueWithoutNotify(settings.MouseSensitivity);
            }
            UpdateSensitivityLabel(settings.MouseSensitivity);

            if (invertYToggle != null)
                invertYToggle.SetIsOnWithoutNotify(settings.InvertY);

            if (masterSlider != null)
            {
                masterSlider.minValue = 0f;
                masterSlider.maxValue = 1f;
                masterSlider.SetValueWithoutNotify(settings.MasterVolume);
            }
            UpdatePercentLabel(masterValueText, settings.MasterVolume);

            if (sfxSlider != null)
            {
                sfxSlider.minValue = 0f;
                sfxSlider.maxValue = 1f;
                sfxSlider.SetValueWithoutNotify(settings.SfxVolume);
            }
            UpdatePercentLabel(sfxValueText, settings.SfxVolume);

            if (bgmSlider != null)
            {
                bgmSlider.minValue = 0f;
                bgmSlider.maxValue = 1f;
                bgmSlider.SetValueWithoutNotify(settings.BgmVolume);
            }
            UpdatePercentLabel(bgmValueText, settings.BgmVolume);

            PopulateVideoDropdowns(settings);
            RefreshKeybindLabels();
        }
        finally
        {
            _isRefreshingUI = false;
        }
    }

    private void SetupSceneContextVisibility()
    {
        bool hasTraining = _trainingManager != null;
        if (trainingSectionRoot != null)
            trainingSectionRoot.SetActive(hasTraining);

        if (mainMenuButton != null)
        {
            bool inMainMenu = SceneManager.GetActiveScene().name == mainMenuSceneName;
            mainMenuButton.gameObject.SetActive(!inMainMenu);
        }
    }

    private void BindUIListeners()
    {
        if (_listenersBound) return;
        _listenersBound = true;

        if (controlsTabButton != null) controlsTabButton.onClick.AddListener(() => SelectTab(0));
        if (keybindsTabButton != null) keybindsTabButton.onClick.AddListener(() => SelectTab(1));
        if (audioTabButton != null) audioTabButton.onClick.AddListener(() => SelectTab(2));
        if (videoTabButton != null) videoTabButton.onClick.AddListener(() => SelectTab(3));
        if (resetKeybindsButton != null) resetKeybindsButton.onClick.AddListener(OnResetKeybindsOnlyClicked);

        // Guard against double-binding sensitivitySlider if GameManager already listens to the exact same slider
        bool gmOwnsSensitivitySlider = _gameManager != null && _gameManager.sensitivitySlider == sensitivitySlider;
        if (sensitivitySlider != null && !gmOwnsSensitivitySlider)
            sensitivitySlider.onValueChanged.AddListener(OnSensitivitySliderChanged);

        if (invertYToggle != null)
            invertYToggle.onValueChanged.AddListener(OnInvertYToggled);

        if (masterSlider != null) masterSlider.onValueChanged.AddListener(OnMasterSliderChanged);
        if (sfxSlider != null) sfxSlider.onValueChanged.AddListener(OnSfxSliderChanged);
        if (bgmSlider != null) bgmSlider.onValueChanged.AddListener(OnBgmSliderChanged);

        if (applyVideoButton != null) applyVideoButton.onClick.AddListener(OnApplyVideoClicked);
        if (resetDefaultsButton != null) resetDefaultsButton.onClick.AddListener(OnResetDefaultsClicked);

        // Guard against double-binding resumeButton / mainMenuButton if TrainingManager owns them
        bool tmOwnsResume = _trainingManager != null && _trainingManager.closeButton == resumeButton;
        if (resumeButton != null && !tmOwnsResume)
            resumeButton.onClick.AddListener(ClosePanel);

        bool tmOwnsMainMenu = _trainingManager != null && _trainingManager.exitButton == mainMenuButton;
        if (mainMenuButton != null && !tmOwnsMainMenu)
            mainMenuButton.onClick.AddListener(OnReturnToMainMenuClicked);
    }

    private void PopulateVideoDropdowns(GameSettingsManager settings)
    {
        if (resolutionDropdown != null)
        {
            _resolutions = settings.GetAvailableResolutions();
            resolutionDropdown.ClearOptions();
            var labels = new List<string>(_resolutions.Count);
            int selectedIndex = 0;

            for (int i = 0; i < _resolutions.Count; i++)
            {
                labels.Add(_resolutions[i].Label);
                if (_resolutions[i].width == settings.ResolutionWidth &&
                    _resolutions[i].height == settings.ResolutionHeight)
                {
                    selectedIndex = i;
                }
            }

            resolutionDropdown.AddOptions(labels);
            resolutionDropdown.SetValueWithoutNotify(selectedIndex);
            resolutionDropdown.RefreshShownValue();
        }

        if (displayModeDropdown != null)
        {
            displayModeDropdown.ClearOptions();
            displayModeDropdown.AddOptions(new List<string>
            {
                "Không viền (Borderless)",
                "Toàn màn hình (Fullscreen)",
                "Cửa sổ (Windowed)"
            });

            int modeIndex = settings.DisplayMode switch
            {
                FullScreenMode.ExclusiveFullScreen => 1,
                FullScreenMode.Windowed => 2,
                _ => 0
            };
            displayModeDropdown.SetValueWithoutNotify(modeIndex);
            displayModeDropdown.RefreshShownValue();
        }
    }

    private void OnSensitivitySliderChanged(float val)
    {
        if (_isRefreshingUI) return;
        GameSettingsManager.EnsureInstance().SetMouseSensitivity(val);
        UpdateSensitivityLabel(val);
    }

    private void OnInvertYToggled(bool isOn)
    {
        if (_isRefreshingUI) return;
        GameSettingsManager.EnsureInstance().SetInvertY(isOn);
    }

    private void OnMasterSliderChanged(float val)
    {
        if (_isRefreshingUI) return;
        GameSettingsManager.EnsureInstance().SetMasterVolume(val);
        UpdatePercentLabel(masterValueText, val);
    }

    private void OnSfxSliderChanged(float val)
    {
        if (_isRefreshingUI) return;
        GameSettingsManager.EnsureInstance().SetSfxVolume(val);
        UpdatePercentLabel(sfxValueText, val);
    }

    private void OnBgmSliderChanged(float val)
    {
        if (_isRefreshingUI) return;
        GameSettingsManager.EnsureInstance().SetBgmVolume(val);
        UpdatePercentLabel(bgmValueText, val);
    }

    private void OnApplyVideoClicked()
    {
        var settings = GameSettingsManager.EnsureInstance();
        int width = settings.ResolutionWidth;
        int height = settings.ResolutionHeight;
        int refresh = settings.RefreshRate;

        if (resolutionDropdown != null && _resolutions.Count > 0)
        {
            int idx = Mathf.Clamp(resolutionDropdown.value, 0, _resolutions.Count - 1);
            width = _resolutions[idx].width;
            height = _resolutions[idx].height;
            refresh = _resolutions[idx].refreshRate;
        }

        FullScreenMode mode = FullScreenMode.FullScreenWindow;
        if (displayModeDropdown != null)
        {
            mode = displayModeDropdown.value switch
            {
                1 => FullScreenMode.ExclusiveFullScreen,
                2 => FullScreenMode.Windowed,
                _ => FullScreenMode.FullScreenWindow
            };
        }

        settings.ApplyVideoSettings(width, height, refresh, mode, save: true);
        if (videoFeedbackText != null)
            videoFeedbackText.text = $"Đã áp dụng: {width}x{height} ({refresh}Hz)";
    }

    private void OnResetDefaultsClicked()
    {
        GameSettingsManager.EnsureInstance().ResetToDefaults();
        KeyBindManager.EnsureInstance().ResetToDefaults();
        RefreshUIFromSettings();
        if (videoFeedbackText != null)
            videoFeedbackText.text = "Đã khôi phục cài đặt mặc định.";
        if (keybindFeedbackText != null)
            keybindFeedbackText.text = "Đã đặt lại phím mặc định.";
    }

    private void OnResetKeybindsOnlyClicked()
    {
        KeyBindManager.EnsureInstance().ResetToDefaults();
        RefreshKeybindLabels();
        if (keybindFeedbackText != null)
            keybindFeedbackText.text = "Đã đặt lại toàn bộ phím về mặc định.";
    }

    private void BuildKeybindRowsIfNeeded()
    {
        if (_keybindRowsBuilt || keybindRowsContainer == null)
            return;
        _keybindRowsBuilt = true;

        for (int i = keybindRowsContainer.childCount - 1; i >= 0; i--)
            Destroy(keybindRowsContainer.GetChild(i).gameObject);

        TMP_FontAsset font = keybindFontAsset != null
            ? keybindFontAsset
            : (sensitivityValueText != null ? sensitivityValueText.font : TMP_Settings.defaultFontAsset);

        System.Array actions = System.Enum.GetValues(typeof(GameAction));
        for (int i = 0; i < actions.Length; i++)
        {
            GameAction act = (GameAction)actions.GetValue(i);

            var rowGo = new GameObject($"KeyRow_{act}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
            rowGo.transform.SetParent(keybindRowsContainer, false);
            var rowRect = rowGo.GetComponent<RectTransform>();
            rowRect.sizeDelta = new Vector2(0f, 44f);
            var le = rowGo.GetComponent<LayoutElement>();
            le.preferredHeight = 44f;
            le.minHeight = 44f;

            var rowImg = rowGo.GetComponent<Image>();
            rowImg.color = (i % 2 == 0) ? new Color(1f, 1f, 1f, 0.06f) : new Color(1f, 1f, 1f, 0.025f);
            rowImg.raycastTarget = false;

            // Action Label
            var lblGo = new GameObject("ActionLabel", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            lblGo.transform.SetParent(rowRect, false);
            var lblRect = lblGo.GetComponent<RectTransform>();
            lblRect.anchorMin = new Vector2(0f, 0f);
            lblRect.anchorMax = new Vector2(1f, 1f);
            lblRect.offsetMin = new Vector2(16f, 2f);
            lblRect.offsetMax = new Vector2(-220f, -2f);
            var lblTmp = lblGo.GetComponent<TextMeshProUGUI>();
            lblTmp.font = font;
            lblTmp.fontSize = 17f;
            lblTmp.alignment = TextAlignmentOptions.MidlineLeft;
            lblTmp.textWrappingMode = TextWrappingModes.NoWrap;
            lblTmp.overflowMode = TextOverflowModes.Truncate;
            lblTmp.color = Color.white;
            lblTmp.text = KeyBindManager.GetActionDisplayName(act);
            lblTmp.raycastTarget = false;

            // Key Rebind Button
            var btnGo = new GameObject("KeyButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            btnGo.transform.SetParent(rowRect, false);
            var btnRect = btnGo.GetComponent<RectTransform>();
            btnRect.anchorMin = new Vector2(1f, 0.5f);
            btnRect.anchorMax = new Vector2(1f, 0.5f);
            btnRect.pivot = new Vector2(1f, 0.5f);
            btnRect.anchoredPosition = new Vector2(-12f, 0f);
            btnRect.sizeDelta = new Vector2(190f, 34f);

            var btnImg = btnGo.GetComponent<Image>();
            btnImg.color = TabInactiveBg;

            var btn = btnGo.GetComponent<Button>();
            btn.targetGraphic = btnImg;

            var valGo = new GameObject("KeyText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            valGo.transform.SetParent(btnRect, false);
            var valRect = valGo.GetComponent<RectTransform>();
            valRect.anchorMin = Vector2.zero;
            valRect.anchorMax = Vector2.one;
            valRect.offsetMin = new Vector2(8f, 2f);
            valRect.offsetMax = new Vector2(-8f, -2f);
            var valTmp = valGo.GetComponent<TextMeshProUGUI>();
            valTmp.font = font;
            valTmp.fontSize = 16f;
            valTmp.fontStyle = FontStyles.Bold;
            valTmp.alignment = TextAlignmentOptions.Center;
            valTmp.textWrappingMode = TextWrappingModes.NoWrap;
            valTmp.overflowMode = TextOverflowModes.Truncate;
            valTmp.color = Color.white;
            valTmp.raycastTarget = false;

            GameAction captured = act;
            btn.onClick.AddListener(() => HandleRebindButtonClicked(captured));

            _keybindValueTexts[act] = valTmp;
            _keybindButtonBgs[act] = btnImg;
        }

        GameAudioManager.BindButtonsInHierarchy(keybindRowsContainer.gameObject);
        RefreshKeybindLabels();
    }

    private void HandleRebindButtonClicked(GameAction action)
    {
        if (keybindFeedbackText != null)
            keybindFeedbackText.text = $"Đang chờ phím cho [{KeyBindManager.GetActionDisplayName(action)}]... (ESC để hủy)";

        KeyBindManager.EnsureInstance().BeginListening(action, msg =>
        {
            if (keybindFeedbackText != null)
                keybindFeedbackText.text = msg;
            RefreshKeybindLabels();
        });
        RefreshKeybindLabels();
    }

    private void RefreshKeybindLabels()
    {
        if (!_keybindRowsBuilt)
            BuildKeybindRowsIfNeeded();

        foreach (var kvp in _keybindValueTexts)
        {
            GameAction act = kvp.Key;
            TextMeshProUGUI tmp = kvp.Value;
            if (tmp == null) continue;

            bool listeningThis = KeyBindManager.IsListeningForKey && KeyBindManager.ListeningAction == act;
            tmp.text = listeningThis ? "Press any key..." : KeyBindManager.GetKeyDisplayName(act);
            tmp.color = listeningThis ? new Color(1f, 0.894f, 0.839f, 1f) : Color.white;

            if (_keybindButtonBgs.TryGetValue(act, out Image bg) && bg != null)
                bg.color = listeningThis ? TabActiveBg : TabInactiveBg;
        }
    }

    private async void OnReturnToMainMenuClicked()
    {
        if (GameSettingsManager.Instance != null)
            _ = GameSettingsManager.Instance.TrySyncSettingsToNakamaAsync();

        if (NakamaManager.Instance != null && NakamaManager.Instance.IsInMatch)
        {
            try
            {
                await NakamaManager.Instance.LeaveMatchAsync();
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[SettingsMenuController] Lỗi LeaveMatchAsync: {ex.Message}");
            }
        }

        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
        if (!string.IsNullOrEmpty(mainMenuSceneName))
            SceneManager.LoadScene(mainMenuSceneName);
    }

    private void HandleExternalSettingsChanged()
    {
        if (!_isRefreshingUI)
            RefreshUIFromSettings();
    }

    private void UpdateSensitivityLabel(float value)
    {
        if (sensitivityValueText != null)
            sensitivityValueText.text = value.ToString("F2");
    }

    private static void UpdatePercentLabel(TextMeshProUGUI label, float value)
    {
        if (label != null)
            label.text = $"{Mathf.RoundToInt(Mathf.Clamp01(value) * 100f)}%";
    }

    private static void SetTabVisual(Button btn, bool active)
    {
        if (btn == null) return;
        var img = btn.GetComponent<Image>();
        if (img != null) img.color = active ? TabActiveBg : TabInactiveBg;

        var txt = btn.GetComponentInChildren<TextMeshProUGUI>(true);
        if (txt != null) txt.color = active ? TabActiveText : TabInactiveText;
    }
}
