using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Dynamically expands/contracts a 4-tick tactical reticle with subtle procedural
/// jitter during sprinting/airborne instability without altering existing Canvas layout.
/// </summary>
public class DynamicCrosshairController : MonoBehaviour
{
    [Header("Bloom & Sizing")]
    public float pixelsPerDegree = 6.5f;
    public float minGapPx = 6f;
    public float maxGapPx = 56f;
    public float tickLength = 10f;
    public float tickThickness = 2.2f;
    public float centerDotSize = 3.2f;
    public float smoothSpeed = 18f;

    [Header("Procedural Sprint Jitter")]
    public float maxSprintJitterPx = 7.5f;
    public float jitterFrequency = 11f;

    [Header("Colors")]
    public Color idleColor = new Color(1f, 1f, 1f, 0.88f);
    public Color aimColor = new Color(0.65f, 1f, 0.82f, 0.96f);
    public Color unstableColor = new Color(1f, 0.86f, 0.68f, 0.85f);

    private static Sprite _solidWhiteSprite;

    private Shooting _shooting;
    private ThirdPersonAimZoom _aimZoom;
    private Controller _controller;
    private GameManager _gameManager;

    private RectTransform _ticksRoot;
    private RectTransform _topTick;
    private RectTransform _bottomTick;
    private RectTransform _leftTick;
    private RectTransform _rightTick;
    private Image[] _tickImages;
    private Image _centerDotImage;

    private float _currentGapPx;
    private Vector2 _currentJitter;
    private bool _built;

    public void Initialize(Shooting shooting, ThirdPersonAimZoom aimZoom)
    {
        _shooting = shooting;
        _aimZoom = aimZoom;
        _controller = shooting != null ? shooting.transform.root.GetComponent<Controller>() : FindFirstObjectByType<Controller>();
        _gameManager = FindFirstObjectByType<GameManager>();
        BuildDynamicTicksIfNeeded();
    }

    private void Awake()
    {
        BuildDynamicTicksIfNeeded();
    }

    private void LateUpdate()
    {
        if (!_built) BuildDynamicTicksIfNeeded();

        if (_shooting == null) _shooting = FindFirstObjectByType<Shooting>();
        if (_aimZoom == null) _aimZoom = FindFirstObjectByType<ThirdPersonAimZoom>();
        if (_controller == null) _controller = FindFirstObjectByType<Controller>();
        if (_gameManager == null) _gameManager = FindFirstObjectByType<GameManager>();

        bool pausedOrDead = (_gameManager != null && _gameManager.IsGameplayPaused) ||
                            BuyMenuController.IsBuyMenuOpen ||
                            (_shooting != null && _shooting.IsPlayerDead);

        float spreadDeg = _aimZoom != null
            ? _aimZoom.CurrentSpreadAngle
            : (_shooting != null ? _shooting.CurrentSpread : 0.45f);
        float aimBlend = _aimZoom != null ? _aimZoom.AimBlend : 0f;
        float instability = _aimZoom != null ? _aimZoom.Instability01 : 0f;
        float sprintFactor = _aimZoom != null ? _aimZoom.CurrentSprintSwayFactor : 0f;
        bool airborne = _controller != null && !_controller.IsGrounded;

        float targetGap = Mathf.Clamp(minGapPx + spreadDeg * pixelsPerDegree, minGapPx, maxGapPx);
        float dt = Time.deltaTime;
        _currentGapPx = Mathf.Lerp(_currentGapPx, targetGap, dt * smoothSpeed);

        Vector2 targetJitter = Vector2.zero;
        if (!pausedOrDead && (sprintFactor > 0.05f || airborne))
        {
            float jitterAmp = maxSprintJitterPx * Mathf.Max(sprintFactor, airborne ? 0.65f : 0f);
            float t = Time.unscaledTime * jitterFrequency;
            float jx = (Mathf.PerlinNoise(t, 13.7f) - 0.5f) * 2f * jitterAmp;
            float jy = (Mathf.PerlinNoise(47.3f, t) - 0.5f) * 2f * jitterAmp;
            targetJitter = new Vector2(jx, jy);
        }
        _currentJitter = Vector2.Lerp(_currentJitter, targetJitter, dt * 16f);

        if (_ticksRoot != null)
            _ticksRoot.anchoredPosition = _currentJitter;

        float halfTick = tickLength * 0.5f;
        float offset = _currentGapPx + halfTick;

        if (_topTick != null)
        {
            _topTick.anchoredPosition = new Vector2(0f, offset);
            _topTick.sizeDelta = new Vector2(tickThickness, tickLength);
        }
        if (_bottomTick != null)
        {
            _bottomTick.anchoredPosition = new Vector2(0f, -offset);
            _bottomTick.sizeDelta = new Vector2(tickThickness, tickLength);
        }
        if (_leftTick != null)
        {
            _leftTick.anchoredPosition = new Vector2(-offset, 0f);
            _leftTick.sizeDelta = new Vector2(tickLength, tickThickness);
        }
        if (_rightTick != null)
        {
            _rightTick.anchoredPosition = new Vector2(offset, 0f);
            _rightTick.sizeDelta = new Vector2(tickLength, tickThickness);
        }

        Color c = Color.Lerp(idleColor, aimColor, aimBlend);
        if (instability > 0.35f)
            c = Color.Lerp(c, unstableColor, Mathf.InverseLerp(0.35f, 1f, instability) * 0.7f);

        if (_tickImages != null)
        {
            for (int i = 0; i < _tickImages.Length; i++)
            {
                if (_tickImages[i] != null)
                    _tickImages[i].color = c;
            }
        }

        if (_centerDotImage != null)
        {
            Color dotCol = c;
            dotCol.a = Mathf.Lerp(0.60f, 0.95f, aimBlend) * Mathf.Lerp(1f, 0.35f, instability);
            _centerDotImage.color = dotCol;
        }
    }

    private void BuildDynamicTicksIfNeeded()
    {
        if (_built) return;
        _built = true;

        var rootRect = GetComponent<RectTransform>();
        if (rootRect == null) return;

        rootRect.anchorMin = new Vector2(0.5f, 0.5f);
        rootRect.anchorMax = new Vector2(0.5f, 0.5f);
        rootRect.pivot = new Vector2(0.5f, 0.5f);
        rootRect.anchoredPosition = Vector2.zero;

        if (TryGetComponent<Image>(out var staticImg))
            staticImg.enabled = false;

        Transform existing = transform.Find("DynamicTicksRoot");
        if (existing != null)
            Destroy(existing.gameObject);

        var holder = new GameObject("DynamicTicksRoot", typeof(RectTransform));
        holder.transform.SetParent(transform, false);
        _ticksRoot = holder.GetComponent<RectTransform>();
        _ticksRoot.anchorMin = new Vector2(0.5f, 0.5f);
        _ticksRoot.anchorMax = new Vector2(0.5f, 0.5f);
        _ticksRoot.pivot = new Vector2(0.5f, 0.5f);
        _ticksRoot.anchoredPosition = Vector2.zero;
        _ticksRoot.sizeDelta = new Vector2(120f, 120f);

        Sprite whiteSprite = GetOrCreateWhiteSprite();

        _topTick = CreateTickRect("Tick_Top", _ticksRoot, whiteSprite, out Image imgTop);
        _bottomTick = CreateTickRect("Tick_Bottom", _ticksRoot, whiteSprite, out Image imgBot);
        _leftTick = CreateTickRect("Tick_Left", _ticksRoot, whiteSprite, out Image imgLeft);
        _rightTick = CreateTickRect("Tick_Right", _ticksRoot, whiteSprite, out Image imgRight);
        _tickImages = new Image[] { imgTop, imgBot, imgLeft, imgRight };

        RectTransform dotRect = CreateTickRect("CenterDot", _ticksRoot, whiteSprite, out _centerDotImage);
        dotRect.anchoredPosition = Vector2.zero;
        dotRect.sizeDelta = new Vector2(centerDotSize, centerDotSize);

        _currentGapPx = minGapPx;
    }

    private static RectTransform CreateTickRect(string name, RectTransform parent, Sprite sprite, out Image img)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);

        img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.color = Color.white;
        img.raycastTarget = false;
        return rect;
    }

    private static Sprite GetOrCreateWhiteSprite()
    {
        if (_solidWhiteSprite != null)
            return _solidWhiteSprite;

        Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        tex.name = "DynamicCrosshair_WhiteTex";
        Color32[] pixels = { new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255) };
        tex.SetPixels32(pixels);
        tex.Apply();

        _solidWhiteSprite = Sprite.Create(tex, new Rect(0f, 0f, 2f, 2f), new Vector2(0.5f, 0.5f), 100f);
        return _solidWhiteSprite;
    }
}
