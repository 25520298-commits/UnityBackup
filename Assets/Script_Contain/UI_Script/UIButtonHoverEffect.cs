using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Pure-UI hover, press, and disabled visual transition for Unity UI Buttons.
/// Respects Selectable.interactable every frame (safe with LoginUI cooldown & isSubmitting).
/// </summary>
[DisallowMultipleComponent]
public class UIButtonHoverEffect : MonoBehaviour,
    IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
{
    [Header("Targets")]
    [SerializeField] private Graphic targetGraphic;
    [SerializeField] private Graphic labelGraphic;

    [Header("Graphic Colors")]
    [SerializeField] private Color idleColor = Color.white;
    [SerializeField] private Color hoverColor = new Color(1f, 0.92f, 0.88f, 1f);
    [SerializeField] private Color pressedColor = new Color(0.95f, 0.72f, 0.62f, 1f);
    [SerializeField] private Color disabledColor = new Color(1f, 1f, 1f, 0.38f);

    [Header("Label Colors")]
    [SerializeField] private Color idleLabelColor = Color.white;
    [SerializeField] private Color hoverLabelColor = Color.white;
    [SerializeField] private Color disabledLabelColor = new Color(1f, 1f, 1f, 0.45f);

    [Header("Motion")]
    [SerializeField] private float hoverScale = 1.02f;
    [SerializeField] private float pressedScale = 0.985f;
    [SerializeField] private float transitionSpeed = 12f;

    private Selectable _selectable;
    private Vector3 _baseScale = Vector3.one;
    private bool _isHovered;
    private bool _isPressed;
    private bool _initialized;

    private void Awake()
    {
        EnsureInitialized();
    }

    private void OnEnable()
    {
        EnsureInitialized();
        _isHovered = false;
        _isPressed = false;
        ApplyImmediate();
    }

    private void OnDisable()
    {
        _isHovered = false;
        _isPressed = false;
        transform.localScale = _baseScale;
    }

    private void Update()
    {
        bool interactable = _selectable == null || _selectable.IsInteractable();

        Color targetBg;
        Color targetLbl;
        float targetScaleMul;

        if (!interactable)
        {
            targetBg = disabledColor;
            targetLbl = disabledLabelColor;
            targetScaleMul = 1f;
        }
        else if (_isPressed)
        {
            targetBg = pressedColor;
            targetLbl = hoverLabelColor;
            targetScaleMul = pressedScale;
        }
        else if (_isHovered)
        {
            targetBg = hoverColor;
            targetLbl = hoverLabelColor;
            targetScaleMul = hoverScale;
        }
        else
        {
            targetBg = idleColor;
            targetLbl = idleLabelColor;
            targetScaleMul = 1f;
        }

        float dt = Mathf.Clamp01(Time.unscaledDeltaTime * transitionSpeed);

        if (targetGraphic != null)
            targetGraphic.color = Color.Lerp(targetGraphic.color, targetBg, dt);

        if (labelGraphic != null)
            labelGraphic.color = Color.Lerp(labelGraphic.color, targetLbl, dt);

        Vector3 desiredScale = _baseScale * targetScaleMul;
        transform.localScale = Vector3.Lerp(transform.localScale, desiredScale, dt);
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        _isHovered = true;
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        _isHovered = false;
        _isPressed = false;
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (_selectable != null && !_selectable.IsInteractable()) return;
        _isPressed = true;
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        _isPressed = false;
    }

    private void EnsureInitialized()
    {
        if (_initialized) return;
        _initialized = true;
        _selectable = GetComponent<Selectable>();
        if (targetGraphic == null)
            targetGraphic = GetComponent<Graphic>();
        _baseScale = transform.localScale;
    }

    private void ApplyImmediate()
    {
        bool interactable = _selectable == null || _selectable.IsInteractable();
        if (targetGraphic != null)
            targetGraphic.color = interactable ? idleColor : disabledColor;
        if (labelGraphic != null)
            labelGraphic.color = interactable ? idleLabelColor : disabledLabelColor;
        transform.localScale = _baseScale;
    }
}
