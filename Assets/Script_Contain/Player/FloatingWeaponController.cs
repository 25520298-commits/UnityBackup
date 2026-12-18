using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Procedural floating-weapon motion controller (no hands required).
/// Handles Idle levitation, Moving sway, Firing recoil, Reload choreography, and Death drop
/// relative to the weapon's base local pose.
/// </summary>
public class FloatingWeaponController : MonoBehaviour
{
    [Header("Target")]
    public Transform weaponVisual;
    public Transform magazineTransform;
    public bool isPlayerWeapon = true;

    [Header("Idle Levitation")]
    public float idleBobAmplitude = 0.035f;
    public float idleBobSpeed = 2.4f;
    public float idleHoverRoll = 1.5f;

    [Header("Movement & Mouse Sway")]
    public float moveSwayAmount = 0.04f;
    public float mouseSwayAmount = 2.5f;
    public float swaySmoothSpeed = 10f;

    [Header("Procedural Recoil")]
    public float recoilKickZ = -0.14f;
    public float recoilPitchX = -9f;
    public float recoilRandomYawRoll = 2.5f;
    public float recoilReturnSpeed = 14f;

    [Header("Reload Choreography")]
    public float magazineDropDistance = 0.14f;

    [Header("Death Drop")]
    public float deathDropY = -0.45f;
    public float deathDropSpeed = 7f;

    [Header("Wall Anti-Clip")]
    public bool enableWallAvoidance = true;
    public float wallProbeRadius = 0.24f;
    public float wallAvoidSmoothSpeed = 22f;
    public float maxWallTiltPitch = 52f;
    public float wallLiftY = 0.16f;

    [Header("Sprint Sway & Aim Steadiness")]
    public float sprintBobAmplitude = 0.055f;
    public float sprintBobFrequency = 11.5f;
    public float sprintRollAngle = 4.2f;
    public float sprintYawAngle = 3.0f;
    public float aimMotionDamping = 0.35f;

    private Vector3 _baseLocalPos;
    private Quaternion _baseLocalRot;
    private Vector3 _magBaseLocalPos;
    private bool _hasMag;

    private Shooting _shooting;
    private GameManager _gameManager;
    private ThirdPersonAimZoom _aimZoom;
    private Controller _parentController;
    private Rigidbody _parentRb;
    private NavMeshAgent _parentAgent;
    private Vector3 _lastWorldPos;
    private float _sprintPhase;
    private float _smoothedSprintSwayFactor;

    private float _recoilZ;
    private float _recoilPitch;
    private float _recoilYaw;
    private float _recoilRoll;

    private Vector3 _smoothedMoveOffset;
    private Vector2 _smoothedMouseSway;
    private Vector3 _smoothedWallPosOffset;
    private Vector3 _smoothedWallEulerOffset;

    private bool _isReloading;
    private float _reloadProgress;
    private bool _isDead;
    private float _deathBlend;
    private bool _hasExternalAim;
    private Quaternion _externalAimWorldRot = Quaternion.identity;

    private void Awake()
    {
        if (weaponVisual == null)
            weaponVisual = transform;

        _baseLocalPos = weaponVisual.localPosition;
        _baseLocalRot = weaponVisual.localRotation;

        if (magazineTransform == null)
            magazineTransform = FindMagazineChild(weaponVisual);

        if (magazineTransform != null)
        {
            _hasMag = true;
            _magBaseLocalPos = magazineTransform.localPosition;
        }

        _shooting = GetComponent<Shooting>();
        _gameManager = FindFirstObjectByType<GameManager>();
        _aimZoom = GetComponentInParent<ThirdPersonAimZoom>();
        _parentController = GetComponentInParent<Controller>();
        _parentRb = GetComponentInParent<Rigidbody>();
        _parentAgent = GetComponentInParent<NavMeshAgent>();
        _lastWorldPos = transform.position;
        DisableChildWeaponColliders(weaponVisual);
    }

    private static void DisableChildWeaponColliders(Transform root)
    {
        if (root == null) return;
        Collider[] cols = root.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < cols.Length; i++)
        {
            if (cols[i] == null) continue;
            cols[i].enabled = false;
            cols[i].isTrigger = true;
        }
    }

    private void LateUpdate()
    {
        if (weaponVisual == null) return;
        if (isPlayerWeapon && ((_gameManager != null && _gameManager.IsGameplayPaused) || BuyMenuController.IsBuyMenuOpen || InMatchChatController.IsChatOpen))
            return;

        float dt = Time.deltaTime;

        // 1. Death blend
        float targetDeath = _isDead ? 1f : 0f;
        _deathBlend = Mathf.Lerp(_deathBlend, targetDeath, dt * deathDropSpeed);

        // 2. Recoil spring recovery
        _recoilZ = Mathf.Lerp(_recoilZ, 0f, dt * recoilReturnSpeed);
        _recoilPitch = Mathf.Lerp(_recoilPitch, 0f, dt * recoilReturnSpeed);
        _recoilYaw = Mathf.Lerp(_recoilYaw, 0f, dt * recoilReturnSpeed);
        _recoilRoll = Mathf.Lerp(_recoilRoll, 0f, dt * recoilReturnSpeed);

        // 3. Idle levitation (fades out when dead, damped smoothly during ADS)
        float aimSteadiness = (isPlayerWeapon && _aimZoom != null)
            ? Mathf.Lerp(1f, aimMotionDamping, _aimZoom.AimBlend)
            : 1f;
        float aliveFactor = (1f - _deathBlend) * aimSteadiness;
        float bobY = Mathf.Sin(Time.time * idleBobSpeed) * idleBobAmplitude * aliveFactor;
        float hoverRoll = Mathf.Cos(Time.time * (idleBobSpeed * 0.8f)) * idleHoverRoll * aliveFactor;

        // 4. Movement & mouse sway
        Vector3 localVel = MeasureLocalHorizontalVelocity();
        Vector3 targetMoveOffset = new Vector3(
            Mathf.Clamp(-localVel.x * 0.008f, -moveSwayAmount, moveSwayAmount),
            Mathf.Abs(Mathf.Sin(Time.time * 9.5f)) * Mathf.Clamp01(localVel.magnitude / 6f) * (moveSwayAmount * 0.55f),
            Mathf.Clamp(-localVel.z * 0.008f, -moveSwayAmount, moveSwayAmount)
        ) * aliveFactor;
        _smoothedMoveOffset = Vector3.Lerp(_smoothedMoveOffset, targetMoveOffset, dt * swaySmoothSpeed);

        Vector2 targetMouse = Vector2.zero;
        if (isPlayerWeapon && !_isDead && Cursor.lockState == CursorLockMode.Locked)
        {
            float mx = Mathf.Clamp(Input.GetAxisRaw("Mouse X"), -4f, 4f);
            float my = Mathf.Clamp(Input.GetAxisRaw("Mouse Y"), -4f, 4f);
            targetMouse = new Vector2(-my * mouseSwayAmount * 0.5f, mx * mouseSwayAmount) * aimSteadiness;
        }
        _smoothedMouseSway = Vector2.Lerp(_smoothedMouseSway, targetMouse, dt * swaySmoothSpeed);

        // 4b. Subtle procedural Sprint bob/sway (off when paused, stationary, airborne, or ADS)
        bool activeSprint = isPlayerWeapon && !_isDead && _parentController != null &&
                            _parentController.IsSprinting && _parentController.IsGrounded;
        float targetSprintFactor = activeSprint ? (_aimZoom != null ? _aimZoom.CurrentSprintSwayFactor : 1f) : 0f;
        _smoothedSprintSwayFactor = Mathf.Lerp(_smoothedSprintSwayFactor, targetSprintFactor, dt * 10f);

        Vector3 sprintPosOffset = Vector3.zero;
        Vector3 sprintEulerOffset = Vector3.zero;
        if (_smoothedSprintSwayFactor > 0.002f)
        {
            float weaponSwayMult = (_shooting != null && _shooting.currentWeaponData != null)
                ? Mathf.Clamp(_shooting.currentWeaponData.sprintSwayMultiplier, 0.2f, 2.5f)
                : 1f;
            _sprintPhase += dt * sprintBobFrequency;
            float swayAmp = _smoothedSprintSwayFactor * weaponSwayMult;
            sprintPosOffset = new Vector3(
                Mathf.Cos(_sprintPhase * 0.5f) * sprintBobAmplitude * 0.65f * swayAmp,
                Mathf.Abs(Mathf.Sin(_sprintPhase)) * sprintBobAmplitude * swayAmp,
                0f);
            sprintEulerOffset = new Vector3(
                -Mathf.Abs(Mathf.Sin(_sprintPhase)) * sprintRollAngle * 0.6f * swayAmp,
                Mathf.Cos(_sprintPhase * 0.5f) * sprintYawAngle * swayAmp,
                Mathf.Sin(_sprintPhase * 0.5f) * sprintRollAngle * swayAmp);
        }

        // 5. Reload choreography
        Vector3 reloadPosOffset = Vector3.zero;
        Vector3 reloadEulerOffset = Vector3.zero;
        float magDropOffset = 0f;

        if (_isReloading && !_isDead)
        {
            float p = Mathf.Clamp01(_reloadProgress);
            if (p < 0.22f)
            {
                float k = Mathf.SmoothStep(0f, 1f, p / 0.22f);
                reloadPosOffset = new Vector3(0f, -0.08f * k, 0f);
                reloadEulerOffset = new Vector3(-18f * k, 0f, 42f * k);
            }
            else if (p < 0.72f)
            {
                float k = (p - 0.22f) / 0.50f;
                float magWave = Mathf.Sin(k * Mathf.PI);
                reloadPosOffset = new Vector3(0f, -0.08f - 0.02f * magWave, 0f);
                reloadEulerOffset = new Vector3(-18f + 5f * magWave, 0f, 42f);
                magDropOffset = -magazineDropDistance * magWave;
            }
            else
            {
                float k = (p - 0.72f) / 0.28f;
                // Crisp upward "rack snap" around k ~ 0.45 then settle to 0
                float snap = Mathf.Sin(k * Mathf.PI);
                float settle = 1f - Mathf.SmoothStep(0f, 1f, k);
                reloadPosOffset = new Vector3(0f, -0.08f * settle, -0.06f * snap);
                reloadEulerOffset = new Vector3(-18f * settle - 14f * snap, 0f, 42f * settle);
            }
        }

        // 6. Death drop offset
        Vector3 deathPosOffset = new Vector3(0f, deathDropY * _deathBlend, 0f);
        Vector3 deathEulerOffset = new Vector3(22f * _deathBlend, 0f, 78f * _deathBlend);

        Quaternion baseLocalRot = _baseLocalRot;
        if (_hasExternalAim)
        {
            baseLocalRot = weaponVisual.parent != null
                ? Quaternion.Inverse(weaponVisual.parent.rotation) * _externalAimWorldRot
                : _externalAimWorldRot;
        }

        // 7. Two-stage wall anti-clipping (side clearance + forward barrel pull-back / high-ready tilt)
        Vector3 targetWallPosOffset = Vector3.zero;
        Vector3 targetWallEulerOffset = Vector3.zero;
        if (enableWallAvoidance && isPlayerWeapon && !_isDead && weaponVisual.parent != null)
            ComputeWallAvoidance(weaponVisual.parent, baseLocalRot, out targetWallPosOffset, out targetWallEulerOffset);

        float wallLerp = 1f - Mathf.Exp(-wallAvoidSmoothSpeed * dt);
        _smoothedWallPosOffset = Vector3.Lerp(_smoothedWallPosOffset, targetWallPosOffset, wallLerp);
        _smoothedWallEulerOffset = Vector3.Lerp(_smoothedWallEulerOffset, targetWallEulerOffset, wallLerp);

        // Combine onto weaponVisual relative to base or external aim pose
        Quaternion totalRotOffset = Quaternion.Euler(
            _recoilPitch + _smoothedMouseSway.x + reloadEulerOffset.x + deathEulerOffset.x + _smoothedWallEulerOffset.x + sprintEulerOffset.x,
            _recoilYaw + _smoothedMouseSway.y + reloadEulerOffset.y + deathEulerOffset.y + _smoothedWallEulerOffset.y + sprintEulerOffset.y,
            _recoilRoll + hoverRoll + reloadEulerOffset.z + deathEulerOffset.z + _smoothedWallEulerOffset.z + sprintEulerOffset.z);

        // Apply bob, recoil (_recoilZ < 0 -> -Z), and reload kick strictly along WeaponPivot's aimed axis
        Vector3 pivotSpacePosOffset = new Vector3(sprintPosOffset.x, bobY + sprintPosOffset.y, _recoilZ + sprintPosOffset.z) + reloadPosOffset;
        weaponVisual.localPosition = _baseLocalPos + _smoothedWallPosOffset + (baseLocalRot * pivotSpacePosOffset) + _smoothedMoveOffset + deathPosOffset;
        weaponVisual.localRotation = baseLocalRot * totalRotOffset;

        if (_hasMag && magazineTransform != null)
            magazineTransform.localPosition = _magBaseLocalPos + new Vector3(0f, magDropOffset, 0f);
    }

    public void SetExternalAimWorldRotation(Quaternion worldRot)
    {
        _hasExternalAim = true;
        _externalAimWorldRot = worldRot;
    }

    public void ClearExternalAimRotation()
    {
        _hasExternalAim = false;
    }

    public void ResetRecoil()
    {
        _recoilZ = 0f;
        _recoilPitch = 0f;
        _recoilYaw = 0f;
        _recoilRoll = 0f;
        _smoothedMoveOffset = Vector3.zero;
        _smoothedMouseSway = Vector2.zero;
        _smoothedWallPosOffset = Vector3.zero;
        _smoothedWallEulerOffset = Vector3.zero;
        _smoothedSprintSwayFactor = 0f;
    }

    public void TriggerRecoil()
    {
        if (_isDead) return;
        float maxYawRoll = Mathf.Max(0.5f, Mathf.Abs(recoilRandomYawRoll) * 2.5f);
        _recoilZ = Mathf.Clamp(_recoilZ + recoilKickZ, recoilKickZ * 2.2f, 0f);
        _recoilPitch = Mathf.Clamp(_recoilPitch + recoilPitchX, recoilPitchX * 2.4f, 0f);
        _recoilYaw = Mathf.Clamp(_recoilYaw + Random.Range(-recoilRandomYawRoll, recoilRandomYawRoll), -maxYawRoll, maxYawRoll);
        _recoilRoll = Mathf.Clamp(_recoilRoll + Random.Range(-recoilRandomYawRoll, recoilRandomYawRoll), -maxYawRoll, maxYawRoll);
    }

    public void SetRecoilTuning(float kickBackZ, float kickUpPitch)
    {
        recoilKickZ = kickBackZ;
        recoilPitchX = kickUpPitch;
    }

    public void RefreshMagazineReference(Transform explicitWeaponRoot = null)
    {
        if (weaponVisual == null) weaponVisual = transform;
        DisableChildWeaponColliders(weaponVisual);
        Transform searchRoot = explicitWeaponRoot != null ? explicitWeaponRoot : weaponVisual;
        DisableChildWeaponColliders(searchRoot);
        magazineTransform = FindMagazineChild(searchRoot);
        if (magazineTransform != null)
        {
            _hasMag = true;
            _magBaseLocalPos = magazineTransform.localPosition;
        }
        else
        {
            _hasMag = false;
        }
    }

    public void SetReloadState(bool reloading, float normalizedProgress)
    {
        _isReloading = reloading;
        _reloadProgress = Mathf.Clamp01(normalizedProgress);

        if (!reloading && _hasMag && magazineTransform != null)
            magazineTransform.localPosition = _magBaseLocalPos;
    }

    public void SetDeadState(bool dead)
    {
        _isDead = dead;
        if (dead)
        {
            _isReloading = false;
            _reloadProgress = 0f;
            if (_hasMag && magazineTransform != null)
                magazineTransform.localPosition = _magBaseLocalPos;
        }
        else
        {
            _deathBlend = 0f;
            ResetRecoil();
            if (weaponVisual != null)
            {
                weaponVisual.localPosition = _baseLocalPos;
                weaponVisual.localRotation = _baseLocalRot;
            }
            if (_hasMag && magazineTransform != null)
                magazineTransform.localPosition = _magBaseLocalPos;
        }
    }

    private Vector3 MeasureLocalHorizontalVelocity()
    {
        Vector3 worldVel = Vector3.zero;
        if (_parentRb != null)
        {
            worldVel = _parentRb.linearVelocity;
        }
        else if (_parentAgent != null && _parentAgent.enabled)
        {
            worldVel = _parentAgent.velocity;
        }
        else if (Time.deltaTime > 0.0001f)
        {
            worldVel = (transform.position - _lastWorldPos) / Time.deltaTime;
        }
        _lastWorldPos = transform.position;
        worldVel.y = 0f;

        Transform refSpace = transform.parent != null ? transform.parent : transform;
        return refSpace.InverseTransformDirection(worldVel);
    }

    private void ComputeWallAvoidance(
        Transform parent,
        Quaternion baseLocalRot,
        out Vector3 localPosOffset,
        out Vector3 eulerOffset)
    {
        float parentScale = Mathf.Max(0.01f, parent.lossyScale.x);
        float visualScale = Mathf.Max(0.01f, weaponVisual.lossyScale.z);
        float radiusWorld = wallProbeRadius * parentScale;

        Vector3 shoulderWorld = parent.TransformPoint(new Vector3(0f, _baseLocalPos.y, 0.15f));
        Vector3 desiredMountWorld = parent.TransformPoint(_baseLocalPos);
        Vector3 safeMountWorld = desiredMountWorld;

        float sideClip = 0f;
        float mountDist = Vector3.Distance(shoulderWorld, desiredMountWorld);
        if (mountDist > 0.001f)
        {
            Vector3 toMountDir = (desiredMountWorld - shoulderWorld) / mountDist;
            if (TryCastSolidObstacle(shoulderWorld, toMountDir, mountDist, radiusWorld, out RaycastHit mountHit))
            {
                float safeFrac = Mathf.Clamp01((mountHit.distance - 0.05f * parentScale) / mountDist);
                safeMountWorld = Vector3.Lerp(shoulderWorld, desiredMountWorld, safeFrac);
                sideClip = 1f - safeFrac;
            }
        }

        float localMuzzleZ = (_shooting != null && _shooting.bulletTransform != null)
            ? Mathf.Max(0.25f, _shooting.bulletTransform.localPosition.z)
            : 0.45f;
        float barrelReachWorld = localMuzzleZ * visualScale + 0.30f * parentScale;
        Vector3 aimForward = (parent.rotation * baseLocalRot) * Vector3.forward;

        float frontClip = 0f;
        if (barrelReachWorld > 0.05f &&
            TryCastSolidObstacle(safeMountWorld, aimForward, barrelReachWorld, radiusWorld * 0.72f, out RaycastHit barrelHit))
        {
            frontClip = Mathf.Clamp01(1f - (barrelHit.distance / Mathf.Max(0.01f, barrelReachWorld)));
            float pullBack = Mathf.Min(barrelReachWorld - barrelHit.distance, 0.65f * barrelReachWorld);
            safeMountWorld -= aimForward * pullBack;
        }

        float clipFactor = Mathf.Clamp01(Mathf.Max(sideClip, frontClip));
        localPosOffset = parent.InverseTransformPoint(safeMountWorld) - _baseLocalPos + new Vector3(0f, wallLiftY * clipFactor, 0f);
        eulerOffset = new Vector3(-maxWallTiltPitch * frontClip - 18f * sideClip, 0f, 16f * clipFactor);
    }

    private bool TryCastSolidObstacle(Vector3 origin, Vector3 dir, float maxDist, float radius, out RaycastHit bestHit)
    {
        bestHit = default;
        if (maxDist <= 0.001f) return false;

        RaycastHit[] hits = Physics.SphereCastAll(origin, radius, dir, maxDist, ~0, QueryTriggerInteraction.Ignore);
        if (hits == null || hits.Length == 0) return false;

        Transform root = transform.root;
        float closestDist = float.MaxValue;
        bool found = false;

        for (int i = 0; i < hits.Length; i++)
        {
            Collider col = hits[i].collider;
            if (col == null) continue;
            if (root != null && (col.transform == root || col.transform.IsChildOf(root))) continue;
            if (col.GetComponentInParent<EnemyController>() != null) continue;
            if (col.CompareTag("Bullet") || col.CompareTag("EnemyBullet")) continue;

            if (hits[i].distance < closestDist)
            {
                closestDist = hits[i].distance;
                bestHit = hits[i];
                found = true;
            }
        }

        return found;
    }

    private static Transform FindMagazineChild(Transform root)
    {
        if (root == null) return null;
        Transform[] children = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < children.Length; i++)
        {
            Transform c = children[i];
            if (c == root) continue;
            if (c.name == "Ak47_Magazine" || c.name.IndexOf("Mag", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return c;
        }
        return null;
    }
}
