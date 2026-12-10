using UnityEngine;

/// <summary>
/// Thư viện lưu trữ toàn bộ AudioClip SFX dùng chung xuyên suốt các Scene (nạp qua Resources/GameAudioLibrary).
/// </summary>
[CreateAssetMenu(fileName = "GameAudioLibrary", menuName = "Isometric/Game Audio Library")]
public class GameAudioLibrary : ScriptableObject
{
    [Header("Weapon Fire SFX")]
    public AudioClip ak47FireClip;
    public AudioClip m16a1FireClip;
    public AudioClip mp5FireClip;
    public AudioClip pistolFireClip;
    public AudioClip shotgunFireClip;
    public AudioClip sniperFireClip;
    public AudioClip sniperAltFireClip;

    [Header("Weapon Reload SFX")]
    public AudioClip rifleSmgReloadClip;
    public AudioClip pistolReloadClip;
    public AudioClip shotgunReloadClip;
    public AudioClip sniperReloadClip;

    [Header("Character & UI SFX")]
    public AudioClip deathClip;
    public AudioClip runClip;
    public AudioClip uiClickClip;
    public AudioClip uiHoverClip;

    [Header("Matchmaking SFX")]
    public AudioClip matchmakingStartClip;
    public AudioClip matchmakingCancelClip;
    public AudioClip matchFoundClip;

    public AudioClip GetWeaponFireClip(string weaponIdOrServerKey)
    {
        if (string.IsNullOrWhiteSpace(weaponIdOrServerKey))
            return ak47FireClip;

        string key = weaponIdOrServerKey.Trim().ToLowerInvariant();
        switch (key)
        {
            case "ak47":
            case "rifle":
                return ak47FireClip != null ? ak47FireClip : m16a1FireClip;
            case "m16a1":
                return m16a1FireClip != null ? m16a1FireClip : ak47FireClip;
            case "hk_mp5":
            case "mp5":
            case "smg":
                return mp5FireClip != null ? mp5FireClip : ak47FireClip;
            case "fn_five_seven":
            case "pistol":
                return pistolFireClip;
            case "shotgun":
                return shotgunFireClip;
            case "barrett_m82a1":
            case "sniper":
                return sniperFireClip != null ? sniperFireClip : sniperAltFireClip;
            default:
                if (key.Contains("mp5") || key.Contains("smg")) return mp5FireClip != null ? mp5FireClip : ak47FireClip;
                if (key.Contains("m16")) return m16a1FireClip != null ? m16a1FireClip : ak47FireClip;
                if (key.Contains("shotgun")) return shotgunFireClip;
                if (key.Contains("barrett") || key.Contains("sniper")) return sniperFireClip != null ? sniperFireClip : sniperAltFireClip;
                if (key.Contains("five") || key.Contains("pistol")) return pistolFireClip;
                return ak47FireClip;
        }
    }

    public AudioClip GetWeaponReloadClip(string weaponIdOrServerKey)
    {
        if (string.IsNullOrWhiteSpace(weaponIdOrServerKey))
            return rifleSmgReloadClip;

        string key = weaponIdOrServerKey.Trim().ToLowerInvariant();
        switch (key)
        {
            case "fn_five_seven":
            case "pistol":
                return pistolReloadClip != null ? pistolReloadClip : rifleSmgReloadClip;
            case "shotgun":
                return shotgunReloadClip != null ? shotgunReloadClip : rifleSmgReloadClip;
            case "barrett_m82a1":
            case "sniper":
                return sniperReloadClip != null ? sniperReloadClip : rifleSmgReloadClip;
            default:
                if (key.Contains("five") || key.Contains("pistol")) return pistolReloadClip != null ? pistolReloadClip : rifleSmgReloadClip;
                if (key.Contains("shotgun")) return shotgunReloadClip != null ? shotgunReloadClip : rifleSmgReloadClip;
                if (key.Contains("barrett") || key.Contains("sniper")) return sniperReloadClip != null ? sniperReloadClip : rifleSmgReloadClip;
                return rifleSmgReloadClip;
        }
    }
}
