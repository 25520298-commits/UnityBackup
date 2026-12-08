using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Manages player's available weapons, buy/equip logic, economy ($), and
/// Training Ground utilities (Refill Ammo / Full Heal / Reset Money).
/// </summary>
public class WeaponInventory : MonoBehaviour
{
    [Header("Catalog")]
    public List<WeaponData> availableWeapons = new List<WeaponData>();
    public WeaponData defaultWeapon;

    [Header("Economy")]
    public int currentMoney = 16000;
    public bool freeTrainingMode = true;

    public WeaponData CurrentWeapon { get; private set; }
    public WeaponData PreviousWeapon { get; private set; }
    public int CurrentMoney => currentMoney;

    public event Action<WeaponData> OnWeaponEquipped;
    public event Action<int> OnMoneyChanged;

    private Shooting _shooting;
    private Controller _controller;
    private HealthBar _healthBar;

    private void Start()
    {
        _shooting = GetComponentInChildren<Shooting>(true);
        _controller = GetComponent<Controller>();
        _healthBar = FindFirstObjectByType<HealthBar>();

        if (defaultWeapon == null && availableWeapons.Count > 0)
            defaultWeapon = availableWeapons[0];

        if (defaultWeapon != null && _shooting != null)
        {
            CurrentWeapon = defaultWeapon;
            _shooting.EquipWeapon(defaultWeapon);
            OnWeaponEquipped?.Invoke(defaultWeapon);
        }

        OnMoneyChanged?.Invoke(currentMoney);
    }

    public bool TryBuyAndEquip(WeaponData weapon, out string feedback)
    {
        feedback = string.Empty;
        if (weapon == null)
        {
            feedback = "Vũ khí không hợp lệ.";
            return false;
        }

        if (_shooting == null)
            _shooting = GetComponentInChildren<Shooting>(true);

        if (_shooting == null)
        {
            feedback = "Không tìm thấy component Shooting.";
            return false;
        }

        if (!freeTrainingMode)
        {
            if (currentMoney < weapon.price)
            {
                feedback = $"Không đủ tiền! Cần ${weapon.price:N0}.";
                return false;
            }
            currentMoney -= weapon.price;
            OnMoneyChanged?.Invoke(currentMoney);
        }

        if (CurrentWeapon != null && CurrentWeapon != weapon)
            PreviousWeapon = CurrentWeapon;
        else if (PreviousWeapon == null)
            PreviousWeapon = weapon;

        CurrentWeapon = weapon;
        _shooting.EquipWeapon(weapon);
        OnWeaponEquipped?.Invoke(weapon);

        feedback = $"Đã trang bị: {weapon.weaponName}";
        return true;
    }

    public bool AutoBuyDefault()
    {
        WeaponData target = defaultWeapon;
        if (target == null && availableWeapons.Count > 0)
            target = availableWeapons[0];
        return target != null && TryBuyAndEquip(target, out _);
    }

    public bool ReBuyPrevious()
    {
        WeaponData target = PreviousWeapon != null ? PreviousWeapon : defaultWeapon;
        return target != null && TryBuyAndEquip(target, out _);
    }

    public void RefillAmmo()
    {
        if (_shooting == null)
            _shooting = GetComponentInChildren<Shooting>(true);
        if (_shooting != null)
            _shooting.RefillAmmoOnly();
    }

    public void FullHeal()
    {
        if (_controller == null) _controller = GetComponent<Controller>();
        if (_healthBar == null) _healthBar = FindFirstObjectByType<HealthBar>();

        if (_healthBar != null)
        {
            float maxHp = _controller != null ? _controller.maxHealth : 100f;
            _healthBar.SetMaxHealth(maxHp);
        }
    }

    public void RefillMoney(int amount = 16000)
    {
        currentMoney = Mathf.Max(0, amount);
        OnMoneyChanged?.Invoke(currentMoney);
    }
}
