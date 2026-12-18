using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using System.Collections.Generic;

public class TrainingManager : MonoBehaviour
{
    [Header("UI Settings")]
    public GameObject trainingMenuPanel; 
    public Toggle moveToggle;        
    public Toggle shootToggle;       
    public Button spawnButton;       // Nút kích hoạt chế độ đặt Bot
    public Button closeButton;       
    public Button exitButton;        
    public string mainMenuSceneName = "MainMenuUI"; 

    [Header("Spawn Settings")]
    public GameObject enemyPrefab;   
    public LayerMask groundLayer;    
    public Material ghostMaterial;   

    [Header("Optional Hotkeys & Actions")]
    public Button clearBotsButton;
    public KeyCode spawnBotKey = KeyCode.G;
    public KeyCode clearBotsKey = KeyCode.X;

    private List<EnemyController> enemies = new List<EnemyController>();
    
    public bool IsPlacingModeActive { get; private set; } = false;
    private static int _lastEndedFrame = -1;
    public static bool WasEndedThisFrame => _lastEndedFrame == Time.frameCount;

    public int ActiveBotCount
    {
        get
        {
            enemies.RemoveAll(e => e == null);
            return enemies.Count;
        }
    }
    private GameObject ghostEnemy = null;
    private bool _hasValidGhostPlacement = false;
    private GameManager gameManager;
    private Shooting playerShooting;
    private GetHit playerGetHit;
    private MapSafetyBounds _safetyBounds;

    void Start()
    {
        gameManager = FindFirstObjectByType<GameManager>();
        playerShooting = FindFirstObjectByType<Shooting>();
        playerGetHit = playerShooting != null ? playerShooting.transform.root.GetComponent<GetHit>() : FindFirstObjectByType<GetHit>();
        FindAllEnemies();

        // --- TỰ ĐỘNG GẮN SỰ KIỆN CHO CÁC NÚT BẤM VÀ TOGGLE ---
        if (moveToggle != null) moveToggle.onValueChanged.AddListener(ToggleMovement);
        if (shootToggle != null) shootToggle.onValueChanged.AddListener(ToggleShooting);
        
        if (spawnButton != null) spawnButton.onClick.AddListener(StartPlacingMode);
        if (clearBotsButton != null) clearBotsButton.onClick.AddListener(ClearAllEnemies);
        if (closeButton != null) closeButton.onClick.AddListener(CloseMenu);
        if (exitButton != null) exitButton.onClick.AddListener(ExitToMainMenu);

        // Trạng thái ban đầu
        if (moveToggle != null) moveToggle.isOn = true;
        if (shootToggle != null) shootToggle.isOn = true;
    }

    void Update()
    {
        if (BuyMenuController.IsBuyMenuOpen) return;

        if (IsPlacingModeActive)
        {
            UpdateGhostPosition();

            if (Input.GetMouseButtonDown(0)) PlaceEnemy();
            if (Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape)) CancelPlacingMode();
            return;
        }

        if (gameManager == null || !gameManager.isMenuOpen)
        {
            if (Input.GetKeyDown(spawnBotKey)) StartPlacingMode();
            if (Input.GetKeyDown(clearBotsKey)) ClearAllEnemies();
        }
    }

    private void FindAllEnemies()
    {
        enemies.Clear();
        GameObject[] enemyObjects = GameObject.FindGameObjectsWithTag("Enemy");
        foreach (GameObject obj in enemyObjects)
        {
            EnemyController controller = obj.GetComponent<EnemyController>();
            if (controller != null) enemies.Add(controller);
        }
    }

    // ==================== CHẾ ĐỘ ĐẶT BOT ====================

    private void StartPlacingMode()
    {
        if (enemyPrefab == null) return;

        if (gameManager != null)
        {
            gameManager.CloseMenuFromScript(); // Ẩn menu
            gameManager.SetCursorState(true);  // Hiện chuột
        }
        else
        {
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }

        if (playerShooting == null) playerShooting = FindFirstObjectByType<Shooting>();
        if (playerShooting != null)
        {
            playerShooting.CancelReload();
            playerShooting.canFire = false;
        }

        ghostEnemy = Instantiate(enemyPrefab);
        DisableGhostComponents(ghostEnemy);
        _hasValidGhostPlacement = false;
        if (_safetyBounds == null)
            _safetyBounds = FindFirstObjectByType<MapSafetyBounds>();

        IsPlacingModeActive = true;
    }

    private void UpdateGhostPosition()
    {
        if (ghostEnemy == null) return;
        Camera cam = Camera.main;
        if (cam == null) return;

        Ray ray = cam.ScreenPointToRay(Input.mousePosition);
        int mask = groundLayer.value != 0 ? groundLayer.value : ~0;
        if (Physics.Raycast(ray, out RaycastHit hit, 150f, mask, QueryTriggerInteraction.Ignore))
        {
            Vector3 candidate = hit.point;
            if (UnityEngine.AI.NavMesh.SamplePosition(candidate, out UnityEngine.AI.NavMeshHit navHit, 5f, UnityEngine.AI.NavMesh.AllAreas))
            {
                if (_safetyBounds == null || _safetyBounds.IsWithinPlayableBounds(navHit.position))
                {
                    ghostEnemy.transform.position = navHit.position;
                    _hasValidGhostPlacement = true;
                    return;
                }
            }
            else if (_safetyBounds == null || _safetyBounds.IsWithinPlayableBounds(candidate))
            {
                ghostEnemy.transform.position = candidate;
                _hasValidGhostPlacement = true;
                return;
            }
        }

        _hasValidGhostPlacement = false;
    }

    private void PlaceEnemy()
    {
        if (ghostEnemy == null) return;
        if (!_hasValidGhostPlacement)
        {
            Debug.LogWarning("[TrainingManager] Vị trí đặt Bot không nằm trên mặt sàn/NavMesh hợp lệ.");
            return;
        }

        CreateRealEnemy(ghostEnemy.transform.position);
        Destroy(ghostEnemy);
        EndPlacingMode();
    }

    private void CancelPlacingMode()
    {
        if (ghostEnemy != null) Destroy(ghostEnemy);
        EndPlacingMode();
    }

    private void EndPlacingMode()
    {
        IsPlacingModeActive = false;
        _lastEndedFrame = Time.frameCount;

        bool menuStillOpen = (gameManager != null && gameManager.isMenuOpen) || BuyMenuController.IsBuyMenuOpen;
        if (!menuStillOpen)
        {
            if (gameManager != null)
            {
                gameManager.SetCursorState(false); // Khóa chuột lại
            }
            else
            {
                Cursor.visible = false;
                Cursor.lockState = CursorLockMode.Locked;
            }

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

    private void DisableGhostComponents(GameObject ghost)
    {
        var controller = ghost.GetComponent<EnemyController>();
        if (controller != null) controller.enabled = false;

        var shooting = ghost.GetComponent<EnemyShooting>();
        if (shooting != null) shooting.enabled = false;

        var agent = ghost.GetComponent<UnityEngine.AI.NavMeshAgent>();
        if (agent != null) agent.enabled = false;

        Collider[] cols = ghost.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < cols.Length; i++)
        {
            if (cols[i] != null) cols[i].enabled = false;
        }

        FloatingWeaponController[] fws = ghost.GetComponentsInChildren<FloatingWeaponController>(true);
        for (int i = 0; i < fws.Length; i++)
        {
            if (fws[i] != null) fws[i].enabled = false;
        }

        if (ghostMaterial != null)
        {
            Renderer[] renderers = ghost.GetComponentsInChildren<Renderer>();
            foreach (var r in renderers) r.material = ghostMaterial;
        }
    }

    // ==================== CÁC HÀM HỖ TRỢ KHÁC ====================

    private void CreateRealEnemy(Vector3 position)
    {
        Vector3 spawnPos = position;
        if (UnityEngine.AI.NavMesh.SamplePosition(position, out UnityEngine.AI.NavMeshHit navHit, 8f, UnityEngine.AI.NavMesh.AllAreas))
        {
            spawnPos = navHit.position;
        }
        else
        {
            spawnPos = MapSpawnPointsRegistry.SnapPositionToEnvironmentFloor(position, 0.08f);
        }

        GameObject newEnemy = Instantiate(enemyPrefab, spawnPos, Quaternion.identity);

        var agent = newEnemy.GetComponent<UnityEngine.AI.NavMeshAgent>();
        if (agent != null && agent.enabled && UnityEngine.AI.NavMesh.SamplePosition(spawnPos, out UnityEngine.AI.NavMeshHit warpHit, 8f, UnityEngine.AI.NavMesh.AllAreas))
        {
            agent.Warp(warpHit.position);
        }

        EnemyController controller = newEnemy.GetComponent<EnemyController>();
        if (controller != null) enemies.Add(controller);

        if (controller != null && moveToggle != null) controller.enabled = moveToggle.isOn;
        var shooting = newEnemy.GetComponent<EnemyShooting>();
        if (shooting != null && shootToggle != null) shooting.enabled = shootToggle.isOn;
    }

    private void ToggleMovement(bool isOn)
    {
        foreach (var enemy in enemies)
        {
            if (enemy != null)
            {
                enemy.enabled = isOn; 
                var agent = enemy.GetComponent<UnityEngine.AI.NavMeshAgent>();
                if (agent != null) agent.isStopped = !isOn;
            }
        }
    }

    private void ToggleShooting(bool isOn)
    {
        foreach (var enemy in enemies)
        {
            if (enemy != null)
            {
                var shooting = enemy.GetComponent<EnemyShooting>(); 
                if (shooting != null) shooting.enabled = isOn;
            }
        }
    }

    public void ClearAllEnemies()
    {
        for (int i = enemies.Count - 1; i >= 0; i--)
        {
            if (enemies[i] != null)
                Destroy(enemies[i].gameObject);
        }
        enemies.Clear();

        GameObject[] tagged = GameObject.FindGameObjectsWithTag("Enemy");
        for (int i = 0; i < tagged.Length; i++)
        {
            if (tagged[i] != null)
                Destroy(tagged[i]);
        }
    }

    private void CloseMenu()
    {
        gameManager.CloseMenuFromScript();
    }

    private async void ExitToMainMenu()
    {
        if (NakamaManager.Instance != null && NakamaManager.Instance.IsInMatch)
        {
            try
            {
                await NakamaManager.Instance.LeaveMatchAsync();
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[TrainingManager] Lỗi LeaveMatchAsync: {ex.Message}");
            }
        }

        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
        SceneManager.LoadScene(mainMenuSceneName);
    }
}