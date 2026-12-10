#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using GameClient.Networking;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// Full-project repair and verification tool:
/// 1. Fixes ProjectSettings/DynamicsManager.asset gravity to (0, -9.81, 0).
/// 2. Rebuilds Training Ground UI + Arena + 6 WeaponData + BuyMenuPanel.prefab + GameAudioLibrary SFX.
/// 3. Rebuilds RemotePlayer.prefab + Map1.unity + MainMenuUI.unity.
/// 4. Sanitizes any TextOverflowModes.Ellipsis across LoginUI, MainMenuUI, TestPlace, and Map1.
/// 5. Audits all 4 scenes, 2 UI prefabs, 6 WeaponData assets, and GameAudioLibrary.
/// </summary>
public static class RepairAllScenesTool
{
    private const string LoginScenePath = "Assets/Scenes/LoginUI.unity";
    private const string MainMenuScenePath = "Assets/Scenes/MainMenuUI.unity";
    private const string TestPlaceScenePath = "Assets/Scenes/TestPlace.unity";
    private const string Map1ScenePath = "Assets/Scenes/Map1.unity";
    private const string WeaponsAssetDir = "Assets/ScriptableObjects/Weapons";
    private const string AudioLibraryPath = "Assets/Resources/GameAudioLibrary.asset";
    private const string BuyMenuPrefabPath = "Assets/Prefab/UI/BuyMenuPanel.prefab";
    private const string SettingsPrefabPath = "Assets/Prefab/UI/SettingsMenuPanel.prefab";
    private const string DynamicsManagerPath = "ProjectSettings/DynamicsManager.asset";

    private static readonly Dictionary<string, Vector3> ExpectedWeaponEulerById = new Dictionary<string, Vector3>(StringComparer.OrdinalIgnoreCase)
    {
        { "fn_five_seven", new Vector3(0f, 0f, 0f) },
        { "hk_mp5", new Vector3(0f, 90f, 0f) },
        { "m16a1", new Vector3(0f, 90f, 0f) },
        { "ak47", new Vector3(0f, -90f, 0f) },
        { "shotgun", new Vector3(-90f, -90f, 0f) },
        { "barrett_m82a1", new Vector3(0f, 90f, 0f) }
    };

    [MenuItem("Tools/Repair/Fix AK-47 & Shotgun Orientation Only", priority = 2)]
    public static void FixAk47AndShotgunOnly()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        string prevScenePath = SceneManager.GetActiveScene().path;

        // 1. Update only Weapon_AK47.asset and Weapon_Shotgun.asset
        BuildWeaponsAndBuyMenu.FixAk47AndShotgunOnlyInternal();

        // 2. Sync Edit-Mode AK-47 & Muzzle in TestPlace.unity and Map1.unity
        WeaponData akData = AssetDatabase.LoadAssetAtPath<WeaponData>(WeaponsAssetDir + "/Weapon_AK47.asset");
        if (akData != null)
        {
            SyncDefaultWeaponInScene(TestPlaceScenePath, akData);
            SyncDefaultWeaponInScene(Map1ScenePath, akData);
        }

        // 3. Rebuild RemotePlayer.prefab with updated Weapon_AK47.asset
        SetupPvPMultiplayerTool.BuildRemotePlayerPrefabInternal();

        // 4. Audit AK-47 and Combat Shotgun WeaponData assets
        int passCount = 0;
        int failCount = 0;
        AuditSingleWeaponAsset(WeaponsAssetDir + "/Weapon_AK47.asset", ref passCount, ref failCount);
        AuditSingleWeaponAsset(WeaponsAssetDir + "/Weapon_Shotgun.asset", ref passCount, ref failCount);

        string restorePath = File.Exists(prevScenePath) ? prevScenePath : TestPlaceScenePath;
        if (File.Exists(restorePath))
            EditorSceneManager.OpenScene(restorePath, OpenSceneMode.Single);

        if (failCount == 0)
            Debug.Log($"<color=#7CFF9B>[FixAk47AndShotgun] HOAN TAT: PASS={passCount} | FAIL=0 (AK-47=(0,-90,0), Combat Shotgun=(-90,-90,0)).</color>");
        else
            Debug.LogError($"<color=#FF6B6B>[FixAk47AndShotgun] PASS={passCount} | FAIL={failCount}.</color>");
    }

    private static void SyncDefaultWeaponInScene(string scenePath, WeaponData akData)
    {
        if (!File.Exists(scenePath) || akData == null) return;

        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        Shooting shooting = Object.FindFirstObjectByType<Shooting>(FindObjectsInactive.Include);
        if (shooting == null) return;

        // Reload AK47 asset after OpenSceneMode.Single
        WeaponData reloaded = AssetDatabase.LoadAssetAtPath<WeaponData>(WeaponsAssetDir + "/Weapon_AK47.asset");
        if (reloaded == null) reloaded = akData;

        for (int i = 0; i < shooting.transform.childCount; i++)
        {
            Transform child = shooting.transform.GetChild(i);
            bool isMuzzleOrFlash =
                (shooting.bulletTransform != null && (child == shooting.bulletTransform || shooting.bulletTransform.IsChildOf(child))) ||
                (shooting.muzzleFlash != null && (child == shooting.muzzleFlash.transform || shooting.muzzleFlash.transform.IsChildOf(child)));
            if (!isMuzzleOrFlash)
            {
                child.localPosition = reloaded.localPositionOffset;
                child.localRotation = Quaternion.Euler(reloaded.localRotationOffset);
                child.localScale = reloaded.localScale;
                EditorUtility.SetDirty(child);
            }
        }

        if (shooting.bulletTransform != null)
        {
            shooting.bulletTransform.localPosition = reloaded.muzzleLocalOffset;
            shooting.bulletTransform.localRotation = Quaternion.identity;
            EditorUtility.SetDirty(shooting.bulletTransform);
        }

        EditorUtility.SetDirty(shooting);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, scenePath);
    }

    private static void AuditSingleWeaponAsset(string assetPath, ref int passCount, ref int failCount)
    {
        WeaponData w = AssetDatabase.LoadAssetAtPath<WeaponData>(assetPath);
        if (w == null)
        {
            LogFail($"Missing WeaponData '{assetPath}'.", ref failCount);
            return;
        }

        bool ok = w.weaponPrefab != null && w.fireClip != null && w.reloadClip != null;
        if (!ok)
            LogFail($"WeaponData '{w.weaponName}' missing prefab or audio clip(s).", ref failCount);

        if (ExpectedWeaponEulerById.TryGetValue(w.weaponId ?? string.Empty, out Vector3 expectedEuler))
        {
            float angleDiff = Quaternion.Angle(Quaternion.Euler(w.localRotationOffset), Quaternion.Euler(expectedEuler));
            if (angleDiff > 1f)
            {
                LogFail($"WeaponData '{w.weaponName}' has rot={w.localRotationOffset} (expected {expectedEuler}).", ref failCount);
                ok = false;
            }
        }

        if (ok)
            LogPass($"WeaponData '{w.weaponName}' OK (rot={w.localRotationOffset}, pos={w.localPositionOffset}, muzzle={w.muzzleLocalOffset}).", ref passCount);
    }

    [MenuItem("Tools/Repair/Repair & Audit All Scenes (Full Fix)", priority = 1)]
    public static void RepairAndAuditAllScenes()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        Debug.Log("<color=#7CCBFF>========== [RepairAllScenes] STARTING FULL REPAIR & AUDIT ==========</color>");

        // 1. Fix Physics.gravity -> (0, -9.81, 0)
        FixProjectGravity();

        // 2. Rebuild SettingsMenuPanel + Training Ground UI in TestPlace
        ApplyTrainingGroundUI.BuildAllAndApplyWithoutPrompt();

        // 3. Rebuild Training Ground Arena + NavMesh in TestPlace
        BuildTrainingGroundArena.BuildArenaInternal();

        // 4. Rebuild 6 WeaponData + BuyMenuPanel.prefab + TestPlace wiring + GameAudio SFX
        BuildWeaponsAndBuyMenu.GenerateWeaponsAndBuyMenuWithoutPrompt();

        // 5. Rebuild RemotePlayer.prefab + Map1.unity + MainMenuUI.unity
        SetupPvPMultiplayerTool.SetupAllPhase2PvPWithoutPrompt();

        // 6. Sanitize any remaining TMP Ellipsis overflow mode across all 4 core scenes
        SanitizeSceneTmpEllipsis(LoginScenePath);
        SanitizeSceneTmpEllipsis(MainMenuScenePath);
        SanitizeSceneTmpEllipsis(TestPlaceScenePath);
        SanitizeSceneTmpEllipsis(Map1ScenePath);

        // 7. Run full PASS/FAIL audit across all assets, prefabs, and scenes
        int passCount = 0;
        int failCount = 0;

        AuditGravity(ref passCount, ref failCount);
        AuditWeaponsAndAudio(ref passCount, ref failCount);
        AuditUiPrefabs(ref passCount, ref failCount);
        AuditCoreScenes(ref passCount, ref failCount);

        // 8. Leave TestPlace.unity open cleanly and run Training Ground verification
        if (File.Exists(TestPlaceScenePath))
        {
            EditorSceneManager.OpenScene(TestPlaceScenePath, OpenSceneMode.Single);
            BuildWeaponsAndBuyMenu.VerifyFullTrainingGroundInternal();
        }

        string summaryColor = failCount > 0 ? "#FF6B6B" : "#7CFF9B";
        string summaryMsg = $"[RepairAllScenes] SUMMARY -> PASS: {passCount} | FAIL: {failCount}";
        if (failCount > 0)
            Debug.LogError($"<color={summaryColor}>{summaryMsg}</color>");
        else
            Debug.Log($"<color={summaryColor}>{summaryMsg}</color>");
    }

    private static void FixProjectGravity()
    {
        Vector3 targetGravity = new Vector3(0f, -9.81f, 0f);
        Physics.gravity = targetGravity;

        Object[] dynAssets = AssetDatabase.LoadAllAssetsAtPath(DynamicsManagerPath);
        if (dynAssets != null && dynAssets.Length > 0 && dynAssets[0] != null)
        {
            var so = new SerializedObject(dynAssets[0]);
            SerializedProperty gravProp = so.FindProperty("m_Gravity");
            if (gravProp != null)
            {
                gravProp.vector3Value = targetGravity;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(dynAssets[0]);
            }
        }

        AssetDatabase.SaveAssets();
        Debug.Log($"[RepairAllScenes] Set Physics.gravity = {Physics.gravity}.");
    }

    private static void SanitizeSceneTmpEllipsis(string scenePath)
    {
        if (!File.Exists(scenePath)) return;

        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        int fixedCount = 0;

        TMP_Text[] tmps = Object.FindObjectsByType<TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < tmps.Length; i++)
        {
            TMP_Text tmp = tmps[i];
            if (tmp != null && tmp.overflowMode == TextOverflowModes.Ellipsis)
            {
                tmp.overflowMode = TextOverflowModes.Truncate;
                EditorUtility.SetDirty(tmp);
                fixedCount++;
            }
        }

        if (fixedCount > 0)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log($"[RepairAllScenes] Converted {fixedCount} Ellipsis TMP component(s) to Truncate in '{scenePath}'.");
        }
    }

    private static void AuditGravity(ref int passCount, ref int failCount)
    {
        if (Physics.gravity.y <= -9f)
            LogPass($"Physics.gravity = {Physics.gravity}", ref passCount);
        else
            LogFail($"Physics.gravity invalid: {Physics.gravity} (expected y <= -9)", ref failCount);
    }

    private static void AuditWeaponsAndAudio(ref int passCount, ref int failCount)
    {
        string[] guids = AssetDatabase.FindAssets("t:WeaponData", new[] { WeaponsAssetDir });
        if (guids == null || guids.Length < 6)
        {
            LogFail($"Expected >= 6 WeaponData assets in '{WeaponsAssetDir}', found {(guids != null ? guids.Length : 0)}.", ref failCount);
        }
        else
        {
            LogPass($"Found {guids.Length} WeaponData assets.", ref passCount);
        }

        if (guids != null)
        {
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                WeaponData w = AssetDatabase.LoadAssetAtPath<WeaponData>(path);
                if (w == null)
                {
                    LogFail($"Failed to load WeaponData at '{path}'.", ref failCount);
                    continue;
                }

                bool ok = true;
                if (w.weaponPrefab == null)
                {
                    LogFail($"WeaponData '{w.weaponName}' missing weaponPrefab.", ref failCount);
                    ok = false;
                }
                if (w.fireClip == null || w.reloadClip == null)
                {
                    LogFail($"WeaponData '{w.weaponName}' missing fireClip/reloadClip.", ref failCount);
                    ok = false;
                }
                if (ExpectedWeaponEulerById.TryGetValue(w.weaponId ?? string.Empty, out Vector3 expectedEuler))
                {
                    float delta = Quaternion.Angle(Quaternion.Euler(w.localRotationOffset), Quaternion.Euler(expectedEuler));
                    if (delta > 1f)
                    {
                        LogFail($"WeaponData '{w.weaponName}' has rot={w.localRotationOffset} (expected {expectedEuler}).", ref failCount);
                        ok = false;
                    }
                }

                if (ok)
                    LogPass($"WeaponData '{w.weaponName}' OK (rot={w.localRotationOffset}, scale={w.localScale.x:F4}, audio=OK).", ref passCount);
            }
        }

        GameAudioLibrary lib = AssetDatabase.LoadAssetAtPath<GameAudioLibrary>(AudioLibraryPath);
        if (lib == null)
        {
            LogFail($"Missing '{AudioLibraryPath}'.", ref failCount);
            return;
        }

        AudioClip[] clips =
        {
            lib.ak47FireClip, lib.m16a1FireClip, lib.mp5FireClip, lib.pistolFireClip,
            lib.shotgunFireClip, lib.sniperFireClip, lib.sniperAltFireClip,
            lib.rifleSmgReloadClip, lib.pistolReloadClip, lib.shotgunReloadClip, lib.sniperReloadClip,
            lib.deathClip, lib.runClip, lib.uiClickClip
        };

        int nullClips = 0;
        for (int i = 0; i < clips.Length; i++)
        {
            if (clips[i] == null) nullClips++;
        }

        if (nullClips > 0)
            LogFail($"GameAudioLibrary.asset has {nullClips} null clip slot(s).", ref failCount);
        else
            LogPass("GameAudioLibrary.asset verified (14/14 clips non-null).", ref passCount);
    }

    private static void AuditUiPrefabs(ref int passCount, ref int failCount)
    {
        AuditSingleUiPrefab(BuyMenuPrefabPath, "BuyMenuPanel.prefab", ref passCount, ref failCount);
        AuditSingleUiPrefab(SettingsPrefabPath, "SettingsMenuPanel.prefab", ref passCount, ref failCount);
    }

    private static void AuditSingleUiPrefab(string path, string label, ref int passCount, ref int failCount)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
        {
            LogFail($"Missing prefab '{path}'.", ref failCount);
            return;
        }

        int missingScripts = 0;
        Transform[] trs = prefab.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < trs.Length; i++)
            missingScripts += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(trs[i].gameObject);

        int ellipsisCount = 0;
        TMP_Text[] tmps = prefab.GetComponentsInChildren<TMP_Text>(true);
        for (int i = 0; i < tmps.Length; i++)
        {
            if (tmps[i] != null && tmps[i].overflowMode == TextOverflowModes.Ellipsis)
                ellipsisCount++;
        }

        if (missingScripts > 0 || ellipsisCount > 0)
            LogFail($"{label} failed check (missingScripts={missingScripts}, ellipsisTMP={ellipsisCount}).", ref failCount);
        else
            LogPass($"{label} verified (missingScripts=0, ellipsisTMP=0).", ref passCount);
    }

    private static void AuditCoreScenes(ref int passCount, ref int failCount)
    {
        string[] scenes = { LoginScenePath, MainMenuScenePath, TestPlaceScenePath, Map1ScenePath };
        for (int s = 0; s < scenes.Length; s++)
        {
            string scenePath = scenes[s];
            if (!File.Exists(scenePath))
            {
                LogFail($"Missing scene '{scenePath}'.", ref failCount);
                continue;
            }

            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            int missingScripts = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    missingScripts += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
            }

            int ellipsisCount = 0;
            TMP_Text[] tmps = Object.FindObjectsByType<TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < tmps.Length; i++)
            {
                if (tmps[i] != null && tmps[i].overflowMode == TextOverflowModes.Ellipsis)
                    ellipsisCount++;
            }

            if (missingScripts > 0 || ellipsisCount > 0)
                LogFail($"Scene '{scenePath}' has missingScripts={missingScripts}, ellipsisTMP={ellipsisCount}.", ref failCount);
            else
                LogPass($"Scene '{scenePath}' clean (missingScripts=0, ellipsisTMP=0).", ref passCount);

            if (scenePath == LoginScenePath)
            {
                if (Object.FindFirstObjectByType<LoginUI>(FindObjectsInactive.Include) != null)
                    LogPass("LoginUI.unity has LoginUI controller.", ref passCount);
                else
                    LogFail("LoginUI.unity missing LoginUI controller.", ref failCount);
            }
            else if (scenePath == MainMenuScenePath)
            {
                if (Object.FindFirstObjectByType<MainMenuUI>(FindObjectsInactive.Include) != null)
                    LogPass("MainMenuUI.unity has MainMenuUI controller.", ref passCount);
                else
                    LogFail("MainMenuUI.unity missing MainMenuUI controller.", ref failCount);
            }
            else if (scenePath == Map1ScenePath)
            {
                bool hasBridge = Object.FindFirstObjectByType<MatchGameplayBridge>(FindObjectsInactive.Include) != null;
                bool hasSync = Object.FindFirstObjectByType<NakamaMatchSync>(FindObjectsInactive.Include) != null;
                int tmCount = Object.FindObjectsByType<TrainingManager>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
                int hudCount = Object.FindObjectsByType<TrainingHUDController>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
                int bmCount = Object.FindObjectsByType<BuyMenuController>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;

                if (hasBridge && hasSync && tmCount == 0 && hudCount == 0 && bmCount == 0)
                    LogPass("Map1.unity PvP setup clean (Bridge+Sync present, TrainingLeft=0/0/0).", ref passCount);
                else
                    LogFail($"Map1.unity invalid PvP state (hasBridge={hasBridge}, hasSync={hasSync}, TrainingLeft={tmCount}/{hudCount}/{bmCount}).", ref failCount);
            }
            else if (scenePath == TestPlaceScenePath)
            {
                TrainingManager tm = Object.FindFirstObjectByType<TrainingManager>(FindObjectsInactive.Include);
                BuyMenuController bm = Object.FindFirstObjectByType<BuyMenuController>(FindObjectsInactive.Include);
                WeaponInventory inv = Object.FindFirstObjectByType<WeaponInventory>(FindObjectsInactive.Include);
                GameObject player = GameObject.FindGameObjectWithTag("Player");

                int validWeapons = 0;
                if (inv != null && inv.availableWeapons != null)
                {
                    for (int i = 0; i < inv.availableWeapons.Count; i++)
                    {
                        if (inv.availableWeapons[i] != null) validWeapons++;
                    }
                }

                int farEnemies = 0;
                if (player != null)
                {
                    EnemyController[] enemies = Object.FindObjectsByType<EnemyController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                    for (int i = 0; i < enemies.Length; i++)
                    {
                        if (enemies[i] == null) continue;
                        float dist = Vector2.Distance(
                            new Vector2(enemies[i].transform.position.x, enemies[i].transform.position.z),
                            new Vector2(player.transform.position.x, player.transform.position.z));
                        if (dist > 60f) farEnemies++;
                    }
                }

                if (tm != null && bm != null && validWeapons >= 6 && farEnemies == 0)
                    LogPass($"TestPlace.unity verified (BuyMenuController+TrainingManager OK, Weapons={validWeapons}, FarEnemies=0).", ref passCount);
                else
                    LogFail($"TestPlace.unity failed check (tm={tm != null}, bm={bm != null}, validWeapons={validWeapons}, farEnemies={farEnemies}).", ref failCount);
            }
        }
    }

    private static void LogPass(string msg, ref int passCount)
    {
        passCount++;
        Debug.Log($"<color=#7CFF9B>[RepairAllScenes PASS]</color> {msg}");
    }

    private static void LogFail(string msg, ref int failCount)
    {
        failCount++;
        Debug.LogError($"<color=#FF6B6B>[RepairAllScenes FAIL]</color> {msg}");
    }
}
#endif
