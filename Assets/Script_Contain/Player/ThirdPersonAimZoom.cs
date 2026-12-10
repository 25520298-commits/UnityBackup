using Unity.Cinemachine;
using UnityEngine;

/// <summary>
/// Manages Centered Third-Person Aim Zoom (Mouse1) on Cinemachine 3.x
/// and 4-tier Movement/Sprint Aim Instability (Idle/ADS, Walk, Sprint, Airborne).
/// </summary>
[DefaultExecutionOrder(-50)]
public class ThirdPersonAimZoom : MonoBehaviour
{
    [Header("Aim Zoom Input & Transitions")]
    public KeyCode aimKey = KeyCode.Mouse1;
    public float zoomInSpeed = 12f;
    public float zoomOutSpeed = 10f;

    [Header("Instability & Recoil Transitions")]
    public float spreadIncreaseSpeed = 14f;
    public float recoilSpreadDecayMultiplier = 1.0f;

    [Header("Sprint Camera Sway (Subtle)")]
    public float sprintCameraSwayAmpX = 0.08f;
    public float sprintCameraSwayAmpY = 0.06f;
    public float sprintCameraSwayFreq = 10.5f;

    [Header("Optional Scene Overrides")]
    [SerializeField] private CinemachineCamera targetCamera;

    public bool IsAiming { get; private set; }
    public float AimBlend { get; private set; }
    public float CurrentSpreadAngle { get; private set; } = 0.45f;
    public float Instability01 { get; private set; }
    public float CurrentSprintSwayFactor { get; private set; }
    public float BaseNormalFov => _hasCameraBaseline ? _baseFov : 60f;

    private Controller _controller;
    private Shooting _shooting;
    private GameManager _gameManager;
    private TrainingManager _trainingManager;
    private GetHit _getHit;

    private CinemachineCamera _vcam;
    private CinemachineOrbitalFollow _orbitalFollow;
    private CinemachineRotationComposer _rotationComposer;
    private CinemachineDeoccluder _deoccluder;

    private bool _hasCameraBaseline;
    private float _baseFov = 60f;
    private float _baseRadius = 30f;
    private Cinemachine3OrbitRig.Settings _baseOrbits;
    private Vector3 _baseOrbitalTargetOffset;
    private Vector3 _baseComposerTargetOffset;

    private float _stanceSpreadAngle = 0.45f;
    private float _recoilSpread;
    private float _sprintSwayBlend;
    private float _sprintSwayTime;
    private float _ladderCamBlend;

    private void Awake()
    {
        if (GetComponent<RemotePlayerIdentity>() != null || GetComponent<Controller>() == null)
        {
            enabled = false;
            return;
        }
        CacheComponents();
    }

    private void Start()
    {
        if (GetComponent<RemotePlayerIdentity>() != null || GetComponent<Controller>() == null)
        {
            enabled = false;
            return;
        }
        CacheComponents();
        TryBindCinemachineCamera();
        ResetInstability();
    }

    private void OnDisable()
    {
        IsAiming = false;
        AimBlend = 0f;
        _sprintSwayBlend = 0f;
        CurrentSprintSwayFactor = 0f;

        if (_controller != null)
            _controller.SetAimMovementState(false, 1f);

        RestoreCameraBaseline();
        if (GameSettingsManager.Instance != null)
            GameSettingsManager.Instance.SetAimSensitivityScale(1f);
    }

    private void OnDestroy()
    {
        if (GameSettingsManager.Instance != null)
            GameSettingsManager.Instance.SetAimSensitivityScale(1f);
    }

    private void CacheComponents()
    {
        if (_controller == null) _controller = GetComponent<Controller>();
        if (_shooting == null) _shooting = GetComponentInChildren<Shooting>(true);
        if (_getHit == null) _getHit = GetComponent<GetHit>();
        if (_gameManager == null) _gameManager = FindFirstObjectByType<GameManager>();
        if (_trainingManager == null) _trainingManager = FindFirstObjectByType<TrainingManager>();
    }

    private bool TryBindCinemachineCamera()
    {
        if (_hasCameraBaseline && _vcam != null)
            return true;

        if (targetCamera != null)
            _vcam = targetCamera;

        if (_vcam == null)
        {
            CinemachineCamera[] vcams = FindObjectsByType<CinemachineCamera>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            for (int i = 0; i < vcams.Length; i++)
            {
                if (vcams[i] != null && vcams[i].gameObject.activeInHierarchy)
                {
                    _vcam = vcams[i];
                    break;
                }
            }

            if (_vcam == null && vcams.Length > 0)
                _vcam = vcams[0];
        }

        if (_vcam == null)
            return false;

        _orbitalFollow = _vcam.GetComponent<CinemachineOrbitalFollow>();
        _rotationComposer = _vcam.GetComponent<CinemachineRotationComposer>();
        _deoccluder = _vcam.GetComponent<CinemachineDeoccluder>();

        if (_deoccluder != null)
        {
            int envLayer = LayerMask.NameToLayer("Environment");
            if (envLayer >= 0)
            {
                _deoccluder.CollideAgainst = 1 << envLayer;
            }
            _deoccluder.MinimumDistanceFromTarget = Mathf.Max(_deoccluder.MinimumDistanceFromTarget, 3.2f);
            var avoid = _deoccluder.AvoidObstacles;
            avoid.Enabled = true;
            avoid.CameraRadius = 0.45f;
            avoid.Damping = 0.22f;
            avoid.DampingWhenOccluded = 0.08f;
            _deoccluder.AvoidObstacles = avoid;
        }

        _baseFov = Mathf.Max(20f, _vcam.Lens.FieldOfView);

        if (_orbitalFollow != null)
        {
            _baseRadius = Mathf.Max(1f, _orbitalFollow.Radius);
            _baseOrbits = _orbitalFollow.Orbits;
            Vector3 orbOff = _orbitalFollow.TargetOffset;
            orbOff.x = 0f;
            _baseOrbitalTargetOffset = orbOff;
            _orbitalFollow.TargetOffset = orbOff;
        }

        if (_rotationComposer != null)
        {
            Vector3 compOff = _rotationComposer.TargetOffset;
            compOff.x = 0f;
            _baseComposerTargetOffset = compOff;
            _rotationComposer.TargetOffset = compOff;

            var comp = _rotationComposer.Composition;
            comp.ScreenPosition = new Vector2(0f, comp.ScreenPosition.y);
            _rotationComposer.Composition = comp;
        }

        _hasCameraBaseline = true;
        return true;
    }

    private void Update()
    {
        CacheComponents();
        float dt = Time.deltaTime;

        WeaponData w = _shooting != null ? _shooting.currentWeaponData : null;
        float aimFov = w != null ? Mathf.Clamp(w.aimFov, 18f, _baseFov) : 42f;
        float aimSensMult = w != null ? Mathf.Clamp(w.aimSensitivityMultiplier, 0.20f, 1.0f) : 0.70f;
        float aimMoveMult = w != null ? Mathf.Clamp(w.aimMoveSpeedMultiplier, 0.35f, 1.0f) : 0.65f;

        bool blocked = IsInputOrStateBlocked();
        bool wantsAim = !blocked && KeyBindManager.GetKey(GameAction.Aim);
        IsAiming = wantsAim;

        float blendSpeed = IsAiming ? zoomInSpeed : zoomOutSpeed;
        float targetBlend = IsAiming ? 1f : 0f;
        AimBlend = Mathf.MoveTowards(AimBlend, targetBlend, dt * Mathf.Max(1f, blendSpeed));

        if (_controller != null)
            _controller.SetAimMovementState(IsAiming, aimMoveMult);

        if (GameSettingsManager.EnsureInstance() != null)
        {
            float autoRatio = _hasCameraBaseline ? Mathf.Clamp(aimFov / Mathf.Max(1f, _baseFov), 0.30f, 1f) : 0.70f;
            float effectiveAimSens = Mathf.Min(aimSensMult, Mathf.Lerp(aimSensMult, autoRatio, 0.35f));
            GameSettingsManager.Instance.SetAimSensitivityScale(Mathf.Lerp(1f, effectiveAimSens, AimBlend));
        }

        bool climbing = !blocked && _controller != null && _controller.IsClimbingLadder;
        _ladderCamBlend = Mathf.MoveTowards(_ladderCamBlend, climbing ? 1f : 0f, dt * 6f);

        UpdateAimInstability(dt, w, blocked);
    }

    private void LateUpdate()
    {
        if (!TryBindCinemachineCamera())
            return;

        WeaponData w = _shooting != null ? _shooting.currentWeaponData : null;
        float aimFov = w != null ? Mathf.Clamp(w.aimFov, 18f, _baseFov) : 42f;
        float distMult = w != null ? Mathf.Clamp(w.aimDistanceMultiplier, 0.45f, 0.98f) : 0.70f;
        float vertAdd = w != null ? w.aimVerticalOffsetAdd : 0.35f;
        float weaponSwayMult = w != null ? Mathf.Clamp(w.sprintSwayMultiplier, 0.2f, 2.5f) : 1.0f;

        float charScale = Mathf.Clamp(transform.lossyScale.y, 1f, 10f);

        // 1. Interpolate FOV cleanly
        var lens = _vcam.Lens;
        lens.FieldOfView = Mathf.Lerp(_baseFov, aimFov, AimBlend);
        _vcam.Lens = lens;

        // 2. Pull camera closer & lift slightly vertically while keeping X = 0 centered
        float ladderDistMult = Mathf.Lerp(1f, 0.48f, _ladderCamBlend);
        float activeDistMult = Mathf.Lerp(1f, distMult, AimBlend) * ladderDistMult;
        float ladderLiftWorld = 1.6f * _ladderCamBlend;
        float verticalLiftWorld = vertAdd * charScale * AimBlend + ladderLiftWorld;

        if (_orbitalFollow != null)
        {
            if (_orbitalFollow.OrbitStyle == CinemachineOrbitalFollow.OrbitStyles.ThreeRing)
            {
                var orbits = _baseOrbits;
                orbits.Top.Radius = _baseOrbits.Top.Radius * activeDistMult;
                orbits.Center.Radius = _baseOrbits.Center.Radius * activeDistMult;
                orbits.Bottom.Radius = _baseOrbits.Bottom.Radius * activeDistMult;
                _orbitalFollow.Orbits = orbits;
            }
            else
            {
                _orbitalFollow.Radius = _baseRadius * activeDistMult;
            }

            _orbitalFollow.TargetOffset = new Vector3(
                0f,
                _baseOrbitalTargetOffset.y + verticalLiftWorld * 0.6f,
                _baseOrbitalTargetOffset.z);
        }

        // 3. Apply centered vertical aim clearance + subtle sprint sway on composer TargetOffset
        Vector3 sprintSwayOffset = Vector3.zero;
        if (!IsInputOrStateBlocked() && _sprintSwayBlend > 0.001f)
        {
            float sx = Mathf.Sin(_sprintSwayTime * sprintCameraSwayFreq) * sprintCameraSwayAmpX;
            float sy = Mathf.Abs(Mathf.Cos(_sprintSwayTime * sprintCameraSwayFreq)) * sprintCameraSwayAmpY;
            sprintSwayOffset = new Vector3(sx, sy, 0f) * (charScale * weaponSwayMult * _sprintSwayBlend);
        }

        if (_rotationComposer != null)
        {
            _rotationComposer.TargetOffset = new Vector3(
                sprintSwayOffset.x,
                _baseComposerTargetOffset.y + verticalLiftWorld + sprintSwayOffset.y,
                _baseComposerTargetOffset.z);

            var comp = _rotationComposer.Composition;
            comp.ScreenPosition = new Vector2(0f, comp.ScreenPosition.y);
            _rotationComposer.Composition = comp;
        }
    }

    private void UpdateAimInstability(float dt, WeaponData w, bool blocked)
    {
        float baseAngle = w != null ? Mathf.Max(0.02f, w.baseSpreadAngle) : 0.45f;
        float aimMult = w != null ? Mathf.Clamp(w.aimSpreadMultiplier, 0.02f, 1.0f) : 0.25f;
        float walkAdd = w != null ? Mathf.Max(0f, w.walkSpreadAdd) : 0.80f;
        float sprintAdd = w != null ? Mathf.Max(0f, w.sprintSpreadAdd) : 2.80f;
        float airAdd = w != null ? Mathf.Max(0f, w.airSpreadAdd) : 4.20f;
        float maxAngle = w != null ? Mathf.Max(baseAngle, w.maxSpreadAngle) : 7.5f;
        float recSpeed = w != null ? Mathf.Max(1f, w.spreadRecoverySpeed) : 9.0f;

        if (blocked)
        {
            _sprintSwayBlend = Mathf.MoveTowards(_sprintSwayBlend, 0f, dt * 10f);
            CurrentSprintSwayFactor = _sprintSwayBlend;
            _recoilSpread = Mathf.MoveTowards(_recoilSpread, 0f, recSpeed * dt);
            _stanceSpreadAngle = Mathf.MoveTowards(_stanceSpreadAngle, baseAngle, recSpeed * dt);
            CurrentSpreadAngle = Mathf.Clamp(_stanceSpreadAngle + _recoilSpread, 0.02f, maxAngle);
            Instability01 = Mathf.InverseLerp(baseAngle * aimMult, maxAngle, CurrentSpreadAngle);
            return;
        }

        bool grounded = _controller == null || _controller.IsGrounded;
        bool sprinting = _controller != null && _controller.IsSprinting && !IsAiming;
        float horizSpeed = _controller != null ? _controller.HorizontalSpeed : 0f;
        float walkRef = _controller != null ? Mathf.Max(0.1f, _controller.walkSpeed) : 15f;
        float moveFactor = Mathf.Clamp01(horizSpeed / walkRef);

        // 1. Base stance (ADS tightens base spread smoothly)
        float targetSpread = baseAngle * Mathf.Lerp(1f, aimMult, AimBlend);

        // 2. Movement instability
        if (!grounded)
        {
            // Highest penalty while airborne; hipfire/movement makes it even looser
            targetSpread += airAdd + (moveFactor * walkAdd * 0.5f);
        }
        else if (sprinting && horizSpeed > 0.5f)
        {
            // Strong sprint spread penalty
            float sprintRatio = _controller != null
                ? Mathf.Clamp01(horizSpeed / Mathf.Max(0.1f, _controller.runSpeed))
                : 1f;
            targetSpread += Mathf.Lerp(walkAdd, sprintAdd, Mathf.Max(0.55f, sprintRatio));
        }
        else if (moveFactor > 0.04f)
        {
            // Walk adds moderate spread; Walk + ADS retains partial instability rather than locking at 0
            targetSpread += walkAdd * moveFactor * Mathf.Lerp(1f, 0.55f, AimBlend);
        }

        float interpRate = targetSpread > _stanceSpreadAngle ? spreadIncreaseSpeed : recSpeed;
        _stanceSpreadAngle = Mathf.MoveTowards(_stanceSpreadAngle, targetSpread, interpRate * dt);
        _recoilSpread = Mathf.MoveTowards(_recoilSpread, 0f, recSpeed * recoilSpreadDecayMultiplier * dt);

        CurrentSpreadAngle = Mathf.Clamp(_stanceSpreadAngle + _recoilSpread, 0.02f, maxAngle);
        Instability01 = Mathf.InverseLerp(baseAngle * aimMult, maxAngle, CurrentSpreadAngle);

        bool activeSprintSway = sprinting && grounded && horizSpeed > 0.5f;
        _sprintSwayBlend = Mathf.MoveTowards(_sprintSwayBlend, activeSprintSway ? 1f : 0f, dt * 8f);
        CurrentSprintSwayFactor = _sprintSwayBlend;
        if (_sprintSwayBlend > 0.001f)
            _sprintSwayTime += dt;
    }

    public void AddRecoilSpread(float amount)
    {
        if (amount <= 0f) return;
        WeaponData w = _shooting != null ? _shooting.currentWeaponData : null;
        float maxAngle = w != null ? w.maxSpreadAngle : 7.5f;
        _recoilSpread = Mathf.Min(_recoilSpread + amount, maxAngle);
        CurrentSpreadAngle = Mathf.Clamp(_stanceSpreadAngle + _recoilSpread, 0.02f, maxAngle);
    }

    public void ResetInstability()
    {
        WeaponData w = _shooting != null ? _shooting.currentWeaponData : null;
        float baseAngle = w != null ? Mathf.Max(0.02f, w.baseSpreadAngle) : 0.45f;
        _recoilSpread = 0f;
        _stanceSpreadAngle = baseAngle;
        CurrentSpreadAngle = baseAngle;
        Instability01 = 0f;
        _sprintSwayBlend = 0f;
        CurrentSprintSwayFactor = 0f;
    }

    private bool IsInputOrStateBlocked()
    {
        if (_gameManager != null && _gameManager.IsGameplayPaused) return true;
        if (KeyBindManager.IsListeningForKey || KeyBindManager.WasCancelledThisFrame) return true;
        if (BuyMenuController.IsBuyMenuOpen || InMatchChatController.IsChatOpen || InMatchChatController.WasClosedThisFrame) return true;
        if (_trainingManager != null && _trainingManager.IsPlacingModeActive) return true;
        if (_getHit != null && _getHit.IsDead) return true;
        if (Cursor.lockState != CursorLockMode.Locked) return true;
        return false;
    }

    private void RestoreCameraBaseline()
    {
        if (!_hasCameraBaseline || _vcam == null) return;

        var lens = _vcam.Lens;
        lens.FieldOfView = _baseFov;
        _vcam.Lens = lens;

        if (_orbitalFollow != null)
        {
            if (_orbitalFollow.OrbitStyle == CinemachineOrbitalFollow.OrbitStyles.ThreeRing)
                _orbitalFollow.Orbits = _baseOrbits;
            else
                _orbitalFollow.Radius = _baseRadius;

            _orbitalFollow.TargetOffset = _baseOrbitalTargetOffset;
        }

        if (_rotationComposer != null)
            _rotationComposer.TargetOffset = _baseComposerTargetOffset;
    }
}
