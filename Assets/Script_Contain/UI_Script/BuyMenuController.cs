using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Controls the CS-style Tactical Buy Menu (BuyMenuPanel.prefab).
/// Press B to toggle, ESC to close (prioritized over Pause Menu), F3 Auto Buy, F4 Re-Buy Previous.
/// </summary>
public class BuyMenuController : MonoBehaviour
{
    public static bool IsBuyMenuOpen { get; private set; }
    private static int _lastClosedFrame = -1;
    public static bool WasClosedThisFrame => _lastClosedFrame == Time.frameCount;

    [Header("Root & Header")]
    [SerializeField] private CanvasGroup canvasGroup;
    [SerializeField] private TextMeshProUGUI moneyText;
    [SerializeField] private TextMeshProUGUI modeBadgeText;
    [SerializeField] private TextMeshProUGUI statusText;

    [Header("Column Containers")]
    [SerializeField] private Transform gearColumn;
    [SerializeField] private Transform pistolsColumn;
    [SerializeField] private Transform smgsColumn;
    [SerializeField] private Transform riflesColumn;
    [SerializeField] private Transform heavyColumn;
    [SerializeField] private BuyMenuItemCard cardTemplate;

    [Header("Stat Comparison Preview")]
    [SerializeField] private TextMeshProUGUI statWeaponNameText;
    [SerializeField] private Image damageBarFill;
    [SerializeField] private TextMeshProUGUI damageValueText;
    [SerializeField] private Image accuracyBarFill;
    [SerializeField] private TextMeshProUGUI accuracyValueText;
    [SerializeField] private Image fireRateBarFill;
    [SerializeField] private TextMeshProUGUI fireRateValueText;
    [SerializeField] private Image bulletSpeedBarFill;
    [SerializeField] private TextMeshProUGUI bulletSpeedValueText;

    private readonly List<BuyMenuItemCard> _spawnedCards = new List<BuyMenuItemCard>();
    private BuyMenuItemCard _armorCard;
    private WeaponInventory _inventory;
    private GameManager _gameManager;
    private TrainingManager _trainingManager;
    private GameClient.Networking.MatchGameplayBridge _matchBridge;
    private Shooting _shooting;
    private GetHit _playerGetHit;
    private bool _builtCards;

    private void Awake()
    {
        if (canvasGroup == null)
            canvasGroup = GetComponent<CanvasGroup>();

        IsBuyMenuOpen = false;
        SetVisibleImmediate(false);
    }

    private void Start()
    {
        _inventory = FindFirstObjectByType<WeaponInventory>();
        _gameManager = FindFirstObjectByType<GameManager>();
        _trainingManager = FindFirstObjectByType<TrainingManager>();
        _matchBridge = FindFirstObjectByType<GameClient.Networking.MatchGameplayBridge>();
        _shooting = FindFirstObjectByType<Shooting>();
        _playerGetHit = _shooting != null ? _shooting.transform.root.GetComponent<GetHit>() : FindFirstObjectByType<GetHit>();

        if (_inventory != null)
        {
            _inventory.OnWeaponEquipped += HandleWeaponEquipped;
            _inventory.OnMoneyChanged += HandleMoneyChanged;
        }
        if (_matchBridge != null)
        {
            _matchBridge.OnEconomyUpdated += RefreshHeaderAndStates;
            _matchBridge.OnStateUpdated += RefreshHeaderAndStates;
        }

        BuildColumnCardsIfNeeded();
        RefreshHeaderAndStates();
        if (_inventory != null && _inventory.CurrentWeapon != null)
            ShowWeaponStats(_inventory.CurrentWeapon);
        else
            ClearWeaponStats();
    }

    private void OnDestroy()
    {
        IsBuyMenuOpen = false;
        if (_inventory != null)
        {
            _inventory.OnWeaponEquipped -= HandleWeaponEquipped;
            _inventory.OnMoneyChanged -= HandleMoneyChanged;
        }
        if (_matchBridge != null)
        {
            _matchBridge.OnEconomyUpdated -= RefreshHeaderAndStates;
            _matchBridge.OnStateUpdated -= RefreshHeaderAndStates;
        }
    }

    private void Update()
    {
        if (KeyBindManager.IsListeningForKey || KeyBindManager.WasCancelledThisFrame)
            return;

        if (IsBuyMenuOpen)
        {
            if ((_playerGetHit != null && _playerGetHit.IsDead) || (_matchBridge != null && _matchBridge.MatchEnded))
            {
                CloseBuyMenu();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Escape) || KeyBindManager.GetKeyDown(GameAction.BuyMenu))
            {
                CloseBuyMenu();
                return;
            }

            if (Input.GetKeyDown(KeyCode.F3))
            {
                if (_inventory != null && _inventory.AutoBuyDefault())
                    CloseBuyMenu();
                return;
            }

            if (Input.GetKeyDown(KeyCode.F4))
            {
                if (_inventory != null && _inventory.ReBuyPrevious())
                    CloseBuyMenu();
                return;
            }

            return;
        }

        if (KeyBindManager.GetKeyDown(GameAction.BuyMenu))
        {
            if (InMatchChatController.IsChatOpen || InMatchChatController.WasClosedThisFrame)
                return;

            bool pauseOpen = _gameManager != null && _gameManager.isMenuOpen;
            bool placing = _trainingManager != null && _trainingManager.IsPlacingModeActive;
            bool isDead = _playerGetHit != null && _playerGetHit.IsDead;
            bool ended = _matchBridge != null && _matchBridge.MatchEnded;
            if (!pauseOpen && !placing && !isDead && !ended)
                OpenBuyMenu();
        }
    }

    /// <summary>Mở cửa sổ Kho Trang Bị (phím B), mở khóa chuột và tạm chặn bắn súng khi người chơi chọn mua vũ khí/giáp.</summary>
    public void OpenBuyMenu()
    {
        if (_inventory == null) _inventory = FindFirstObjectByType<WeaponInventory>();
        if (_gameManager == null) _gameManager = FindFirstObjectByType<GameManager>();
        if (_shooting == null) _shooting = FindFirstObjectByType<Shooting>();
        if (_playerGetHit == null)
            _playerGetHit = _shooting != null ? _shooting.transform.root.GetComponent<GetHit>() : FindFirstObjectByType<GetHit>();
        if (_matchBridge == null)
            _matchBridge = FindFirstObjectByType<GameClient.Networking.MatchGameplayBridge>();

        if (_playerGetHit != null && _playerGetHit.IsDead)
            return;
        ApplyThemeAndTitle();
        if (_matchBridge != null && _matchBridge.MatchEnded)
            return;

        BuildColumnCardsIfNeeded();
        RefreshHeaderAndStates();

        if (_inventory != null && _inventory.CurrentWeapon != null)
            ShowWeaponStats(_inventory.CurrentWeapon);

        if (statusText != null)
            statusText.text = string.Empty;

        IsBuyMenuOpen = true;
        SetVisibleImmediate(true);
        transform.SetAsLastSibling();

        if (_gameManager != null)
            _gameManager.SetCursorState(true);
        else
        {
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }

        if (_shooting != null)
        {
            _shooting.CancelReload();
            _shooting.canFire = false;
        }
    }

    // [UI/UX FIX] Tiêu đề & màu theo theme: "TRAINING ARMORY" chỉ dùng ở Training Ground,
    // thanh chỉ số dùng cam san hô (#F69476) thay vì xanh lá.
    private static Color ThemeCoral => UITheme.AccentCoral;
    private bool _themeApplied;

    private void ApplyThemeAndTitle()
    {
        Transform title = transform.Find("Title");
        if (title == null)
        {
            foreach (var t in GetComponentsInChildren<TextMeshProUGUI>(true))
                if (t.gameObject.name == "Title") { title = t.transform; break; }
        }
        if (title != null)
        {
            var tmp = title.GetComponent<TextMeshProUGUI>();
            if (tmp != null)
                tmp.text = (_inventory != null && _inventory.IsPvPMode)
                    ? GameLocalization.T("KHO TRANG BỊ", "ARMORY")
                    : GameLocalization.T("KHO TRANG BỊ TÂN BINH", "TRAINING ARMORY");
        }

        if (_themeApplied) return;
        _themeApplied = true;
        if (moneyText != null) moneyText.color = UITheme.AccentHoney; // [T6] tiền = vàng mật
        Image[] bars = { damageBarFill, accuracyBarFill, fireRateBarFill, bulletSpeedBarFill };
        for (int i = 0; i < bars.Length; i++)
            if (bars[i] != null) bars[i].color = ThemeCoral;
    }

    /// <summary>Đóng cửa sổ Kho Trang Bị và khôi phục trạng thái khóa chuột/bắn súng nếu đang ở giai đoạn InProgress.</summary>
    public void CloseBuyMenu()
    {
        if (!IsBuyMenuOpen) return;

        IsBuyMenuOpen = false;
        _lastClosedFrame = Time.frameCount;
        SetVisibleImmediate(false);

        if (_gameManager == null) _gameManager = FindFirstObjectByType<GameManager>();
        if (_trainingManager == null) _trainingManager = FindFirstObjectByType<TrainingManager>();
        if (_shooting == null) _shooting = FindFirstObjectByType<Shooting>();
        if (_playerGetHit == null)
            _playerGetHit = _shooting != null ? _shooting.transform.root.GetComponent<GetHit>() : FindFirstObjectByType<GetHit>();

        bool pauseOpen = _gameManager != null && _gameManager.isMenuOpen;
        bool placing = _trainingManager != null && _trainingManager.IsPlacingModeActive;
        bool isDead = _playerGetHit != null && _playerGetHit.IsDead;

        if (!pauseOpen && !placing)
        {
            if (_gameManager != null)
                _gameManager.SetCursorState(false);
            else
            {
                Cursor.visible = false;
                Cursor.lockState = CursorLockMode.Locked;
            }

            if (_shooting != null)
            {
                _shooting.SuppressFireUntilMouseRelease();
                bool matchLocked = _matchBridge != null &&
                    (_matchBridge.MatchEnded ||
                     string.Equals(_matchBridge.CurrentPhase, "Waiting", System.StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(_matchBridge.CurrentPhase, "BuyPhase", System.StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(_matchBridge.CurrentPhase, "RoundEnd", System.StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(_matchBridge.CurrentPhase, "Countdown", System.StringComparison.OrdinalIgnoreCase));
                _shooting.canFire = !isDead && !matchLocked;
            }
        }
    }

    /// <summary>Xử lý khi bấm chọn một thẻ vũ khí: gọi WeaponInventory mua/trang bị (tự gửi OP_BUY lên Nakama Server nếu đang ở PvP).</summary>
    public void OnWeaponCardClicked(WeaponData weapon)
    {
        if (_inventory == null) _inventory = FindFirstObjectByType<WeaponInventory>();
        if (_inventory == null) return;

        if (_inventory.TryBuyAndEquip(weapon, out string feedback))
        {
            if (statusText != null) statusText.text = feedback;
            RefreshHeaderAndStates();
            CloseBuyMenu();
        }
        else if (statusText != null)
        {
            statusText.text = feedback;
        }
    }

    public void ShowWeaponStats(WeaponData weapon)
    {
        if (weapon == null)
        {
            ClearWeaponStats();
            return;
        }

        if (statWeaponNameText != null)
            statWeaponNameText.text = $"{weapon.weaponName}  •  {GetCategoryLabel(weapon.category)}";

        float totalDamage = weapon.damage * Mathf.Max(1, weapon.bulletsPerShot);
        SetBar(damageBarFill, damageValueText, totalDamage / 115f,
            weapon.bulletsPerShot > 1 ? $"{weapon.damage}x{weapon.bulletsPerShot}" : $"{weapon.damage}");

        // Lower baseSpread + spreadIncreasePerShot = higher accuracy bar
        float accScore = 1f - Mathf.Clamp01((weapon.baseSpread + weapon.spreadIncreasePerShot * 0.45f) / 3.0f);
        SetBar(accuracyBarFill, accuracyValueText, accScore, $"{Mathf.RoundToInt(accScore * 100f)}%");

        float rpm = weapon.timeBetweenBullets > 0.01f ? (60f / weapon.timeBetweenBullets) : 600f;
        SetBar(fireRateBarFill, fireRateValueText, rpm / 750f, $"{Mathf.RoundToInt(rpm)} RPM");

        SetBar(bulletSpeedBarFill, bulletSpeedValueText, weapon.bulletSpeed / 260f, $"{Mathf.RoundToInt(weapon.bulletSpeed)} u/s");
    }

    public void ClearWeaponStats()
    {
        if (statWeaponNameText != null)
            statWeaponNameText.text = GameLocalization.T("Chọn vũ khí để xem chỉ số", "Select a weapon to inspect stats");
        SetBar(damageBarFill, damageValueText, 0f, "-");
        SetBar(accuracyBarFill, accuracyValueText, 0f, "-");
        SetBar(fireRateBarFill, fireRateValueText, 0f, "-");
        SetBar(bulletSpeedBarFill, bulletSpeedValueText, 0f, "-");
    }

    private static string GetCategoryLabel(WeaponCategory cat)
    {
        switch (cat)
        {
            case WeaponCategory.Pistols: return GameLocalization.T("Súng lục", "Pistols");
            case WeaponCategory.SMGs: return GameLocalization.T("Tiểu liên", "SMGs");
            case WeaponCategory.Rifles: return GameLocalization.T("Súng trường", "Rifles");
            case WeaponCategory.Heavy: return GameLocalization.T("Hạng nặng", "Heavy");
            default: return cat.ToString();
        }
    }

    private void BuildColumnCardsIfNeeded()
    {
        if (_builtCards || cardTemplate == null) return;
        _builtCards = true;

        cardTemplate.gameObject.SetActive(false);

        bool isPvP = _inventory != null && _inventory.IsPvPMode;

        // Gear utility items
        if (gearColumn != null)
        {
            _armorCard = CreateGearCard(
                gearColumn,
                $"${WeaponInventory.ArmorPrice:N0}",
                GameLocalization.T("Giáp Vỏ", "Tactical Armor"),
                GameLocalization.T("+50 AP • Giảm 35% sát thương (có thể vỡ)", "+50 AP • -35% damage taken (breakable)"),
                () =>
            {
                if (_inventory != null && _inventory.TryBuyArmor(out string feedback))
                {
                    if (statusText != null) statusText.text = feedback;
                }
                else if (statusText != null)
                {
                    statusText.text = GameLocalization.T("Không thể mua Giáp lúc này.", "Cannot buy armor right now.");
                }
                RefreshHeaderAndStates();
            });

            CreateGearCard(
                gearColumn,
                GameLocalization.T("MIỄN PHÍ", "FREE"),
                GameLocalization.T("Nạp đầy đạn", "Refill Ammo"),
                GameLocalization.T("Nạp đầy đạn & băng hiện tại", "Refill current & reserve ammo"),
                () =>
            {
                if (_inventory != null) _inventory.RefillAmmo();
                if (statusText != null) statusText.text = GameLocalization.T("Đã nạp đầy đạn!", "Ammo refilled!");
                CloseBuyMenu();
            });

            if (!isPvP)
            {
                CreateGearCard(
                    gearColumn,
                    GameLocalization.T("MIỄN PHÍ", "FREE"),
                    GameLocalization.T("Hồi đầy máu", "Full Heal"),
                    GameLocalization.T("Hồi đầy 100% HP ngay lập tức", "Restore 100% HP immediately"),
                    () =>
                {
                    if (_inventory != null) _inventory.FullHeal();
                    if (statusText != null) statusText.text = GameLocalization.T("Đã hồi đầy máu!", "Health restored!");
                    CloseBuyMenu();
                });

                CreateGearCard(
                    gearColumn,
                    "$16,000",
                    GameLocalization.T("Đặt lại tiền", "Reset Economy"),
                    GameLocalization.T("Cấp lại $16,000 ngân sách", "Reset budget to $16,000"),
                    () =>
                {
                    if (_inventory != null) _inventory.RefillMoney(16000);
                    RefreshHeaderAndStates();
                    if (statusText != null) statusText.text = GameLocalization.T("Đã đặt lại $16,000.", "Budget reset to $16,000.");
                });
            }
        }

        if (_inventory == null || _inventory.availableWeapons == null) return;

        for (int i = 0; i < _inventory.availableWeapons.Count; i++)
        {
            WeaponData w = _inventory.availableWeapons[i];
            if (w == null) continue;

            Transform parentCol = w.category switch
            {
                WeaponCategory.Pistols => pistolsColumn,
                WeaponCategory.SMGs => smgsColumn,
                WeaponCategory.Rifles => riflesColumn,
                WeaponCategory.Heavy => heavyColumn,
                _ => riflesColumn
            };

            if (parentCol == null) continue;

            BuyMenuItemCard card = Instantiate(cardTemplate, parentCol);
            card.name = $"Card_{w.weaponId}";
            card.gameObject.SetActive(true);
            card.SetupWeapon(w, this);
            _spawnedCards.Add(card);
        }

        GameAudioManager.BindButtonsInHierarchy(gameObject);
    }

    private BuyMenuItemCard CreateGearCard(Transform parentCol, string price, string title, string subtitle, System.Action onClick)
    {
        BuyMenuItemCard card = Instantiate(cardTemplate, parentCol);
        card.name = $"Gear_{title.Replace(" ", "")}";
        card.gameObject.SetActive(true);
        card.SetupGear(price, title, subtitle, onClick, this);
        _spawnedCards.Add(card);
        return card;
    }

    /// <summary>Cập nhật tiêu đề tiền hiện tại, trạng thái mở/đóng BuyPhase, chuỗi thắng/thua và màu sắc từng thẻ súng/giáp theo dữ liệu Server.</summary>
    private void RefreshHeaderAndStates()
    {
        if (_inventory == null) return;

        if (moneyText != null)
            moneyText.text = $"${_inventory.CurrentMoney:N0}";

        bool isPvP = _inventory.IsPvPMode;
        if (modeBadgeText != null)
        {
            if (isPvP)
            {
                string buyState = _inventory.CanOpenPvPBuyWindow()
                    ? GameLocalization.T("MỞ MUA", "BUY OPEN")
                    : GameLocalization.T("ĐÓNG MUA", "BUY CLOSED");
                string streakSuffix = string.Empty;
                if (_matchBridge != null)
                {
                    if (_matchBridge.LocalWinStreak >= 2)
                        streakSuffix = GameLocalization.T($" · CHUỖI THẮNG x{_matchBridge.LocalWinStreak}", $" · WIN STREAK x{_matchBridge.LocalWinStreak}");
                    else if (_matchBridge.LocalLossStreak >= 2)
                        streakSuffix = GameLocalization.T($" · THƯỞNG THUA x{_matchBridge.LocalLossStreak}", $" · LOSS BONUS x{_matchBridge.LocalLossStreak}");
                }
                modeBadgeText.text = $"R{(_matchBridge != null ? Mathf.Max(1, _matchBridge.CurrentRound) : 1)} · {buyState}{streakSuffix}";
            }
            else
            {
                modeBadgeText.text = _inventory.freeTrainingMode
                    ? GameLocalization.T("SÂN TẬP · MUA MIỄN PHÍ", "TRAINING · FREE BUY")
                    : GameLocalization.T("CHẾ ĐỘ KINH TẾ", "ECONOMY MODE");
            }
        }

        if (_armorCard != null)
        {
            int curArmor = _inventory.CurrentArmor;
            int cost = _inventory.GetArmorPurchaseCost();
            string priceLbl = curArmor >= WeaponInventory.MaxArmor
                ? GameLocalization.T("ĐẦY", "FULL")
                : ((!isPvP && _inventory.freeTrainingMode) ? GameLocalization.T("MIỄN PHÍ", "FREE") : $"${cost:N0}");
            string sub = curArmor >= WeaponInventory.MaxArmor
                ? GameLocalization.T($"Đang có {curArmor}/{WeaponInventory.MaxArmor} AP • Giảm 35% sát thương", $"Current {curArmor}/{WeaponInventory.MaxArmor} AP • -35% damage taken")
                : GameLocalization.T($"+50 AP (hiện có {curArmor}/50) • Giảm 35% sát thương", $"+50 AP (current {curArmor}/50) • -35% damage taken");
            _armorCard.UpdateGearState(priceLbl, sub, curArmor >= WeaponInventory.MaxArmor);
        }

        for (int i = 0; i < _spawnedCards.Count; i++)
        {
            BuyMenuItemCard card = _spawnedCards[i];
            if (card != null && card.WeaponData != null)
            {
                bool equipped = card.WeaponData == _inventory.CurrentWeapon;
                if (isPvP || !_inventory.freeTrainingMode)
                {
                    bool owned = _inventory.IsWeaponOwned(card.WeaponData);
                    bool canAfford = _inventory.CurrentMoney >= card.WeaponData.price;
                    card.SetWeaponEconomyState(equipped, owned, canAfford);
                }
                else
                {
                    card.SetEquippedState(equipped);
                }
            }
        }
    }

    private void HandleWeaponEquipped(WeaponData w)
    {
        RefreshHeaderAndStates();
        ShowWeaponStats(w);
    }

    private void HandleMoneyChanged(int _)
    {
        RefreshHeaderAndStates();
    }

    private void SetVisibleImmediate(bool visible)
    {
        if (canvasGroup == null) return;
        canvasGroup.alpha = visible ? 1f : 0f;
        canvasGroup.interactable = visible;
        canvasGroup.blocksRaycasts = visible;
    }

    private static void SetBar(Image fillImg, TextMeshProUGUI valueTxt, float normalized, string label)
    {
        if (fillImg != null)
            fillImg.fillAmount = Mathf.Clamp01(normalized);
        if (valueTxt != null)
            valueTxt.text = label;
    }
}
