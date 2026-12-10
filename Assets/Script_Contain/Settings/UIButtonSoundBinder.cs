using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Tự động gắn tiếng UI Click & Hover cho UnityEngine.UI.Button thông qua GameAudioManager.
/// Có cờ chống đăng ký trùng listener khi Scene/Panel bật tắt nhiều lần.
/// </summary>
[DisallowMultipleComponent]
public class UIButtonSoundBinder : MonoBehaviour, IPointerEnterHandler
{
    public bool playClickSound = true;
    public bool playHoverSound = true;

    private Button _button;
    private bool _clickBound;

    private void Awake()
    {
        EnsureBound();
    }

    private void OnEnable()
    {
        EnsureBound();
    }

    public void EnsureBound()
    {
        if (_button == null)
            _button = GetComponent<Button>();

        if (_button != null && !_clickBound)
        {
            _button.onClick.RemoveListener(HandleButtonClick);
            _button.onClick.AddListener(HandleButtonClick);
            _clickBound = true;
        }
    }

    private void HandleButtonClick()
    {
        if (!playClickSound) return;
        GameAudioManager.EnsureInstance().PlayUiClick();
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (!playHoverSound) return;
        if (_button == null) _button = GetComponent<Button>();
        if (_button == null || !_button.IsInteractable()) return;

        GameAudioManager.EnsureInstance().PlayUiHover();
    }
}
