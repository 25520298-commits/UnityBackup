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
    private WeaponInventory _inventory;
    private GameManager _gameManager;
    private TrainingManager _trainingManager;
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
        _shooting = FindFirstObjectByType<Shooting>();
        _playerGetHit = _shooting != null ? _shooting.transform.root.GetComponent<GetHit>() : FindFirstObjectByType<GetHit>();

        if (_inventory != null)
        {
            _inventory.OnWeaponEquipped += HandleWeaponEquipped;
            _inventory.OnMoneyChanged += HandleMoneyChanged;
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
    }

    private void Update()
    {
        if (IsBuyMenuOpen)
        {
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.B))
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

        if (Input.GetKeyDown(KeyCode.B))
        {
            bool pauseOpen = _gameManager != null && _gameManager.isMenuOpen;
            bool placing = _trainingManager != null && _trainingManager.IsPlacingModeActive;
            if (!pauseOpen && !placing)
                OpenBuyMenu();
        }
    }

    public void OpenBuyMenu()
    {
        if (_inventory == null) _inventory = FindFirstObjectByType<WeaponInventory>();
        if (_gameManager == null) _gameManager = FindFirstObjectByType<GameManager>();
        if (_shooting == null) _shooting = FindFirstObjectByType<Shooting>();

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
                _shooting.canFire = !isDead;
            }
        }
    }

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
            statWeaponNameText.text = $"{weapon.weaponName}  •  {weapon.category}";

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
            statWeaponNameText.text = "Hover a weapon to inspect stats";
        SetBar(damageBarFill, damageValueText, 0f, "-");
        SetBar(accuracyBarFill, accuracyValueText, 0f, "-");
        SetBar(fireRateBarFill, fireRateValueText, 0f, "-");
        SetBar(bulletSpeedBarFill, bulletSpeedValueText, 0f, "-");
    }

    private void BuildColumnCardsIfNeeded()
    {
        if (_builtCards || cardTemplate == null) return;
        _builtCards = true;

        cardTemplate.gameObject.SetActive(false);

        // Gear utility items
        if (gearColumn != null)
        {
            CreateGearCard(gearColumn, "FREE", "Refill Ammo", "Nạp đầy đạn & băng hiện tại", () =>
            {
                if (_inventory != null) _inventory.RefillAmmo();
                if (statusText != null) statusText.text = "Đã nạp đầy đạn!";
                CloseBuyMenu();
            });

            CreateGearCard(gearColumn, "FREE", "Full Heal", "Hồi đầy 100% HP ngay lập tức", () =>
            {
                if (_inventory != null) _inventory.FullHeal();
                if (statusText != null) statusText.text = "Đã hồi đầy máu!";
                CloseBuyMenu();
            });

            CreateGearCard(gearColumn, "$16,000", "Reset Economy", "Cấp lại $16,000 ngân sách", () =>
            {
                if (_inventory != null) _inventory.RefillMoney(16000);
                RefreshHeaderAndStates();
                if (statusText != null) statusText.text = "Đã đặt lại $16,000.";
            });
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
    }

    private void CreateGearCard(Transform parentCol, string price, string title, string subtitle, System.Action onClick)
    {
        BuyMenuItemCard card = Instantiate(cardTemplate, parentCol);
        card.name = $"Gear_{title.Replace(" ", "")}";
        card.gameObject.SetActive(true);
        card.SetupGear(price, title, subtitle, onClick, this);
        _spawnedCards.Add(card);
    }

    private void RefreshHeaderAndStates()
    {
        if (_inventory == null) return;

        if (moneyText != null)
            moneyText.text = $"${_inventory.CurrentMoney:N0}";

        if (modeBadgeText != null)
            modeBadgeText.text = _inventory.freeTrainingMode ? "TRAINING FREE-BUY" : "ECONOMY MODE";

        for (int i = 0; i < _spawnedCards.Count; i++)
        {
            BuyMenuItemCard card = _spawnedCards[i];
            if (card != null && card.WeaponData != null)
                card.SetEquippedState(card.WeaponData == _inventory.CurrentWeapon);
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
