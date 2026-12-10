using UnityEngine;

public class RunEffect : MonoBehaviour
{
    private Controller controller;
    private Rigidbody rb;
    private GetHit getHit;
    private SweetPotatoVisualController visualController;
    private GameManager _gameManager;
    private AudioSource _runAudioSource;

    [Header("Run Dust Effect")]
    public ParticleSystem dustParticles;

    [Header("Run Audio")]
    public AudioClip runLoopClip;
    [Range(0f, 1.5f)] public float runAudioVolume = 0.65f;
    public float walkPitch = 0.88f;
    public float runPitch = 1.15f;

    void Start()
    {
        if (GetComponent<RemotePlayerIdentity>() != null || GetComponent<Controller>() == null)
        {
            enabled = false;
            return;
        }

        controller = GetComponent<Controller>();
        rb = GetComponent<Rigidbody>();
        getHit = GetComponent<GetHit>();
        visualController = GetComponentInChildren<SweetPotatoVisualController>(true);
        _gameManager = FindFirstObjectByType<GameManager>();

        if (dustParticles != null)
        {
            var emission = dustParticles.emission;
            emission.enabled = false;
        }

        EnsureRunAudioSource();
        if (GameSettingsManager.EnsureInstance() != null)
            GameSettingsManager.Instance.OnSettingsChanged += HandleSettingsChanged;
    }

    void OnDisable()
    {
        StopRunAudio();
    }

    void OnDestroy()
    {
        if (GameSettingsManager.Instance != null)
            GameSettingsManager.Instance.OnSettingsChanged -= HandleSettingsChanged;
    }

    private void EnsureRunAudioSource()
    {
        if (_runAudioSource != null) return;

        _runAudioSource = GetComponent<AudioSource>();
        if (_runAudioSource == null)
            _runAudioSource = gameObject.AddComponent<AudioSource>();

        _runAudioSource.playOnAwake = false;
        _runAudioSource.loop = true;
        _runAudioSource.spatialBlend = 0f;

        if (runLoopClip == null)
            runLoopClip = GameAudioManager.EnsureInstance().GetRunClip();

        _runAudioSource.clip = runLoopClip;
        UpdateRunAudioVolume();
    }

    private void HandleSettingsChanged()
    {
        UpdateRunAudioVolume();
    }

    private void UpdateRunAudioVolume()
    {
        if (_runAudioSource == null) return;
        _runAudioSource.volume = Mathf.Clamp01(runAudioVolume * GameAudioManager.EnsureInstance().CurrentSfxVolume);
    }

    private void StopRunAudio()
    {
        if (_runAudioSource != null && _runAudioSource.isPlaying)
            _runAudioSource.Stop();
    }

    void Update()
    {
        bool isDead = (getHit != null && getHit.IsDead) || (visualController != null && visualController.IsDead);
        bool isPaused = (_gameManager != null && _gameManager.IsGameplayPaused) ||
                        BuyMenuController.IsBuyMenuOpen ||
                        (controller != null && !controller.enabled);
        bool isGrounded = controller == null || controller.IsGrounded;

        bool isMoving = false;
        if (!isDead && !isPaused && isGrounded)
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

        if (dustParticles != null)
        {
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

        UpdateRunAudio(isMoving);
    }

    private void UpdateRunAudio(bool isMoving)
    {
        EnsureRunAudioSource();
        if (_runAudioSource == null) return;

        if (_runAudioSource.clip == null)
        {
            runLoopClip = GameAudioManager.EnsureInstance().GetRunClip();
            _runAudioSource.clip = runLoopClip;
        }

        if (_runAudioSource.clip == null) return;

        if (isMoving)
        {
            UpdateRunAudioVolume();
            _runAudioSource.pitch = (controller != null && controller.IsRunning) ? runPitch : walkPitch;
            if (!_runAudioSource.isPlaying)
                _runAudioSource.Play();
        }
        else if (_runAudioSource.isPlaying)
        {
            _runAudioSource.Stop();
        }
    }
}
