using System;
using UnityEngine;

public class Controller : MonoBehaviour
{
    private Rigidbody rb;
    private Collider rootCollider;

    [Header("Stats")]
    public float maxHealth = 100f; // Khai báo máu tối đa

    [Header("Movement Settings")]
    public float walkSpeed = 5f;
    public float runSpeed = 10f;
    public float rotationSpeed = 10f;

    [Header("Gravity & Stairs")]
    public float customGravity = 45f;
    public float maxFallSpeed = 80f;
    public float maxSlopeAngle = 50f;
    public float groundCheckExtraDistance = 0.25f;
    public float slopeStickVelocity = -4f;
    [Tooltip("Giới hạn vận tốc ngang tối đa chống văng OOB do depenetration spike")]
    public float maxHorizontalSpeed = 16f;
    [Tooltip("Giới hạn vận tốc đẩy lên tối đa chống bắn tung lên trời")]
    public float maxUpwardSpeed = 28f;

    [Header("Jump Settings")]
    public KeyCode jumpKey = KeyCode.Space;
    public float jumpHeight = 5.5f;
    public float coyoteTime = 0.12f;
    public float jumpBufferTime = 0.14f;
    public float fallGravityMultiplier = 1.35f;
    public float jumpUngroundedDuration = 0.15f;
    [Range(0.2f, 1f)] public float airControlMultiplier = 0.85f;

    [Header("Stairs & Ladders")]
    public float maxStepHeight = 0.65f;
    public float stepClimbSpeed = 24f;
    public float ladderClimbSpeed = 16f;
    [Tooltip("Chỉ bật nếu scene không được dựng sẵn LadderZone từ Editor Tool")]
    public bool autoSetupRuntimeLadders = false;

    [Header("Camera Reference")]
    public Transform cameraTransform;

    private GameManager gameManager;
    private TrainingManager trainingManager;
    private GetHit getHit;

    private float _coyoteTimer;
    private float _jumpBufferTimer;
    private float _jumpUngroundedTimer;
    private bool _wasGrounded;
    private LadderZone _activeLadder;
    private bool _isClimbingLadder;
    private float _ladderRegrabCooldown;
    private int _mapBoundaryLayer = -1;

    public bool IsRunning { get; private set; }
    public bool IsGrounded { get; private set; }
    public bool IsClimbingLadder => _isClimbingLadder;
    public bool IsJumping => !IsGrounded && rb != null && rb.linearVelocity.y > 0.1f;
    public float HorizontalSpeed { get; private set; }
    public bool IsSprinting => IsRunning;
    public float NormalizedMoveSpeed { get; private set; }
    public bool IsAiming { get; private set; }
    public float CurrentAimMoveSpeedMultiplier { get; private set; } = 1f;

    public event Action OnJumped;
    public event Action OnLanded;

    public void SetAimMovementState(bool aiming, float aimMoveSpeedMultiplier)
    {
        IsAiming = aiming;
        CurrentAimMoveSpeedMultiplier = Mathf.Clamp(aimMoveSpeedMultiplier, 0.30f, 1.0f);
    }

    void Start()
    {
        if (GetComponent<RemotePlayerIdentity>() != null)
        {
            enabled = false;
            return;
        }

        rb = GetComponent<Rigidbody>();
        rootCollider = GetComponent<Collider>();
        gameManager = FindFirstObjectByType<GameManager>();
        trainingManager = FindFirstObjectByType<TrainingManager>();
        getHit = GetComponent<GetHit>();

        // Khắc phục cài đặt trọng lực cũ {0, 0, -9.81} trong ProjectSettings làm nhân vật bay lên trời khi leo dốc
        if (Physics.gravity.y > -0.1f)
            Physics.gravity = new Vector3(0f, -9.81f, 0f);

        // Khóa cứng xoay X/Y/Z vật lý, bật ContinuousDynamic và giới hạn depenetration để va chạm không đẩy văng Player OOB
        rb.constraints = RigidbodyConstraints.FreezeRotation;
        rb.useGravity = true;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.maxDepenetrationVelocity = 5f;

        _mapBoundaryLayer = LayerMask.NameToLayer("MapBoundary");
        if (rootCollider is CapsuleCollider cap && cap.radius >= 0.48f)
        {
            cap.radius = 0.42f;
        }
        ApplyZeroFrictionMaterial();
        IgnoreOwnChildColliders();
        IgnoreRemotePlayerPhysicalCollisions();
        MapSafetyBounds.EnsureAttachedInScene(this);
        if (autoSetupRuntimeLadders && FindObjectsByType<LadderZone>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Length == 0)
        {
            LadderZone.AutoSetupSceneLadders();
            LadderZone.AutoSetupSmoothStairRamps();
        }

        if (cameraTransform == null && Camera.main != null)
        {
            cameraTransform = Camera.main.transform;
        }
    }

    private void OnDisable()
    {
        _isClimbingLadder = false;
        _activeLadder = null;
        if (rb != null)
            rb.useGravity = true;
    }

    public void ResetMovementState()
    {
        _isClimbingLadder = false;
        _activeLadder = null;
        _ladderRegrabCooldown = 0.25f;
        _coyoteTimer = 0f;
        _jumpBufferTimer = 0f;
        _jumpUngroundedTimer = 0f;
        _wasGrounded = false;
        IsRunning = false;
        HorizontalSpeed = 0f;
        NormalizedMoveSpeed = 0f;
        if (rb != null)
        {
            rb.useGravity = true;
            if (!rb.isKinematic)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
        }
        IgnoreOwnChildColliders();
        IgnoreRemotePlayerPhysicalCollisions();
    }

    public void IgnoreOwnChildColliders()
    {
        if (rootCollider == null) rootCollider = GetComponent<Collider>();
        if (rootCollider == null) return;
        Collider[] allCols = GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < allCols.Length; i++)
        {
            Collider c = allCols[i];
            if (c != null && c != rootCollider)
                Physics.IgnoreCollision(rootCollider, c, true);
        }
    }

    public void IgnoreRemotePlayerPhysicalCollisions()
    {
        if (rootCollider == null) rootCollider = GetComponent<Collider>();
        if (rootCollider == null) return;

        RemotePlayerIdentity[] remotes = FindObjectsByType<RemotePlayerIdentity>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < remotes.Length; i++)
        {
            if (remotes[i] == null) continue;
            Collider[] remoteCols = remotes[i].GetComponentsInChildren<Collider>(true);
            for (int c = 0; c < remoteCols.Length; c++)
            {
                if (remoteCols[c] != null && !remoteCols[c].isTrigger)
                    Physics.IgnoreCollision(rootCollider, remoteCols[c], true);
            }
        }
    }

    private void ApplyZeroFrictionMaterial()
    {
        if (rootCollider == null) return;
        var zeroFriction = new PhysicsMaterial("PlayerZeroFriction")
        {
            dynamicFriction = 0f,
            staticFriction = 0f,
            bounciness = 0f,
            frictionCombine = PhysicsMaterialCombine.Minimum,
            bounceCombine = PhysicsMaterialCombine.Minimum
        };
        rootCollider.material = zeroFriction;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (other == null) return;
        LadderZone zone = other.GetComponent<LadderZone>();
        if (zone != null)
            _activeLadder = zone;
    }

    private void OnTriggerStay(Collider other)
    {
        if (_activeLadder != null || other == null) return;
        LadderZone zone = other.GetComponent<LadderZone>();
        if (zone != null)
            _activeLadder = zone;
    }

    private void OnTriggerExit(Collider other)
    {
        if (other == null || _activeLadder == null) return;
        LadderZone zone = other.GetComponent<LadderZone>();
        if (zone != null && zone == _activeLadder)
        {
            _activeLadder = null;
            _isClimbingLadder = false;
            if (rb != null)
                rb.useGravity = true;
        }
    }

    private bool IsGameplayBlocked()
    {
        return (gameManager != null && gameManager.IsGameplayPaused) ||
               BuyMenuController.IsBuyMenuOpen ||
               InMatchChatController.IsChatOpen ||
               InMatchChatController.WasClosedThisFrame ||
               KeyBindManager.IsListeningForKey ||
               KeyBindManager.WasCancelledThisFrame ||
               (trainingManager != null && trainingManager.IsPlacingModeActive) ||
               (getHit != null && getHit.IsDead);
    }

    void Update()
    {
        if (IsGameplayBlocked())
        {
            _jumpBufferTimer = 0f;
            return;
        }

        if (_jumpBufferTimer > 0f)
            _jumpBufferTimer -= Time.deltaTime;

        if (KeyBindManager.GetKeyDown(GameAction.Jump))
            _jumpBufferTimer = jumpBufferTime;
    }

    void FixedUpdate()
    {
        if (cameraTransform == null)
        {
            if (Camera.main != null)
                cameraTransform = Camera.main.transform;
            else
                return;
        }

        if (rb == null || rb.isKinematic)
            return;

        // Chặn vận tốc NaN/Infinity hoặc xung lực vật lý bất thường ngay đầu FixedUpdate
        SanitizeAndClampVelocity();

        if (_jumpUngroundedTimer > 0f)
            _jumpUngroundedTimer -= Time.fixedDeltaTime;
        if (_ladderRegrabCooldown > 0f)
            _ladderRegrabCooldown -= Time.fixedDeltaTime;

        rb.angularVelocity = Vector3.zero;
        bool rawGrounded = CheckGrounded(out Vector3 groundNormal);
        bool grounded = rawGrounded && !(_jumpUngroundedTimer > 0f && rb.linearVelocity.y > 0.5f);
        IsGrounded = grounded;

        bool pausedOrDead = IsGameplayBlocked();
        if (!_wasGrounded && grounded && !pausedOrDead)
            OnLanded?.Invoke();

        if (grounded)
            _coyoteTimer = coyoteTime;
        else
            _coyoteTimer = Mathf.Max(0f, _coyoteTimer - Time.fixedDeltaTime);

        if (pausedOrDead)
        {
            _isClimbingLadder = false;
            rb.useGravity = true;
            IsRunning = false;
            HorizontalSpeed = 0f;
            NormalizedMoveSpeed = 0f;
            _jumpBufferTimer = 0f;
            float grav = rb.linearVelocity.y < 0f ? customGravity * fallGravityMultiplier : customGravity;
            float extraGrav = Mathf.Max(0f, grav - Mathf.Abs(Physics.gravity.y));
            float menuVy = grounded
                ? Mathf.Min(rb.linearVelocity.y, 0f)
                : Mathf.Max(rb.linearVelocity.y - extraGrav * Time.fixedDeltaTime, -maxFallSpeed);
            rb.linearVelocity = new Vector3(0f, menuVy, 0f);
            rb.angularVelocity = Vector3.zero;
            _wasGrounded = grounded;
            return;
        }

        KeyBindManager.GetMoveAxes(out float h, out float v);

        GetPlanarCameraAxes(out Vector3 camForward, out Vector3 camRight);

        // Hướng di chuyển phẳng trên mặt XZ (y = 0) bất kể góc pitch camera
        Vector3 moveDirection = camForward * v + camRight * h;
        moveDirection.y = 0f;
        if (moveDirection.sqrMagnitude > 0.0001f)
            moveDirection.Normalize();

        // Tương tác Sprint <-> Aim: ưu tiên ngắm (tắt sprint và hạ tốc độ theo aimMoveSpeedMultiplier)
        bool hasMoveInput = moveDirection.sqrMagnitude > 0.01f;
        IsRunning = !IsAiming && KeyBindManager.GetKey(GameAction.Sprint) && hasMoveInput;

        float currentSpeed = IsAiming
            ? walkSpeed * CurrentAimMoveSpeedMultiplier
            : (IsRunning ? runSpeed : walkSpeed);

        Bounds bodyBounds = rootCollider != null
            ? rootCollider.bounds
            : new Bounds(transform.position, Vector3.one * 2f);

        // Xử lý leo thang dọc (LadderZone)
        if (_activeLadder != null)
        {
            Collider ladderCol = _activeLadder.GetComponent<Collider>();
            if (ladderCol == null || !ladderCol.bounds.Intersects(new Bounds(bodyBounds.center, bodyBounds.size + Vector3.one * 0.8f)))
            {
                _activeLadder = null;
                _isClimbingLadder = false;
                rb.useGravity = true;
            }
        }

        if (_activeLadder != null && _ladderRegrabCooldown <= 0f)
        {
            bool pushingIntoLadder = Vector3.Dot(moveDirection, -_activeLadder.ladderFacingOut) > 0.10f ||
                                     Vector3.Dot(camForward, -_activeLadder.ladderFacingOut) > 0.25f;
            if (!_isClimbingLadder && v > 0.1f && pushingIntoLadder)
                _isClimbingLadder = true;
        }
        else if (_activeLadder == null)
        {
            _isClimbingLadder = false;
        }

        if (_isClimbingLadder && _activeLadder != null)
        {
            rb.useGravity = false;

            if (_jumpBufferTimer > 0f)
            {
                _isClimbingLadder = false;
                _ladderRegrabCooldown = 0.35f;
                _jumpBufferTimer = 0f;
                _coyoteTimer = 0f;
                _jumpUngroundedTimer = jumpUngroundedDuration;
                rb.useGravity = true;
                float jumpVel = Mathf.Sqrt(2f * Mathf.Max(1f, customGravity) * Mathf.Max(0.1f, jumpHeight));
                Vector3 pushBack = (_activeLadder.ladderFacingOut * 0.65f + moveDirection * 0.35f);
                pushBack.y = 0f;
                if (pushBack.sqrMagnitude > 0.001f) pushBack.Normalize();
                rb.linearVelocity = new Vector3(pushBack.x * walkSpeed, jumpVel, pushBack.z * walkSpeed);
                IsGrounded = false;
                _wasGrounded = false;
                OnJumped?.Invoke();
                return;
            }

            if (Vector3.Dot(moveDirection, _activeLadder.ladderFacingOut) > 0.45f)
            {
                _isClimbingLadder = false;
                _ladderRegrabCooldown = 0.25f;
                rb.useGravity = true;
                Vector3 dropHoriz = moveDirection.sqrMagnitude > 0.01f
                    ? moveDirection * walkSpeed
                    : _activeLadder.ladderFacingOut * (walkSpeed * 0.65f);
                rb.linearVelocity = new Vector3(dropHoriz.x, Mathf.Min(rb.linearVelocity.y, -2f), dropHoriz.z);
                IsGrounded = false;
                _wasGrounded = false;
                IsRunning = false;
                HorizontalSpeed = new Vector2(dropHoriz.x, dropHoriz.z).magnitude;
                NormalizedMoveSpeed = Mathf.Clamp01(HorizontalSpeed / Mathf.Max(0.01f, runSpeed));
                RotateTowardsCamera();
                return;
            }

            if (bodyBounds.min.y >= _activeLadder.topExitY - 0.20f && v >= -0.05f)
            {
                Vector3 roofDir = -_activeLadder.ladderFacingOut;
                roofDir.y = 0f;
                if (roofDir.sqrMagnitude > 0.001f) roofDir.Normalize();
                else roofDir = camForward;

                // Kiểm tra hướng bước lên nóc an toàn (không xuyên tường / không văng OOB)
                Vector3 candidateExit = rb.position + new Vector3(roofDir.x * 1.4f, 0.55f, roofDir.z * 1.4f);
                if (!IsStepDestinationClear(bodyBounds, candidateExit))
                {
                    Vector3 fallbackDir = _activeLadder.ladderFacingOut;
                    fallbackDir.y = 0f;
                    if (fallbackDir.sqrMagnitude > 0.001f) fallbackDir.Normalize();
                    Vector3 altExit = rb.position + new Vector3(fallbackDir.x * 1.1f, 0.45f, fallbackDir.z * 1.1f);
                    candidateExit = IsStepDestinationClear(bodyBounds, altExit) ? altExit : rb.position + Vector3.up * 0.35f;
                }

                _isClimbingLadder = false;
                _ladderRegrabCooldown = 0.65f;
                rb.useGravity = true;
                rb.position = candidateExit;
                Physics.SyncTransforms();
                rb.linearVelocity = new Vector3(roofDir.x * walkSpeed * 0.55f, -2f, roofDir.z * walkSpeed * 0.55f);
                IsGrounded = false;
                _wasGrounded = false;
                IsRunning = false;
                HorizontalSpeed = walkSpeed * 0.55f;
                NormalizedMoveSpeed = Mathf.Clamp01(HorizontalSpeed / Mathf.Max(0.01f, runSpeed));
                RotateTowardsCamera();
                return;
            }

            float bodyRadius = Mathf.Max(0.25f, Mathf.Min(bodyBounds.extents.x, bodyBounds.extents.z));
            float climbVy = 0f;
            Vector3 climbHoriz = camRight * (h * walkSpeed * 0.45f);

            if (v > 0.05f)
            {
                climbVy = ladderClimbSpeed;
                Vector3 idealPos = _activeLadder.transform.position + _activeLadder.ladderFacingOut * (bodyRadius + 0.15f);
                Vector3 toCenter = idealPos - rb.position;
                toCenter.y = 0f;
                climbHoriz = camRight * (h * walkSpeed * 0.35f) + Vector3.ClampMagnitude(toCenter, 3f) * 2.5f;
            }
            else if (v < -0.05f)
            {
                climbVy = -ladderClimbSpeed;
                if (rawGrounded && bodyBounds.min.y <= _activeLadder.bottomY + 1.2f)
                {
                    _isClimbingLadder = false;
                    _ladderRegrabCooldown = 0.25f;
                    rb.useGravity = true;
                }
            }

            IsGrounded = true;
            _wasGrounded = true;
            IsRunning = false;
            rb.linearVelocity = new Vector3(climbHoriz.x, climbVy, climbHoriz.z);
            HorizontalSpeed = new Vector2(climbHoriz.x, climbHoriz.z).magnitude;
            NormalizedMoveSpeed = Mathf.Clamp01(HorizontalSpeed / Mathf.Max(0.01f, runSpeed));
            RotateTowardsCamera();
            return;
        }

        if (_jumpBufferTimer > 0f && _coyoteTimer > 0f)
        {
            rb.useGravity = true;
            float jumpVel = Mathf.Sqrt(2f * Mathf.Max(1f, customGravity) * Mathf.Max(0.1f, jumpHeight));
            Vector3 launchHoriz = ResolveAirborneWallSlide(bodyBounds, moveDirection * currentSpeed);
            rb.linearVelocity = new Vector3(launchHoriz.x, jumpVel, launchHoriz.z);

            _jumpBufferTimer = 0f;
            _coyoteTimer = 0f;
            _jumpUngroundedTimer = jumpUngroundedDuration;
            IsGrounded = false;
            grounded = false;

            OnJumped?.Invoke();
        }
        else if (grounded)
        {
            float slopeAngle = Vector3.Angle(groundNormal, Vector3.up);
            bool onValidSlope = slopeAngle > 0.1f && slopeAngle <= maxSlopeAngle;

            if (onValidSlope)
            {
                rb.useGravity = false;
                if (moveDirection.sqrMagnitude > 0.01f)
                {
                    Vector3 slopeDir = Vector3.ProjectOnPlane(moveDirection, groundNormal).normalized;
                    rb.linearVelocity = slopeDir * currentSpeed;
                }
                else
                {
                    rb.linearVelocity = Vector3.zero;
                }
            }
            else
            {
                rb.useGravity = true;
                float safeVy = Mathf.Min(rb.linearVelocity.y, 0f);
                if (moveDirection.sqrMagnitude > 0.01f)
                {
                    if (TryStepClimb(bodyBounds, moveDirection))
                    {
                        rb.linearVelocity = new Vector3(moveDirection.x * currentSpeed, 0f, moveDirection.z * currentSpeed);
                    }
                    else
                    {
                        rb.linearVelocity = new Vector3(moveDirection.x * currentSpeed, safeVy, moveDirection.z * currentSpeed);
                    }
                }
                else
                {
                    rb.linearVelocity = new Vector3(0f, safeVy, 0f);
                }
            }
        }
        else
        {
            rb.useGravity = true;
            float grav = rb.linearVelocity.y < 0f ? customGravity * fallGravityMultiplier : customGravity;
            float extraGrav = Mathf.Max(0f, grav - Mathf.Abs(Physics.gravity.y));
            float vy = Mathf.Max(rb.linearVelocity.y - extraGrav * Time.fixedDeltaTime, -maxFallSpeed);

            Vector3 curHoriz = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);
            Vector3 targetHoriz = moveDirection * currentSpeed;
            Vector3 nextHoriz = Vector3.Lerp(curHoriz, targetHoriz, airControlMultiplier);
            nextHoriz = ResolveAirborneWallSlide(bodyBounds, nextHoriz);

            rb.linearVelocity = new Vector3(nextHoriz.x, vy, nextHoriz.z);
        }

        SanitizeAndClampVelocity();
        _wasGrounded = grounded;

        Vector3 horizVel = rb.linearVelocity;
        horizVel.y = 0f;
        HorizontalSpeed = horizVel.magnitude;
        NormalizedMoveSpeed = Mathf.Clamp01(HorizontalSpeed / Mathf.Max(0.01f, runSpeed));

        RotateTowardsCamera();
    }

    private void SanitizeAndClampVelocity()
    {
        if (rb == null || rb.isKinematic)
            return;

        Vector3 vel = rb.linearVelocity;
        if (float.IsNaN(vel.x) || float.IsNaN(vel.y) || float.IsNaN(vel.z) ||
            float.IsInfinity(vel.x) || float.IsInfinity(vel.y) || float.IsInfinity(vel.z))
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            return;
        }

        float maxHoriz = Mathf.Max(runSpeed * 1.35f, maxHorizontalSpeed);
        Vector2 horiz = new Vector2(vel.x, vel.z);
        if (horiz.sqrMagnitude > maxHoriz * maxHoriz)
        {
            horiz = horiz.normalized * maxHoriz;
            vel.x = horiz.x;
            vel.z = horiz.y;
        }

        float jumpCeiling = Mathf.Max(maxUpwardSpeed, Mathf.Sqrt(2f * Mathf.Max(1f, customGravity) * Mathf.Max(0.5f, jumpHeight)) * 1.25f);
        vel.y = Mathf.Clamp(vel.y, -Mathf.Max(20f, maxFallSpeed), jumpCeiling);
        rb.linearVelocity = vel;
    }

    private bool IsStepDestinationClear(Bounds currentBounds, Vector3 candidateRootPos)
    {
        Vector3 delta = candidateRootPos - rb.position;
        float radius = Mathf.Max(0.25f, Mathf.Min(currentBounds.extents.x, currentBounds.extents.z) * 0.88f);
        Vector3 p1 = new Vector3(currentBounds.center.x + delta.x, currentBounds.min.y + delta.y + radius + 0.1f, currentBounds.center.z + delta.z);
        Vector3 p2 = new Vector3(currentBounds.center.x + delta.x, Mathf.Max(p1.y + 0.1f, currentBounds.max.y + delta.y - radius - 0.05f), currentBounds.center.z + delta.z);

        Collider[] overlaps = Physics.OverlapCapsule(p1, p2, radius, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < overlaps.Length; i++)
        {
            if (IsOwnOrIgnoredCollider(overlaps[i])) continue;
            return false;
        }

        MapSafetyBounds safety = FindFirstObjectByType<MapSafetyBounds>();
        if (safety != null && !safety.IsWithinPlayableBounds(candidateRootPos))
            return false;

        return true;
    }

    private void GetPlanarCameraAxes(out Vector3 camForward, out Vector3 camRight)
    {
        camForward = cameraTransform.forward;
        camForward.y = 0f;
        if (camForward.sqrMagnitude < 0.0001f)
        {
            camForward = cameraTransform.up;
            camForward.y = 0f;
        }
        if (camForward.sqrMagnitude < 0.0001f)
        {
            camForward = transform.forward;
            camForward.y = 0f;
        }
        camForward.Normalize();

        camRight = cameraTransform.right;
        camRight.y = 0f;
        if (camRight.sqrMagnitude < 0.0001f)
        {
            camRight = Vector3.Cross(Vector3.up, camForward);
        }
        camRight.Normalize();
    }

    private void RotateTowardsCamera()
    {
        GetPlanarCameraAxes(out Vector3 camLookDir, out _);
        if (camLookDir.sqrMagnitude > 0.01f)
        {
            Quaternion targetRotation = Quaternion.LookRotation(camLookDir);
            rb.MoveRotation(Quaternion.Slerp(rb.rotation, targetRotation, Time.fixedDeltaTime * rotationSpeed));
        }
    }

    private bool IsOwnOrIgnoredCollider(Collider col)
    {
        if (col == null || col.isTrigger) return true;
        if (col.transform == transform || col.transform.IsChildOf(transform)) return true;
        if (col.GetComponentInParent<RemotePlayerIdentity>() != null) return true;
        if (_mapBoundaryLayer >= 0 && col.gameObject.layer == _mapBoundaryLayer &&
            !col.gameObject.name.StartsWith("SmoothStairRamp_", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (col.CompareTag("Bullet") || col.CompareTag("EnemyBullet")) return true;
        return false;
    }

    private bool TryStepClimb(Bounds b, Vector3 moveDir)
    {
        if (maxStepHeight <= 0.1f || moveDir.sqrMagnitude < 0.001f)
            return false;

        Vector3 dir = new Vector3(moveDir.x, 0f, moveDir.z).normalized;
        float radius = Mathf.Max(0.3f, Mathf.Min(b.extents.x, b.extents.z));
        float feetY = b.min.y;

        // 1. Kiểm tra mặt bậc dựng đứng ngay trước chân
        float lowSphereRadius = Mathf.Min(radius * 0.42f, 0.85f);
        Vector3 lowOrigin = new Vector3(b.center.x, feetY + lowSphereRadius + 0.12f, b.center.z);
        float lowCastDist = radius + 0.75f;

        RaycastHit[] lowHits = Physics.SphereCastAll(lowOrigin, lowSphereRadius, dir, lowCastDist, ~0, QueryTriggerInteraction.Ignore);
        bool hitStepWall = false;
        RaycastHit closestWall = default;
        float bestDist = float.MaxValue;

        for (int i = 0; i < lowHits.Length; i++)
        {
            Collider col = lowHits[i].collider;
            if (IsOwnOrIgnoredCollider(col)) continue;
            if (col.GetComponentInParent<RemotePlayerIdentity>() != null || col.GetComponentInParent<EnemyController>() != null)
                continue;

            if (Vector3.Angle(lowHits[i].normal, Vector3.up) > maxSlopeAngle && lowHits[i].distance < bestDist)
            {
                bestDist = lowHits[i].distance;
                closestWall = lowHits[i];
                hitStepWall = true;
            }
        }

        if (!hitStepWall)
            return false;

        // 2. Raycast từ trên xuống tìm mặt bậc đứng được
        Vector3 stepProbeXZ = closestWall.point + dir * 0.45f;
        Vector3 downOrigin = new Vector3(stepProbeXZ.x, feetY + maxStepHeight + 0.45f, stepProbeXZ.z);
        RaycastHit[] topHits = Physics.RaycastAll(downOrigin, Vector3.down, maxStepHeight + 0.60f, ~0, QueryTriggerInteraction.Ignore);

        float bestStepDelta = -1f;
        for (int i = 0; i < topHits.Length; i++)
        {
            Collider col = topHits[i].collider;
            if (IsOwnOrIgnoredCollider(col)) continue;
            if (col.GetComponentInParent<RemotePlayerIdentity>() != null || col.GetComponentInParent<EnemyController>() != null)
                continue;
            if (Vector3.Angle(topHits[i].normal, Vector3.up) > maxSlopeAngle)
                continue;

            float delta = topHits[i].point.y - feetY;
            if (delta > 0.05f && delta <= maxStepHeight && delta > bestStepDelta)
                bestStepDelta = delta;
        }

        if (bestStepDelta <= 0.05f)
            return false;

        // 3. Đảm bảo khoảng trống ngay phía trên bậc sắp bước lên (cự ly ngắn để không vướng bậc cao hơn)
        float upperCheckRadius = radius * 0.75f;
        Vector3 upperOrigin = new Vector3(b.center.x, feetY + bestStepDelta + upperCheckRadius + 0.2f, b.center.z);
        float upperCastDist = Mathf.Min(radius + 0.45f, closestWall.distance + 0.45f);
        RaycastHit[] upperHits = Physics.SphereCastAll(upperOrigin, upperCheckRadius, dir, upperCastDist, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < upperHits.Length; i++)
        {
            if (IsOwnOrIgnoredCollider(upperHits[i].collider)) continue;
            if (upperHits[i].collider.GetComponentInParent<RemotePlayerIdentity>() != null ||
                upperHits[i].collider.GetComponentInParent<EnemyController>() != null)
                continue;
            return false;
        }

        float lift = Mathf.Min(bestStepDelta + 0.08f, stepClimbSpeed * Time.fixedDeltaTime);
        Vector3 candidatePos = rb.position + new Vector3(0f, lift, 0f);
        if (!IsStepDestinationClear(b, candidatePos))
            return false;

        rb.position = candidatePos;
        Physics.SyncTransforms();
        return true;
    }

    private Vector3 ResolveAirborneWallSlide(Bounds b, Vector3 horizVel)
    {
        if (horizVel.sqrMagnitude < 0.0001f)
            return horizVel;

        float radius = Mathf.Max(0.25f, Mathf.Min(b.extents.x, b.extents.z) * 0.94f);
        Vector3 p1 = new Vector3(b.center.x, b.min.y + radius + 0.12f, b.center.z);
        Vector3 p2 = new Vector3(b.center.x, Mathf.Max(p1.y + 0.1f, b.max.y - radius - 0.05f), b.center.z);

        Vector3 dir = horizVel.normalized;
        float castDist = Mathf.Max(0.35f, horizVel.magnitude * Time.fixedDeltaTime + 0.15f);

        RaycastHit[] hits = Physics.CapsuleCastAll(p1, p2, radius, dir, castDist, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hits.Length; i++)
        {
            if (IsOwnOrIgnoredCollider(hits[i].collider)) continue;

            if (Vector3.Angle(hits[i].normal, Vector3.up) > maxSlopeAngle)
            {
                Vector3 wallNorm = new Vector3(hits[i].normal.x, 0f, hits[i].normal.z);
                if (wallNorm.sqrMagnitude > 0.0001f)
                {
                    wallNorm.Normalize();
                    float intoWall = Vector3.Dot(horizVel, wallNorm);
                    if (intoWall < 0f)
                        horizVel -= wallNorm * intoWall;
                }
            }
        }

        return horizVel;
    }

    private bool CheckGrounded(out Vector3 groundNormal)
    {
        groundNormal = Vector3.up;

        Bounds b = rootCollider != null
            ? rootCollider.bounds
            : new Bounds(transform.position, Vector3.one * 2f);

        float bodyRadius = Mathf.Max(0.25f, Mathf.Min(b.extents.x, b.extents.z));
        float sphereRadius = bodyRadius * 0.72f;
        float startLift = sphereRadius + 0.45f;
        Vector3 origin = new Vector3(b.center.x, b.min.y + startLift, b.center.z);
        float castDist = 0.45f + groundCheckExtraDistance + bodyRadius * 0.35f;
        float maxContactY = b.min.y + Mathf.Max(0.55f, bodyRadius * 0.58f);

        RaycastHit[] hits = Physics.SphereCastAll(
            origin,
            sphereRadius,
            Vector3.down,
            castDist,
            ~0,
            QueryTriggerInteraction.Ignore);

        float closestDist = float.MaxValue;
        bool found = false;

        for (int i = 0; i < hits.Length; i++)
        {
            Collider col = hits[i].collider;
            if (IsOwnOrIgnoredCollider(col)) continue;
            if (hits[i].point.y > maxContactY) continue;

            if (Vector3.Angle(hits[i].normal, Vector3.up) <= maxSlopeAngle && hits[i].distance < closestDist)
            {
                closestDist = hits[i].distance;
                groundNormal = hits[i].normal;
                found = true;
            }
        }

        return found;
    }
}