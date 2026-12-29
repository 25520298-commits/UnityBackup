using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Single item card inside a Buy Menu column (supports both WeaponData and Gear actions).
/// Highlights with tactical green (#1F7A45) on hover or when equipped.
/// </summary>
public class BuyMenuItemCard : MonoBehaviour,
    IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    [Header("UI References")]
    [SerializeField] private Image backgroundImage;
    [SerializeField] private TextMeshProUGUI priceText;
    [SerializeField] private TextMeshProUGUI nameText;
    [SerializeField] private TextMeshProUGUI subtitleText;

    [Header("Sprites & Colors")]
    [SerializeField] private Sprite idleSprite;
    [SerializeField] private Sprite highlightSprite;
    [SerializeField] private Color idleBgColor = new Color(1f, 1f, 1f, 0.90f);
    [SerializeField] private Color hoverBgColor = new Color(1f, 1f, 1f, 1f);
    [SerializeField] private Color equippedBgColor = new Color(0.95f, 1f, 0.96f, 1f);
    [SerializeField] private Color idlePriceColor = new Color(0.68f, 0.72f, 0.76f, 1f);
    [SerializeField] private Color activePriceColor = new Color(0.55f, 0.95f, 0.68f, 1f);
    // [UI/UX FIX] Rê chuột chỉ làm sáng thẻ; "đang cầm" mới dùng sprite highlight (cam san hô)
    [SerializeField] private Color equippedPriceColor = new Color(0.965f, 0.580f, 0.463f, 1f);

    private WeaponData _weaponData;
    private Action _gearAction;
    private BuyMenuController _owner;
    private bool _isHovered;
    private bool _isEquipped;

    public WeaponData WeaponData => _weaponData;

    public void SetupWeapon(WeaponData weapon, BuyMenuController owner)
    {
        _weaponData = weapon;
        _gearAction = null;
        _owner = owner;

        if (priceText != null) priceText.text = $"${weapon.price:N0}";
        if (nameText != null) nameText.text = weapon.weaponName;
        if (subtitleText != null) subtitleText.text = weapon.subtitle;

        RefreshVisual();
    }

    public void SetupGear(string priceLabel, string title, string subtitle, Action onClick, BuyMenuController owner)
    {
        _weaponData = null;
        _gearAction = onClick;
        _owner = owner;
        _isEquipped = false;

        if (priceText != null) priceText.text = priceLabel;
        if (nameText != null) nameText.text = title;
        if (subtitleText != null) subtitleText.text = subtitle;

        RefreshVisual();
    }

    public void SetEquippedState(bool equipped)
    {
        _isEquipped = equipped;
        RefreshVisual();
    }

    public void UpdateGearState(string priceLabel, string subtitle, bool highlighted)
    {
        _isEquipped = highlighted;
        if (priceText != null && priceLabel != null)
            priceText.text = priceLabel;
        if (subtitleText != null && subtitle != null)
            subtitleText.text = subtitle;
        RefreshVisual();
    }

    public void SetWeaponEconomyState(bool equipped, bool owned, bool canAfford)
    {
        _isEquipped = equipped;
        if (_weaponData != null && priceText != null)
        {
            if (equipped)
                priceText.text = GameLocalization.T("ĐANG CẦM", "EQUIPPED");
            else if (owned)
                priceText.text = GameLocalization.T("ĐÃ SỞ HỮU", "OWNED");
            else
                priceText.text = $"${_weaponData.price:N0}";
        }

        RefreshVisual();

        if (priceText != null && !equipped && !owned && !canAfford)
            priceText.color = new Color(0.973f, 0.443f, 0.443f, 1f);
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        _isHovered = true;
        RefreshVisual();

        if (_owner != null)
        {
            if (_weaponData != null)
                _owner.ShowWeaponStats(_weaponData);
            else
                _owner.ClearWeaponStats();
        }
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        _isHovered = false;
        RefreshVisual();
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (_owner == null) return;

        if (_weaponData != null)
            _owner.OnWeaponCardClicked(_weaponData);
        else
            _gearAction?.Invoke();
    }

    private void OnDisable()
    {
        _isHovered = false;
        RefreshVisual();
    }

    private void RefreshVisual()
    {
        if (backgroundImage != null)
        {
            if (_isEquipped && highlightSprite != null)
                backgroundImage.sprite = highlightSprite;
            else if (idleSprite != null)
                backgroundImage.sprite = idleSprite;

            backgroundImage.color = _isEquipped ? equippedBgColor : (_isHovered ? hoverBgColor : idleBgColor);
        }

        if (priceText != null)
            priceText.color = _isEquipped ? equippedPriceColor : (_isHovered ? activePriceColor : idlePriceColor);
    }
}
