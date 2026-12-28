using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Đại diện cho người chơi đối thủ (Remote Player) trong trận Multiplayer PvP qua Nakama.
/// Quản lý UserId, Username, Team, HP hiển thị, trạng thái sống/chết, hiệu ứng hình ảnh
/// (SweetPotatoVisualController / FloatingWeaponController) và thanh máu/tên trên đầu nhân vật.
/// </summary>
public class RemotePlayerIdentity : MonoBehaviour
{
    [Header("Identity & Combat State")]
    [SerializeField] private string userId;
    [SerializeField] private string username = "Opponent";
    [SerializeField] private string team = "Solo";
    [SerializeField] private int maxHp = 100;
    [SerializeField] private int currentHp = 100;
    [SerializeField] private int maxArmor = 50;
    [SerializeField] private int currentArmor = 0;
    [SerializeField] private bool isDead;

    [Header("Overhead HUD Settings")]
    [SerializeField] private bool createOverheadHud = true;
    [SerializeField] private float hudLocalHeight = 2.65f;
    [SerializeField] private float hudWorldScale = 0.008f;
    private static Sprite _whiteSprite;

    [Header("Optional Pre-wired Visuals")]
    [SerializeField] private SweetPotatoVisualController visualController;
    [SerializeField] private FloatingWeaponController floatingWeapon;

    private Collider[] _allColliders;
    private Camera _cachedCamera;
    private Transform _hudRoot;
    private TextMeshProUGUI _nameText;
    private Image _hpFillImage;
    private Image _armorFillImage;
    private GameObject _armorBgObject;
    private GameObject _hudContainer;
    private TacticalArmorVisual _armorVisual;
    private string _currentWeaponId = string.Empty;
    private Transform _weaponMount;
    private WeaponInventory _cachedInventory;

    public string UserId => userId;
    public string Username => username;
    public string Team => team;
    public int MaxHp => maxHp;
    public int CurrentHp => currentHp;
    public int MaxArmor => maxArmor;
    public int CurrentArmor => currentArmor;
    public bool IsDead => isDead;

    private void Awake()
    {
        DisableStrayLocalComponents();
        EnsureKinematicRigidbody();
        CacheReferences();
        if (createOverheadHud)
        {
            EnsureOverheadHud();
        }
        RefreshOverheadHud();
    }

    private void DisableStrayLocalComponents()
    {
        DisableAllOfType<Controller>();
        DisableAllOfType<ThirdPersonAimZoom>();
        DisableAllOfType<RunEffect>();
        DisableAllOfType<Shooting>();
        DisableAllOfType<WeaponInventory>();
        DisableAllOfType<CameraSnapRotate>();
    }

    private void DisableAllOfType<T>() where T : MonoBehaviour
    {
        T[] comps = GetComponentsInChildren<T>(true);
        for (int i = 0; i < comps.Length; i++)
        {
            if (comps[i] != null)
                comps[i].enabled = false;
        }
    }

    private void EnsureKinematicRigidbody()
    {
        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb == null)
            rb = gameObject.AddComponent<Rigidbody>();

        rb.isKinematic = true;
        rb.useGravity = false;
        rb.interpolation = RigidbodyInterpolation.None;
        rb.constraints = RigidbodyConstraints.FreezeRotation;

        // Tránh va chạm vật lý kinematic RemotePlayer đẩy văng Local Player (đạn vẫn hit bình thường bằng SphereCast)
        Controller localCtrl = FindFirstObjectByType<Controller>();
        if (localCtrl != null)
        {
            Collider localCol = localCtrl.GetComponent<Collider>();
            if (localCol != null)
            {
                Collider[] myCols = GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < myCols.Length; i++)
                {
                    if (myCols[i] != null && !myCols[i].isTrigger)
                        Physics.IgnoreCollision(localCol, myCols[i], true);
                }
            }
        }
    }

    private void LateUpdate()
    {
        if (_hudRoot == null || !_hudRoot.gameObject.activeSelf)
            return;

        if (_cachedCamera == null)
            _cachedCamera = Camera.main;

        if (_cachedCamera != null)
        {
            Vector3 lookDir = _hudRoot.position - _cachedCamera.transform.position;
            if (lookDir.sqrMagnitude > 0.0001f)
            {
                _hudRoot.rotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
            }

            _hudRoot.localScale = Vector3.one * hudWorldScale;
        }
    }

    /// <summary>
    /// Khởi tạo thông tin Remote Player ngay khi spawn hoặc khi nhận OP_STATE_SYNC.
    /// </summary>
    public void Initialize(string targetUserId, string targetUsername, string targetTeam = "Solo", int targetMaxHp = 100)
    {
        CacheReferences();

        userId = targetUserId ?? string.Empty;
        username = string.IsNullOrWhiteSpace(targetUsername)
            ? (userId.Length > 6 ? $"Player_{userId.Substring(0, 6)}" : (!string.IsNullOrEmpty(userId) ? userId : "Opponent"))
            : targetUsername;
        team = string.IsNullOrWhiteSpace(targetTeam) ? "Solo" : targetTeam;
        maxHp = Mathf.Max(1, targetMaxHp);
        currentHp = maxHp;
        maxArmor = 50;
        currentArmor = 0;
        isDead = false;

        gameObject.name = $"RemotePlayer_{username}";

        SetHitboxesEnabled(true);
        if (visualController != null)
            visualController.ResetVisualState();
        if (floatingWeapon != null)
            floatingWeapon.SetDeadState(false);

        if (_armorVisual != null)
            _armorVisual.SetArmorState(0, maxArmor, false);

        ApplyTeamVisual();
        SetEquippedWeapon("fn_five_seven");

        if (createOverheadHud)
            EnsureOverheadHud();
        RefreshOverheadHud();
    }

    /// <summary>
    /// Áp dụng kết quả sát thương chuẩn từ Server (OP_DAMAGE).
    /// </summary>
    public void ApplyServerDamage(int newHp, bool killed, Vector3 hitPoint, Vector3 hitDirection, bool isHeadshot, int newArmor = -1)
    {
        CacheReferences();

        int prevArmor = currentArmor;
        currentHp = Mathf.Clamp(newHp, 0, maxHp);
        if (newArmor >= 0)
            currentArmor = Mathf.Clamp(newArmor, 0, maxArmor);

        if (_armorVisual != null && newArmor >= 0)
        {
            bool broke = prevArmor > 0 && currentArmor == 0;
            _armorVisual.SetArmorState(currentArmor, maxArmor, playBreakVfx: broke);
            if (!broke && currentArmor < prevArmor && currentArmor > 0)
                _armorVisual.PlayArmorHitFlash();
        }

        if (visualController != null && !isDead)
        {
            Vector3 fxPoint = hitPoint != Vector3.zero ? hitPoint : transform.position + Vector3.up * 1.4f;
            Vector3 fxDir = hitDirection.sqrMagnitude > 0.0001f ? hitDirection.normalized : -transform.forward;
            visualController.PlayHitReaction(fxPoint, fxDir, isHeadshot);
        }

        if ((killed || currentHp <= 0) && !isDead)
        {
            EnterDeadState(hitDirection);
        }

        RefreshOverheadHud();
    }

    /// <summary>
    /// Áp dụng hồi sinh từ Server (OP_RESPAWN).
    /// </summary>
    public void ApplyServerRespawn(int hp, Vector3 spawnPosition, Quaternion spawnRotation, int armor = 0)
    {
        CacheReferences();

        isDead = false;
        currentHp = Mathf.Clamp(hp > 0 ? hp : maxHp, 1, maxHp);
        currentArmor = Mathf.Clamp(armor, 0, maxArmor);
        transform.SetPositionAndRotation(spawnPosition, spawnRotation);

        SetHitboxesEnabled(true);

        if (visualController != null)
            visualController.ResetVisualState();

        if (floatingWeapon != null)
        {
            floatingWeapon.SetDeadState(false);
            floatingWeapon.ResetRecoil();
        }

        if (_armorVisual != null)
            _armorVisual.SetArmorState(currentArmor, maxArmor, false);

        RefreshOverheadHud();
    }

    /// <summary>
    /// Đồng bộ trạng thái định kỳ từ OP_STATE_SYNC mà không kích hoạt lại animation chết nhiều lần.
    /// </summary>
    public void SyncStateFromServer(int hp, string updatedUsername = null, string updatedTeam = null, int armor = -1, string equippedWeapon = null)
    {
        CacheReferences();

        if (!string.IsNullOrWhiteSpace(updatedUsername))
            username = updatedUsername;
        if (!string.IsNullOrWhiteSpace(updatedTeam))
            team = updatedTeam;

        if (!string.IsNullOrWhiteSpace(equippedWeapon))
            SetEquippedWeapon(equippedWeapon);

        currentHp = Mathf.Clamp(hp, 0, maxHp);
        if (armor >= 0)
            currentArmor = Mathf.Clamp(armor, 0, maxArmor);
        if (_armorVisual != null)
            _armorVisual.SetArmorState(isDead ? 0 : currentArmor, maxArmor, false);
        bool serverSaysDead = currentHp <= 0;

        if (serverSaysDead && !isDead)
        {
            EnterDeadState(-transform.forward);
        }
        else if (!serverSaysDead && isDead)
        {
            isDead = false;
            SetHitboxesEnabled(true);
            if (visualController != null)
                visualController.ResetVisualState();
            if (floatingWeapon != null)
                floatingWeapon.SetDeadState(false);
        }

        ApplyTeamVisual();
        RefreshOverheadHud();
    }

    private void ApplyTeamVisual()
    {
        if (visualController == null) return;
        bool isTeamMode = (GameClient.Networking.MatchGameplayBridge.ActiveInstance != null &&
                           GameClient.Networking.MatchGameplayBridge.ActiveInstance.IsTeamMode) ||
                          string.Equals(team, "Red", System.StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(team, "Blue", System.StringComparison.OrdinalIgnoreCase);
        visualController.SetTeamVisual(team, isTeamMode);
    }

    /// <summary>
    /// Phát phản hồi giật súng khi nhận OP_SHOOT từ đối thủ.
    /// </summary>
    public void PlayRemoteShootFeedback()
    {
        if (isDead) return;
        CacheReferences();
        if (floatingWeapon != null)
        {
            floatingWeapon.TriggerRecoil();
        }
    }

    public void SetEquippedWeapon(string weaponId)
    {
        if (string.IsNullOrWhiteSpace(weaponId))
            return;

        string normalized = NormalizeRemoteWeaponKey(weaponId);
        if (string.IsNullOrEmpty(normalized) || string.Equals(_currentWeaponId, normalized, System.StringComparison.Ordinal))
            return;

        WeaponData weapon = ResolveRemoteWeaponData(normalized);
        if (weapon == null || weapon.weaponPrefab == null)
            return;

        CacheReferences();
        if (_weaponMount == null)
        {
            _weaponMount = floatingWeapon != null
                ? floatingWeapon.transform
                : transform.Find("WeaponPivot/FloatingWeaponMount");
        }
        if (_weaponMount == null)
            return;

        for (int i = _weaponMount.childCount - 1; i >= 0; i--)
        {
            Transform child = _weaponMount.GetChild(i);
            if (child == null) continue;
            child.SetParent(null);
            Destroy(child.gameObject);
        }

        GameObject modelObj = Instantiate(weapon.weaponPrefab, _weaponMount, false);
        modelObj.name = weapon.weaponPrefab.name;

        Shooting[] strayShooters = modelObj.GetComponentsInChildren<Shooting>(true);
        for (int i = 0; i < strayShooters.Length; i++) Destroy(strayShooters[i]);
        Collider[] strayCols = modelObj.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < strayCols.Length; i++)
        {
            if (strayCols[i] != null)
            {
                strayCols[i].enabled = false;
                strayCols[i].isTrigger = true;
                Destroy(strayCols[i]);
            }
        }
        Rigidbody[] strayRbs = modelObj.GetComponentsInChildren<Rigidbody>(true);
        for (int i = 0; i < strayRbs.Length; i++) Destroy(strayRbs[i]);

        modelObj.transform.localPosition = weapon.localPositionOffset;
        modelObj.transform.localRotation = Quaternion.Euler(weapon.localRotationOffset);
        modelObj.transform.localScale = weapon.localScale;

        if (weapon.overrideMaterial != null)
        {
            MeshRenderer[] mrs = modelObj.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < mrs.Length; i++)
                mrs[i].sharedMaterial = weapon.overrideMaterial;
        }

        if (floatingWeapon != null)
        {
            floatingWeapon.RefreshMagazineReference(modelObj.transform);
            floatingWeapon.SetRecoilTuning(weapon.recoilKickBack, weapon.recoilKickUp);
            floatingWeapon.ResetRecoil();
        }

        _currentWeaponId = normalized;
    }

    private static string NormalizeRemoteWeaponKey(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string key = raw.Trim().ToLowerInvariant();
        switch (key)
        {
            case "pistol": return "fn_five_seven";
            case "smg":
            case "mp5": return "hk_mp5";
            case "rifle": return "ak47";
            case "sniper": return "barrett_m82a1";
            default: return key;
        }
    }

    private WeaponData ResolveRemoteWeaponData(string normalizedId)
    {
        if (_cachedInventory == null)
            _cachedInventory = FindFirstObjectByType<WeaponInventory>(FindObjectsInactive.Include);
        if (_cachedInventory == null || _cachedInventory.availableWeapons == null)
            return null;

        for (int i = 0; i < _cachedInventory.availableWeapons.Count; i++)
        {
            WeaponData w = _cachedInventory.availableWeapons[i];
            if (w == null) continue;
            string wid = string.IsNullOrWhiteSpace(w.weaponId) ? string.Empty : w.weaponId.Trim().ToLowerInvariant();
            if (string.Equals(wid, normalizedId, System.StringComparison.Ordinal))
                return w;
        }
        return null;
    }

    private void EnterDeadState(Vector3 hitDirection)
    {
        if (isDead) return;
        isDead = true;
        GameAudioManager.EnsureInstance().PlayDeathAt(transform.position, false);
        SetHitboxesEnabled(false);

        if (floatingWeapon != null)
            floatingWeapon.SetDeadState(true);

        if (visualController != null)
        {
            Vector3 dir = hitDirection.sqrMagnitude > 0.0001f ? hitDirection.normalized : -transform.forward;
            visualController.PlayDeathAnimation(dir);
        }
    }

    private void CacheReferences()
    {
        if (_allColliders == null || _allColliders.Length == 0)
            _allColliders = GetComponentsInChildren<Collider>(true);

        if (visualController == null)
            visualController = GetComponentInChildren<SweetPotatoVisualController>(true);

        if (floatingWeapon == null)
        {
            floatingWeapon = GetComponentInChildren<FloatingWeaponController>(true);
            if (floatingWeapon != null)
                floatingWeapon.isPlayerWeapon = false;
        }

        if (_armorVisual == null)
            _armorVisual = TacticalArmorVisual.EnsureAttached(transform);
    }

    private void SetHitboxesEnabled(bool enabledState)
    {
        if (_allColliders == null) return;
        for (int i = 0; i < _allColliders.Length; i++)
        {
            if (_allColliders[i] != null)
                _allColliders[i].enabled = enabledState;
        }
    }

    private void EnsureOverheadHud()
    {
        if (_hudRoot != null) return;

        Transform existing = transform.Find("OverheadHUD");
        if (existing != null)
        {
            _hudRoot = existing;
            _hudContainer = existing.gameObject;
            _nameText = existing.GetComponentInChildren<TextMeshProUGUI>(true);
            Transform fillTr = existing.Find("HpBg/HpFill");
            if (fillTr != null)
            {
                _hpFillImage = fillTr.GetComponent<Image>();
                if (_hpFillImage != null && _hpFillImage.sprite == null)
                    _hpFillImage.sprite = GetWhiteSprite();
            }
            Transform armorBgTr = existing.Find("ArmorBg");
            if (armorBgTr != null)
            {
                _armorBgObject = armorBgTr.gameObject;
                Transform armorFillTr = armorBgTr.Find("ArmorFill");
                if (armorFillTr != null)
                {
                    _armorFillImage = armorFillTr.GetComponent<Image>();
                    if (_armorFillImage != null && _armorFillImage.sprite == null)
                        _armorFillImage.sprite = GetWhiteSprite();
                }
            }
            return;
        }

        var canvasGo = new GameObject("OverheadHUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        canvasGo.transform.SetParent(transform, false);
        canvasGo.transform.localPosition = new Vector3(0f, hudLocalHeight, 0f);
        canvasGo.transform.localScale = Vector3.one * hudWorldScale;

        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 10;

        var rect = canvasGo.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(220f, 64f);

        _hudRoot = canvasGo.transform;
        _hudContainer = canvasGo;

        // Nameplate
        var nameGo = new GameObject("NameText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        nameGo.transform.SetParent(rect, false);
        var nameRect = nameGo.GetComponent<RectTransform>();
        nameRect.anchorMin = new Vector2(0f, 0.50f);
        nameRect.anchorMax = new Vector2(1f, 1f);
        nameRect.offsetMin = Vector2.zero;
        nameRect.offsetMax = Vector2.zero;

        _nameText = nameGo.GetComponent<TextMeshProUGUI>();
        _nameText.alignment = TextAlignmentOptions.Center;
        _nameText.fontSize = 24f;
        _nameText.fontStyle = FontStyles.Bold;
        _nameText.color = Color.white;
        _nameText.outlineWidth = 0.22f;               // [UI/UX FIX] viền tối cho dễ đọc trên nền sáng
        _nameText.outlineColor = new Color32(18, 11, 7, 230);
        _nameText.textWrappingMode = TextWrappingModes.NoWrap;
        _nameText.raycastTarget = false;

        // Armor Bar Background (sits directly above HP Bar)
        _armorBgObject = new GameObject("ArmorBg", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        _armorBgObject.transform.SetParent(rect, false);
        var armorBgRect = _armorBgObject.GetComponent<RectTransform>();
        armorBgRect.anchorMin = new Vector2(0.08f, 0.36f);
        armorBgRect.anchorMax = new Vector2(0.92f, 0.49f);
        armorBgRect.offsetMin = Vector2.zero;
        armorBgRect.offsetMax = Vector2.zero;
        var armorBgImg = _armorBgObject.GetComponent<Image>();
        armorBgImg.color = new Color(0.08f, 0.08f, 0.12f, 0.85f);
        armorBgImg.raycastTarget = false;

        var armorFillGo = new GameObject("ArmorFill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        armorFillGo.transform.SetParent(armorBgRect, false);
        var armorFillRect = armorFillGo.GetComponent<RectTransform>();
        armorFillRect.anchorMin = Vector2.zero;
        armorFillRect.anchorMax = Vector2.one;
        armorFillRect.offsetMin = new Vector2(1.5f, 1.5f);
        armorFillRect.offsetMax = new Vector2(-1.5f, -1.5f);
        _armorFillImage = armorFillGo.GetComponent<Image>();
        _armorFillImage.sprite = GetWhiteSprite();
        _armorFillImage.color = new Color(0.220f, 0.741f, 0.973f, 1f);
        _armorFillImage.type = Image.Type.Filled;
        _armorFillImage.fillMethod = Image.FillMethod.Horizontal;
        _armorFillImage.fillOrigin = (int)Image.OriginHorizontal.Left;
        _armorFillImage.fillAmount = 0f;
        _armorFillImage.raycastTarget = false;

        // HP Bar Background
        var bgGo = new GameObject("HpBg", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        bgGo.transform.SetParent(rect, false);
        var bgRect = bgGo.GetComponent<RectTransform>();
        bgRect.anchorMin = new Vector2(0.08f, 0.08f);
        bgRect.anchorMax = new Vector2(0.92f, 0.33f);
        bgRect.offsetMin = Vector2.zero;
        bgRect.offsetMax = Vector2.zero;
        var bgImg = bgGo.GetComponent<Image>();
        bgImg.color = new Color(0.08f, 0.08f, 0.10f, 0.85f);
        bgImg.raycastTarget = false;

        // HP Bar Fill
        var fillGo = new GameObject("HpFill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        fillGo.transform.SetParent(bgRect, false);
        var fillRect = fillGo.GetComponent<RectTransform>();
        fillRect.anchorMin = Vector2.zero;
        fillRect.anchorMax = Vector2.one;
        fillRect.offsetMin = new Vector2(2f, 2f);
        fillRect.offsetMax = new Vector2(-2f, -2f);
        _hpFillImage = fillGo.GetComponent<Image>();
        _hpFillImage.sprite = GetWhiteSprite();
        _hpFillImage.color = new Color(0.92f, 0.28f, 0.25f, 1f);
        _hpFillImage.type = Image.Type.Filled;
        _hpFillImage.fillMethod = Image.FillMethod.Horizontal;
        _hpFillImage.fillOrigin = (int)Image.OriginHorizontal.Left;
        _hpFillImage.fillAmount = 1f;
        _hpFillImage.raycastTarget = false;
    }

    private void RefreshOverheadHud()
    {
        if (_hudContainer != null)
            _hudContainer.SetActive(!isDead);

        var bridge = GameClient.Networking.MatchGameplayBridge.ActiveInstance;
        bool isTeamMode = bridge != null && bridge.IsTeamMode;
        bool isTeammate = isTeamMode && bridge.IsTeammate(userId, team);

        if (_nameText != null)
        {
            if (isTeamMode && !string.IsNullOrEmpty(team) && !string.Equals(team, "Solo", System.StringComparison.OrdinalIgnoreCase))
            {
                string tag = isTeammate ? "ĐỒNG ĐỘI" : UITheme.TeamDisplayName(team);
                _nameText.text = string.IsNullOrEmpty(tag) ? username : $"[{tag}] {username}";
            }
            else
            {
                _nameText.text = username;
            }

            if (isTeammate)
                _nameText.color = UITheme.TeamGreenCanal;
            else if (string.Equals(team, "Blue", System.StringComparison.OrdinalIgnoreCase))
                _nameText.color = new Color(0.45f, 0.78f, 1f, 1f);
            else if (string.Equals(team, "Red", System.StringComparison.OrdinalIgnoreCase))
                _nameText.color = new Color(1f, 0.52f, 0.48f, 1f);
            else
                _nameText.color = Color.white;
        }

        if (_armorBgObject != null)
            _armorBgObject.SetActive(currentArmor > 0);

        if (_armorFillImage != null)
        {
            float armorRatio = maxArmor > 0 ? Mathf.Clamp01((float)currentArmor / maxArmor) : 0f;
            _armorFillImage.fillAmount = armorRatio;
            _armorFillImage.rectTransform.anchorMax = new Vector2(armorRatio, 1f);
        }

        if (_hpFillImage != null)
        {
            _hpFillImage.color = isTeammate
                ? UITheme.TeamGreenCanal
                : new Color(0.92f, 0.28f, 0.25f, 1f);
            float ratio = maxHp > 0 ? Mathf.Clamp01((float)currentHp / maxHp) : 0f;
            _hpFillImage.fillAmount = ratio;
            _hpFillImage.rectTransform.anchorMax = new Vector2(ratio, 1f);
        }
    }

    private static Sprite GetWhiteSprite()
    {
        if (_whiteSprite == null)
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            _whiteSprite = Sprite.Create(tex, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f));
        }
        return _whiteSprite;
    }
}
