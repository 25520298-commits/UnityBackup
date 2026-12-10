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

    public bool IsDead => isDead;

    private bool isInvincible = false;
    private bool isDead = false;
    private bool _isInitialized = false;

    private Renderer rend;
    private Collider col;
    private Collider[] allColliders;
    private Color originalColor;

    private SweetPotatoVisualController visualController;
    private Shooting playerShooting;
    private FloatingWeaponController floatingWeapon;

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
            healthBar.SetMaxHealth(playerController.maxHealth);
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

    public void TakeHit(float damage, Vector3 hitPoint, Vector3 hitDirection)
    {
        EnsureInitialized();
        if (serverControlledHealth || isDead) return;

        if (healthBar != null)
            healthBar.TakeDamage(damage);

        if (visualController != null)
            visualController.PlayHitReaction(hitPoint, hitDirection, false);

        if (healthBar != null && healthBar.currentHealth <= 0f)
            StartCoroutine(DieAndRespawn(hitDirection));
        else
            StartCoroutine(Invincible());
    }

    /// <summary>
    /// Nhận cập nhật máu & trạng thái tử vong trực tiếp từ Nakama Server (OP_DAMAGE / OP_STATE_SYNC).
    /// </summary>
    public void ApplyServerHealthUpdate(int newHp, bool killed, Vector3 hitPoint, Vector3 hitDirection, bool isHeadshot = false)
    {
        EnsureInitialized();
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
            EnterDeadState(hitDirection);
        }
    }

    /// <summary>
    /// Nhận lệnh hồi sinh từ Nakama Server (OP_RESPAWN sau 3s).
    /// </summary>
    public void ApplyServerRespawn(Vector3 spawnPos, Quaternion spawnRot, int hp = 100)
    {
        EnsureInitialized();
        StopAllCoroutines();
        float maxHp = playerController != null ? playerController.maxHealth : 100f;
        if (healthBar != null)
            healthBar.SetMaxHealth(maxHp);

        float targetHp = hp > 0 ? hp : maxHp;
        RestoreAliveState(spawnPos, spawnRot, targetHp);
        Debug.Log($"<color=green>[Player] Hồi sinh theo lệnh Server tại {spawnPos} (HP={targetHp})!</color>");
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
        if (isDead || serverControlledHealth) yield break;
        EnterDeadState(hitDirection);

        yield return new WaitForSeconds(respawnDelay);

        Respawn();
    }

    private void EnterDeadState(Vector3 hitDirection)
    {
        EnsureInitialized();
        if (isDead) return;
        isDead = true;
        GameAudioManager.EnsureInstance().PlayDeathAt(transform.position, true);
        Debug.Log("<color=red>[Player] Đã chết! Đang chờ hồi sinh...</color>");

        if (playerController != null)
        {
            playerController.enabled = false;
            Rigidbody rb = GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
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
        Vector3 targetPos = spawnPoint != null ? spawnPoint.position : initialSpawnPos;
        Quaternion targetRot = spawnPoint != null ? spawnPoint.rotation : initialSpawnRot;
        float targetHp = playerController != null ? playerController.maxHealth : 100f;

        if (healthBar != null && playerController != null)
            healthBar.SetMaxHealth(targetHp);

        RestoreAliveState(targetPos, targetRot, targetHp);
        Debug.Log("<color=green>[Player] Đã hồi sinh!</color>");
    }

    private void RestoreAliveState(Vector3 targetPos, Quaternion targetRot, float targetHp)
    {
        EnsureInitialized();
        transform.SetPositionAndRotation(targetPos, targetRot);
        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.position = targetPos;
            rb.rotation = targetRot;
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
        }

        if (healthBar != null)
            healthBar.SetHealth(targetHp);

        if (allColliders != null)
        {
            for (int i = 0; i < allColliders.Length; i++)
            {
                if (allColliders[i] != null)
                    allColliders[i].enabled = true;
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

        if (playerController != null)
            playerController.enabled = true;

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
