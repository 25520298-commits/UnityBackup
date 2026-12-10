#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// Editor tool that configures Centered Third-Person Aim Zoom and
/// Movement/Sprint Aim Instability across all 6 WeaponData assets,
/// SweetPotatoCharacter.prefab, TestPlace.unity, and Map1.unity.
/// </summary>
public static class SetupCombatAimTool
{
    private const string WeaponsDir = "Assets/ScriptableObjects/Weapons";
    private const string SweetPotatoPrefabPath = "Assets/Prefab/Characters/SweetPotatoCharacter.prefab";
    private const string TestPlaceScenePath = "Assets/Scenes/TestPlace.unity";
    private const string Map1ScenePath = "Assets/Scenes/Map1.unity";

    private struct CombatBalancePreset
    {
        public float aimFov;
        public float aimDistanceMult;
        public float aimVertOffsetAdd;
        public float aimSensMult;
        public float aimMoveMult;
        public float baseSpread;
        public float aimSpreadMult;
        public float walkAdd;
        public float sprintAdd;
        public float airAdd;
        public float recoilPerShot;
        public float maxSpread;
        public float recoverySpeed;
        public float sprintSwayMult;

        public CombatBalancePreset(
            float aimFov, float distMult, float vertAdd, float sensMult, float moveMult,
            float baseSpread, float aimSpreadMult, float walkAdd, float sprintAdd, float airAdd,
            float recoilPerShot, float maxSpread, float recoverySpeed, float sprintSwayMult)
        {
            this.aimFov = aimFov;
            this.aimDistanceMult = distMult;
            this.aimVertOffsetAdd = vertAdd;
            this.aimSensMult = sensMult;
            this.aimMoveMult = moveMult;
            this.baseSpread = baseSpread;
            this.aimSpreadMult = aimSpreadMult;
            this.walkAdd = walkAdd;
            this.sprintAdd = sprintAdd;
            this.airAdd = airAdd;
            this.recoilPerShot = recoilPerShot;
            this.maxSpread = maxSpread;
            this.recoverySpeed = recoverySpeed;
            this.sprintSwayMult = sprintSwayMult;
        }
    }

    private static readonly Dictionary<string, CombatBalancePreset> PresetsById =
        new Dictionary<string, CombatBalancePreset>(StringComparer.OrdinalIgnoreCase)
        {
            {
                "fn_five_seven",
                new CombatBalancePreset(48f, 0.74f, 0.30f, 0.80f, 0.78f, 0.35f, 0.25f, 0.45f, 1.50f, 2.80f, 0.45f, 4.5f, 11.0f, 0.70f)
            },
            {
                "hk_mp5",
                new CombatBalancePreset(48f, 0.73f, 0.30f, 0.80f, 0.76f, 0.60f, 0.32f, 0.50f, 1.65f, 3.00f, 0.35f, 6.0f, 10.5f, 0.75f)
            },
            {
                "m16a1",
                new CombatBalancePreset(42f, 0.68f, 0.35f, 0.70f, 0.65f, 0.40f, 0.20f, 0.80f, 2.80f, 4.20f, 0.32f, 6.5f, 9.5f, 1.00f)
            },
            {
                "ak47",
                new CombatBalancePreset(42f, 0.68f, 0.35f, 0.70f, 0.64f, 0.50f, 0.22f, 0.95f, 3.20f, 4.60f, 0.48f, 7.8f, 8.5f, 1.10f)
            },
            {
                "shotgun",
                new CombatBalancePreset(50f, 0.74f, 0.32f, 0.82f, 0.70f, 2.20f, 0.78f, 0.65f, 1.95f, 3.20f, 1.10f, 8.0f, 7.5f, 1.05f)
            },
            {
                "barrett_m82a1",
                new CombatBalancePreset(28f, 0.65f, 0.42f, 0.48f, 0.50f, 2.60f, 0.03f, 1.80f, 5.80f, 7.50f, 2.50f, 11.5f, 6.0f, 1.45f)
            }
        };

    [MenuItem("Tools/Combat/Setup Centered Aim Zoom & Instability", priority = 15)]
    public static void SetupCenteredAimAndInstability()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        string prevScenePath = SceneManager.GetActiveScene().path;
        int pass = 0;
        int fail = 0;

        int updatedWeapons = ApplyBalancedWeaponStatsInternal();
        if (updatedWeapons >= 6)
        {
            Debug.Log($"<color=#7CFF9B>[SetupCombatAimTool PASS]</color> Updated {updatedWeapons} WeaponData assets with Zoom & Instability presets.");
            pass++;
        }
        else
        {
            Debug.LogError($"[SetupCombatAimTool FAIL] Only updated {updatedWeapons} WeaponData assets (expected >= 6).");
            fail++;
        }

        if (ConfigureSweetPotatoPrefab())
            pass++;
        else
            fail++;

        if (ConfigureSceneCombatAim(TestPlaceScenePath))
            pass++;
        else
            fail++;

        if (ConfigureSceneCombatAim(Map1ScenePath))
            pass++;
        else
            fail++;

        string restorePath = File.Exists(prevScenePath) ? prevScenePath : TestPlaceScenePath;
        if (File.Exists(restorePath))
            EditorSceneManager.OpenScene(restorePath, OpenSceneMode.Single);

        if (fail == 0)
            Debug.Log($"<color=#7CFF9B>[SetupCombatAimTool] SUMMARY -> PASS: {pass} | FAIL: 0 (Zoom + Instability ready on Prefab, 6 Weapons, TestPlace, and Map1).</color>");
        else
            Debug.LogError($"<color=#FF6B6B>[SetupCombatAimTool] SUMMARY -> PASS: {pass} | FAIL: {fail}.</color>");
    }

    internal static int ApplyBalancedWeaponStatsInternal()
    {
        string[] guids = AssetDatabase.FindAssets("t:WeaponData", new[] { WeaponsDir });
        int updated = 0;

        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            WeaponData w = AssetDatabase.LoadAssetAtPath<WeaponData>(path);
            if (w == null) continue;

            if (!PresetsById.TryGetValue(w.weaponId ?? string.Empty, out CombatBalancePreset preset))
                continue;

            w.aimFov = preset.aimFov;
            w.aimDistanceMultiplier = preset.aimDistanceMult;
            w.aimVerticalOffsetAdd = preset.aimVertOffsetAdd;
            w.aimSensitivityMultiplier = preset.aimSensMult;
            w.aimMoveSpeedMultiplier = preset.aimMoveMult;

            w.baseSpreadAngle = preset.baseSpread;
            w.aimSpreadMultiplier = preset.aimSpreadMult;
            w.walkSpreadAdd = preset.walkAdd;
            w.sprintSpreadAdd = preset.sprintAdd;
            w.airSpreadAdd = preset.airAdd;
            w.recoilSpreadPerShot = preset.recoilPerShot;
            w.maxSpreadAngle = preset.maxSpread;
            w.spreadRecoverySpeed = preset.recoverySpeed;
            w.sprintSwayMultiplier = preset.sprintSwayMult;

            EditorUtility.SetDirty(w);
            updated++;
        }

        if (updated > 0)
        {
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        return updated;
    }

    private static bool ConfigureSweetPotatoPrefab()
    {
        if (!File.Exists(SweetPotatoPrefabPath))
        {
            Debug.LogWarning($"[SetupCombatAimTool] '{SweetPotatoPrefabPath}' not found; runtime fallback on Shooting.Start() will still attach ThirdPersonAimZoom.");
            return true;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(SweetPotatoPrefabPath);
        try
        {
            if (root.GetComponent<ThirdPersonAimZoom>() == null)
                root.AddComponent<ThirdPersonAimZoom>();

            PrefabUtility.SaveAsPrefabAsset(root, SweetPotatoPrefabPath);
            Debug.Log("<color=#7CFF9B>[SetupCombatAimTool PASS]</color> SweetPotatoCharacter.prefab has ThirdPersonAimZoom.");
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static bool ConfigureSceneCombatAim(string scenePath)
    {
        if (!File.Exists(scenePath))
        {
            Debug.LogError($"[SetupCombatAimTool FAIL] Missing scene: {scenePath}");
            return false;
        }

        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        bool ok = true;

        Controller playerCtrl = Object.FindFirstObjectByType<Controller>(FindObjectsInactive.Include);
        if (playerCtrl != null)
        {
            if (playerCtrl.GetComponent<ThirdPersonAimZoom>() == null)
                playerCtrl.gameObject.AddComponent<ThirdPersonAimZoom>();
            EditorUtility.SetDirty(playerCtrl.gameObject);
        }
        else
        {
            Debug.LogError($"[SetupCombatAimTool FAIL] Controller missing in '{scenePath}'.");
            ok = false;
        }

        Shooting shooting = Object.FindFirstObjectByType<Shooting>(FindObjectsInactive.Include);
        if (shooting != null && shooting.crosshairUI != null)
        {
            if (shooting.crosshairUI.GetComponent<DynamicCrosshairController>() == null)
                shooting.crosshairUI.gameObject.AddComponent<DynamicCrosshairController>();
            EditorUtility.SetDirty(shooting.crosshairUI.gameObject);
        }
        else
        {
            Debug.LogError($"[SetupCombatAimTool FAIL] Shooting or crosshairUI missing in '{scenePath}'.");
            ok = false;
        }

        // Enforce horizontal center X = 0 on FreeLook Cinemachine components
        CinemachineOrbitalFollow[] orbitals = Object.FindObjectsByType<CinemachineOrbitalFollow>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < orbitals.Length; i++)
        {
            if (orbitals[i] == null) continue;
            Vector3 off = orbitals[i].TargetOffset;
            if (!Mathf.Approximately(off.x, 0f))
            {
                off.x = 0f;
                orbitals[i].TargetOffset = off;
                EditorUtility.SetDirty(orbitals[i]);
            }
        }

        CinemachineRotationComposer[] composers = Object.FindObjectsByType<CinemachineRotationComposer>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < composers.Length; i++)
        {
            if (composers[i] == null) continue;
            Vector3 off = composers[i].TargetOffset;
            off.x = 0f;
            composers[i].TargetOffset = off;
            var comp = composers[i].Composition;
            comp.ScreenPosition = new Vector2(0f, comp.ScreenPosition.y);
            composers[i].Composition = comp;
            EditorUtility.SetDirty(composers[i]);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, scenePath);

        if (ok)
            Debug.Log($"<color=#7CFF9B>[SetupCombatAimTool PASS]</color> Configured Centered Aim Zoom & DynamicCrosshair in '{scenePath}'.");

        return ok;
    }
}
#endif
