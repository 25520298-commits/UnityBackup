using UnityEngine;
using UnityEngine.UI;

public class GameManager : MonoBehaviour
{
    [Header("Camera Sensitivity Settings")]
    public float mouseSensitivity = 1f; 
    public float sensitivityMultiplier = 50f; 
    public bool invertY = true; 

    [Header("UI Settings")]
    public GameObject trainingMenuPanel; 
    public Slider sensitivitySlider; 
    public TMPro.TextMeshProUGUI sensitivityValueText;

    // Biến này để Shooting kiểm tra xem Menu có đang mở không
    public bool isMenuOpen { get; private set; } = false;
    public bool IsGameplayPaused => isMenuOpen || BuyMenuController.IsBuyMenuOpen || InMatchChatController.IsChatOpen || KeyBindManager.IsListeningForKey;

    private CanvasGroup trainingMenuCanvasGroup;
    private Unity.Cinemachine.CinemachineInputAxisController inputAxisController;
    private Unity.Cinemachine.CinemachineOrbitalFollow orbitalFollow;
    private Shooting playerShooting;
    private Rigidbody playerRigidbody;
    private TrainingManager trainingManager;
    private GetHit playerGetHit;

    void Start()
    {
        EnsureInputAxisController();
        playerShooting = FindFirstObjectByType<Shooting>();
        playerRigidbody = playerShooting != null ? playerShooting.transform.root.GetComponent<Rigidbody>() : null;
        trainingManager = FindFirstObjectByType<TrainingManager>();
        playerGetHit = playerShooting != null ? playerShooting.transform.root.GetComponent<GetHit>() : FindFirstObjectByType<GetHit>();

        var settings = GameSettingsManager.EnsureInstance();
        mouseSensitivity = settings.MouseSensitivity;
        invertY = settings.InvertY;
        settings.OnSettingsChanged += HandleGlobalSettingsChanged;

        if (sensitivitySlider != null)
        {
            sensitivitySlider.minValue = GameSettingsManager.MinSensitivity;
            sensitivitySlider.maxValue = GameSettingsManager.MaxSensitivity;
            sensitivitySlider.SetValueWithoutNotify(mouseSensitivity);
            sensitivitySlider.onValueChanged.AddListener(SetSensitivity);
        }

        settings.ApplySensitivityToActiveScene();
        UpdateSensitivityText();

        if (trainingMenuPanel != null)
        {
            trainingMenuCanvasGroup = trainingMenuPanel.GetComponent<CanvasGroup>();
            if (trainingMenuCanvasGroup == null)
                trainingMenuCanvasGroup = trainingMenuPanel.AddComponent<CanvasGroup>();
            trainingMenuCanvasGroup.alpha = 0f;
            trainingMenuCanvasGroup.interactable = false;
            trainingMenuCanvasGroup.blocksRaycasts = false;
        }

        SetCursorState(false);
        EnsureCameraWallCollision();
    }

    private void EnsureCameraWallCollision()
    {
        var vcams = FindObjectsByType<Unity.Cinemachine.CinemachineCamera>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        int envLayer = LayerMask.NameToLayer("Environment");
        LayerMask collideMask = envLayer >= 0 ? (1 << envLayer) : (~0 & ~(1 << 2) & ~(1 << 5));

        for (int i = 0; i < vcams.Length; i++)
        {
            var vcam = vcams[i];
            if (vcam == null) continue;

            var deoccluder = vcam.GetComponent<Unity.Cinemachine.CinemachineDeoccluder>();
            if (deoccluder == null)
                deoccluder = vcam.gameObject.AddComponent<Unity.Cinemachine.CinemachineDeoccluder>();

            deoccluder.CollideAgainst = collideMask;
            deoccluder.IgnoreTag = "Player";
            deoccluder.TransparentLayers = 0;
            deoccluder.MinimumDistanceFromTarget = 1.5f;

            var ao = deoccluder.AvoidObstacles;
            ao.Enabled = true;
            ao.DistanceLimit = 0f;
            ao.MinimumOcclusionTime = 0f;
            ao.CameraRadius = 1.25f;
            ao.Strategy = Unity.Cinemachine.CinemachineDeoccluder.ObstacleAvoidance.ResolutionStrategy.PullCameraForward;
            ao.MaximumEffort = 5;
            ao.SmoothingTime = 0f;
            ao.Damping = 0.2f;
            ao.DampingWhenOccluded = 0f;
            deoccluder.AvoidObstacles = ao;
        }

        if (Camera.main != null && Camera.main.nearClipPlane > 0.25f)
            Camera.main.nearClipPlane = 0.25f;
    }

    void OnDestroy()
    {
        if (GameSettingsManager.Instance != null)
            GameSettingsManager.Instance.OnSettingsChanged -= HandleGlobalSettingsChanged;
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (KeyBindManager.IsListeningForKey || KeyBindManager.WasCancelledThisFrame) return;
            if (InMatchChatController.IsChatOpen || InMatchChatController.WasClosedThisFrame) return;
            if (BuyMenuController.IsBuyMenuOpen || BuyMenuController.WasClosedThisFrame) return;

            if (trainingManager == null) trainingManager = FindFirstObjectByType<TrainingManager>();
            if ((trainingManager != null && trainingManager.IsPlacingModeActive) || TrainingManager.WasEndedThisFrame) return;

            if (isMenuOpen) ResumeGame();
            else PauseGame();
        }
    }

    public void PauseGame()
    {
        isMenuOpen = true;
        SetCursorState(true);

        if (playerShooting == null) playerShooting = FindFirstObjectByType<Shooting>();
        if (playerShooting != null)
        {
            playerShooting.CancelReload();
            playerShooting.canFire = false;
        }

        if (trainingMenuCanvasGroup != null)
        {
            trainingMenuCanvasGroup.alpha = 1f;
            trainingMenuCanvasGroup.interactable = true;
            trainingMenuCanvasGroup.blocksRaycasts = true;
            trainingMenuPanel.transform.SetAsLastSibling();

            var settingsCtrl = trainingMenuPanel.GetComponent<SettingsMenuController>();
            if (settingsCtrl != null)
                settingsCtrl.RefreshUIFromSettings();
        }
    }

    public void ResumeGame()
    {
        isMenuOpen = false;

        if (trainingMenuCanvasGroup != null)
        {
            trainingMenuCanvasGroup.alpha = 0f;
            trainingMenuCanvasGroup.interactable = false;
            trainingMenuCanvasGroup.blocksRaycasts = false;
        }

        if (trainingManager == null) trainingManager = FindFirstObjectByType<TrainingManager>();
        bool otherOverlayActive = BuyMenuController.IsBuyMenuOpen ||
                                  InMatchChatController.IsChatOpen ||
                                  (trainingManager != null && trainingManager.IsPlacingModeActive);
        if (!otherOverlayActive)
        {
            SetCursorState(false);

            if (playerShooting == null) playerShooting = FindFirstObjectByType<Shooting>();
            if (playerGetHit == null && playerShooting != null)
                playerGetHit = playerShooting.transform.root.GetComponent<GetHit>();

            if (playerShooting != null)
            {
                playerShooting.SuppressFireUntilMouseRelease();
                playerShooting.canFire = playerGetHit == null || !playerGetHit.IsDead;
            }
        }
    }

    public void CloseMenuFromScript()
    {
        ResumeGame();
    }

    public void SetCursorState(bool showCursor)
    {
        EnsureInputAxisController();

        if (showCursor)
        {
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            FreezeCameraAndPlayerForMenu();
        }
        else
        {
            Cursor.visible = false;
            Cursor.lockState = CursorLockMode.Locked;
            ClearCameraAxisInputBuffer();
            if (inputAxisController != null) inputAxisController.enabled = true;
        }
    }

    private void ClearCameraAxisInputBuffer()
    {
        if (orbitalFollow == null)
            orbitalFollow = FindFirstObjectByType<Unity.Cinemachine.CinemachineOrbitalFollow>(FindObjectsInactive.Include);

        if (inputAxisController != null && inputAxisController.Controllers != null)
        {
            for (int i = 0; i < inputAxisController.Controllers.Count; i++)
            {
                var ctrl = inputAxisController.Controllers[i];
                if (ctrl == null) continue;
                ctrl.InputValue = 0f;
                if (orbitalFollow != null)
                {
                    if (i == 0) ctrl.Driver.CancelCurrentInput(ref orbitalFollow.HorizontalAxis);
                    else if (i == 1) ctrl.Driver.CancelCurrentInput(ref orbitalFollow.VerticalAxis);
                }
            }
        }
    }

    private void FreezeCameraAndPlayerForMenu()
    {
        if (orbitalFollow == null)
            orbitalFollow = FindFirstObjectByType<Unity.Cinemachine.CinemachineOrbitalFollow>(FindObjectsInactive.Include);

        if (inputAxisController != null)
        {
            inputAxisController.enabled = false;
            if (inputAxisController.Controllers != null)
            {
                for (int i = 0; i < inputAxisController.Controllers.Count; i++)
                {
                    var ctrl = inputAxisController.Controllers[i];
                    if (ctrl == null) continue;
                    ctrl.InputValue = 0f;
                    if (orbitalFollow != null)
                    {
                        if (i == 0) ctrl.Driver.CancelCurrentInput(ref orbitalFollow.HorizontalAxis);
                        else if (i == 1) ctrl.Driver.CancelCurrentInput(ref orbitalFollow.VerticalAxis);
                    }
                }
            }
        }

        if (orbitalFollow != null)
        {
            orbitalFollow.HorizontalAxis.CancelRecentering();
            orbitalFollow.VerticalAxis.CancelRecentering();
        }

        if (playerRigidbody == null)
        {
            GameObject pObj = GameObject.FindGameObjectWithTag("Player");
            if (pObj != null) playerRigidbody = pObj.GetComponent<Rigidbody>();
        }

        if (playerRigidbody != null && !playerRigidbody.isKinematic)
        {
            playerRigidbody.linearVelocity = new Vector3(0f, Mathf.Min(playerRigidbody.linearVelocity.y, 0f), 0f);
            playerRigidbody.angularVelocity = Vector3.zero;
        }
    }

    private void EnsureInputAxisController()
    {
        if (inputAxisController == null)
            inputAxisController = FindFirstObjectByType<Unity.Cinemachine.CinemachineInputAxisController>(FindObjectsInactive.Include);
        if (orbitalFollow == null)
            orbitalFollow = FindFirstObjectByType<Unity.Cinemachine.CinemachineOrbitalFollow>(FindObjectsInactive.Include);
    }

    // ==================== QUẢN LÝ ĐỘ NHẠY ====================
    public void SetSensitivity(float newSensitivity)
    {
        var settings = GameSettingsManager.EnsureInstance();
        settings.SetMouseSensitivity(newSensitivity);
        mouseSensitivity = settings.MouseSensitivity;
        invertY = settings.InvertY;
        UpdateSensitivityText();
    }

    private void HandleGlobalSettingsChanged()
    {
        if (GameSettingsManager.Instance == null) return;
        mouseSensitivity = GameSettingsManager.Instance.MouseSensitivity;
        invertY = GameSettingsManager.Instance.InvertY;
        if (sensitivitySlider != null)
            sensitivitySlider.SetValueWithoutNotify(mouseSensitivity);
        UpdateSensitivityText();
    }

    private void UpdateSensitivityText()
    {
        if (sensitivityValueText != null)
        {
            sensitivityValueText.text = $"{mouseSensitivity:F2}";
        }
    }

    private void ApplySensitivity()
    {
        GameSettingsManager.EnsureInstance().ApplySensitivityToActiveScene();
    }
}