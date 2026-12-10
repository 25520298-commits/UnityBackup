#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Editor tool cấu hình AudioImporter cho toàn bộ file âm thanh trong Assets/Sound_Effect_Unity/,
/// gán fireClip + reloadClip cho 6 WeaponData, tạo Assets/Resources/GameAudioLibrary.asset và chạy audit.
/// </summary>
public static class SetupGameAudioTool
{
    private const string SoundDir = "Assets/Sound_Effect_Unity";
    private const string WeaponsDir = "Assets/ScriptableObjects/Weapons";
    private const string ResourcesDir = "Assets/Resources";
    private const string AudioLibraryPath = ResourcesDir + "/GameAudioLibrary.asset";

    private static readonly string[] DecompressOnLoadFiles =
    {
        "ak-47-firing.mp3",
        "m16a1-shot.mp3",
        "gunshot_mp5_shot.mp3",
        "fn-five-seven-shot.mp3",
        "shotgun.mp3",
        "BarrettM82A1.mp3",
        "sniper_firing_sound.mp3",
        "death-sound.mp3",
        "click-sound.mp3"
    };

    private static readonly string[] CompressedInMemoryFiles =
    {
        "run.mp3",
        "pistal-reload.mp3",
        "shotgun-reload-sfx.mp3",
        "smg-and-ar-reload.mp3",
        "sniper-reload.mp3"
    };

    [MenuItem("Tools/Audio/Setup All Sound Effects", priority = 10)]
    public static void SetupAllSoundEffects()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        // 1. Cấu hình AudioImporter cho 13+ file SFX
        int configuredCount = 0;
        for (int i = 0; i < DecompressOnLoadFiles.Length; i++)
        {
            if (ConfigureAudioImporter(SoundDir + "/" + DecompressOnLoadFiles[i], AudioClipLoadType.DecompressOnLoad, 0.75f))
                configuredCount++;
        }

        for (int i = 0; i < CompressedInMemoryFiles.Length; i++)
        {
            if (ConfigureAudioImporter(SoundDir + "/" + CompressedInMemoryFiles[i], AudioClipLoadType.CompressedInMemory, 0.70f))
                configuredCount++;
        }

        // 2. Nạp AudioClips
        AudioClip akFire = LoadClip("ak-47-firing.mp3");
        AudioClip m16Fire = LoadClip("m16a1-shot.mp3");
        AudioClip mp5Fire = LoadClip("gunshot_mp5_shot.mp3");
        AudioClip pistolFire = LoadClip("fn-five-seven-shot.mp3");
        AudioClip shotgunFire = LoadClip("shotgun.mp3");
        AudioClip sniperFire = LoadClip("BarrettM82A1.mp3");
        AudioClip sniperAltFire = LoadClip("sniper_firing_sound.mp3");

        AudioClip arSmgReload = LoadClip("smg-and-ar-reload.mp3");
        AudioClip pistolReload = LoadClip("pistal-reload.mp3");
        AudioClip shotgunReload = LoadClip("shotgun-reload-sfx.mp3");
        AudioClip sniperReload = LoadClip("sniper-reload.mp3");

        AudioClip deathClip = LoadClip("death-sound.mp3");
        AudioClip runClip = LoadClip("run.mp3");
        AudioClip clickClip = LoadClip("click-sound.mp3");
        AudioClip hoverClip = LoadOptionalClip("ui-hover");
        AudioClip mmStartClip = LoadOptionalClip("matchmaking-start");
        AudioClip mmCancelClip = LoadOptionalClip("matchmaking-cancel");
        AudioClip mmFoundClip = LoadOptionalClip("matchmaking-found");

        // 3. Gán cho toàn bộ 6 WeaponData
        int weaponsUpdated = 0;
        if (AssignWeaponAudio("Weapon_AK47.asset", akFire, arSmgReload, 0.85f, 0.80f)) weaponsUpdated++;
        if (AssignWeaponAudio("Weapon_M16A1.asset", m16Fire, arSmgReload, 0.85f, 0.80f)) weaponsUpdated++;
        if (AssignWeaponAudio("Weapon_HK_MP5.asset", mp5Fire, arSmgReload, 0.80f, 0.80f)) weaponsUpdated++;
        if (AssignWeaponAudio("Weapon_FN_Five_Seven.asset", pistolFire, pistolReload, 0.85f, 0.80f)) weaponsUpdated++;
        if (AssignWeaponAudio("Weapon_Shotgun.asset", shotgunFire, shotgunReload, 0.90f, 0.85f)) weaponsUpdated++;
        if (AssignWeaponAudio("Weapon_Barrett_M82A1.asset", sniperFire, sniperReload, 0.95f, 0.85f)) weaponsUpdated++;

        // 4. Tạo / cập nhật Assets/Resources/GameAudioLibrary.asset
        Directory.CreateDirectory(ResourcesDir);
        GameAudioLibrary library = AssetDatabase.LoadAssetAtPath<GameAudioLibrary>(AudioLibraryPath);
        if (library == null)
        {
            library = ScriptableObject.CreateInstance<GameAudioLibrary>();
            AssetDatabase.CreateAsset(library, AudioLibraryPath);
        }

        library.ak47FireClip = akFire;
        library.m16a1FireClip = m16Fire;
        library.mp5FireClip = mp5Fire;
        library.pistolFireClip = pistolFire;
        library.shotgunFireClip = shotgunFire;
        library.sniperFireClip = sniperFire;
        library.sniperAltFireClip = sniperAltFire;

        library.rifleSmgReloadClip = arSmgReload;
        library.pistolReloadClip = pistolReload;
        library.shotgunReloadClip = shotgunReload;
        library.sniperReloadClip = sniperReload;

        library.deathClip = deathClip;
        library.runClip = runClip;
        library.uiClickClip = clickClip;
        library.uiHoverClip = hoverClip;
        library.matchmakingStartClip = mmStartClip;
        library.matchmakingCancelClip = mmCancelClip;
        library.matchFoundClip = mmFoundClip;

        EditorUtility.SetDirty(library);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        // 5. Audit & báo cáo
        RunAudioAudit(library, configuredCount, weaponsUpdated);
    }

    private static bool ConfigureAudioImporter(string assetPath, AudioClipLoadType loadType, float quality)
    {
        if (!File.Exists(assetPath))
            return false;

        AudioImporter importer = AssetImporter.GetAtPath(assetPath) as AudioImporter;
        if (importer == null)
        {
            Debug.LogWarning($"[SetupGameAudioTool] Không lấy được AudioImporter cho '{assetPath}'.");
            return false;
        }

        bool changed = false;
        if (!importer.forceToMono)
        {
            importer.forceToMono = true;
            changed = true;
        }

        AudioImporterSampleSettings settings = importer.defaultSampleSettings;
        if (settings.loadType != loadType)
        {
            settings.loadType = loadType;
            changed = true;
        }
        if (settings.compressionFormat != AudioCompressionFormat.Vorbis)
        {
            settings.compressionFormat = AudioCompressionFormat.Vorbis;
            changed = true;
        }
        if (!Mathf.Approximately(settings.quality, quality))
        {
            settings.quality = quality;
            changed = true;
        }

        if (changed)
        {
            importer.defaultSampleSettings = settings;
            importer.SaveAndReimport();
        }

        return true;
    }

    private static AudioClip LoadClip(string fileName)
    {
        string path = SoundDir + "/" + fileName;
        AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        if (clip == null)
            Debug.LogWarning($"[SetupGameAudioTool] Thiếu hoặc chưa nạp được AudioClip tại '{path}'.");
        return clip;
    }

    private static AudioClip LoadOptionalClip(string baseName)
    {
        string[] exts = { ".mp3", ".wav", ".ogg" };
        for (int i = 0; i < exts.Length; i++)
        {
            string p = SoundDir + "/" + baseName + exts[i];
            if (File.Exists(p))
            {
                ConfigureAudioImporter(p, AudioClipLoadType.DecompressOnLoad, 0.75f);
                AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(p);
                if (clip != null)
                    return clip;
            }
        }
        return null;
    }

    private static bool AssignWeaponAudio(string assetFileName, AudioClip fire, AudioClip reload, float fireVol, float reloadVol)
    {
        string path = WeaponsDir + "/" + assetFileName;
        WeaponData wd = AssetDatabase.LoadAssetAtPath<WeaponData>(path);
        if (wd == null)
        {
            Debug.LogError($"[SetupGameAudioTool] Không tìm thấy WeaponData tại '{path}'.");
            return false;
        }

        wd.fireClip = fire;
        wd.reloadClip = reload;
        wd.fireVolume = fireVol;
        wd.reloadVolume = reloadVol;
        EditorUtility.SetDirty(wd);
        return true;
    }

    private static void RunAudioAudit(GameAudioLibrary library, int configuredClips, int updatedWeapons)
    {
        int issues = 0;

        string[] weaponAssets =
        {
            "Weapon_AK47.asset",
            "Weapon_M16A1.asset",
            "Weapon_HK_MP5.asset",
            "Weapon_FN_Five_Seven.asset",
            "Weapon_Shotgun.asset",
            "Weapon_Barrett_M82A1.asset"
        };

        int validWeapons = 0;
        for (int i = 0; i < weaponAssets.Length; i++)
        {
            string p = WeaponsDir + "/" + weaponAssets[i];
            WeaponData wd = AssetDatabase.LoadAssetAtPath<WeaponData>(p);
            if (wd == null || wd.fireClip == null || wd.reloadClip == null)
            {
                Debug.LogError($"[AudioAudit] FAIL WeaponData '{weaponAssets[i]}' thiếu fireClip hoặc reloadClip!");
                issues++;
            }
            else
            {
                validWeapons++;
            }
        }

        int nullLibFields = 0;
        if (library == null)
        {
            Debug.LogError("[AudioAudit] FAIL: GameAudioLibrary.asset là null!");
            issues++;
        }
        else
        {
            AudioClip[] required =
            {
                library.ak47FireClip,
                library.m16a1FireClip,
                library.mp5FireClip,
                library.pistolFireClip,
                library.shotgunFireClip,
                library.sniperFireClip,
                library.sniperAltFireClip,
                library.rifleSmgReloadClip,
                library.pistolReloadClip,
                library.shotgunReloadClip,
                library.sniperReloadClip,
                library.deathClip,
                library.runClip
            };
            for (int i = 0; i < required.Length; i++)
            {
                if (required[i] == null) nullLibFields++;
            }
            if (nullLibFields > 0)
            {
                Debug.LogError($"[AudioAudit] FAIL: GameAudioLibrary.asset còn {nullLibFields} field AudioClip bị null!");
                issues += nullLibFields;
            }
        }

        if (issues == 0)
        {
            Debug.Log($"<color=#7CFF9B>[AudioAudit] PASS: ImporterConfigured={configuredClips}, WeaponData={validWeapons}/6 (updated={updatedWeapons}), GameAudioLibrary NullFields=0, uiClickClip={(library.uiClickClip != null ? library.uiClickClip.name : "none")}.</color>");
        }
        else
        {
            Debug.LogError($"[AudioAudit] HOÀN TẤT VỚI {issues} LỖI.");
        }
    }
}
#endif
