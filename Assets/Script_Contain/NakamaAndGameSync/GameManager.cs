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

    private CanvasGroup trainingMenuCanvasGroup;
    private Unity.Cinemachine.CinemachineInputAxisController inputAxisController;
    private Shooting playerShooting; // Thêm tham chiếu đến Shooting

    void Start()
    {
        inputAxisController = FindFirstObjectByType<Unity.Cinemachine.CinemachineInputAxisController>();
        playerShooting = FindFirstObjectByType<Shooting>(); // Tìm script Shooting

        if (PlayerPrefs.HasKey("MouseSensitivity"))
            mouseSensitivity = PlayerPrefs.GetFloat("MouseSensitivity");
        
        if (sensitivitySlider != null)
        {
            sensitivitySlider.value = mouseSensitivity;
            sensitivitySlider.onValueChanged.AddListener(SetSensitivity);
        }

        ApplySensitivity();
        UpdateSensitivityText();

        if (trainingMenuPanel != null)
        {
            trainingMenuCanvasGroup = trainingMenuPanel.GetComponent<CanvasGroup>();
            trainingMenuCanvasGroup.alpha = 0f;
            trainingMenuCanvasGroup.interactable = false;
            trainingMenuCanvasGroup.blocksRaycasts = false;
        }

        SetCursorState(false);
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            TrainingManager tm = FindFirstObjectByType<TrainingManager>();
            if (tm != null && tm.IsPlacingModeActive) return;

            if (isMenuOpen) ResumeGame();
            else PauseGame();
        }
    }

    public void PauseGame()
    {
        isMenuOpen = true; // Bật cờ
        SetCursorState(true);
        
        // Tắt bắn khi mở Menu
        if (playerShooting != null) playerShooting.canFire = false;

        if (trainingMenuCanvasGroup != null)
        {
            trainingMenuCanvasGroup.alpha = 1f;
            trainingMenuCanvasGroup.interactable = true;
            trainingMenuCanvasGroup.blocksRaycasts = true;
            trainingMenuPanel.transform.SetAsLastSibling();
        }
    }

    public void ResumeGame()
    {
        isMenuOpen = false; // Tắt cờ
        SetCursorState(false);
        
        // Bật bắn lại khi đóng Menu
        if (playerShooting != null) playerShooting.canFire = true;

        if (trainingMenuCanvasGroup != null)
        {
            trainingMenuCanvasGroup.alpha = 0f;
            trainingMenuCanvasGroup.interactable = false;
            trainingMenuCanvasGroup.blocksRaycasts = false;
        }
    }

    public void CloseMenuFromScript()
    {
        ResumeGame();
    }

    public void SetCursorState(bool showCursor)
    {
        if (showCursor)
        {
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            if (inputAxisController != null) inputAxisController.enabled = false;
        }
        else
        {
            Cursor.visible = false;
            Cursor.lockState = CursorLockMode.Locked;
            if (inputAxisController != null) inputAxisController.enabled = true;
        }
    }

    // ==================== QUẢN LÝ ĐỘ NHẠY ====================
    public void SetSensitivity(float newSensitivity)
    {
        mouseSensitivity = newSensitivity;
        ApplySensitivity();
        UpdateSensitivityText();
        PlayerPrefs.SetFloat("MouseSensitivity", mouseSensitivity);
        PlayerPrefs.Save();
    }

    private void UpdateSensitivityText()
    {
        if (sensitivityValueText != null)
        {
            sensitivityValueText.text = $"Độ nhạy: {mouseSensitivity:F1}";
        }
    }

    private void ApplySensitivity()
    {
        if (inputAxisController == null) return;

        if (inputAxisController.Controllers.Count > 0)
            inputAxisController.Controllers[0].Input.Gain = mouseSensitivity * sensitivityMultiplier;
        
        if (inputAxisController.Controllers.Count > 1)
        {
            float yGain = mouseSensitivity * sensitivityMultiplier;
            if (invertY) yGain *= -1f;
            inputAxisController.Controllers[1].Input.Gain = yGain;
        }
    }
}