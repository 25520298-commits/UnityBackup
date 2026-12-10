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
    public float maxSlopeAngle = 55f;
    public float groundCheckExtraDistance = 0.65f;
    public float slopeStickVelocity = -4f;

    [Header("Jump Settings")]
    public KeyCode jumpKey = KeyCode.Space;
    public float jumpHeight = 5.5f;
    public float coyoteTime = 0.12f;
    public float jumpBufferTime = 0.14f;
    public float fallGravityMultiplier = 1.35f;
    public float jumpUngroundedDuration = 0.15f;
    [Range(0.2f, 1f)] public float airControlMultiplier = 0.85f;

    [Header("Camera Reference")]
    public Transform cameraTransform;

    private GameManager gameManager;
    private TrainingManager trainingManager;
    private GetHit getHit;

    private float _coyoteTimer;
    private float _jumpBufferTimer;
    private float _jumpUngroundedTimer;
    private bool _wasGrounded;

    public bool IsRunning { get; private set; }
    public bool IsGrounded { get; private set; }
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
        rb = GetComponent<Rigidbody>();
        rootCollider = GetComponent<Collider>();
        gameManager = FindFirstObjectByType<GameManager>();
        trainingManager = FindFirstObjectByType<TrainingManager>();
        getHit = GetComponent<GetHit>();

        // Khắc phục cài đặt trọng lực cũ {0, 0, -9.81} trong ProjectSettings làm nhân vật bay lên trời khi leo dốc
        if (Physics.gravity.y > -0.1f)
            Physics.gravity = new Vector3(0f, -9.81f, 0f);

        // Khóa cứng xoay X/Y/Z vật lý để va chạm collider không tạo torque làm nhân vật tự quay vòng
        rb.constraints = RigidbodyConstraints.FreezeRotation;
        rb.useGravity = false;

        if (cameraTransform == null && Camera.main != null)
        {
            cameraTransform = Camera.main.transform;
        }
    }

    private bool IsGameplayBlocked()
    {
        return (gameManager != null && gameManager.IsGameplayPaused) ||
               BuyMenuController.IsBuyMenuOpen ||
               InMatchChatController.IsChatOpen ||
               InMatchChatController.WasClosedThisFrame ||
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

        if (Input.GetKeyDown(jumpKey))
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

        if (_jumpUngroundedTimer > 0f)
            _jumpUngroundedTimer -= Time.fixedDeltaTime;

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
            IsRunning = false;
            HorizontalSpeed = 0f;
            NormalizedMoveSpeed = 0f;
            _jumpBufferTimer = 0f;
            float grav = rb.linearVelocity.y < 0f ? customGravity * fallGravityMultiplier : customGravity;
            float menuVy = grounded
                ? 0f
                : Mathf.Max(rb.linearVelocity.y - grav * Time.fixedDeltaTime, -maxFallSpeed);
            rb.linearVelocity = new Vector3(0f, menuVy, 0f);
            rb.angularVelocity = Vector3.zero;
            _wasGrounded = grounded;
            return;
        }

        float h = Input.GetAxisRaw("Horizontal");
        float v = Input.GetAxisRaw("Vertical");

        Vector3 camForward = cameraTransform.forward;
        Vector3 camRight = cameraTransform.right;
        camForward.y = 0f;
        camRight.y = 0f;
        camForward.Normalize();
        camRight.Normalize();

        // Hướng di chuyển dựa trên Camera
        Vector3 moveDirection = (camForward * v + camRight * h).normalized;

        // Tương tác Sprint <-> Aim: ưu tiên ngắm (tắt sprint và hạ tốc độ theo aimMoveSpeedMultiplier)
        bool hasMoveInput = moveDirection.sqrMagnitude > 0.01f;
        IsRunning = !IsAiming && Input.GetKey(KeyCode.LeftShift) && hasMoveInput;

        float currentSpeed = IsAiming
            ? walkSpeed * CurrentAimMoveSpeedMultiplier
            : (IsRunning ? runSpeed : walkSpeed);

        if (_jumpBufferTimer > 0f && _coyoteTimer > 0f)
        {
            float jumpVel = Mathf.Sqrt(2f * Mathf.Max(1f, customGravity) * Mathf.Max(0.1f, jumpHeight));
            rb.linearVelocity = new Vector3(moveDirection.x * currentSpeed, jumpVel, moveDirection.z * currentSpeed);

            _jumpBufferTimer = 0f;
            _coyoteTimer = 0f;
            _jumpUngroundedTimer = jumpUngroundedDuration;
            IsGrounded = false;
            grounded = false;

            OnJumped?.Invoke();
        }
        else if (grounded)
        {
            if (moveDirection.sqrMagnitude > 0.01f)
            {
                Vector3 slopeDir = Vector3.ProjectOnPlane(moveDirection, groundNormal).normalized;
                Vector3 vel = slopeDir * currentSpeed;

                if (vel.y <= 0.05f)
                    vel.y = Mathf.Min(vel.y, slopeStickVelocity);
                else
                    vel.y = Mathf.Min(vel.y, currentSpeed * 0.95f);

                rb.linearVelocity = vel;
            }
            else
            {
                rb.linearVelocity = new Vector3(0f, -1.5f, 0f);
            }
        }
        else
        {
            float grav = rb.linearVelocity.y < 0f ? customGravity * fallGravityMultiplier : customGravity;
            float vy = Mathf.Max(rb.linearVelocity.y - grav * Time.fixedDeltaTime, -maxFallSpeed);

            Vector3 curHoriz = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);
            Vector3 targetHoriz = moveDirection * currentSpeed;
            Vector3 nextHoriz = Vector3.Lerp(curHoriz, targetHoriz, airControlMultiplier);

            rb.linearVelocity = new Vector3(nextHoriz.x, vy, nextHoriz.z);
        }

        _wasGrounded = grounded;

        Vector3 horizVel = rb.linearVelocity;
        horizVel.y = 0f;
        HorizontalSpeed = horizVel.magnitude;
        NormalizedMoveSpeed = Mathf.Clamp01(HorizontalSpeed / Mathf.Max(0.01f, runSpeed));

        // Xoay nhân vật theo hướng nhìn ngang của Camera
        Vector3 camLookDir = cameraTransform.forward;
        camLookDir.y = 0f;
        if (camLookDir.sqrMagnitude > 0.01f)
        {
            Quaternion targetRotation = Quaternion.LookRotation(camLookDir);
            rb.MoveRotation(Quaternion.Slerp(rb.rotation, targetRotation, Time.fixedDeltaTime * rotationSpeed));
        }
    }

    private bool CheckGrounded(out Vector3 groundNormal)
    {
        groundNormal = Vector3.up;

        Bounds b = rootCollider != null
            ? rootCollider.bounds
            : new Bounds(transform.position, Vector3.one * 2f);

        float radius = Mathf.Max(0.2f, Mathf.Min(b.extents.x, b.extents.z) * 0.85f);
        Vector3 origin = new Vector3(b.center.x, b.min.y + radius + 0.35f, b.center.z);
        float castDist = 0.35f + groundCheckExtraDistance;

        RaycastHit[] hits = Physics.SphereCastAll(
            origin,
            radius,
            Vector3.down,
            castDist,
            ~0,
            QueryTriggerInteraction.Ignore);

        float closestDist = float.MaxValue;
        bool found = false;

        for (int i = 0; i < hits.Length; i++)
        {
            Collider col = hits[i].collider;
            if (col == null) continue;
            if (col.transform == transform || col.transform.IsChildOf(transform)) continue;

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