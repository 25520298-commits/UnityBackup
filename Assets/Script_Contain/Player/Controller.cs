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

    [Header("Camera Reference")]
    public Transform cameraTransform;

    private GameManager gameManager;
    private TrainingManager trainingManager;

    public bool IsRunning { get; private set; }

    void Start()
    {
        rb = GetComponent<Rigidbody>();
        rootCollider = GetComponent<Collider>();
        gameManager = FindFirstObjectByType<GameManager>();
        trainingManager = FindFirstObjectByType<TrainingManager>();

        // Khắc phục cài đặt trọng lực cũ {0, 0, -9.81} trong ProjectSettings làm nhân vật bay lên trời khi leo dốc
        if (Physics.gravity.y > -0.1f)
            Physics.gravity = new Vector3(0f, -9.81f, 0f);

        // Khóa xoay X/Z để nhân vật không bị ngã, tự quản lý trọng lực -Y & bám cầu thang
        rb.constraints = RigidbodyConstraints.FreezeRotationX
                         | RigidbodyConstraints.FreezeRotationZ;
        rb.useGravity = false;

        if (cameraTransform == null && Camera.main != null)
        {
            cameraTransform = Camera.main.transform;
        }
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

        bool grounded = CheckGrounded(out Vector3 groundNormal);

        if (BuyMenuController.IsBuyMenuOpen ||
            (gameManager != null && gameManager.isMenuOpen) ||
            (trainingManager != null && trainingManager.IsPlacingModeActive))
        {
            IsRunning = false;
            float menuVy = grounded
                ? 0f
                : Mathf.Max(Mathf.Min(rb.linearVelocity.y, 0f) - customGravity * Time.fixedDeltaTime, -maxFallSpeed);
            rb.linearVelocity = new Vector3(0f, menuVy, 0f);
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

        // Kiểm tra chạy
        IsRunning = Input.GetKey(KeyCode.LeftShift) && moveDirection.sqrMagnitude > 0.01f;

        float currentSpeed = IsRunning ? runSpeed : walkSpeed;

        if (grounded)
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
            float vy = Mathf.Min(rb.linearVelocity.y, 0f) - customGravity * Time.fixedDeltaTime;
            vy = Mathf.Max(vy, -maxFallSpeed);
            rb.linearVelocity = new Vector3(moveDirection.x * currentSpeed, vy, moveDirection.z * currentSpeed);
        }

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