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
}
