using UnityEngine;

public enum WeaponCategory
{
    Pistols,
    SMGs,
    Rifles,
    Heavy
}

/// <summary>
/// ScriptableObject defining combat stats, projectile speed, recoil feel,
/// and +Z alignment offsets for each weapon in the Buy Menu and Armory.
/// </summary>
[CreateAssetMenu(fileName = "WeaponData", menuName = "Isometric/Weapon Data")]
public class WeaponData : ScriptableObject
{
    [Header("Identity & Shop")]
    public string weaponId = "ak47";
    public string weaponName = "AK-47";
    public string subtitle = "High Damage • Heavy Recoil";
    public WeaponCategory category = WeaponCategory.Rifles;
    public int price = 2700;

    [Header("Visual Model")]
    public GameObject weaponPrefab;
    public Material overrideMaterial;

    [Header("Combat & Damage")]
    public int damage = 38;
    public float headshotMultiplier = 2.5f;

    [Header("Spread & Accuracy")]
    public float baseSpread = 0.45f;
    public float maxSpread = 6.2f;
    public float spreadIncreasePerShot = 0.48f;
    public float spreadDecreaseRate = 8.5f;

    [Header("Fire Rate & Ammo")]
    public float timeBetweenBullets = 0.115f;
    public bool isAutomatic = true;
    public int bulletsPerShot = 1;
    public int magazineSize = 30;
    public int maxReserveAmmo = 90;
    public float reloadTime = 2.0f;

    [Header("Floating Recoil & Ballistics")]
    public float recoilKickBack = -0.14f;
    public float recoilKickUp = -9.0f;
    [Tooltip("Projectile speed (always high: 160 - 260+ units/s)")]
    public float bulletSpeed = 210f;

    [Header("+Z Orientation & Muzzle Alignment")]
    public Vector3 localPositionOffset = new Vector3(0f, -0.02f, 0f);
    public Vector3 localRotationOffset = new Vector3(0f, -90f, 0f);
    public Vector3 localScale = Vector3.one;
    public Vector3 muzzleLocalOffset = new Vector3(0f, 0.07f, 0.65f);
    public bool autoComputeMuzzleFromBounds = true;

    [Header("Audio")]
    public AudioClip fireClip;
    public AudioClip reloadClip;
    [Range(0f, 1.5f)] public float fireVolume = 0.85f;
    [Range(0f, 1.5f)] public float reloadVolume = 0.8f;

    [Header("Centered Aim Zoom (ADS)")]
    public float aimFov = 42f;
    [Range(0.50f, 0.95f)] public float aimDistanceMultiplier = 0.70f;
    public float aimVerticalOffsetAdd = 0.35f;
    [Range(0.20f, 1.0f)] public float aimSensitivityMultiplier = 0.70f;
    [Range(0.35f, 1.0f)] public float aimMoveSpeedMultiplier = 0.65f;

    [Header("Movement & Sprint Instability")]
    public float baseSpreadAngle = 0.45f;
    [Range(0.02f, 1.0f)] public float aimSpreadMultiplier = 0.25f;
    public float walkSpreadAdd = 0.80f;
    public float sprintSpreadAdd = 2.80f;
    public float airSpreadAdd = 4.20f;
    public float recoilSpreadPerShot = 0.48f;
    public float maxSpreadAngle = 7.5f;
    public float spreadRecoverySpeed = 9.0f;
    [Range(0.2f, 2.5f)] public float sprintSwayMultiplier = 1.0f;
}
