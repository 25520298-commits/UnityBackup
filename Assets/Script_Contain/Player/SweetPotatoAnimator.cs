using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Procedural idle breathing and walk/run waddle animation for SweetPotatoCharacter.
/// Reads velocity from parent Rigidbody, NavMeshAgent, or world-position delta so it works
/// seamlessly for Player, Bots, and Online Remote Players without an AnimatorController.
/// </summary>
public class SweetPotatoAnimator : MonoBehaviour
{
    [Header("Rig References")]
    [SerializeField] private Transform bodyTransform;
    [SerializeField] private Transform leftFoot;
    [SerializeField] private Transform rightFoot;
    [SerializeField] private Transform leftArm;
    [SerializeField] private Transform rightArm;

    [Header("Motion Tuning")]
    [SerializeField] private float walkBobAmplitude = 0.06f;
    [SerializeField] private float walkBobFrequency = 11f;
    [SerializeField] private float waddleAngle = 6f;
    [SerializeField] private float footSwingAngle = 28f;
    [SerializeField] private float idleBreathSpeed = 2.4f;
    [SerializeField] private float idleBreathScale = 0.025f;

    private Rigidbody _parentRb;
    private NavMeshAgent _parentAgent;
    private Vector3 _bodyBasePos;
    private Vector3 _bodyBaseScale = Vector3.one;
    private Vector3 _lastRootPos;
    private float _walkPhase;
    private float _smoothedSpeedRatio;

    private void Awake()
    {
        _parentRb = GetComponentInParent<Rigidbody>();
        _parentAgent = GetComponentInParent<NavMeshAgent>();
        _lastRootPos = transform.position;

        if (bodyTransform != null)
        {
            _bodyBasePos = bodyTransform.localPosition;
            _bodyBaseScale = bodyTransform.localScale;
        }
    }

    private void Update()
    {
        float horizontalSpeed = MeasureHorizontalSpeed();
        float targetRatio = Mathf.Clamp01(horizontalSpeed / 5f);
        _smoothedSpeedRatio = Mathf.Lerp(_smoothedSpeedRatio, targetRatio, Time.deltaTime * 10f);

        if (_smoothedSpeedRatio > 0.02f)
            _walkPhase += Time.deltaTime * walkBobFrequency * (0.6f + 0.6f * _smoothedSpeedRatio);

        float bobY = Mathf.Abs(Mathf.Sin(_walkPhase)) * walkBobAmplitude * _smoothedSpeedRatio;
        float waddleZ = Mathf.Sin(_walkPhase) * waddleAngle * _smoothedSpeedRatio;
        float breath = Mathf.Sin(Time.time * idleBreathSpeed) * idleBreathScale * (1f - 0.5f * _smoothedSpeedRatio);

        if (bodyTransform != null)
        {
            bodyTransform.localPosition = _bodyBasePos + new Vector3(0f, bobY, 0f);
            bodyTransform.localRotation = Quaternion.Euler(0f, 0f, waddleZ);
            bodyTransform.localScale = new Vector3(
                _bodyBaseScale.x * (1f - breath * 0.5f),
                _bodyBaseScale.y * (1f + breath),
                _bodyBaseScale.z * (1f - breath * 0.5f));
        }

        float swing = Mathf.Sin(_walkPhase) * footSwingAngle * _smoothedSpeedRatio;
        if (leftFoot != null)
            leftFoot.localRotation = Quaternion.Euler(swing, 0f, 0f);
        if (rightFoot != null)
            rightFoot.localRotation = Quaternion.Euler(-swing, 0f, 0f);

        float armSwing = swing * 0.55f;
        if (leftArm != null)
            leftArm.localRotation = Quaternion.Euler(-armSwing, 0f, 18f);
        if (rightArm != null)
            rightArm.localRotation = Quaternion.Euler(armSwing * 0.35f, 0f, -16f);
    }

    private float MeasureHorizontalSpeed()
    {
        if (_parentRb != null)
        {
            Vector3 v = _parentRb.linearVelocity;
            v.y = 0f;
            return v.magnitude;
        }

        if (_parentAgent != null && _parentAgent.enabled)
        {
            Vector3 v = _parentAgent.velocity;
            v.y = 0f;
            return v.magnitude;
        }

        Vector3 current = transform.position;
        Vector3 delta = current - _lastRootPos;
        delta.y = 0f;
        _lastRootPos = current;
        return Time.deltaTime > 0.0001f ? delta.magnitude / Time.deltaTime : 0f;
    }
}
