using UnityEngine;

public class RunEffect : MonoBehaviour
{
    private Controller controller;
    private Rigidbody rb;
    private GetHit getHit;
    private SweetPotatoVisualController visualController;

    [Header("Run Dust Effect")]
    public ParticleSystem dustParticles;

    void Start()
    {
        controller = GetComponent<Controller>();
        rb = GetComponent<Rigidbody>();
        getHit = GetComponent<GetHit>();
        visualController = GetComponentInChildren<SweetPotatoVisualController>(true);

        if (dustParticles != null)
        {
            var emission = dustParticles.emission;
            emission.enabled = false;
        }
    }

    void Update()
    {
        if (dustParticles == null) return;

        bool isDead = (getHit != null && getHit.IsDead) || (visualController != null && visualController.IsDead);
        bool isMoving = false;
        if (!isDead)
        {
            if (rb != null)
            {
                Vector3 v = rb.linearVelocity;
                v.y = 0f;
                isMoving = v.sqrMagnitude > 0.25f;
            }
            else if (controller != null)
            {
                isMoving = controller.IsRunning;
            }
        }

        var emission = dustParticles.emission;
        if (isMoving)
        {
            if (!emission.enabled)
            {
                emission.enabled = true;
                dustParticles.Play();
            }
        }
        else if (emission.enabled)
        {
            emission.enabled = false;
        }
    }
}
