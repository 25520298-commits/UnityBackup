using System;
using System.Collections;
using UnityEngine;
using UnityEngine.AI;

public class EnemyController : MonoBehaviour
{
    [Header("Movement")]
    [SerializeField] private float speed = 3f;
    [SerializeField] private float lineOfSight = 10f;

    [Header("Wander")]
    public Transform moveSpots;
    [SerializeField] private float startWaitTime = 3f;
    [SerializeField] private float minX = -10f, maxX = 10f;
    [SerializeField] private float minZ = -10f, maxZ = 10f;

    [Header("Target & Raycast")]
    public Transform player;
    public LayerMask obstacleMask;
    public Transform eyePoint;

    [Header("Health & Death Settings")]
    [SerializeField] private float maxHealth = 50f;
    [SerializeField] private float iframeDuration = 0.2f;
    [SerializeField] private float deathAnimationDuration = 1.35f;

    private NavMeshAgent agent;
    private Renderer rend;
    private Collider col;
    private Collider[] allColliders;
    private Color originalColor;

    private SweetPotatoVisualController visualController;
    private FloatingWeaponController floatingWeapon;
    private EnemyShooting enemyShooting;

    private float currentHealth;
    private float waitTime;
    private bool isInvincible = false;
    private bool isDead = false;
    private Vector3 _initialValidNavPos;
    private bool _hasInitialNavPos;
    private MapSafetyBounds _safetyBounds;

    public bool IsDead => isDead;
    public Transform Player => player;

    public static event Action<float> OnEnemyHit;
    public static event Action<float, bool> OnEnemyHitDetailed;
    public static event Action OnEnemyKilled;

    void Start()
    {
        agent = GetComponent<NavMeshAgent>();
        rend = GetComponent<Renderer>();
        col = GetComponent<Collider>();
        allColliders = GetComponentsInChildren<Collider>(true);
        visualController = GetComponentInChildren<SweetPotatoVisualController>(true);
        floatingWeapon = GetComponentInChildren<FloatingWeaponController>(true);
        enemyShooting = GetComponent<EnemyShooting>();

        if (agent == null)
        {
            Debug.LogError($"[{name}] EnemyController cần NavMeshAgent!");
            enabled = false;
            return;
        }

        agent.speed = speed;
        agent.stoppingDistance = 1f;
        currentHealth = maxHealth;

        if (eyePoint == null) eyePoint = transform;

        if (rend != null)
        {
            if (rend.material.HasProperty("_Color")) originalColor = rend.material.color;
            else if (rend.material.HasProperty("_BaseColor")) originalColor = rend.material.GetColor("_BaseColor");
            else originalColor = Color.white;
        }

        if (player == null)
        {
            GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
            if (playerObj != null) player = playerObj.transform;
        }

        _safetyBounds = FindFirstObjectByType<MapSafetyBounds>();
        EnsureBotOnValidNavMesh(transform.position);

        waitTime = startWaitTime;
        SetNewWanderTarget();
    }

    public bool WarpToValidNavMesh(Vector3 desiredPosition, float searchRadius = 10f)
    {
        if (agent == null) agent = GetComponent<NavMeshAgent>();
        if (!MapSafetyBounds.IsFinite(desiredPosition))
            desiredPosition = _hasInitialNavPos ? _initialValidNavPos : Vector3.zero;

        if (NavMesh.SamplePosition(desiredPosition, out NavMeshHit hit, Mathf.Max(2f, searchRadius), NavMesh.AllAreas))
        {
            if (agent != null && agent.enabled)
                agent.Warp(hit.position);
            else
                transform.position = hit.position;

            _initialValidNavPos = hit.position;
            _hasInitialNavPos = true;
            return true;
        }
        return false;
    }

    private void EnsureBotOnValidNavMesh(Vector3 referencePos)
    {
        if (agent == null || !agent.enabled) return;

        if (agent.isOnNavMesh && MapSafetyBounds.IsFinite(transform.position) &&
            (_safetyBounds == null || _safetyBounds.IsWithinPlayableBounds(transform.position)))
        {
            _initialValidNavPos = transform.position;
            _hasInitialNavPos = true;
            return;
        }

        if (!WarpToValidNavMesh(referencePos, 15f) && _hasInitialNavPos)
        {
            WarpToValidNavMesh(_initialValidNavPos, 15f);
        }
    }

    void Update()
    {
        if (isDead || player == null) return;
        if (agent == null || !agent.enabled) return;

        if (!MapSafetyBounds.IsFinite(transform.position) ||
            !agent.isOnNavMesh ||
            (_safetyBounds != null && !_safetyBounds.IsWithinPlayableBounds(transform.position)))
        {
            EnsureBotOnValidNavMesh(_hasInitialNavPos ? _initialValidNavPos : transform.position);
            if (!agent.isOnNavMesh) return;
        }

        float distanceToPlayer = Vector3.Distance(transform.position, player.position);

        if (distanceToPlayer < lineOfSight && CanSeePlayer())
        {
            agent.isStopped = false;
            agent.SetDestination(player.position);
        }
        else
        {
            if (!agent.pathPending && agent.remainingDistance < 0.5f)
            {
                agent.isStopped = true;
                if (waitTime <= 0f)
                {
                    SetNewWanderTarget();
                    waitTime = startWaitTime;
                    agent.isStopped = false;
                }
                else waitTime -= Time.deltaTime;
            }
        }
    }

    private bool CanSeePlayer()
    {
        Vector3 dirToPlayer = (player.position - eyePoint.position).normalized;
        if (Physics.Raycast(eyePoint.position, dirToPlayer, out RaycastHit hit, lineOfSight))
        {
            if (hit.transform == player || hit.transform.IsChildOf(player)) return true;
        }
        return false;
    }

    private void SetNewWanderTarget()
    {
        if (agent == null || !agent.enabled || !agent.isOnNavMesh) return;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            Vector3 randomDirection = UnityEngine.Random.insideUnitSphere * 10f;
            randomDirection.y = 0f;
            randomDirection += transform.position;
            if (NavMesh.SamplePosition(randomDirection, out NavMeshHit hit, 10f, NavMesh.AllAreas))
            {
                if (_safetyBounds != null && !_safetyBounds.IsWithinPlayableBounds(hit.position))
                    continue;
                agent.SetDestination(hit.position);
                if (moveSpots != null) moveSpots.position = hit.position;
                return;
            }
        }
    }

    private void OnTriggerEnter(Collider hitInfo)
    {
        if (isDead || hitInfo == null) return;

        if (hitInfo.CompareTag("Bullet"))
        {
            Bullet playerBullet = hitInfo.GetComponent<Bullet>();
            if (playerBullet != null)
                return;

            if (isInvincible) return;

            Vector3 hitDir = hitInfo.transform.forward;
            Destroy(hitInfo.gameObject);
            TakeDamage(10f, hitInfo.transform.position, hitDir, false);
        }
    }

    public void TakeDamage(float damage)
    {
        TakeDamage(damage, transform.position + Vector3.up * 0.8f, -transform.forward, false);
    }

    public void TakeDamage(float damage, Vector3 hitPoint, Vector3 hitDirection, bool isHeadshot = false)
    {
        if (isDead) return;

        currentHealth -= damage;
        OnEnemyHit?.Invoke(damage);
        OnEnemyHitDetailed?.Invoke(damage, isHeadshot);

        if (visualController != null)
            visualController.PlayHitReaction(hitPoint, hitDirection, isHeadshot);

        if (currentHealth <= 0f)
        {
            Die(hitDirection);
        }
        else if (visualController == null && !isInvincible)
        {
            StartCoroutine(InvincibleRoutine());
        }
    }

    private IEnumerator InvincibleRoutine()
    {
        isInvincible = true;
        for (int i = 0; i < 3; i++)
        {
            SetColor(Color.red);
            yield return new WaitForSeconds(iframeDuration * 0.5f);
            SetColor(originalColor);
            yield return new WaitForSeconds(iframeDuration * 0.5f);
        }
        isInvincible = false;
    }

    private void SetColor(Color color)
    {
        if (rend == null) return;
        if (rend.material.HasProperty("_Color")) rend.material.color = color;
        else if (rend.material.HasProperty("_BaseColor")) rend.material.SetColor("_BaseColor", color);
    }

    private void Die(Vector3 hitDirection)
    {
        if (isDead) return;
        isDead = true;
        GameAudioManager.EnsureInstance().PlayDeathAt(transform.position, false);
        OnEnemyKilled?.Invoke();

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

        if (enemyShooting != null)
            enemyShooting.enabled = false;

        if (agent != null)
        {
            if (agent.isOnNavMesh)
                agent.isStopped = true;
            agent.enabled = false;
        }

        if (floatingWeapon != null)
            floatingWeapon.SetDeadState(true);

        if (visualController != null)
            visualController.PlayDeathAnimation(hitDirection);

        Destroy(gameObject, deathAnimationDuration);
    }

    private void OnDrawGizmos()
    {
        if (!Application.isPlaying) return;
        if (player == null || eyePoint == null) return;

        Vector3 dirToPlayer = (player.position - eyePoint.position).normalized;
        if (Physics.Raycast(eyePoint.position, dirToPlayer, out RaycastHit hit, lineOfSight, obstacleMask))
        {
            Gizmos.color = (hit.transform == player || hit.transform.IsChildOf(player)) ? Color.green : Color.red;
            Gizmos.DrawLine(eyePoint.position, hit.point);
        }
        else
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(eyePoint.position, eyePoint.position + dirToPlayer * lineOfSight);
        }
        Gizmos.color = new Color(1f, 0f, 0f, 0.3f);
        Gizmos.DrawWireSphere(eyePoint.position, lineOfSight);
    }
}
