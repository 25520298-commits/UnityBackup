using System;
using System.Collections;
using System.Collections.Generic;
using GameClient.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class Shooting : MonoBehaviour
{
    private Camera mainCam;
    private GameManager gameManager;

    [Header("References")]
    public Transform weaponPivot;
    public Transform bulletTransform;
    public GameObject bullet;
    public Bullet _bullet;

    [Header("Weapon Data & Floating Weapon")]
    public WeaponData currentWeaponData;
    public FloatingWeaponController floatingWeapon;
    public LayerMask aimLayerMask = ~0;
    public float minAimConvergenceDistance = 2.0f;

    [Header("Muzzle Flash")]
    public ParticleSystem muzzleFlash;
    public float flashDuration = 0.05f;

    [Header("Weapon Aim Settings")]
    public float maxAimDistance = 1000f;
    public float weaponRotateSpeed = 15f;

    [Header("UI Crosshair Settings")]
    public RectTransform crosshairUI;
    public float baseCrosshairSize = 40f;
    public float crosshairPixelPerDegree = 5f;
    public float crosshairExpandSpeed = 15f;
    public float crosshairShrinkSpeed = 8f;
    private float currentCrosshairSize;

    [Header("Ammo & Magazine Settings")]
    public int magazineSize = 30;
    public int currentAmmo;
    public int maxReserveAmmo = 100;
    public int currentReserveAmmo;
    public float reloadTime = 2f;
    public bool isReloading = false;

    [Header("UI Ammo Settings")]
    public TextMeshProUGUI ammoText;
    public TextMeshProUGUI weaponNameText;
    public Image ammoIcon;
    public CanvasGroup ammoCanvasGroup;

    [Header("Firing & Ballistics")]
    public bool canFire = true;
    public bool isAutomatic = true;
    public int bulletDamage = 38;
    public float headshotMultiplier = 2.5f;
    public float bulletSpeed = 210f;
    [Range(1f, 2.5f)] public float bulletSpeedMultiplier = 1.45f;
    private float timer;
    public float timeBetweenBullets = 0.12f;
    public int bulletsPerShot = 1;
    public float delayBetweenBullets = 0f;

    [Header("Spread (Độ tản đạn)")]
    public float baseSpread = 0.35f;
    public float maxSpread = 4.5f;
    public float spreadIncreasePerShot = 0.55f;
    public float spreadDecreaseRate = 8.5f;

    private float _nextFireTime;
    private float currentSpread = 0f;
    private int bulletsFiredInBurst = 0;
    private float burstTimer = 0f;
    private bool isBursting = false;
    private Coroutine _reloadCoroutine;
    private TrainingManager _trainingManager;
    private GetHit _playerGetHit;
    private ThirdPersonAimZoom _aimZoom;
    private DynamicCrosshairController _dynamicCrosshair;
    private bool _waitForMouseRelease;
    private Quaternion _smoothedAimWorldRot = Quaternion.identity;
    private AudioSource _reloadAudioSource;
    private int _shotSequence;

    public float CurrentSpread => _aimZoom != null ? _aimZoom.CurrentSpreadAngle : currentSpread;
    public bool IsPlayerDead => _playerGetHit != null && _playerGetHit.IsDead;
    public Vector3 LastAimTargetPoint { get; private set; }
    public Vector3 LastAimRayOrigin { get; private set; }
    public Vector3 LastMuzzleWorldPos { get; private set; }
    public float LastAimDistance { get; private set; }

    public static event Action OnShotFired;

    void Start()
    {
        mainCam = Camera.main;
        gameManager = FindFirstObjectByType<GameManager>();
        _trainingManager = FindFirstObjectByType<TrainingManager>();
        _playerGetHit = transform.root.GetComponent<GetHit>();
        _aimZoom = transform.root.GetComponent<ThirdPersonAimZoom>();
        if (_aimZoom == null)
            _aimZoom = transform.root.gameObject.AddComponent<ThirdPersonAimZoom>();

        if (floatingWeapon == null)
            floatingWeapon = GetComponent<FloatingWeaponController>();
        _smoothedAimWorldRot = weaponPivot != null ? weaponPivot.rotation : transform.rotation;

        if (currentWeaponData != null)
        {
            ApplyWeaponStatsOnly(currentWeaponData);
        }
        else
        {
            currentSpread = baseSpread;
            currentAmmo = magazineSize;
            currentReserveAmmo = maxReserveAmmo;
            if (_bullet != null) bulletDamage = _bullet.damage;
        }

        canFire = true;
        _nextFireTime = 0f;
        EnsureReloadAudioSource();
        if (GameSettingsManager.EnsureInstance() != null)
            GameSettingsManager.Instance.OnSettingsChanged += HandleSettingsChanged;
        UpdateAmmoUI();

        if (crosshairUI != null)
        {
            crosshairUI.anchorMin = new Vector2(0.5f, 0.5f);
            crosshairUI.anchorMax = new Vector2(0.5f, 0.5f);
            crosshairUI.pivot = new Vector2(0.5f, 0.5f);
            crosshairUI.anchoredPosition = Vector2.zero;
            currentCrosshairSize = baseCrosshairSize;
            crosshairUI.sizeDelta = new Vector2(currentCrosshairSize, currentCrosshairSize);

            _dynamicCrosshair = crosshairUI.GetComponent<DynamicCrosshairController>();
            if (_dynamicCrosshair == null)
                _dynamicCrosshair = crosshairUI.gameObject.AddComponent<DynamicCrosshairController>();
            _dynamicCrosshair.Initialize(this, _aimZoom);
        }
    }

    void OnDisable()
    {
        CancelReload();
    }

    void OnDestroy()
    {
        if (GameSettingsManager.Instance != null)
            GameSettingsManager.Instance.OnSettingsChanged -= HandleSettingsChanged;
    }

    private void EnsureReloadAudioSource()
    {
        if (_reloadAudioSource != null) return;
        _reloadAudioSource = gameObject.AddComponent<AudioSource>();
        _reloadAudioSource.playOnAwake = false;
        _reloadAudioSource.loop = false;
        _reloadAudioSource.spatialBlend = 0f;
        UpdateReloadAudioVolume();
    }

    private void HandleSettingsChanged()
    {
        UpdateReloadAudioVolume();
    }

    private void UpdateReloadAudioVolume()
    {
        if (_reloadAudioSource == null) return;
        float baseVol = currentWeaponData != null ? currentWeaponData.reloadVolume : 0.8f;
        _reloadAudioSource.volume = Mathf.Clamp01(baseVol * GameAudioManager.EnsureInstance().CurrentSfxVolume);
    }

    public void SuppressFireUntilMouseRelease()
    {
        _waitForMouseRelease = true;
    }

    private bool IsGameplayInputBlocked()
    {
        if (KeyBindManager.IsListeningForKey || KeyBindManager.WasCancelledThisFrame) return true;
        if (InMatchChatController.IsChatOpen || InMatchChatController.WasClosedThisFrame) return true;
        if (BuyMenuController.IsBuyMenuOpen || BuyMenuController.WasClosedThisFrame) return true;
        if (gameManager != null && gameManager.IsGameplayPaused) return true;
        if (_trainingManager != null && _trainingManager.IsPlacingModeActive) return true;
        if (TrainingManager.WasEndedThisFrame) return true;
        if (IsPlayerDead) return true;
        return false;
    }

    void Update()
    {
        if (_waitForMouseRelease && !KeyBindManager.GetKey(GameAction.Fire))
            _waitForMouseRelease = false;

        HandleFiring();
        HandleBurst();
        HandleCooldown();
        HandleSpreadRecovery();
        HandleCrosshairAnimation();

        if (!IsGameplayInputBlocked() && KeyBindManager.GetKeyDown(GameAction.Reload) && !isReloading && currentAmmo < magazineSize && currentReserveAmmo > 0)
        {
            StartReload();
        }
    }

    void LateUpdate()
    {
        RotateWeaponPivot();
    }

    void RotateWeaponPivot()
    {
        if (mainCam == null) mainCam = Camera.main;
        if (weaponPivot == null || mainCam == null) return;
        if (IsGameplayInputBlocked()) return;

        Quaternion cameraRotation = mainCam.transform.rotation;
        float t = 1f - Mathf.Exp(-weaponRotateSpeed * Time.deltaTime);
        _smoothedAimWorldRot = Quaternion.Slerp(_smoothedAimWorldRot, cameraRotation, t);

        if (floatingWeapon != null && floatingWeapon.weaponVisual == weaponPivot)
            floatingWeapon.SetExternalAimWorldRotation(_smoothedAimWorldRot);
        else
            weaponPivot.rotation = _smoothedAimWorldRot;
    }

    void HandleFiring()
    {
        if (IsGameplayInputBlocked() || isReloading || _waitForMouseRelease) return;
        if (Cursor.lockState != CursorLockMode.Locked && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            return;

        bool triggerHeld = isAutomatic ? KeyBindManager.GetKey(GameAction.Fire) : KeyBindManager.GetKeyDown(GameAction.Fire);
        if (triggerHeld && canFire && !isBursting && Time.time >= _nextFireTime)
        {
            if (currentAmmo <= 0)
            {
                if (currentReserveAmmo > 0)
                    StartReload();
                return;
            }

            float interval = Mathf.Max(0.05f, timeBetweenBullets);
            _nextFireTime = Time.time + interval;
            timer = interval;
            currentAmmo--;
            UpdateAmmoUI();

            StartBurst();
        }
    }

    void HandleCooldown()
    {
        timer = Mathf.Max(0f, _nextFireTime - Time.time);
    }

    void HandleSpreadRecovery()
    {
        if (!KeyBindManager.GetKey(GameAction.Fire) || !isAutomatic || isReloading)
            currentSpread = Mathf.MoveTowards(currentSpread, baseSpread, spreadDecreaseRate * Time.deltaTime);
    }

    void StartBurst()
    {
        if (bulletsPerShot <= 1) { FireSingleShot(1); return; }
        if (delayBetweenBullets <= 0f) { FireSingleShot(bulletsPerShot); return; }

        isBursting = true;
        bulletsFiredInBurst = 0;
        burstTimer = 0f;
        FireSingleShot(1);
        bulletsFiredInBurst++;
    }

    void HandleBurst()
    {
        if (!isBursting) return;
        if (IsGameplayInputBlocked())
        {
            isBursting = false;
            bulletsFiredInBurst = 0;
            burstTimer = 0f;
            return;
        }
        if (delayBetweenBullets <= 0f)
        {
            int remaining = Mathf.Max(0, bulletsPerShot - bulletsFiredInBurst);
            if (remaining > 0) FireSingleShot(remaining);
            bulletsFiredInBurst = bulletsPerShot;
            isBursting = false;
            return;
        }
        burstTimer += Time.deltaTime;
        if (burstTimer >= delayBetweenBullets)
        {
            burstTimer = 0f;
            FireSingleShot(1);
            bulletsFiredInBurst++;
            if (bulletsFiredInBurst >= bulletsPerShot) isBursting = false;
        }
    }

    void FireBullet()
    {
        FireSingleShot(1);
    }

    void FireSingleShot(int pelletCount)
    {
        if (bulletTransform == null || bullet == null) return;
        if (mainCam == null) mainCam = Camera.main;

        if (muzzleFlash != null)
        {
            muzzleFlash.Play();
            StartCoroutine(StopMuzzleFlash());
        }

        Vector3 targetPoint;
        Vector3 baseDirection;
        if (TryComputeCurrentAimPoint(out Ray camRay, out targetPoint, out float aimDist))
        {
            LastAimRayOrigin = camRay.origin;
            LastAimTargetPoint = targetPoint;
            LastMuzzleWorldPos = bulletTransform.position;
            LastAimDistance = aimDist;

            baseDirection = (targetPoint - bulletTransform.position).normalized;
            if (baseDirection.sqrMagnitude < 0.0001f || Vector3.Dot(baseDirection, camRay.direction) < 0.25f)
                baseDirection = camRay.direction;
        }
        else
        {
            baseDirection = bulletTransform.forward;
            targetPoint = bulletTransform.position + baseDirection * maxAimDistance;
            LastAimRayOrigin = bulletTransform.position;
            LastAimTargetPoint = targetPoint;
            LastMuzzleWorldPos = bulletTransform.position;
            LastAimDistance = maxAimDistance;
        }

        int finalDamage = currentWeaponData != null ? bulletDamage : (_bullet != null ? _bullet.damage : bulletDamage);
        float finalSpeed = Mathf.Max(230f, bulletSpeed * Mathf.Max(1f, bulletSpeedMultiplier));
        Quaternion baseLookRot = Quaternion.LookRotation(baseDirection);
        int count = Mathf.Max(1, pelletCount);
        string serverWeaponId = GetServerWeaponId();
        HashSet<string> volleyReportedTargets = new HashSet<string>();

        float activeSpread = _aimZoom != null ? _aimZoom.CurrentSpreadAngle : currentSpread;
        Vector3[] fireDirections = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            Vector2 coneSample = UnityEngine.Random.insideUnitCircle * activeSpread;
            Quaternion aimRot = baseLookRot * Quaternion.Euler(coneSample.y, coneSample.x, 0f);
            fireDirections[i] = aimRot * Vector3.forward;
        }
        Vector3 networkFireDir = fireDirections[0];
        int shotSeq = ++_shotSequence;

        if (NakamaMatchSync.ActiveInstance != null && NakamaMatchSync.ActiveInstance.IsInMatch)
        {
            _ = NakamaMatchSync.ActiveInstance.SendShootAsync(bulletTransform.position, networkFireDir, serverWeaponId, shotSeq);
        }

        for (int i = 0; i < count; i++)
        {
            Quaternion bulletRotation = Quaternion.LookRotation(fireDirections[i]);
            GameObject newBullet = Instantiate(bullet, bulletTransform.position, bulletRotation);

            Bullet bComp = newBullet.GetComponent<Bullet>();
            if (bComp != null)
            {
                bComp.ownerRoot = transform.root;
                bComp.damage = finalDamage;
                bComp.headshotMultiplier = headshotMultiplier;
                bComp.speed = finalSpeed;
                bComp.serverWeaponId = serverWeaponId;
                bComp.isVisualOnly = false;
                bComp.volleyReportedTargets = volleyReportedTargets;
                bComp.shotSeq = shotSeq;
            }
        }

        AudioClip fireClip = (currentWeaponData != null && currentWeaponData.fireClip != null)
            ? currentWeaponData.fireClip
            : GameAudioManager.EnsureInstance().GetWeaponFireClip(serverWeaponId);
        float fireVol = currentWeaponData != null ? currentWeaponData.fireVolume : 0.85f;
        if (fireClip != null)
            GameAudioManager.EnsureInstance().PlaySfx2D(fireClip, fireVol, 0.95f, 1.05f);

        if (floatingWeapon != null)
            floatingWeapon.TriggerRecoil();

        OnShotFired?.Invoke();
        currentSpread = Mathf.Min(currentSpread + spreadIncreasePerShot, maxSpread);
        if (_aimZoom != null)
        {
            float recoilAdd = currentWeaponData != null ? currentWeaponData.recoilSpreadPerShot : spreadIncreasePerShot;
            _aimZoom.AddRecoilSpread(recoilAdd);
        }
    }

    public string GetServerWeaponId()
    {
        if (currentWeaponData == null)
            return "rifle";

        string rawId = (currentWeaponData.weaponId ?? string.Empty).Trim().ToLowerInvariant();
        switch (rawId)
        {
            case "ak47":
            case "m16a1":
            case "rifle":
                return "rifle";
            case "fn_five_seven":
            case "pistol":
                return "pistol";
            case "hk_mp5":
            case "mp5":
            case "smg":
                return "smg";
            case "shotgun":
                return "shotgun";
            case "barrett_m82a1":
            case "sniper":
                return "sniper";
        }

        string rawName = (currentWeaponData.weaponName ?? string.Empty).ToLowerInvariant();
        if (rawName.Contains("mp5") || rawName.Contains("smg")) return "smg";
        if (rawName.Contains("shotgun")) return "shotgun";
        if (rawName.Contains("barrett") || rawName.Contains("sniper")) return "sniper";
        if (rawName.Contains("five") || rawName.Contains("pistol")) return "pistol";
        return "rifle";
    }

    public bool TryComputeCurrentAimPoint(out Ray camRay, out Vector3 targetPoint, out float aimDistance)
    {
        if (mainCam == null) mainCam = Camera.main;
        if (mainCam == null)
        {
            Vector3 origin = bulletTransform != null ? bulletTransform.position : transform.position;
            Vector3 dir = bulletTransform != null ? bulletTransform.forward : transform.forward;
            camRay = new Ray(origin, dir);
            targetPoint = origin + dir * maxAimDistance;
            aimDistance = maxAimDistance;
            return false;
        }

        camRay = mainCam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        targetPoint = ResolveAimPoint(camRay);
        aimDistance = Vector3.Distance(camRay.origin, targetPoint);
        return true;
    }

    public void EquipWeapon(WeaponData weapon)
    {
        if (weapon == null) return;

        CancelReload();

        GameObject modelObj = null;
        if (weapon.weaponPrefab != null)
        {
            // Detach and destroy old gun model(s) while preserving Muzzle & MuzzleFlash
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform child = transform.GetChild(i);
                bool keep = (bulletTransform != null && (child == bulletTransform || bulletTransform.IsChildOf(child))) ||
                            (muzzleFlash != null && (child == muzzleFlash.transform || muzzleFlash.transform.IsChildOf(child)));
                if (!keep)
                {
                    child.SetParent(null);
                    Destroy(child.gameObject);
                }
            }

            modelObj = Instantiate(weapon.weaponPrefab, transform, false);
            modelObj.name = weapon.weaponPrefab.name;

            // Strip any stray gameplay/physics components inside imported model prefabs (e.g. Shotgun.prefab)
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

            if (bulletTransform != null)
            {
                Vector3 muzzlePos = weapon.autoComputeMuzzleFromBounds
                    ? ComputeBarrelTipLocalPos(transform, modelObj.transform)
                    : weapon.muzzleLocalOffset;
                bulletTransform.localPosition = muzzlePos;
                bulletTransform.localRotation = Quaternion.identity;
            }
        }

        if (muzzleFlash != null)
        {
            muzzleFlash.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (bulletTransform != null && !muzzleFlash.transform.IsChildOf(bulletTransform))
                muzzleFlash.transform.SetParent(bulletTransform, false);
            muzzleFlash.transform.localPosition = Vector3.zero;
            muzzleFlash.transform.localRotation = Quaternion.identity;
        }

        if (floatingWeapon == null)
            floatingWeapon = GetComponent<FloatingWeaponController>();
        if (floatingWeapon != null)
        {
            floatingWeapon.RefreshMagazineReference(modelObj != null ? modelObj.transform : null);
            floatingWeapon.SetRecoilTuning(weapon.recoilKickBack, weapon.recoilKickUp);
            floatingWeapon.ResetRecoil();
        }

        ApplyWeaponStatsOnly(weapon);
        if (_aimZoom != null)
            _aimZoom.ResetInstability();

        canFire = !IsGameplayInputBlocked();
        isBursting = false;
        _nextFireTime = Mathf.Max(_nextFireTime, Time.time + 0.12f);
        timer = 0f;
        UpdateAmmoUI();
    }

    public void RefillAmmoOnly()
    {
        CancelReload();
        currentAmmo = magazineSize;
        currentReserveAmmo = maxReserveAmmo;
        UpdateAmmoUI();
    }

    private void ApplyWeaponStatsOnly(WeaponData weapon)
    {
        currentWeaponData = weapon;
        bulletDamage = weapon.damage;
        headshotMultiplier = weapon.headshotMultiplier;
        bulletSpeed = Mathf.Max(160f, weapon.bulletSpeed);

        baseSpread = weapon.baseSpread;
        maxSpread = weapon.maxSpread;
        spreadIncreasePerShot = weapon.spreadIncreasePerShot;
        spreadDecreaseRate = weapon.spreadDecreaseRate;

        timeBetweenBullets = Mathf.Max(0.05f, weapon.timeBetweenBullets);
        isAutomatic = weapon.isAutomatic;
        bulletsPerShot = Mathf.Max(1, weapon.bulletsPerShot);
        magazineSize = Mathf.Max(1, weapon.magazineSize);
        maxReserveAmmo = Mathf.Max(0, weapon.maxReserveAmmo);
        reloadTime = Mathf.Max(0.2f, weapon.reloadTime);

        currentAmmo = magazineSize;
        currentReserveAmmo = maxReserveAmmo;
        currentSpread = baseSpread;
    }

    private static Vector3 ComputeBarrelTipLocalPos(Transform gunRoot, Transform modelRoot)
    {
        MeshFilter[] filters = modelRoot.GetComponentsInChildren<MeshFilter>(true);
        if (filters == null || filters.Length == 0)
            return new Vector3(0f, 0.07f, 0.65f);

        float maxZ = float.MinValue;
        float minY = float.MaxValue;
        float maxY = float.MinValue;
        float sumX = 0f;
        int count = 0;

        for (int i = 0; i < filters.Length; i++)
        {
            Mesh m = filters[i].sharedMesh;
            if (m == null) continue;
            Bounds b = m.bounds;
            Vector3 c = b.center;
            Vector3 e = b.extents;

            for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                Vector3 localPt = c + new Vector3(e.x * sx, e.y * sy, e.z * sz);
                Vector3 worldPt = filters[i].transform.TransformPoint(localPt);
                Vector3 gunPt = gunRoot.InverseTransformPoint(worldPt);

                if (gunPt.z > maxZ) maxZ = gunPt.z;
                if (gunPt.y < minY) minY = gunPt.y;
                if (gunPt.y > maxY) maxY = gunPt.y;
                sumX += gunPt.x;
                count++;
            }
        }

        if (count == 0)
            return new Vector3(0f, 0.07f, 0.65f);

        return new Vector3(sumX / count, Mathf.Lerp(minY, maxY, 0.68f), maxZ + 0.03f);
    }

    private Vector3 ResolveAimPoint(Ray ray)
    {
        RaycastHit[] hits = Physics.RaycastAll(ray, maxAimDistance, aimLayerMask, QueryTriggerInteraction.Collide);
        if (hits != null && hits.Length > 0)
        {
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            Transform playerRoot = transform.root;

            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit h = hits[i];
                Collider col = h.collider;
                if (col == null) continue;
                if (col.transform == playerRoot || col.transform.IsChildOf(playerRoot)) continue;
                if (col.CompareTag("Bullet") || col.CompareTag("EnemyBullet")) continue;
                int mapBoundary = LayerMask.NameToLayer("MapBoundary");
                if (mapBoundary >= 0 && col.gameObject.layer == mapBoundary) continue;

                EnemyController enemy = col.GetComponentInParent<EnemyController>();
                if (enemy != null && enemy.IsDead) continue;

                RemotePlayerIdentity remote = col.GetComponentInParent<RemotePlayerIdentity>();
                if (remote != null && remote.IsDead) continue;

                if (col.isTrigger && enemy == null && remote == null)
                    continue;

                Vector3 muzzlePos = bulletTransform != null ? bulletTransform.position : ray.origin;
                float forwardFromMuzzle = Vector3.Dot(h.point - muzzlePos, ray.direction);
                if (forwardFromMuzzle >= minAimConvergenceDistance)
                    return h.point;
            }
        }

        return ray.GetPoint(maxAimDistance);
    }

    private void StartReload()
    {
        if (isReloading || currentAmmo >= magazineSize || currentReserveAmmo <= 0)
            return;

        EnsureReloadAudioSource();
        AudioClip reloadClip = (currentWeaponData != null && currentWeaponData.reloadClip != null)
            ? currentWeaponData.reloadClip
            : GameAudioManager.EnsureInstance().GetWeaponReloadClip(GetServerWeaponId());
        if (_reloadAudioSource != null && reloadClip != null)
        {
            UpdateReloadAudioVolume();
            _reloadAudioSource.clip = reloadClip;
            _reloadAudioSource.Play();
        }

        _reloadCoroutine = StartCoroutine(Reload());
    }

    public void CancelReload()
    {
        if (_reloadCoroutine != null)
        {
            StopCoroutine(_reloadCoroutine);
            _reloadCoroutine = null;
        }

        if (_reloadAudioSource != null && _reloadAudioSource.isPlaying)
            _reloadAudioSource.Stop();

        isReloading = false;
        if (ammoCanvasGroup != null) ammoCanvasGroup.alpha = 1f;
        if (ammoIcon != null) ammoIcon.color = new Color(ammoIcon.color.r, ammoIcon.color.g, ammoIcon.color.b, 1f);
        if (floatingWeapon != null) floatingWeapon.SetReloadState(false, 0f);
        UpdateAmmoUI();
    }

    public void ResetWeaponState()
    {
        CancelReload();
        currentAmmo = magazineSize;
        currentReserveAmmo = maxReserveAmmo;
        currentSpread = baseSpread;
        canFire = true;
        isBursting = false;
        _nextFireTime = 0f;
        timer = 0f;
        if (floatingWeapon != null) floatingWeapon.SetDeadState(false);
        if (_aimZoom != null) _aimZoom.ResetInstability();
        UpdateAmmoUI();
    }

    IEnumerator Reload()
    {
        isReloading = true;
        if (ammoText != null) ammoText.text = "Reloading...";
        if (ammoIcon != null) ammoIcon.color = new Color(ammoIcon.color.r, ammoIcon.color.g, ammoIcon.color.b, 0.5f);

        float duration = Mathf.Max(0.1f, reloadTime);
        float elapsed = 0f;

        while (elapsed < duration)
        {
            if (IsGameplayInputBlocked())
            {
                CancelReload();
                yield break;
            }

            elapsed += Time.deltaTime;
            float progress = Mathf.Clamp01(elapsed / duration);

            if (ammoCanvasGroup != null)
            {
                float wave = Mathf.Sin(progress * Mathf.PI);
                ammoCanvasGroup.alpha = Mathf.Lerp(1f, 0.28f, wave);
            }

            if (floatingWeapon != null)
                floatingWeapon.SetReloadState(true, progress);

            yield return null;
        }

        if (ammoCanvasGroup != null) ammoCanvasGroup.alpha = 1f;
        if (ammoIcon != null) ammoIcon.color = new Color(ammoIcon.color.r, ammoIcon.color.g, ammoIcon.color.b, 1f);
        if (floatingWeapon != null) floatingWeapon.SetReloadState(false, 0f);

        int ammoNeeded = magazineSize - currentAmmo;
        if (currentReserveAmmo >= ammoNeeded)
        {
            currentAmmo += ammoNeeded;
            currentReserveAmmo -= ammoNeeded;
        }
        else
        {
            currentAmmo += currentReserveAmmo;
            currentReserveAmmo = 0;
        }

        isReloading = false;
        _reloadCoroutine = null;
        UpdateAmmoUI();
    }

    void UpdateAmmoUI()
    {
        if (ammoText != null)
        {
            ammoText.text = $"{currentAmmo} / {currentReserveAmmo}";
        }
        if (weaponNameText != null && currentWeaponData != null)
        {
            weaponNameText.text = currentWeaponData.weaponName.ToUpperInvariant();
        }
    }

    IEnumerator StopMuzzleFlash()
    {
        yield return new WaitForSeconds(flashDuration);
        if (muzzleFlash != null) muzzleFlash.Stop();
    }

    void HandleCrosshairAnimation()
    {
        if (crosshairUI == null || _dynamicCrosshair != null) return;
        float targetSize = baseCrosshairSize + (currentSpread * crosshairPixelPerDegree);
        float speed = (targetSize > currentCrosshairSize) ? crosshairExpandSpeed : crosshairShrinkSpeed;
        currentCrosshairSize = Mathf.Lerp(currentCrosshairSize, targetSize, Time.deltaTime * speed);
        crosshairUI.sizeDelta = new Vector2(currentCrosshairSize, currentCrosshairSize);
    }

    private void OnDrawGizmos()
    {
        if (bulletTransform == null) return;

        Gizmos.color = new Color(0.20f, 0.65f, 1.0f, 1f);
        Gizmos.DrawSphere(bulletTransform.position, 0.12f);
        Gizmos.DrawRay(bulletTransform.position, bulletTransform.forward * 3.0f);
    }
}
