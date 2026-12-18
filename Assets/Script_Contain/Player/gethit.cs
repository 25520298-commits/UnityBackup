using System.Collections;
using UnityEngine;

public class GetHit : MonoBehaviour
{
    [Header("References")]
    public HealthBar healthBar;
    private Controller playerController;

    [Header("Hit Settings")]
    [SerializeField] private float iframeDuration = 0.5f;
    [SerializeField] private float defaultDamage = 10f;

    [Header("Respawn Settings")]
    public Transform spawnPoint;
    public float respawnDelay = 2.0f;

    [Header("Multiplayer (Server-Authoritative)")]
    [Tooltip("Bật trên Map1 PvP: bỏ sát thương local & coroutine respawn 2s, chờ OP_DAMAGE và OP_RESPAWN 3s từ Nakama Server.")]
    public bool serverControlledHealth = false;

    [Header("Tactical Armor (+50 AP, -35% Damage)")]
    public const int MaxArmorValue = 50;
    public const float ArmorDamageReduction = 0.35f;

    public bool IsDead => isDead;
    public int CurrentArmor { get; private set; }
    public int MaxArmor => MaxArmorValue;

    public event System.Action<int, int> OnArmorChanged;
    public event System.Action OnArmorBroken;

    private bool isInvincible = false;
    private bool isDead = false;
    private bool _isInitialized = false;

    private Renderer rend;
    private Collider col;
    private Collider[] allColliders;
    private bool[] colliderInitialEnabledStates;
    private Color originalColor;

    private SweetPotatoVisualController visualController;
    private Shooting playerShooting;
    private FloatingWeaponController floatingWeapon;
    private Coroutine _respawnCoroutine;

    private Vector3 initialSpawnPos;
    private Quaternion initialSpawnRot;

    private Transform[] allChildren;
    private bool[] childrenActiveStates;

    private void Awake()
    {
        EnsureInitialized();
    }

    private void Start()
    {
        EnsureInitialized();

        if (healthBar == null)
            Debug.LogError("GetHit: HealthBar chưa được gán!", this);
        else if (playerController != null)
        {
            healthBar.SetMaxHealth(playerController.maxHealth);
            healthBar.SetArmor(CurrentArmor, MaxArmorValue);
        }
    }

    private void EnsureInitialized()
    {
        if (_isInitialized)
            return;

        _isInitialized = true;
        playerController = GetComponent<Controller>();
        rend = GetComponent<Renderer>();
        col = GetComponent<Collider>();
        allColliders = GetComponentsInChildren<Collider>(true);
        colliderInitialEnabledStates = new bool[allColliders.Length];
        for (int i = 0; i < allColliders.Length; i++)
        {
            Collider c = allColliders[i];
            if (c == null) continue;
            bool isWeaponCol = c.GetComponentInParent<FloatingWeaponController>() != null;
            if (isWeaponCol)
            {
                c.enabled = false;
                c.isTrigger = true;
                colliderInitialEnabledStates[i] = false;
            }
            else
            {
                colliderInitialEnabledStates[i] = c.enabled;
            }
        }
        visualController = GetComponentInChildren<SweetPotatoVisualController>(true);
        playerShooting = GetComponentInChildren<Shooting>(true);
        floatingWeapon = GetComponentInChildren<FloatingWeaponController>(true);

        initialSpawnPos = transform.position;
        initialSpawnRot = transform.rotation;

        if (rend != null && rend.material != null && rend.material.HasProperty("_Color"))
            originalColor = rend.material.color;

        allChildren = GetComponentsInChildren<Transform>(true);
        childrenActiveStates = new bool[allChildren.Length];
        for (int i = 0; i < allChildren.Length; i++)
        {
            if (allChildren[i] != null)
                childrenActiveStates[i] = allChildren[i].gameObject.activeSelf;
        }
    }

    private void OnTriggerEnter(Collider hitInfo)
    {
        if (serverControlledHealth) return;
        if (isDead || isInvincible) return;
        if (hitInfo == null) return;

        if (hitInfo.CompareTag("EnemyBullet"))
        {
            float damage = defaultDamage;
            EnemyBullet bullet = hitInfo.GetComponent<EnemyBullet>();
            if (bullet != null) damage = bullet.damage;

            Vector3 hitPos = hitInfo.transform.position;
            Vector3 hitDir = hitInfo.transform.forward;
            Destroy(hitInfo.gameObject);
            TakeHit(damage, hitPos, hitDir);
        }
        else if (hitInfo.CompareTag("Enemy"))
        {
            Vector3 dir = (transform.position - hitInfo.transform.position).normalized;
            TakeHit(defaultDamage, hitInfo.ClosestPoint(transform.position), dir);
        }
    }

    public void TakeHit(float damage)
    {
        TakeHit(damage, transform.position + Vector3.up, -transform.forward);
    }

    public void SetArmor(int armor, bool notifyBroken = false)
    {
        EnsureInitialized();
        int prev = CurrentArmor;
        CurrentArmor = Mathf.Clamp(armor, 0, MaxArmorValue);

        if (healthBar != null)
            healthBar.SetArmor(CurrentArmor, MaxArmorValue);

        TacticalArmorVisual armorVis = TacticalArmorVisual.EnsureAttached(transform);
        bool didBreak = prev > 0 && CurrentArmor == 0 && notifyBroken;
        if (armorVis != null)
        {
            armorVis.SetArmorState(CurrentArmor, MaxArmorValue, playBreakVfx: didBreak);
            if (!didBreak && CurrentArmor < prev && CurrentArmor > 0)
                armorVis.PlayArmorHitFlash();
        }

        OnArmorChanged?.Invoke(CurrentArmor, MaxArmorValue);

        if (didBreak)
        {
            if (healthBar != null)
                healthBar.TriggerArmorBrokenBanner();
            GameAudioManager.EnsureInstance().PlayArmorBreak();
            OnArmorBroken?.Invoke();
        }
    }

    public void TakeHit(float damage, Vector3 hitPoint, Vector3 hitDirection)
    {
        EnsureInitialized();
        if (serverControlledHealth || isDead) return;

        float hpDamage = damage;
        if (CurrentArmor > 0 && damage > 0f)
        {
            int desiredAbsorb = Mathf.Max(1, Mathf.CeilToInt(damage * ArmorDamageReduction));
            int absorbed = Mathf.Min(CurrentArmor, desiredAbsorb);
            int nextArmor = CurrentArmor - absorbed;
            hpDamage = Mathf.Max(1f, damage - absorbed);
            SetArmor(nextArmor, notifyBroken: nextArmor == 0);
        }

        if (healthBar != null)
            healthBar.TakeDamage(hpDamage);

        if (visualController != null)
            visualController.PlayHitReaction(hitPoint, hitDirection, false);

        if (healthBar != null && healthBar.currentHealth <= 0f)
        {
            if (_respawnCoroutine == null)
                _respawnCoroutine = StartCoroutine(DieAndRespawn(hitDirection));
        }
        else
            StartCoroutine(Invincible());
    }

    /// <summary>
    /// Nhận cập nhật máu, giáp & trạng thái tử vong trực tiếp từ Nakama Server (OP_DAMAGE / OP_STATE_SYNC).
    /// </summary>
    public void ApplyServerHealthUpdate(
        int newHp,
        bool killed,
        Vector3 hitPoint,
        Vector3 hitDirection,
        bool isHeadshot = false,
        int newArmor = -1,
        bool armorBroken = false)
    {
        EnsureInitialized();
        if (newArmor >= 0)
            SetArmor(newArmor, notifyBroken: armorBroken);

        if (healthBar != null)
            healthBar.SetHealth(newHp);

        if (visualController != null && !isDead)
        {
            Vector3 fxPoint = hitPoint != Vector3.zero ? hitPoint : transform.position + Vector3.up;
            Vector3 fxDir = hitDirection.sqrMagnitude > 0.0001f ? hitDirection.normalized : -transform.forward;
            visualController.PlayHitReaction(fxPoint, fxDir, isHeadshot);
        }

        if ((killed || newHp <= 0) && !isDead)
        {
            StopAllCoroutines();
            _respawnCoroutine = null;
            EnterDeadState(hitDirection);
        }
    }

    /// <summary>
    /// Nhận lệnh spawn / sang round mới từ Nakama Server.
    /// spawnFeetPos là tọa độ MẶT CHÂN trên sàn — tự cộng PivotToFeetOffset để nhân vật đứng khít trên mặt đất.
    /// </summary>
    public void ApplyServerRespawn(Vector3 spawnFeetPos, Quaternion spawnRot, int hp = 100)
    {
        ApplyServerRespawn(spawnFeetPos, spawnRot, hp, CurrentArmor);
    }

    public void ApplyServerRespawn(Vector3 spawnFeetPos, Quaternion spawnRot, int hp, int armor)
    {
        EnsureInitialized();
        StopAllCoroutines();
        _respawnCoroutine = null;
        float maxHp = playerController != null ? playerController.maxHealth : 100f;
        if (healthBar != null)
            healthBar.SetMaxHealth(maxHp);

        if (!MapSafetyBounds.IsFinite(spawnFeetPos))
        {
            Debug.LogWarning($"[GetHit] Nhận tọa độ hồi sinh không hợp lệ ({spawnFeetPos}) -> fallback về initialSpawnPos.");
            spawnFeetPos = MapSpawnPointsRegistry.RootPositionToFeetPosition(initialSpawnPos, transform);
        }
        if (!MapSafetyBounds.IsFinite(spawnRot.eulerAngles))
            spawnRot = Quaternion.identity;

        Vector3 snappedFeet = MapSpawnPointsRegistry.SnapPositionToEnvironmentFloor(spawnFeetPos, 0.08f, transform);
        Vector3 rootTargetPos = MapSpawnPointsRegistry.FeetPositionToRootPosition(snappedFeet, transform);
        float targetHp = hp > 0 ? hp : maxHp;
        SetArmor(armor, notifyBroken: false);
        RestoreAliveState(rootTargetPos, spawnRot, targetHp);
        Debug.Log($"<color=green>[Player] Spawn/Hồi sinh Server feet={snappedFeet} -> root={rootTargetPos} (HP={targetHp}, AP={CurrentArmor})!</color>");
    }

    private IEnumerator Invincible()
    {
        isInvincible = true;
        if (visualController != null)
        {
            yield return new WaitForSeconds(iframeDuration);
        }
        else
        {
            for (int i = 0; i < 3; i++)
            {
                if (rend != null && rend.material.HasProperty("_Color")) rend.material.color = Color.red;
                yield return new WaitForSeconds(iframeDuration * 0.5f);
                if (rend != null && rend.material.HasProperty("_Color")) rend.material.color = originalColor;
                yield return new WaitForSeconds(iframeDuration * 0.5f);
            }
        }
        isInvincible = false;
    }

    // ==================== LOGIC CHẾT VÀ HỒI SINH ====================
    private IEnumerator DieAndRespawn(Vector3 hitDirection)
    {
        if (isDead || serverControlledHealth)
        {
            _respawnCoroutine = null;
            yield break;
        }
        EnterDeadState(hitDirection);

        yield return new WaitForSeconds(respawnDelay);

        _respawnCoroutine = null;
        if (isDead && !serverControlledHealth)
            Respawn();
    }

    private void EnterDeadState(Vector3 hitDirection)
    {
        EnsureInitialized();
        if (isDead) return;
        isDead = true;
        GameAudioManager.EnsureInstance().PlayDeathAt(transform.position, true);
        Debug.Log("<color=red>[Player] Đã chết! Đang chờ hồi sinh...</color>");

        if (BuyMenuController.IsBuyMenuOpen)
        {
            var buyMenu = FindFirstObjectByType<BuyMenuController>();
            if (buyMenu != null)
                buyMenu.CloseBuyMenu();
        }

        if (playerController != null)
        {
            playerController.ResetMovementState();
            playerController.enabled = false;
            Rigidbody rb = GetComponent<Rigidbody>();
            if (rb != null)
            {
                if (!rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                // [UI/UX FIX] Collider bị tắt khi chết -> nếu Rigidbody vẫn chịu trọng lực thì
                // nhân vật (và camera bám theo) rơi xuyên sàn. Đóng băng tại chỗ cho tới khi hồi sinh.
                _wasKinematicBeforeDeath = rb.isKinematic;
                rb.isKinematic = true;
            }
        }

        if (playerShooting != null)
        {
            playerShooting.CancelReload();
            playerShooting.canFire = false;
            playerShooting.enabled = false;
        }

        if (allColliders != null)
        {
            for (int i = 0; i < allColliders.Length; i++)
            {
                if (allColliders[i] != null)
                    allColliders[i].enabled = false;
            }
        }
        else if (col != null)
        {
            col.enabled = false;
        }

        if (floatingWeapon != null)
            floatingWeapon.SetDeadState(true);

        if (visualController != null)
        {
            visualController.PlayDeathAnimation(hitDirection);
        }
        else
        {
            if (rend != null) rend.enabled = false;
            if (allChildren != null && childrenActiveStates != null)
            {
                for (int i = 0; i < allChildren.Length; i++)
                {
                    if (allChildren[i] == null || allChildren[i] == transform) continue;
                    childrenActiveStates[i] = allChildren[i].gameObject.activeSelf;
                    allChildren[i].gameObject.SetActive(false);
                }
            }
        }
    }

    private void Respawn()
    {
        Vector3 rawPos = spawnPoint != null ? spawnPoint.position : initialSpawnPos;
        Quaternion targetRot = spawnPoint != null ? spawnPoint.rotation : initialSpawnRot;
        if (!MapSafetyBounds.IsFinite(rawPos))
            rawPos = initialSpawnPos;
        if (!MapSafetyBounds.IsFinite(targetRot.eulerAngles))
            targetRot = Quaternion.identity;

        Vector3 feetPos = MapSpawnPointsRegistry.SnapPositionToEnvironmentFloor(rawPos, 0.12f, transform);
        Vector3 targetPos = MapSpawnPointsRegistry.FeetPositionToRootPosition(feetPos, transform);
        float targetHp = playerController != null ? playerController.maxHealth : 100f;

        if (healthBar != null && playerController != null)
            healthBar.SetMaxHealth(targetHp);

        RestoreAliveState(targetPos, targetRot, targetHp);
        Debug.Log($"<color=green>[Player] Đã hồi sinh tại {targetPos}!</color>");
    }

    // [UI/UX FIX] Trạng thái kinematic trước khi chết, để trả lại khi hồi sinh
    private bool _wasKinematicBeforeDeath;

    private void RestoreAliveState(Vector3 targetPos, Quaternion targetRot, float targetHp)
    {
        EnsureInitialized();
        if (!MapSafetyBounds.IsFinite(targetPos))
            targetPos = initialSpawnPos;
        if (!MapSafetyBounds.IsFinite(targetRot.eulerAngles))
            targetRot = Quaternion.identity;

        // Tắt CharacterController (nếu có) trước khi dịch chuyển để tránh kẹt/văng
        CharacterController cc = GetComponent<CharacterController>();
        bool ccWasEnabled = cc != null && cc.enabled;
        if (ccWasEnabled)
            cc.enabled = false;

        transform.SetPositionAndRotation(targetPos, targetRot);
        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.isKinematic = isDead ? _wasKinematicBeforeDeath : false;
            rb.position = targetPos;
            rb.rotation = targetRot;
            if (!rb.isKinematic)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
        }
        Physics.SyncTransforms();

        if (ccWasEnabled)
            cc.enabled = true;

        if (healthBar != null)
            healthBar.SetHealth(targetHp);

        // Chỉ bật lại những collider vốn đang bật trước khi chết và tuyệt đối không bật collider trên vũ khí
        if (allColliders != null)
        {
            for (int i = 0; i < allColliders.Length; i++)
            {
                Collider c = allColliders[i];
                if (c == null) continue;
                if (c.GetComponentInParent<FloatingWeaponController>() != null)
                {
                    c.enabled = false;
                    continue;
                }
                bool shouldEnable = colliderInitialEnabledStates != null && i < colliderInitialEnabledStates.Length
                    ? colliderInitialEnabledStates[i]
                    : (c == col);
                c.enabled = shouldEnable;
            }
        }
        else if (col != null)
        {
            col.enabled = true;
        }

        if (visualController != null)
        {
            visualController.ResetVisualState();
        }
        else
        {
            if (rend != null) rend.enabled = true;
            if (allChildren != null && childrenActiveStates != null)
            {
                for (int i = 0; i < allChildren.Length; i++)
                {
                    if (allChildren[i] == null || allChildren[i] == transform) continue;
                    if (childrenActiveStates[i])
                        allChildren[i].gameObject.SetActive(true);
                }
            }
        }

        var inv = GetComponent<WeaponInventory>();
        if (inv != null && !inv.enabled)
            inv.enabled = true;

        if (playerController != null)
        {
            playerController.enabled = true;
            playerController.ResetMovementState();
        }

        if (playerShooting != null)
        {
            playerShooting.enabled = true;
            playerShooting.ResetWeaponState();
        }

        if (floatingWeapon != null)
            floatingWeapon.SetDeadState(false);

        isDead = false;
        isInvincible = false;
    }
}
