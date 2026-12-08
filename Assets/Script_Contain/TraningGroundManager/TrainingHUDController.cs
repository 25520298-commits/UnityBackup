using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Manages Training Ground In-Game HUD elements:
/// Hitmarker feedback, live session timer, kills/shots/hits/accuracy stats,
/// toggleable keybind hints (F1), stats reset (F5 / button), and Placing Mode banner.
/// </summary>
public class TrainingHUDController : MonoBehaviour
{
    [Header("Hitmarker")]
    [SerializeField] private CanvasGroup hitmarkerGroup;
    [SerializeField] private Image hitmarkerImage;
    [SerializeField] private Color hitColor = new Color(1f, 0.96f, 0.94f, 1f);
    [SerializeField] private Color headshotColor = new Color(1f, 0.878f, 0.278f, 1f);
    [SerializeField] private Color killColor = new Color(0.965f, 0.580f, 0.463f, 1f);
    [SerializeField] private float hitmarkerDuration = 0.14f;

    [Header("Training Stats Panel")]
    [SerializeField] private TextMeshProUGUI timerText;
    [SerializeField] private TextMeshProUGUI killsText;
    [SerializeField] private TextMeshProUGUI shotsHitsText;
    [SerializeField] private TextMeshProUGUI accuracyText;
    [SerializeField] private Button resetStatsButton;

    [Header("Hints & Placing Banner")]
    [SerializeField] private GameObject hintsPanelRoot;
    [SerializeField] private GameObject placingModeBanner;

    private GameManager _gameManager;
    private TrainingManager _trainingManager;

    private float _elapsedSeconds;
    private int _shotsFired;
    private int _hitsLanded;
    private int _botsEliminated;
    private float _hitmarkerTimer;

    private void Awake()
    {
        _gameManager = FindFirstObjectByType<GameManager>();
        _trainingManager = FindFirstObjectByType<TrainingManager>();

        if (hitmarkerGroup != null)
            hitmarkerGroup.alpha = 0f;

        if (placingModeBanner != null)
            placingModeBanner.SetActive(false);

        if (resetStatsButton != null)
            resetStatsButton.onClick.AddListener(ResetStats);
    }

    private void OnEnable()
    {
        Shooting.OnShotFired += HandleShotFired;
        EnemyController.OnEnemyHitDetailed += HandleEnemyHitDetailed;
        EnemyController.OnEnemyKilled += HandleEnemyKilled;
        RefreshStatsUI();
    }

    private void OnDisable()
    {
        Shooting.OnShotFired -= HandleShotFired;
        EnemyController.OnEnemyHitDetailed -= HandleEnemyHitDetailed;
        EnemyController.OnEnemyKilled -= HandleEnemyKilled;
    }

    private void Update()
    {
        bool menuOpen = _gameManager != null && _gameManager.isMenuOpen;
        if (!menuOpen)
        {
            _elapsedSeconds += Time.deltaTime;
            UpdateTimerUI();
        }

        if (Input.GetKeyDown(KeyCode.F1) && hintsPanelRoot != null)
            hintsPanelRoot.SetActive(!hintsPanelRoot.activeSelf);

        if (Input.GetKeyDown(KeyCode.F5))
            ResetStats();

        if (placingModeBanner != null)
        {
            bool placing = _trainingManager != null && _trainingManager.IsPlacingModeActive;
            if (placingModeBanner.activeSelf != placing)
                placingModeBanner.SetActive(placing);
        }

        UpdateHitmarker();
    }

    public void ResetStats()
    {
        _elapsedSeconds = 0f;
        _shotsFired = 0;
        _hitsLanded = 0;
        _botsEliminated = 0;
        RefreshStatsUI();
    }

    private void HandleShotFired()
    {
        _shotsFired++;
        RefreshStatsUI();
    }

    private void HandleEnemyHitDetailed(float _, bool isHeadshot)
    {
        _hitsLanded++;
        TriggerHitmarker(isKill: false, isHeadshot: isHeadshot);
        RefreshStatsUI();
    }

    private void HandleEnemyKilled()
    {
        _botsEliminated++;
        TriggerHitmarker(isKill: true, isHeadshot: false);
        RefreshStatsUI();
    }

    private void TriggerHitmarker(bool isKill, bool isHeadshot)
    {
        _hitmarkerTimer = hitmarkerDuration;
        if (hitmarkerImage != null)
            hitmarkerImage.color = isKill ? killColor : (isHeadshot ? headshotColor : hitColor);
        if (hitmarkerGroup != null)
        {
            hitmarkerGroup.alpha = 1f;
            hitmarkerGroup.transform.localScale = Vector3.one * (isHeadshot ? 1.32f : (isKill ? 1.28f : 1.08f));
        }
    }

    private void UpdateHitmarker()
    {
        if (_hitmarkerTimer <= 0f || hitmarkerGroup == null) return;

        _hitmarkerTimer -= Time.unscaledDeltaTime;
        float t = Mathf.Clamp01(_hitmarkerTimer / Mathf.Max(0.01f, hitmarkerDuration));
        hitmarkerGroup.alpha = t;
        hitmarkerGroup.transform.localScale = Vector3.Lerp(Vector3.one * 0.92f, Vector3.one * 1.15f, t);

        if (_hitmarkerTimer <= 0f)
        {
            hitmarkerGroup.alpha = 0f;
            hitmarkerGroup.transform.localScale = Vector3.one;
        }
    }

    private void RefreshStatsUI()
    {
        UpdateTimerUI();

        if (killsText != null)
            killsText.text = _botsEliminated.ToString();

        if (shotsHitsText != null)
            shotsHitsText.text = $"{_hitsLanded} / {_shotsFired}";

        if (accuracyText != null)
        {
            float acc = _shotsFired > 0 ? (_hitsLanded * 100f / _shotsFired) : 0f;
            accuracyText.text = $"{acc:F1}%";
        }
    }

    private void UpdateTimerUI()
    {
        if (timerText == null) return;
        int totalSec = Mathf.FloorToInt(_elapsedSeconds);
        int mins = totalSec / 60;
        int secs = totalSec % 60;
        timerText.text = $"{mins:00}:{secs:00}";
    }
}
