using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Unified procedural animation + VFX controller for the limbless Sweet Potato character
/// (reusable for Player, Training Bots, and future Online Remote Players).
/// Handles:
/// - Run lean + squash/stretch hop + ground dust ParticleSystem
/// - Zero-leak MaterialPropertyBlock hit flash + directional punch + crumb burst VFX
/// - Cartoon tumble/squash death animation + purple/gold Death Burst VFX
/// </summary>
public class SweetPotatoVisualController : MonoBehaviour
{
    [Header("Visual References")]
    public Transform bodyTransform;
    public ParticleSystem runDustVfx;
    public Transform dustOrigin;
    public Renderer[] flashRenderers;

    [Header("Run / Hop Animation")]
    public float maxLeanAngle = 14f;
    public float hopHeight = 0.14f;
    public float hopFrequency = 10.5f;
    public float squashAmount = 0.12f;
    public float wobbleRoll = 8f;
    public float idleBreathSpeed = 2.4f;
    public float idleBreathScale = 0.022f;

    [Header("Hit & Death Tuning")]
    public float hitFlashDuration = 0.10f;
    public float deathAnimDuration = 1.05f;
    public Color bodyHitFlashColor = new Color(1f, 0.36f, 0.30f, 1f);
    public Color headshotFlashColor = new Color(1f, 0.878f, 0.278f, 1f);

    public bool IsDead { get; private set; }

    private static readonly int BaseColorProp = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorProp = Shader.PropertyToID("_Color");
    private static readonly int EmissionColorProp = Shader.PropertyToID("_EmissionColor");

    private Rigidbody _parentRb;
    private NavMeshAgent _parentAgent;
    private Controller _parentController;
    private MaterialPropertyBlock _mpb;

    private Vector3 _baseLocalPos;
    private Quaternion _baseLocalRot = Quaternion.identity;
    private Vector3 _baseLocalScale = Vector3.one;
    private Vector3 _lastWorldPos;

    private float _walkPhase;
    private float _smoothedSpeedRatio;
    private Vector3 _smoothedLocalMoveDir;
    private float _jumpSquash;

    private float _hitPunchAmount;
    private Vector3 _hitPunchLocalDir;

    private Coroutine _flashCoroutine;
    private Coroutine _deathCoroutine;
    private static Material _cachedParticleMat;

    private GameObject _teamRingGo;
    private GameObject _teamBandGo;
    private Renderer _teamRingRenderer;
    private Renderer _teamBandRenderer;
    private Material _teamRingMat;
    private Material _teamBandMat;
    private bool _teamVisualActive;
    private string _activeTeamName = string.Empty;

    private static readonly Color TeamRedColor = new Color(0.949f, 0.478f, 0.404f, 1f);
    private static readonly Color TeamBlueColor = new Color(0.380f, 0.824f, 0.776f, 1f);

    private void Awake()
    {
        _mpb = new MaterialPropertyBlock();
        _parentRb = GetComponentInParent<Rigidbody>();
        _parentAgent = GetComponentInParent<NavMeshAgent>();
        _parentController = GetComponentInParent<Controller>();
        _lastWorldPos = transform.position;

        if (bodyTransform == null)
        {
            Transform found = transform.Find("BodyMesh");
            bodyTransform = found != null ? found : transform;
        }

        _baseLocalPos = bodyTransform.localPosition;
        _baseLocalRot = bodyTransform.localRotation;
        _baseLocalScale = bodyTransform.localScale;

        CollectFlashRenderers();
        EnsureRunDustVfx();
    }

    private void OnEnable()
    {
        if (_parentController == null)
            _parentController = GetComponentInParent<Controller>();

        if (_parentController != null)
        {
            _parentController.OnJumped -= HandleJumped;
            _parentController.OnLanded -= HandleLanded;
            _parentController.OnJumped += HandleJumped;
            _parentController.OnLanded += HandleLanded;
        }
    }

    private void OnDisable()
    {
        if (_parentController != null)
        {
            _parentController.OnJumped -= HandleJumped;
            _parentController.OnLanded -= HandleLanded;
        }

        StopRunDust();
    }

    private void OnDestroy()
    {
        if (_parentController != null)
        {
            _parentController.OnJumped -= HandleJumped;
            _parentController.OnLanded -= HandleLanded;
        }
    }

    private void HandleJumped()
    {
        if (IsDead) return;
        _jumpSquash = 0.22f;
        if (runDustVfx != null)
            runDustVfx.Emit(6);
    }

    private void HandleLanded()
    {
        if (IsDead) return;
        _jumpSquash = -0.20f;
        if (runDustVfx != null)
            runDustVfx.Emit(6);
    }

    private void Update()
    {
        if (IsDead || bodyTransform == null) return;

        float dt = Time.deltaTime;
        bool isGrounded = _parentController == null || _parentController.IsGrounded;
        Vector3 worldVel = MeasureHorizontalVelocity();
        float speed = worldVel.magnitude;
        float targetRatio = Mathf.Clamp01(speed / 6f);
        _smoothedSpeedRatio = Mathf.Lerp(_smoothedSpeedRatio, targetRatio, dt * 10f);

        Vector3 localMoveDir = speed > 0.2f
            ? transform.InverseTransformDirection(worldVel.normalized)
            : Vector3.zero;
        _smoothedLocalMoveDir = Vector3.Lerp(_smoothedLocalMoveDir, localMoveDir, dt * 10f);

        if (isGrounded && _smoothedSpeedRatio > 0.03f)
            _walkPhase += dt * hopFrequency * (0.65f + 0.55f * _smoothedSpeedRatio);

        // Hop & squash/stretch (ground hop paused cleanly when airborne)
        float sinHop = Mathf.Abs(Mathf.Sin(_walkPhase));
        float hopY = isGrounded ? sinHop * hopHeight * _smoothedSpeedRatio : 0f;
        float squashY = isGrounded ? Mathf.Cos(_walkPhase * 2f) * squashAmount * _smoothedSpeedRatio : 0f;
        float breath = Mathf.Sin(Time.time * idleBreathSpeed) * idleBreathScale * (1f - 0.5f * _smoothedSpeedRatio);

        _jumpSquash = Mathf.Lerp(_jumpSquash, 0f, dt * 12f);

        float scaleY = 1f + squashY + breath + _jumpSquash;
        float scaleXZ = 1f - (squashY + breath) * 0.5f - (_jumpSquash * 0.45f);

        // Lean in movement direction + playful wobble roll
        float leanX = _smoothedLocalMoveDir.z * maxLeanAngle * _smoothedSpeedRatio;
        float leanZ = -_smoothedLocalMoveDir.x * maxLeanAngle * _smoothedSpeedRatio;
        float wobbleZ = isGrounded ? Mathf.Sin(_walkPhase) * wobbleRoll * _smoothedSpeedRatio : 0f;

        // Impact punch decay
        _hitPunchAmount = Mathf.Lerp(_hitPunchAmount, 0f, dt * 14f);
        float punchPitch = _hitPunchLocalDir.z * _hitPunchAmount * 18f;
        float punchRoll = -_hitPunchLocalDir.x * _hitPunchAmount * 18f;
        float punchSquash = _hitPunchAmount * 0.14f;

        bodyTransform.localPosition = _baseLocalPos + new Vector3(0f, hopY, 0f);
        bodyTransform.localRotation = _baseLocalRot * Quaternion.Euler(leanX + punchPitch, 0f, leanZ + wobbleZ + punchRoll);
        bodyTransform.localScale = new Vector3(
            _baseLocalScale.x * Mathf.Max(0.55f, scaleXZ + punchSquash * 0.5f),
            _baseLocalScale.y * Mathf.Max(0.55f, scaleY - punchSquash),
            _baseLocalScale.z * Mathf.Max(0.55f, scaleXZ + punchSquash * 0.5f));

        UpdateRunDustEmission(isGrounded && speed > 0.35f);
    }

    public void PlayHitReaction(Vector3 hitPoint, Vector3 hitDirection, bool isHeadshot = false)
    {
        if (IsDead) return;

        // Directional impact punch
        Vector3 flatDir = hitDirection;
        flatDir.y = 0f;
        if (flatDir.sqrMagnitude > 0.001f)
            _hitPunchLocalDir = transform.InverseTransformDirection(flatDir.normalized);
        else
            _hitPunchLocalDir = Vector3.back;

        _hitPunchAmount = isHeadshot ? 1.25f : 0.9f;

        if (_flashCoroutine != null)
            StopCoroutine(_flashCoroutine);
        _flashCoroutine = StartCoroutine(HitFlashRoutine(isHeadshot ? headshotFlashColor : bodyHitFlashColor));

        SpawnHitBurstVfx(hitPoint, isHeadshot);
    }

    public void PlayDeathAnimation(Vector3 hitDirection)
    {
        if (IsDead) return;
        IsDead = true;
        StopRunDust();
        if (_teamRingGo != null)
            _teamRingGo.SetActive(false);

        if (_flashCoroutine != null)
        {
            StopCoroutine(_flashCoroutine);
            _flashCoroutine = null;
            ClearMaterialFlash();
        }

        if (_deathCoroutine != null)
            StopCoroutine(_deathCoroutine);

        Vector3 burstPos = bodyTransform != null
            ? bodyTransform.position + Vector3.up * 0.7f
            : transform.position + Vector3.up * 0.7f;
        SpawnDeathBurstVfx(burstPos);

        _deathCoroutine = StartCoroutine(DeathAnimationRoutine(hitDirection));
    }

    public void ResetVisualState()
    {
        if (_deathCoroutine != null)
        {
            StopCoroutine(_deathCoroutine);
            _deathCoroutine = null;
        }
        if (_flashCoroutine != null)
        {
            StopCoroutine(_flashCoroutine);
            _flashCoroutine = null;
        }

        IsDead = false;
        _hitPunchAmount = 0f;
        _smoothedSpeedRatio = 0f;
        _jumpSquash = 0f;
        ClearMaterialFlash();

        if (bodyTransform != null)
        {
            bodyTransform.localPosition = _baseLocalPos;
            bodyTransform.localRotation = _baseLocalRot;
            bodyTransform.localScale = _baseLocalScale;
        }

        if (flashRenderers != null)
        {
            for (int i = 0; i < flashRenderers.Length; i++)
            {
                if (flashRenderers[i] != null)
                    flashRenderers[i].enabled = true;
            }
        }

        if (_teamVisualActive)
            SetTeamVisual(_activeTeamName, true);
    }

    /// <summary>
    /// Hiển thị vòng sáng chân và đai màu đội (Red/Blue) khi chơi chế độ đồng đội (2v2/TDM).
    /// Tự ẩn ở chế độ 1v1 / Solo để giữ nguyên tạo hình gốc.
    /// </summary>
    public void SetTeamVisual(string teamName, bool isTeamMode)
    {
        bool isRed = isTeamMode && string.Equals(teamName, "Red", System.StringComparison.OrdinalIgnoreCase);
        bool isBlue = isTeamMode && string.Equals(teamName, "Blue", System.StringComparison.OrdinalIgnoreCase);

        if (!isRed && !isBlue)
        {
            _teamVisualActive = false;
            _activeTeamName = string.Empty;
            if (_teamRingGo != null) _teamRingGo.SetActive(false);
            if (_teamBandGo != null) _teamBandGo.SetActive(false);
            return;
        }

        _teamVisualActive = true;
        _activeTeamName = isRed ? "Red" : "Blue";
        Color col = isRed ? TeamRedColor : TeamBlueColor;

        EnsureTeamVisualObjects();

        if (_teamRingMat != null)
        {
            _teamRingMat.SetColor(BaseColorProp, new Color(col.r, col.g, col.b, 0.85f));
            _teamRingMat.SetColor(ColorProp, new Color(col.r, col.g, col.b, 0.85f));
            if (_teamRingMat.HasProperty(EmissionColorProp))
                _teamRingMat.SetColor(EmissionColorProp, col * 1.15f);
        }

        if (_teamBandMat != null)
        {
            _teamBandMat.SetColor(BaseColorProp, col);
            _teamBandMat.SetColor(ColorProp, col);
            if (_teamBandMat.HasProperty(EmissionColorProp))
                _teamBandMat.SetColor(EmissionColorProp, col * 0.45f);
        }

        if (_teamRingGo != null) _teamRingGo.SetActive(!IsDead);
        if (_teamBandGo != null) _teamBandGo.SetActive(true);
    }

    private void EnsureTeamVisualObjects()
    {
        if (_teamRingGo == null)
        {
            _teamRingGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            _teamRingGo.name = "TeamGroundRing";
            Collider ringCol = _teamRingGo.GetComponent<Collider>();
            if (ringCol != null) Destroy(ringCol);

            _teamRingGo.transform.SetParent(transform, false);
            float localFeetY = 0.04f;
            Collider parentCol = GetComponentInParent<Collider>();
            if (parentCol != null)
                localFeetY = transform.InverseTransformPoint(new Vector3(transform.position.x, parentCol.bounds.min.y, transform.position.z)).y + 0.04f;

            _teamRingGo.transform.localPosition = new Vector3(0f, localFeetY, 0f);
            _teamRingGo.transform.localRotation = Quaternion.identity;
            _teamRingGo.transform.localScale = new Vector3(1.32f, 0.02f, 1.32f);

            _teamRingRenderer = _teamRingGo.GetComponent<Renderer>();
            if (_teamRingRenderer != null)
            {
                _teamRingRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _teamRingRenderer.receiveShadows = false;
                Shader sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Standard");
                _teamRingMat = new Material(sh);
                _teamRingRenderer.sharedMaterial = _teamRingMat;
            }
        }

        if (_teamBandGo == null)
        {
            Transform bandParent = bodyTransform != null ? bodyTransform : transform;
            _teamBandGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            _teamBandGo.name = "TeamBodyBand";
            Collider bandCol = _teamBandGo.GetComponent<Collider>();
            if (bandCol != null) Destroy(bandCol);

            _teamBandGo.transform.SetParent(bandParent, false);
            Vector3 localCenter = new Vector3(0f, 0.72f, 0f);
            float radiusScale = 0.92f;
            Renderer bodyR = bandParent.GetComponent<Renderer>();
            if (bodyR != null)
            {
                Bounds b = bodyR.bounds;
                localCenter = bandParent.InverseTransformPoint(b.center);
                float maxHoriz = Mathf.Max(b.size.x, b.size.z);
                float parentScale = Mathf.Max(0.01f, Mathf.Max(bandParent.lossyScale.x, bandParent.lossyScale.z));
                radiusScale = Mathf.Clamp((maxHoriz / parentScale) * 1.05f, 0.65f, 1.45f);
            }

            _teamBandGo.transform.localPosition = localCenter;
            _teamBandGo.transform.localRotation = Quaternion.identity;
            _teamBandGo.transform.localScale = new Vector3(radiusScale, 0.09f, radiusScale);

            _teamBandRenderer = _teamBandGo.GetComponent<Renderer>();
            if (_teamBandRenderer != null)
            {
                _teamBandRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                _teamBandMat = new Material(sh);
                _teamBandRenderer.sharedMaterial = _teamBandMat;
            }
        }
    }

    private IEnumerator HitFlashRoutine(Color flashCol)
    {
        ApplyMaterialFlash(flashCol);
        yield return new WaitForSeconds(hitFlashDuration);
        ClearMaterialFlash();
        _flashCoroutine = null;
    }

    private IEnumerator DeathAnimationRoutine(Vector3 hitDirection)
    {
        if (bodyTransform == null) yield break;

        Vector3 startPos = bodyTransform.localPosition;
        Quaternion startRot = bodyTransform.localRotation;
        Vector3 startScale = bodyTransform.localScale;

        Vector3 localDir = hitDirection.sqrMagnitude > 0.001f
            ? transform.InverseTransformDirection(hitDirection.normalized)
            : Vector3.back;
        float rollSign = localDir.x >= 0f ? -1f : 1f;
        Quaternion targetRot = startRot * Quaternion.Euler(24f, 0f, 95f * rollSign);

        float duration = Mathf.Max(0.3f, deathAnimDuration);
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);

            // Upward pop during first 25%, settle into ground squash afterward
            float pop = Mathf.Sin(Mathf.Min(1f, t * 2.2f) * Mathf.PI) * 0.32f;
            float fall = Mathf.SmoothStep(0f, 1f, t);

            bodyTransform.localPosition = startPos + new Vector3(0f, pop - 0.12f * fall, 0f);
            bodyTransform.localRotation = Quaternion.Slerp(startRot, targetRot, Mathf.SmoothStep(0f, 1f, Mathf.Min(1f, t * 1.45f)));

            Vector3 targetScale;
            if (t < 0.6f)
            {
                float k = t / 0.6f;
                targetScale = Vector3.Lerp(startScale, new Vector3(startScale.x * 1.15f, startScale.y * 0.14f, startScale.z * 1.15f), k);
            }
            else
            {
                float k = (t - 0.6f) / 0.4f;
                Vector3 squashed = new Vector3(startScale.x * 1.15f, startScale.y * 0.14f, startScale.z * 1.15f);
                targetScale = Vector3.Lerp(squashed, startScale * 0.02f, k);
            }
            bodyTransform.localScale = targetScale;

            yield return null;
        }

        _deathCoroutine = null;
    }

    private void ApplyMaterialFlash(Color flashCol)
    {
        if (flashRenderers == null || _mpb == null) return;
        for (int i = 0; i < flashRenderers.Length; i++)
        {
            Renderer r = flashRenderers[i];
            if (r == null) continue;
            r.GetPropertyBlock(_mpb);
            _mpb.SetColor(BaseColorProp, flashCol);
            _mpb.SetColor(ColorProp, flashCol);
            _mpb.SetColor(EmissionColorProp, flashCol * 0.55f);
            r.SetPropertyBlock(_mpb);
        }
    }

    private void ClearMaterialFlash()
    {
        if (flashRenderers == null || _mpb == null) return;
        _mpb.Clear();
        for (int i = 0; i < flashRenderers.Length; i++)
        {
            if (flashRenderers[i] != null)
                flashRenderers[i].SetPropertyBlock(_mpb);
        }
    }

    private void CollectFlashRenderers()
    {
        if (flashRenderers != null && flashRenderers.Length > 0) return;

        Renderer[] all = GetComponentsInChildren<Renderer>(true);
        var list = new List<Renderer>(all.Length);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] != null && !(all[i] is ParticleSystemRenderer))
                list.Add(all[i]);
        }
        flashRenderers = list.ToArray();
    }

    private Vector3 MeasureHorizontalVelocity()
    {
        Vector3 v = Vector3.zero;
        if (_parentRb != null)
        {
            v = _parentRb.linearVelocity;
        }
        else if (_parentAgent != null && _parentAgent.enabled)
        {
            v = _parentAgent.velocity;
        }
        else if (Time.deltaTime > 0.0001f)
        {
            v = (transform.position - _lastWorldPos) / Time.deltaTime;
        }
        _lastWorldPos = transform.position;
        v.y = 0f;
        return v;
    }

    // ==================== VFX HELPERS ====================

    private void EnsureRunDustVfx()
    {
        if (runDustVfx != null) return;

        var dustGo = new GameObject("RunDustVFX");
        dustGo.transform.SetParent(dustOrigin != null ? dustOrigin : transform, false);
        dustGo.transform.localPosition = new Vector3(0f, 0.05f, 0f);
        dustGo.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);

        runDustVfx = dustGo.AddComponent<ParticleSystem>();
        runDustVfx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = runDustVfx.main;
        main.playOnAwake = false;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.45f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 1.4f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.34f);
        main.startColor = new Color(0.86f, 0.78f, 0.68f, 0.55f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        var emission = runDustVfx.emission;
        emission.rateOverTime = 16f;
        emission.enabled = false;

        var shape = runDustVfx.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 0.25f;

        var sizeOverLife = runDustVfx.sizeOverLifetime;
        sizeOverLife.enabled = true;
        sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.8f, 1f, 0f));

        var psRenderer = dustGo.GetComponent<ParticleSystemRenderer>();
        psRenderer.sharedMaterial = GetSafeParticleMaterial();
    }

    private void UpdateRunDustEmission(bool moving)
    {
        if (runDustVfx == null) return;
        var emission = runDustVfx.emission;
        if (moving)
        {
            if (!emission.enabled)
            {
                emission.enabled = true;
                runDustVfx.Play();
            }
        }
        else if (emission.enabled)
        {
            emission.enabled = false;
        }
    }

    private void StopRunDust()
    {
        if (runDustVfx == null) return;
        var emission = runDustVfx.emission;
        emission.enabled = false;
        runDustVfx.Stop(true, ParticleSystemStopBehavior.StopEmitting);
    }

    private static void SpawnHitBurstVfx(Vector3 worldPos, bool isHeadshot)
    {
        var go = new GameObject("PotatoHitVFX");
        go.transform.position = worldPos;

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = 0.4f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.35f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(3.5f, isHeadshot ? 8.5f : 6.0f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.10f, isHeadshot ? 0.24f : 0.16f);
        main.gravityModifier = 1.2f;
        main.startColor = isHeadshot
            ? new ParticleSystem.MinMaxGradient(new Color(1f, 0.878f, 0.278f, 1f), new Color(1f, 0.96f, 0.72f, 1f))
            : new ParticleSystem.MinMaxGradient(new Color(0.957f, 0.769f, 0.102f, 1f), new Color(0.541f, 0.141f, 0.290f, 1f));

        var emission = ps.emission;
        emission.enabled = true;
        emission.SetBursts(new ParticleSystem.Burst[]
        {
            new ParticleSystem.Burst(0f, (short)(isHeadshot ? 16 : 10))
        });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.12f;

        var psr = go.GetComponent<ParticleSystemRenderer>();
        psr.sharedMaterial = GetSafeParticleMaterial();

        ps.Play();
        Destroy(go, 1.2f);
    }

    private static void SpawnDeathBurstVfx(Vector3 worldPos)
    {
        var go = new GameObject("PotatoDeathBurstVFX");
        go.transform.position = worldPos;

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = 0.6f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 10f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.42f);
        main.gravityModifier = 1.4f;
        // Purple sweet potato skin chunks + bright golden flesh crumbs
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.541f, 0.141f, 0.290f, 1f),
            new Color(1f, 0.878f, 0.278f, 1f));

        var emission = ps.emission;
        emission.enabled = true;
        emission.SetBursts(new ParticleSystem.Burst[]
        {
            new ParticleSystem.Burst(0f, 28)
        });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.35f;

        var sizeOverLife = ps.sizeOverLifetime;
        sizeOverLife.enabled = true;
        sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));

        var psr = go.GetComponent<ParticleSystemRenderer>();
        psr.sharedMaterial = GetSafeParticleMaterial();

        ps.Play();
        Destroy(go, 1.5f);
    }

    private static Material GetSafeParticleMaterial()
    {
        if (_cachedParticleMat != null) return _cachedParticleMat;
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
        _cachedParticleMat = new Material(shader);
        return _cachedParticleMat;
    }
}
