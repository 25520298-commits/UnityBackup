using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Manages player's available weapons, buy/equip logic, economy ($), tactical armor (+50 AP),
/// and Training Ground / Round-Based PvP utilities.
/// </summary>
public class WeaponInventory : MonoBehaviour
{
    public const int ArmorPrice = 650;
    public const int ArmorRepairPrice = 350;
    public const int MaxArmor = 50;

    [Header("Catalog")]
    public List<WeaponData> availableWeapons = new List<WeaponData>();
    public WeaponData defaultWeapon;

    [Header("Economy")]
    public int currentMoney = 1000;
    public bool freeTrainingMode = true;

    public WeaponData CurrentWeapon { get; private set; }
    public WeaponData PreviousWeapon { get; private set; }
    public WeaponData PrimaryWeapon { get; private set; }
    public WeaponData SecondaryWeapon { get; private set; }
    public int CurrentMoney => currentMoney;
    public int CurrentArmor => _getHit != null ? _getHit.CurrentArmor : 0;

    public event Action<WeaponData> OnWeaponEquipped;
    public event Action<int> OnMoneyChanged;

    private readonly HashSet<string> _ownedWeaponIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private float _nextScrollSwitchTime;

    private Shooting _shooting;
    private Controller _controller;
    private HealthBar _healthBar;
    private GetHit _getHit;
    private GameManager _gameManager;
    private GameClient.Networking.MatchGameplayBridge _matchBridge;

    public bool IsPvPMode
    {
        get
        {
            if (_getHit == null) _getHit = GetComponent<GetHit>();
            if (_getHit != null && _getHit.serverControlledHealth)
                return true;
            if (_matchBridge == null)
                _matchBridge = FindFirstObjectByType<GameClient.Networking.MatchGameplayBridge>();
            return _matchBridge != null;
        }
    }

    private void Start()
    {
        _shooting = GetComponentInChildren<Shooting>(true);
        _controller = GetComponent<Controller>();
        _healthBar = FindFirstObjectByType<HealthBar>();
        _getHit = GetComponent<GetHit>();
        _gameManager = FindFirstObjectByType<GameManager>();
        _matchBridge = FindFirstObjectByType<GameClient.Networking.MatchGameplayBridge>();

        if (IsPvPMode)
        {
            freeTrainingMode = false;
            WeaponData starterPistol = FindWeaponById("fn_five_seven");
            if (starterPistol != null)
                defaultWeapon = starterPistol;
        }

        SecondaryWeapon = FindWeaponById("fn_five_seven");
        if (SecondaryWeapon == null && availableWeapons != null)
        {
            for (int i = 0; i < availableWeapons.Count; i++)
            {
                if (IsPistol(availableWeapons[i]))
                {
                    SecondaryWeapon = availableWeapons[i];
                    break;
                }
            }
        }

        if (defaultWeapon == null && availableWeapons.Count > 0)
            defaultWeapon = availableWeapons[0];

        if (defaultWeapon != null)
        {
            AssignSlotAndSyncOwnedSet(defaultWeapon);
            if (_shooting != null)
            {
                CurrentWeapon = defaultWeapon;
                _shooting.EquipWeapon(defaultWeapon);
                OnWeaponEquipped?.Invoke(defaultWeapon);
            }
        }

        if (_healthBar != null)
            _healthBar.SetMoney(currentMoney);
        OnMoneyChanged?.Invoke(currentMoney);
    }

    private void Update()
    {
        if (availableWeapons == null || availableWeapons.Count == 0)
            return;

        if (BuyMenuController.IsBuyMenuOpen || InMatchChatController.IsChatOpen || KeyBindManager.IsListeningForKey)
            return;

        if (_gameManager != null && _gameManager.IsGameplayPaused)
            return;

        if (_getHit != null && _getHit.IsDead)
            return;

        if (_matchBridge != null && _matchBridge.MatchEnded)
            return;

        float scroll = Input.mouseScrollDelta.y;
        if (Mathf.Abs(scroll) > 0.01f && Time.unscaledTime >= _nextScrollSwitchTime)
        {
            if (PrimaryWeapon != null && SecondaryWeapon != null)
            {
                WeaponData next = (CurrentWeapon == PrimaryWeapon) ? SecondaryWeapon : PrimaryWeapon;
                if (next != null && next != CurrentWeapon)
                {
                    _nextScrollSwitchTime = Time.unscaledTime + 0.12f;
                    EquipWeaponLocalOnly(next);
                }
            }
        }

        if (Input.GetKeyDown(KeyCode.Alpha1))
        {
            if (PrimaryWeapon != null && CurrentWeapon != PrimaryWeapon)
                EquipWeaponLocalOnly(PrimaryWeapon);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha2))
        {
            if (SecondaryWeapon != null && CurrentWeapon != SecondaryWeapon)
                EquipWeaponLocalOnly(SecondaryWeapon);
        }
    }

    public bool IsWeaponOwned(WeaponData weapon)
    {
        if (weapon == null) return false;
        if (!IsPvPMode && freeTrainingMode) return true;
        return _ownedWeaponIds.Contains(NormalizeWeaponKey(weapon));
    }

    public int GetArmorPurchaseCost()
    {
        int armor = CurrentArmor;
        if (armor >= MaxArmor) return 0;
        return armor > 0 ? ArmorRepairPrice : ArmorPrice;
    }

    public bool CanOpenPvPBuyWindow()
    {
        if (!IsPvPMode) return true;
        if (_matchBridge == null)
            _matchBridge = FindFirstObjectByType<GameClient.Networking.MatchGameplayBridge>();
        return _matchBridge == null || _matchBridge.IsBuyWindowOpen;
    }

    public void SyncFromServer(int money, int armor, string equippedWeaponId, string[] ownedWeaponIds)
    {
        currentMoney = Mathf.Max(0, money);
        if (_healthBar == null) _healthBar = FindFirstObjectByType<HealthBar>();
        if (_healthBar != null)
            _healthBar.SetMoney(currentMoney);

        if (_getHit == null) _getHit = GetComponent<GetHit>();
        if (_getHit != null && armor >= 0)
            _getHit.SetArmor(armor, notifyBroken: false);

        if (ownedWeaponIds != null && ownedWeaponIds.Length > 0)
        {
            WeaponData newPrimary = null;
            WeaponData newSecondary = null;
            string eqTrimmed = string.IsNullOrWhiteSpace(equippedWeaponId) ? string.Empty : equippedWeaponId.Trim();

            for (int i = 0; i < ownedWeaponIds.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(ownedWeaponIds[i]))
                    continue;

                WeaponData found = FindWeaponById(ownedWeaponIds[i].Trim());
                if (found == null)
                    continue;

                if (IsPistol(found))
                {
                    newSecondary = found;
                }
                else
                {
                    if (newPrimary == null || string.Equals(NormalizeWeaponKey(found), eqTrimmed, StringComparison.OrdinalIgnoreCase))
                        newPrimary = found;
                }
            }

            if (newSecondary == null)
                newSecondary = FindWeaponById("fn_five_seven") ?? SecondaryWeapon;

            PrimaryWeapon = newPrimary;
            SecondaryWeapon = newSecondary;
            RebuildOwnedWeaponSet();
        }
        else
        {
            if (SecondaryWeapon == null)
                SecondaryWeapon = FindWeaponById("fn_five_seven");
            if (defaultWeapon != null)
                AssignSlotAndSyncOwnedSet(defaultWeapon);
            else
                RebuildOwnedWeaponSet();
        }

        if (!string.IsNullOrWhiteSpace(equippedWeaponId))
        {
            WeaponData target = FindWeaponById(equippedWeaponId);
            if (target != null && target != CurrentWeapon)
            {
                EquipWeaponLocalOnly(target);
            }
        }

        OnMoneyChanged?.Invoke(currentMoney);
    }

    public bool TryBuyAndEquip(WeaponData weapon, out string feedback)
    {
        feedback = string.Empty;
        if (weapon == null)
        {
            feedback = GameLocalization.T("Vũ khí không hợp lệ.", "Invalid weapon.");
            return false;
        }

        if (_shooting == null)
            _shooting = GetComponentInChildren<Shooting>(true);

        if (_shooting == null)
        {
            feedback = GameLocalization.T("Không tìm thấy component Shooting.", "Shooting component not found.");
            return false;
        }

        string key = NormalizeWeaponKey(weapon);
        bool alreadyOwned = _ownedWeaponIds.Contains(key);
        WeaponData oldPrimary = PrimaryWeapon;

        if (IsPvPMode)
        {
            if (!alreadyOwned && !CanOpenPvPBuyWindow())
            {
                feedback = GameLocalization.T("Đã hết giờ mua trang bị.", "Buy phase has ended.");
                return false;
            }

            if (!alreadyOwned && currentMoney < weapon.price)
            {
                int diff = weapon.price - currentMoney;
                feedback = GameLocalization.T($"Thiếu ${diff:N0} để mua.", $"Need ${diff:N0} more.");
                return false;
            }

            if (!alreadyOwned)
            {
                currentMoney -= weapon.price;
                AssignSlotAndSyncOwnedSet(weapon);
                if (_healthBar != null) _healthBar.SetMoney(currentMoney);
                OnMoneyChanged?.Invoke(currentMoney);
            }

            EquipWeaponLocalOnly(weapon);
            if (!alreadyOwned)
            {
                if (_matchBridge == null)
                    _matchBridge = FindFirstObjectByType<GameClient.Networking.MatchGameplayBridge>();
                if (_matchBridge != null)
                    _ = _matchBridge.RequestServerBuyAsync("weapon", key);
            }

            if (alreadyOwned)
                feedback = GameLocalization.T($"Đã chuyển sang {weapon.weaponName}.", $"Switched to {weapon.weaponName}.");
            else if (!IsPistol(weapon) && oldPrimary != null && oldPrimary != weapon)
                feedback = GameLocalization.T($"Đã mua {weapon.weaponName} (thay {oldPrimary.weaponName}) · -${weapon.price:N0}", $"Bought {weapon.weaponName} (replaced {oldPrimary.weaponName}) · -${weapon.price:N0}");
            else
                feedback = GameLocalization.T($"Đã mua {weapon.weaponName} · -${weapon.price:N0}", $"Bought {weapon.weaponName} · -${weapon.price:N0}");
            return true;
        }

        if (!freeTrainingMode && !alreadyOwned)
        {
            if (currentMoney < weapon.price)
            {
                int diff = weapon.price - currentMoney;
                feedback = GameLocalization.T($"Thiếu ${diff:N0} để mua.", $"Need ${diff:N0} more.");
                return false;
            }
            currentMoney -= weapon.price;
            if (_healthBar != null) _healthBar.SetMoney(currentMoney);
            OnMoneyChanged?.Invoke(currentMoney);
        }

        AssignSlotAndSyncOwnedSet(weapon);
        EquipWeaponLocalOnly(weapon);
        feedback = (!IsPistol(weapon) && oldPrimary != null && oldPrimary != weapon)
            ? GameLocalization.T($"Đã trang bị: {weapon.weaponName} (thay {oldPrimary.weaponName})", $"Equipped: {weapon.weaponName} (replaced {oldPrimary.weaponName})")
            : GameLocalization.T($"Đã trang bị: {weapon.weaponName}", $"Equipped: {weapon.weaponName}");
        return true;
    }

    public bool TryBuyArmor(out string feedback)
    {
        feedback = string.Empty;
        if (_getHit == null) _getHit = GetComponent<GetHit>();
        if (_getHit == null)
        {
            feedback = GameLocalization.T("Không tìm thấy component GetHit.", "GetHit component not found.");
            return false;
        }

        if (_getHit.CurrentArmor >= MaxArmor)
        {
            feedback = GameLocalization.T($"Giáp đã đầy ({MaxArmor}/{MaxArmor} AP)!", $"Armor is full ({MaxArmor}/{MaxArmor} AP)!");
            return false;
        }

        int cost = GetArmorPurchaseCost();

        if (IsPvPMode)
        {
            if (!CanOpenPvPBuyWindow())
            {
                feedback = GameLocalization.T("Đã hết giờ mua trang bị.", "Buy phase has ended.");
                return false;
            }

            if (currentMoney < cost)
            {
                int diff = cost - currentMoney;
                feedback = GameLocalization.T($"Thiếu ${diff:N0} để mua.", $"Need ${diff:N0} more.");
                return false;
            }

            currentMoney -= cost;
            _getHit.SetArmor(MaxArmor, notifyBroken: false);
            if (_healthBar != null) _healthBar.SetMoney(currentMoney);
            OnMoneyChanged?.Invoke(currentMoney);

            if (_matchBridge == null)
                _matchBridge = FindFirstObjectByType<GameClient.Networking.MatchGameplayBridge>();
            if (_matchBridge != null)
                _ = _matchBridge.RequestServerBuyAsync("armor", "tactical_armor");

            feedback = GameLocalization.T($"Đã trang bị Giáp +{MaxArmor} AP (-35% ST) [-${cost:N0}]", $"Equipped Armor +{MaxArmor} AP (-35% DMG) [-${cost:N0}]");
            return true;
        }

        if (!freeTrainingMode)
        {
            if (currentMoney < cost)
            {
                int diff = cost - currentMoney;
                feedback = GameLocalization.T($"Thiếu ${diff:N0} để mua.", $"Need ${diff:N0} more.");
                return false;
            }
            currentMoney -= cost;
            if (_healthBar != null) _healthBar.SetMoney(currentMoney);
            OnMoneyChanged?.Invoke(currentMoney);
        }

        _getHit.SetArmor(MaxArmor, notifyBroken: false);
        feedback = GameLocalization.T($"Đã trang bị Giáp +{MaxArmor} AP (-35% ST)!", $"Equipped Armor +{MaxArmor} AP (-35% DMG)!");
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
        if (_healthBar != null) _healthBar.SetMoney(currentMoney);
        OnMoneyChanged?.Invoke(currentMoney);
    }

    private void EquipWeaponLocalOnly(WeaponData weapon)
    {
        if (weapon == null || _shooting == null)
            return;

        if (CurrentWeapon != null && CurrentWeapon != weapon)
            PreviousWeapon = CurrentWeapon;
        else if (PreviousWeapon == null)
            PreviousWeapon = weapon;

        CurrentWeapon = weapon;
        _shooting.EquipWeapon(weapon);
        OnWeaponEquipped?.Invoke(weapon);

        // [SECURITY FIX] Server tự giữ vũ khí đang cầm -> báo mỗi lần đổi súng trong trận PvP
        var sync = GameClient.Networking.NakamaMatchSync.ActiveInstance;
        if (IsPvPMode && sync != null && sync.IsInMatch)
            _ = sync.SendEquipAsync(NormalizeWeaponKey(weapon));
    }

    private WeaponData FindWeaponById(string weaponId)
    {
        if (string.IsNullOrWhiteSpace(weaponId) || availableWeapons == null)
            return null;

        string target = weaponId.Trim();
        for (int i = 0; i < availableWeapons.Count; i++)
        {
            WeaponData w = availableWeapons[i];
            if (w == null) continue;
            if (string.Equals(w.weaponId, target, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(NormalizeWeaponKey(w), target, StringComparison.OrdinalIgnoreCase))
            {
                return w;
            }
        }
        return null;
    }

    public static bool IsPistol(WeaponData weapon)
    {
        if (weapon == null) return false;
        return weapon.category == WeaponCategory.Pistols
            || string.Equals(NormalizeWeaponKey(weapon), "fn_five_seven", StringComparison.OrdinalIgnoreCase);
    }

    private void AssignSlotAndSyncOwnedSet(WeaponData weapon)
    {
        if (weapon == null) return;

        if (IsPistol(weapon))
            SecondaryWeapon = weapon;
        else
            PrimaryWeapon = weapon;

        RebuildOwnedWeaponSet();
    }

    private void RebuildOwnedWeaponSet()
    {
        _ownedWeaponIds.Clear();
        if (SecondaryWeapon != null)
        {
            string secKey = NormalizeWeaponKey(SecondaryWeapon);
            if (!string.IsNullOrWhiteSpace(secKey))
                _ownedWeaponIds.Add(secKey);
        }
        if (PrimaryWeapon != null)
        {
            string priKey = NormalizeWeaponKey(PrimaryWeapon);
            if (!string.IsNullOrWhiteSpace(priKey))
                _ownedWeaponIds.Add(priKey);
        }
    }

    private static string NormalizeWeaponKey(WeaponData weapon)
    {
        return weapon != null && !string.IsNullOrWhiteSpace(weapon.weaponId)
            ? weapon.weaponId.Trim().ToLowerInvariant()
            : string.Empty;
    }
}
