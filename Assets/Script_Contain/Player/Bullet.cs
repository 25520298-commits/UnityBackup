using System;
using System.Collections.Generic;
using GameClient.Networking;
using UnityEngine;

public class Bullet : MonoBehaviour
{
    public float speed = 260f;
    public float lifetime = 6f;

    [Tooltip("Sát thương viên đạn này gây ra")]
    public int damage = 25;
    public float headshotMultiplier = 2.0f;
    public float hitRadius = 0.08f;

    [HideInInspector]
    public Transform ownerRoot;
    [HideInInspector]
    public string serverWeaponId = "rifle";
    [HideInInspector]
    public bool isVisualOnly = false;
    [HideInInspector]
    public HashSet<string> volleyReportedTargets;
    [HideInInspector]
    public int shotSeq;

    public bool HasHit { get; private set; }
    public static event Action<Vector3, bool, bool> OnBulletImpact;

    [Header("Xoay bù Model")]
    [Tooltip("Chỉnh góc xoay này nếu thân đạn bị nằm ngang. Thử X = 90 hoặc Y = 90.")]
    public Vector3 modelRotationOffset = Vector3.zero;

    [Header("Hiệu ứng phát sáng")]
    [Tooltip("Màu của vệt sáng và ánh sáng đạn")]
    public Color glowColor = Color.yellow;
    [Tooltip("Độ dài của vệt sáng")]
    public float trailTime = 0.1f;

    private Vector3 _prevPos;
    private Vector3 _travelDir;
    private int _mapBoundaryLayer = -1;
    private static Material _cachedTrailMat;
    private static Material _cachedImpactMat;

    void Awake()
    {
        // Đảm bảo ngay frame Instantiate đạn là trigger + kinematic để không bao giờ gây lực đẩy ngược lên Player
        if (TryGetComponent<Collider>(out var col))
            col.isTrigger = true;
        if (TryGetComponent<Rigidbody>(out var rb))
        {
            rb.useGravity = false;
            rb.isKinematic = true;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        }
    }

    void Start()
    {
        _mapBoundaryLayer = LayerMask.NameToLayer("MapBoundary");
        speed = Mathf.Max(speed, 220f);
        _travelDir = transform.forward;
        transform.rotation = transform.rotation * Quaternion.Euler(modelRotationOffset);

        if (ownerRoot != null && TryGetComponent<Collider>(out var selfCol))
        {
            Collider[] ownerCols = ownerRoot.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < ownerCols.Length; i++)
            {
                if (ownerCols[i] != null)
                    Physics.IgnoreCollision(selfCol, ownerCols[i], true);
            }
        }

        _prevPos = transform.position;
        SetupGlowEffect();

        if (CheckPointBlankOverlap())
            return;

        Destroy(gameObject, lifetime);
    }

    void Update()
    {
        if (HasHit) return;

        float stepDistance = speed * Time.deltaTime;
        Vector3 dir = _travelDir.sqrMagnitude > 0.0001f ? _travelDir : transform.forward;
        Vector3 nextPos = _prevPos + dir * stepDistance;

        if (stepDistance > 0.0001f)
        {
            RaycastHit[] hits = Physics.SphereCastAll(
                _prevPos,
                hitRadius,
                dir,
                stepDistance,
                ~0,
                QueryTriggerInteraction.Collide);

            if (hits != null && hits.Length > 0)
            {
                Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

                for (int i = 0; i < hits.Length; i++)
                {
                    RaycastHit hit = hits[i];
                    Collider col = hit.collider;
                    if (col == null) continue;

                    if (ownerRoot != null && (col.transform == ownerRoot || col.transform.IsChildOf(ownerRoot)))
                        continue;

                    if (col.CompareTag("Bullet") || col.CompareTag("EnemyBullet"))
                        continue;

                    if (_mapBoundaryLayer >= 0 && col.gameObject.layer == _mapBoundaryLayer)
                        continue;

                    EnemyController enemy = col.GetComponentInParent<EnemyController>();
                    if (enemy != null)
                    {
                        if (enemy.IsDead) continue;

                        Vector3 impactPoint = hit.distance > 0f ? hit.point : transform.position;
                        if (isVisualOnly)
                        {
                            RegisterSurfaceImpact(impactPoint, hit.normal);
                            return;
                        }

                        bool isHeadshot = col.name.IndexOf("HeadHitbox", StringComparison.OrdinalIgnoreCase) >= 0;
                        float finalDamage = isHeadshot ? damage * headshotMultiplier : damage;
                        RegisterEnemyImpact(enemy, impactPoint, dir, finalDamage, isHeadshot);
                        return;
                    }

                    RemotePlayerIdentity remote = col.GetComponentInParent<RemotePlayerIdentity>();
                    if (remote != null)
                    {
                        if (remote.IsDead) continue;

                        if (!isVisualOnly && IsFriendlyTeammate(remote))
                            continue;

                        Vector3 impactPoint = hit.distance > 0f ? hit.point : transform.position;
                        if (isVisualOnly)
                        {
                            RegisterSurfaceImpact(impactPoint, hit.normal);
                            return;
                        }

                        bool isHeadshot = col.name.IndexOf("HeadHitbox", StringComparison.OrdinalIgnoreCase) >= 0;
                        float finalDamage = isHeadshot ? damage * headshotMultiplier : damage;
                        RegisterRemotePlayerImpact(remote, impactPoint, dir, finalDamage, isHeadshot);
                        return;
                    }

                    if (!col.isTrigger)
                    {
                        Vector3 impactPoint = hit.distance > 0f ? hit.point : transform.position;
                        RegisterSurfaceImpact(impactPoint, hit.normal);
                        return;
                    }
                }
            }
        }

        transform.position = nextPos;
        _prevPos = nextPos;
    }

    private bool CheckPointBlankOverlap()
    {
        Collider[] overlaps = Physics.OverlapSphere(_prevPos, hitRadius, ~0, QueryTriggerInteraction.Collide);
        if (overlaps == null || overlaps.Length == 0)
            return false;

        EnemyController bestEnemy = null;
        RemotePlayerIdentity bestRemote = null;
        bool bestIsHeadshot = false;
        Collider fallbackSolid = null;

        for (int i = 0; i < overlaps.Length; i++)
        {
            Collider col = overlaps[i];
            if (col == null) continue;
            if (ownerRoot != null && (col.transform == ownerRoot || col.transform.IsChildOf(ownerRoot)))
                continue;
            if (col.CompareTag("Bullet") || col.CompareTag("EnemyBullet"))
                continue;
            if (_mapBoundaryLayer >= 0 && col.gameObject.layer == _mapBoundaryLayer)
                continue;

            EnemyController enemy = col.GetComponentInParent<EnemyController>();
            if (enemy != null)
            {
                if (enemy.IsDead) continue;
                bool isHead = col.name.IndexOf("HeadHitbox", StringComparison.OrdinalIgnoreCase) >= 0;
                if (bestEnemy == null || (!bestIsHeadshot && isHead))
                {
                    bestEnemy = enemy;
                    bestRemote = null;
                    bestIsHeadshot = isHead;
                }
                continue;
            }

            RemotePlayerIdentity remote = col.GetComponentInParent<RemotePlayerIdentity>();
            if (remote != null)
            {
                if (remote.IsDead) continue;
                if (!isVisualOnly && IsFriendlyTeammate(remote)) continue;
                bool isHead = col.name.IndexOf("HeadHitbox", StringComparison.OrdinalIgnoreCase) >= 0;
                if ((bestEnemy == null && bestRemote == null) || (!bestIsHeadshot && isHead))
                {
                    bestRemote = remote;
                    bestIsHeadshot = isHead;
                }
                continue;
            }

            if (!col.isTrigger && fallbackSolid == null)
                fallbackSolid = col;
        }

        if (bestEnemy != null)
        {
            if (isVisualOnly)
            {
                RegisterSurfaceImpact(_prevPos, -_travelDir);
                return true;
            }
            float finalDamage = bestIsHeadshot ? damage * headshotMultiplier : damage;
            RegisterEnemyImpact(bestEnemy, _prevPos, _travelDir, finalDamage, bestIsHeadshot);
            return true;
        }

        if (bestRemote != null)
        {
            if (isVisualOnly)
            {
                RegisterSurfaceImpact(_prevPos, -_travelDir);
                return true;
            }
            float finalDamage = bestIsHeadshot ? damage * headshotMultiplier : damage;
            RegisterRemotePlayerImpact(bestRemote, _prevPos, _travelDir, finalDamage, bestIsHeadshot);
            return true;
        }

        if (fallbackSolid != null)
        {
            RegisterSurfaceImpact(_prevPos, -_travelDir);
            return true;
        }

        return false;
    }

    private void RegisterEnemyImpact(EnemyController enemy, Vector3 impactPoint, Vector3 dir, float finalDamage, bool isHeadshot)
    {
        HasHit = true;
        if (TryGetComponent<Collider>(out var selfCol))
            selfCol.enabled = false;

        enemy.TakeDamage(finalDamage, impactPoint, dir, isHeadshot);
        OnBulletImpact?.Invoke(impactPoint, true, isHeadshot);
        Destroy(gameObject);
    }

    private static bool IsFriendlyTeammate(RemotePlayerIdentity remote)
    {
        if (remote == null) return false;
        MatchGameplayBridge bridge = MatchGameplayBridge.ActiveInstance;
        return bridge != null && bridge.IsTeamMode && bridge.IsTeammate(remote.UserId, remote.Team);
    }

    private void RegisterRemotePlayerImpact(RemotePlayerIdentity remote, Vector3 impactPoint, Vector3 dir, float finalDamage, bool isHeadshot)
    {
        HasHit = true;
        if (TryGetComponent<Collider>(out var selfCol))
            selfCol.enabled = false;

        bool canSendDamage = volleyReportedTargets == null || volleyReportedTargets.Add(remote.UserId);
        if (canSendDamage && NakamaMatchSync.ActiveInstance != null && NakamaMatchSync.ActiveInstance.IsInMatch)
        {
            _ = NakamaMatchSync.ActiveInstance.SendDamageAsync(
                remote.UserId,
                Mathf.Max(1, Mathf.RoundToInt(finalDamage)),
                isHeadshot,
                string.IsNullOrEmpty(serverWeaponId) ? "rifle" : serverWeaponId,
                shotSeq);
        }

        SpawnSurfaceSpark(impactPoint, -dir);
        OnBulletImpact?.Invoke(impactPoint, true, isHeadshot);
        Destroy(gameObject);
    }

    private void RegisterSurfaceImpact(Vector3 impactPoint, Vector3 normal)
    {
        HasHit = true;
        if (TryGetComponent<Collider>(out var selfCol))
            selfCol.enabled = false;

        SpawnSurfaceSpark(impactPoint, normal);
        OnBulletImpact?.Invoke(impactPoint, false, false);
        Destroy(gameObject);
    }

    private void SetupGlowEffect()
    {
        TrailRenderer trail = gameObject.GetComponent<TrailRenderer>();
        if (trail == null)
            trail = gameObject.AddComponent<TrailRenderer>();

        trail.time = trailTime;
        trail.startWidth = 0.1f;
        trail.endWidth = 0f;

        if (_cachedTrailMat == null)
        {
            Shader s = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
            _cachedTrailMat = new Material(s);
        }
        trail.sharedMaterial = _cachedTrailMat;
        trail.startColor = glowColor;
        trail.endColor = new Color(glowColor.r, glowColor.g, glowColor.b, 0f);

        if (transform.Find("BulletLight") == null)
        {
            GameObject lightObj = new GameObject("BulletLight");
            lightObj.transform.SetParent(transform, false);
            lightObj.transform.localPosition = Vector3.zero;

            Light pointLight = lightObj.AddComponent<Light>();
            pointLight.type = LightType.Point;
            pointLight.color = glowColor;
            pointLight.range = 3f;
            pointLight.intensity = 2f;
        }
    }

    private static void SpawnSurfaceSpark(Vector3 pos, Vector3 normal)
    {
        var go = new GameObject("BulletSurfaceSpark");
        go.transform.position = pos + normal * 0.02f;
        if (normal.sqrMagnitude > 0.001f)
            go.transform.rotation = Quaternion.LookRotation(normal);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = 0.25f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.12f, 0.24f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 5.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
        main.startColor = new Color(1f, 0.85f, 0.45f, 1f);

        var emission = ps.emission;
        emission.enabled = true;
        emission.SetBursts(new ParticleSystem.Burst[] { new ParticleSystem.Burst(0f, 6) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 35f;
        shape.radius = 0.05f;

        if (_cachedImpactMat == null)
        {
            Shader s = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
            _cachedImpactMat = new Material(s);
        }
        go.GetComponent<ParticleSystemRenderer>().sharedMaterial = _cachedImpactMat;

        ps.Play();
        Destroy(go, 0.8f);
    }
}
