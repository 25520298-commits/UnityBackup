using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Pure-UI hover and focus visual feedback for frosted pill TMP_InputFields.
/// Gently lifts pill translucency on hover and brightens surface + icon when focused.
/// </summary>
[DisallowMultipleComponent]
public class UIInputFocusEffect : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [Header("Targets")]
    [SerializeField] private Graphic backgroundGraphic;
    [SerializeField] private Graphic iconGraphic;

    [Header("Colors")]
    [SerializeField] private Color idleBgColor = new Color(1f, 1f, 1f, 0.88f);
    [SerializeField] private Color hoverBgColor = new Color(1f, 1f, 1f, 0.96f);
    [SerializeField] private Color focusBgColor = new Color(1f, 0.96f, 0.94f, 1f);
    [SerializeField] private Color idleIconColor = new Color(1f, 1f, 1f, 0.68f);
    [SerializeField] private Color focusIconColor = new Color(1f, 1f, 1f, 0.96f);

    [Header("Motion")]
    [SerializeField] private float transitionSpeed = 12f;

    private TMP_InputField _inputField;
    private bool _isHovered;
    private bool _isFocused;

    private void Awake()
    {
        _inputField = GetComponent<TMP_InputField>();
        if (backgroundGraphic == null)
            backgroundGraphic = GetComponent<Graphic>();
    }

    private void OnEnable()
    {
        if (_inputField == null)
            _inputField = GetComponent<TMP_InputField>();

        if (_inputField != null)
        {
            _inputField.onSelect.AddListener(HandleSelect);
            _inputField.onDeselect.AddListener(HandleDeselect);
            _isFocused = _inputField.isFocused;
        }

        _isHovered = false;
        ApplyImmediate();
    }

    private void OnDisable()
    {
        if (_inputField != null)
        {
            _inputField.onSelect.RemoveListener(HandleSelect);
            _inputField.onDeselect.RemoveListener(HandleDeselect);
        }

        _isHovered = false;
        _isFocused = false;
    }

    private void Update()
    {
        bool interactable = _inputField == null || _inputField.interactable;
        Color targetBg = !interactable
            ? new Color(idleBgColor.r, idleBgColor.g, idleBgColor.b, idleBgColor.a * 0.6f)
            : (_isFocused ? focusBgColor : (_isHovered ? hoverBgColor : idleBgColor));

        Color targetIcon = !interactable
            ? new Color(idleIconColor.r, idleIconColor.g, idleIconColor.b, idleIconColor.a * 0.6f)
            : (_isFocused ? focusIconColor : (_isHovered ? Color.Lerp(idleIconColor, focusIconColor, 0.5f) : idleIconColor));

        float dt = Mathf.Clamp01(Time.unscaledDeltaTime * transitionSpeed);

        if (backgroundGraphic != null)
            backgroundGraphic.color = Color.Lerp(backgroundGraphic.color, targetBg, dt);

        if (iconGraphic != null)
            iconGraphic.color = Color.Lerp(iconGraphic.color, targetIcon, dt);
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        _isHovered = true;
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        _isHovered = false;
    }

    private void HandleSelect(string _)
    {
        _isFocused = true;
    }

    private void HandleDeselect(string _)
    {
        _isFocused = false;
    }

    private void ApplyImmediate()
    {
        if (backgroundGraphic != null)
            backgroundGraphic.color = _isFocused ? focusBgColor : idleBgColor;
        if (iconGraphic != null)
            iconGraphic.color = _isFocused ? focusIconColor : idleIconColor;
    }
}
