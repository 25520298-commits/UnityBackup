using UnityEngine;
using Unity.Cinemachine; // Bắt buộc phải có thư viện này

public class CameraSnapRotate : MonoBehaviour
{
    public float snapAngle = 90f; // Góc xoay mỗi lần bấm E
    public float rotateSpeed = 2f; // Tốc độ xoay mượt

    private CinemachinePanTilt panTilt;
    private GameManager gameManager;
    private TrainingManager trainingManager;
    private GetHit playerGetHit;
    private float targetPanValue;
    private float currentPanValue;
    private bool isSnapping;

    void Start()
    {
        // Lấy component Pan Tilt trên Camera
        panTilt = GetComponent<CinemachinePanTilt>();
        gameManager = FindFirstObjectByType<GameManager>();
        trainingManager = FindFirstObjectByType<TrainingManager>();
        playerGetHit = FindFirstObjectByType<GetHit>();

        if (panTilt != null)
        {
            // Lấy giá trị xoay hiện tại
            currentPanValue = panTilt.PanAxis.Value;
            targetPanValue = currentPanValue;
        }
        else
        {
            Debug.LogError("Không tìm thấy Cinemachine Pan Tilt trên Camera!");
        }
    }

    void Update()
    {
        if (panTilt == null) return;

        bool menuOpen = BuyMenuController.IsBuyMenuOpen ||
                        InMatchChatController.IsChatOpen ||
                        KeyBindManager.IsListeningForKey ||
                        (gameManager != null && gameManager.IsGameplayPaused) ||
                        (trainingManager != null && trainingManager.IsPlacingModeActive) ||
                        (playerGetHit != null && playerGetHit.IsDead);
        if (menuOpen)
        {
            isSnapping = false;
            currentPanValue = panTilt.PanAxis.Value;
            targetPanValue = currentPanValue;
            return;
        }

        // Nếu bấm E khi không mở UI, đồng bộ từ trục hiện tại rồi snap thêm góc
        if (Input.GetKeyDown(KeyCode.E))
        {
            currentPanValue = panTilt.PanAxis.Value;
            targetPanValue = currentPanValue + snapAngle;
            isSnapping = true;
        }

        if (!isSnapping) return;

        currentPanValue = Mathf.Lerp(currentPanValue, targetPanValue, Time.deltaTime * rotateSpeed);
        if (Mathf.Abs(targetPanValue - currentPanValue) < 0.05f)
        {
            currentPanValue = targetPanValue;
            isSnapping = false;
        }

        // Chỉ ghi vào PanAxis khi đang snap để không đụng độ chuột quay tự do
        panTilt.PanAxis.Value = currentPanValue;
    }
}