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
    [SerializeField] private Button audioTabButton;
    [SerializeField] private Button videoTabButton;
    [SerializeField] private GameObject controlsTabContent;
    [SerializeField] private GameObject audioTabContent;
    [SerializeField] private GameObject videoTabContent;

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

    private List<GameSettingsManager.ResolutionOption> _resolutions = new List<GameSettingsManager.ResolutionOption>();
    private CanvasGroup _canvasGroup;
    private GameManager _gameManager;
    private TrainingManager _trainingManager;
    private bool _isRefreshingUI;
    private bool _listenersBound;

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
        SelectTab(0);
        RefreshUIFromSettings();

        if (GameSettingsManager.Instance != null)
            GameSettingsManager.Instance.OnSettingsChanged += HandleExternalSettingsChanged;
    }

    private void OnDestroy()
    {
        if (GameSettingsManager.Instance != null)
            GameSettingsManager.Instance.OnSettingsChanged -= HandleExternalSettingsChanged;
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
        if (audioTabContent != null) audioTabContent.SetActive(tabIndex == 1);
        if (videoTabContent != null) videoTabContent.SetActive(tabIndex == 2);

        SetTabVisual(controlsTabButton, tabIndex == 0);
        SetTabVisual(audioTabButton, tabIndex == 1);
        SetTabVisual(videoTabButton, tabIndex == 2);

        if (tabIndex == 2 && videoFeedbackText != null)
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
        if (audioTabButton != null) audioTabButton.onClick.AddListener(() => SelectTab(1));
        if (videoTabButton != null) videoTabButton.onClick.AddListener(() => SelectTab(2));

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
        RefreshUIFromSettings();
        if (videoFeedbackText != null)
            videoFeedbackText.text = "Đã khôi phục cài đặt mặc định.";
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
