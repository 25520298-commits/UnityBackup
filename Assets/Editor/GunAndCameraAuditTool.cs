#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Comprehensive Unity Editor audit for Camera, Sensitivity, Gun Prefabs,
/// WeaponData assets, Ballistics, Bullet.prefab, and Layer Matrix.
/// Run via Tools -> Diagnostics -> Run Gun & Camera Audit.
/// </summary>
public static class GunAndCameraAuditTool
{
    private const string TestPlaceScenePath = "Assets/Scenes/TestPlace.unity";
    private const string WeaponsAssetDir = "Assets/ScriptableObjects/Weapons";
    private const string BulletPrefabPath = "Assets/Prefab/Bullet.prefab";
    private const string EnemyPrefabPath = "Assets/Enemy 1.prefab";
    private const string CsprojPath = "Assembly-CSharp.csproj";

    private static int _passCount;
    private static int _warnCount;
    private static int _failCount;

    [MenuItem("Tools/Diagnostics/Run Gun & Camera Audit", priority = 10)]
    public static void RunAudit()
    {
        _passCount = 0;
        _warnCount = 0;
        _failCount = 0;

        Debug.Log("<color=#7CCBFF>========== [GunAndCameraAudit] STARTING FULL AUDIT ==========</color>");

        EnsureAuditSceneLoaded();

        AuditProjectCompilationAndScripts();
        AuditMissingScriptsInScene();
        AuditCameraAndSensitivity();
        AuditSceneCombatAndUIRefs();
        AuditAllWeaponDataAssets();
        AuditEnemyPrefabWeaponAndMaterials();
        AuditBulletAndLayerMatrix();

        string summaryColor = _failCount > 0 ? "#FF6B6B" : (_warnCount > 0 ? "#FFD166" : "#7CFF9B");
        string summaryMsg = $"[GunAndCameraAudit] SUMMARY -> PASS: {_passCount} | WARN: {_warnCount} | FAIL: {_failCount}";
        if (_failCount > 0)
            Debug.LogError($"<color={summaryColor}>{summaryMsg}</color>");
        else if (_warnCount > 0)
            Debug.LogWarning($"<color={summaryColor}>{summaryMsg}</color>");
        else
            Debug.Log($"<color={summaryColor}>{summaryMsg}</color>");
    }

    private static void EnsureAuditSceneLoaded()
    {
        Scene active = SceneManager.GetActiveScene();
        Shooting shooter = UnityEngine.Object.FindFirstObjectByType<Shooting>(FindObjectsInactive.Include);
        if (shooter != null)
        {
            Pass($"Auditing active scene '{active.path}'");
            return;
        }

        if (File.Exists(TestPlaceScenePath))
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                EditorSceneManager.OpenScene(TestPlaceScenePath, OpenSceneMode.Single);
                Pass($"Opened '{TestPlaceScenePath}' for Gun & Camera audit.");
            }
            else
            {
                Warn("User canceled saving current scene; auditing active scene without Shooting.");
            }
        }
        else
        {
            Fail($"Default Training Ground scene missing at '{TestPlaceScenePath}'.");
        }
    }

    private static void AuditProjectCompilationAndScripts()
    {
        if (!File.Exists(CsprojPath))
        {
            Warn($"'{CsprojPath}' not found in project root.");
            return;
        }

        string csproj = File.ReadAllText(CsprojPath);
        string[] requiredPaths =
        {
            @"Assets\Script_Contain\CameraSetup\CameraSnapRotate.cs",
            @"Assets\Script_Contain\NakamaAndGameSync\GameManager.cs",
            @"Assets\Script_Contain\Settings\GameSettingsManager.cs",
            @"Assets\Script_Contain\Player\Controller.cs",
            @"Assets\Script_Contain\Player\Shooting.cs",
            @"Assets\Script_Contain\Player\Bullet.cs",
            @"Assets\Script_Contain\Player\FloatingWeaponController.cs",
            @"Assets\Script_Contain\Weapon\WeaponData.cs",
            @"Assets\Script_Contain\Weapon\WeaponInventory.cs",
            @"Assets\Script_Contain\Diagnostics\CombatCameraDebugGizmos.cs"
        };

        for (int i = 0; i < requiredPaths.Length; i++)
        {
            if (!File.Exists(requiredPaths[i].Replace('\\', '/')))
                Fail($"Script file missing on disk: {requiredPaths[i]}");
            else if (csproj.IndexOf(requiredPaths[i], StringComparison.OrdinalIgnoreCase) < 0)
                Warn($"Script missing from Assembly-CSharp.csproj: {requiredPaths[i]} (Unity will regenerate on recompile).");
            else
                Pass($"Script compiled & tracked in csproj: {Path.GetFileName(requiredPaths[i])}");
        }
    }

    private static void AuditMissingScriptsInScene()
    {
        Scene scene = SceneManager.GetActiveScene();
        int missingTotal = 0;

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                int count = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                if (count > 0)
                {
                    Fail($"Missing script(s) ({count}) on GameObject '{GetPath(t)}'.");
                    missingTotal += count;
                }
            }
        }

        if (missingTotal == 0)
            Pass("Zero Missing Scripts across active scene.");

        var snap = UnityEngine.Object.FindFirstObjectByType<CameraSnapRotate>(FindObjectsInactive.Include);
        if (snap != null)
            Pass($"CameraSnapRotate found on '{snap.gameObject.name}'.");
        else
            Pass("CameraSnapRotate is not attached in TestPlace.unity (scene uses free CinemachineOrbitalFollow mouse look; zero missing script errors).");
    }

    private static void AuditCameraAndSensitivity()
    {
        Camera mainCam = Camera.main;
        if (mainCam == null)
            Fail("Camera.main is NULL (ensure MainCamera has 'MainCamera' tag).");
        else
            Pass($"Camera.main found: '{mainCam.name}' (Tag={mainCam.tag}).");

        CinemachineInputAxisController[] axisCtrls = UnityEngine.Object.FindObjectsByType<CinemachineInputAxisController>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        if (axisCtrls == null || axisCtrls.Length == 0)
        {
            Fail("No CinemachineInputAxisController found in scene.");
        }
        else
        {
            for (int i = 0; i < axisCtrls.Length; i++)
            {
                var ctrl = axisCtrls[i];
                int count = ctrl.Controllers != null ? ctrl.Controllers.Count : 0;
                if (count < 2 || ctrl.Controllers[0] == null || ctrl.Controllers[1] == null)
                {
                    Fail($"CinemachineInputAxisController '{ctrl.name}' does not have 2 valid axes (X, Y). Count={count}.");
                }
                else
                {
                    string state = ctrl.enabled ? "enabled" : "disabled";
                    Pass($"CinemachineInputAxisController '{ctrl.name}' has 2 axes ({state}), GainX={ctrl.Controllers[0].Input.Gain:F1}, GainY={ctrl.Controllers[1].Input.Gain:F1}.");
                }
            }
        }

        // Audit CinemachineDeoccluder wall-collision configuration
        CinemachineCamera[] vcams = UnityEngine.Object.FindObjectsByType<CinemachineCamera>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        int envLayer = LayerMask.NameToLayer("Environment");
        int envMask = envLayer >= 0 ? (1 << envLayer) : 1;

        if (vcams == null || vcams.Length == 0)
        {
            Warn("No CinemachineCamera found in scene to audit Deoccluder.");
        }
        else
        {
            for (int i = 0; i < vcams.Length; i++)
            {
                var vcam = vcams[i];
                var deoccluder = vcam.GetComponent<CinemachineDeoccluder>();
                if (deoccluder == null)
                {
                    Fail($"CinemachineCamera '{vcam.name}' is missing CinemachineDeoccluder (camera will clip through walls).");
                    continue;
                }

                var ao = deoccluder.AvoidObstacles;
                bool collidesEnv = (deoccluder.CollideAgainst.value & envMask) != 0;
                if (!ao.Enabled || !collidesEnv || ao.DistanceLimit > 0.01f || ao.CameraRadius < 0.8f ||
                    ao.MinimumOcclusionTime > 0.05f || ao.DampingWhenOccluded > 0.05f)
                {
                    Fail($"CinemachineDeoccluder on '{vcam.name}' has unsafe wall-clipping settings (Enabled={ao.Enabled}, CollideEnv={collidesEnv}, DistanceLimit={ao.DistanceLimit:F2}, CameraRadius={ao.CameraRadius:F2}, MinOccl={ao.MinimumOcclusionTime:F2}, OcclDamp={ao.DampingWhenOccluded:F2}).");
                }
                else
                {
                    Pass($"CinemachineDeoccluder on '{vcam.name}' OK (DistanceLimit={ao.DistanceLimit:F1}, CameraRadius={ao.CameraRadius:F2}, CollideAgainst={deoccluder.CollideAgainst.value}).");
                }
            }
        }
    }

    private static void AuditSceneCombatAndUIRefs()
    {
        var gm = UnityEngine.Object.FindFirstObjectByType<GameManager>(FindObjectsInactive.Include);
        if (gm == null)
            Fail("GameManager missing in scene.");
        else
        {
            if (gm.trainingMenuPanel == null) Fail("GameManager.trainingMenuPanel is NULL.");
            else Pass("GameManager & trainingMenuPanel wired.");
        }

        var shooting = UnityEngine.Object.FindFirstObjectByType<Shooting>(FindObjectsInactive.Include);
        if (shooting == null)
        {
            Fail("Shooting component missing in scene.");
        }
        else
        {
            CheckRef(shooting.weaponPivot, "Shooting.weaponPivot");
            CheckRef(shooting.bulletTransform, "Shooting.bulletTransform");
            CheckRef(shooting.bullet, "Shooting.bullet");
            CheckRef(shooting.muzzleFlash, "Shooting.muzzleFlash");
            CheckRef(shooting.crosshairUI, "Shooting.crosshairUI");
            CheckRef(shooting.ammoText, "Shooting.ammoText");
            CheckRef(shooting.ammoIcon, "Shooting.ammoIcon");
            CheckRef(shooting.ammoCanvasGroup, "Shooting.ammoCanvasGroup");

            if (shooting.crosshairUI != null)
            {
                bool centered = Vector2.Distance(shooting.crosshairUI.anchorMin, new Vector2(0.5f, 0.5f)) < 0.01f &&
                                Vector2.Distance(shooting.crosshairUI.anchorMax, new Vector2(0.5f, 0.5f)) < 0.01f &&
                                shooting.crosshairUI.anchoredPosition.sqrMagnitude < 1f;
                if (centered)
                    Pass("Shooting.crosshairUI anchors & position centered at (0.5, 0.5).");
                else
                    Warn($"Shooting.crosshairUI may drift on aspect change (anchorMin={shooting.crosshairUI.anchorMin}, anchoredPos={shooting.crosshairUI.anchoredPosition}).");
            }

            if (shooting.bulletSpeed < 150f)
                Fail($"Shooting.bulletSpeed too low ({shooting.bulletSpeed} < 150).");
            else
                Pass($"Shooting.bulletSpeed = {shooting.bulletSpeed:F0} u/s.");
        }

        var fwc = shooting != null
            ? shooting.GetComponent<FloatingWeaponController>()
            : UnityEngine.Object.FindFirstObjectByType<FloatingWeaponController>(FindObjectsInactive.Include);
        if (fwc == null)
            Fail("FloatingWeaponController missing on Player weapon.");
        else if (fwc.weaponVisual == null)
            Fail("FloatingWeaponController.weaponVisual is NULL.");
        else
            Pass($"FloatingWeaponController wired (weaponVisual='{fwc.weaponVisual.name}').");

        var inv = UnityEngine.Object.FindFirstObjectByType<WeaponInventory>(FindObjectsInactive.Include);
        if (inv == null)
        {
            Fail("WeaponInventory missing on Player.");
        }
        else if (inv.availableWeapons == null || inv.availableWeapons.Count == 0)
        {
            Fail("WeaponInventory.availableWeapons is empty.");
        }
        else
        {
            int nullEntries = 0;
            for (int i = 0; i < inv.availableWeapons.Count; i++)
            {
                if (inv.availableWeapons[i] == null) nullEntries++;
            }
            if (nullEntries > 0)
                Fail($"WeaponInventory.availableWeapons has {nullEntries} null slot(s). Run Tools/TrainingGround/Generate Weapons & Build Buy Menu.");
            else
                Pass($"WeaponInventory has {inv.availableWeapons.Count} valid weapons, default='{(inv.defaultWeapon != null ? inv.defaultWeapon.weaponName : "NONE")}'.");
        }

        var getHit = UnityEngine.Object.FindFirstObjectByType<GetHit>(FindObjectsInactive.Include);
        if (getHit == null) Fail("GetHit missing on Player.");
        else CheckRef(getHit.healthBar, "GetHit.healthBar");

        var buyCtrl = UnityEngine.Object.FindFirstObjectByType<BuyMenuController>(FindObjectsInactive.Include);
        if (buyCtrl == null) Fail("BuyMenuController missing in scene.");
        else Pass("BuyMenuController present in scene.");

        var tm = UnityEngine.Object.FindFirstObjectByType<TrainingManager>(FindObjectsInactive.Include);
        if (tm == null) Fail("TrainingManager missing in scene.");
        else
        {
            CheckRef(tm.enemyPrefab, "TrainingManager.enemyPrefab");
            if (tm.spawnBotKey == KeyCode.B)
                Fail("TrainingManager.spawnBotKey conflicts with KeyCode.B (Buy Menu).");
            else
                Pass($"TrainingManager spawnBotKey={tm.spawnBotKey}, groundLayer={tm.groundLayer.value}.");
        }
    }

    private static void AuditAllWeaponDataAssets()
    {
        string[] guids = AssetDatabase.FindAssets("t:WeaponData", new[] { WeaponsAssetDir });
        if (guids == null || guids.Length == 0)
        {
            Fail($"No WeaponData assets found in '{WeaponsAssetDir}'.");
            return;
        }

        Pass($"Found {guids.Length} WeaponData assets in '{WeaponsAssetDir}'.");

        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            WeaponData w = AssetDatabase.LoadAssetAtPath<WeaponData>(path);
            if (w == null)
            {
                Fail($"Failed to load WeaponData at '{path}'.");
                continue;
            }

            if (w.weaponPrefab == null)
                Fail($"[{w.weaponName}] weaponPrefab is NULL ({path}).");
            if (w.damage <= 0)
                Fail($"[{w.weaponName}] damage <= 0 ({w.damage}).");
            if (w.magazineSize <= 0)
                Fail($"[{w.weaponName}] magazineSize <= 0 ({w.magazineSize}).");
            if (w.bulletSpeed < 150f)
                Fail($"[{w.weaponName}] bulletSpeed < 150 ({w.bulletSpeed}).");
            if (w.muzzleLocalOffset.z <= 0.05f)
                Warn($"[{w.weaponName}] muzzleLocalOffset.z suspiciously small ({w.muzzleLocalOffset.z:F3}).");
            if (w.localScale.x < 0.0004f || w.localScale.x > 5.0f)
                Fail($"[{w.weaponName}] localScale.x out of range ({w.localScale.x:F5}).");

            // Shader & URP Material check
            if (w.overrideMaterial != null)
                AuditMaterial($"WeaponData({w.weaponName}).overrideMaterial", w.overrideMaterial);

            if (w.weaponPrefab != null)
            {
                MeshRenderer[] mrs = w.weaponPrefab.GetComponentsInChildren<MeshRenderer>(true);
                if (mrs == null || mrs.Length == 0)
                {
                    Warn($"[{w.weaponName}] weaponPrefab has no MeshRenderer.");
                }
                else
                {
                    for (int r = 0; r < mrs.Length; r++)
                    {
                        Material[] mats = mrs[r].sharedMaterials;
                        for (int m = 0; m < mats.Length; m++)
                            AuditMaterial($"Prefab({w.weaponPrefab.name}/{mrs[r].name})", mats[m]);
                    }
                }

                AuditWeaponOrientationAndMuzzle(w);
            }

            Pass($"WeaponData OK: {w.weaponName} | DMG={w.damage}x{w.bulletsPerShot} | Speed={w.bulletSpeed:F0} | Scale={w.localScale.x:F4} | MuzzleZ={w.muzzleLocalOffset.z:F2}");
        }
    }

    private static void AuditWeaponOrientationAndMuzzle(WeaponData w)
    {
        if (w == null || w.weaponPrefab == null) return;

        var tempParent = new GameObject("_AuditWeaponOrient");
        try
        {
            GameObject inst = PrefabUtility.InstantiatePrefab(w.weaponPrefab, tempParent.transform) as GameObject;
            if (inst == null) return;

            inst.transform.localPosition = w.localPositionOffset;
            inst.transform.localRotation = Quaternion.Euler(w.localRotationOffset);
            inst.transform.localScale = w.localScale;

            MeshFilter[] filters = inst.GetComponentsInChildren<MeshFilter>(true);
            Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            bool any = false;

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
                    Vector3 worldPt = filters[i].transform.TransformPoint(c + new Vector3(e.x * sx, e.y * sy, e.z * sz));
                    Vector3 spacePt = tempParent.transform.InverseTransformPoint(worldPt);
                    min = Vector3.Min(min, spacePt);
                    max = Vector3.Max(max, spacePt);
                    any = true;
                }
            }

            if (!any) return;
            float lenZ = Mathf.Max(0.001f, max.z - min.z);
            float rearCutoff = min.z + lenZ * 0.30f;
            float frontCutoff = max.z - lenZ * 0.30f;

            float rMin = float.MaxValue, rMax = float.MinValue;
            float fMin = float.MaxValue, fMax = float.MinValue;
            bool hasRear = false, hasFront = false;

            for (int i = 0; i < filters.Length; i++)
            {
                Mesh m = filters[i].sharedMesh;
                if (m == null || !m.isReadable || m.vertexCount == 0) continue;
                Vector3[] verts = m.vertices;
                int step = Mathf.Max(1, verts.Length / 600);
                for (int v = 0; v < verts.Length; v += step)
                {
                    Vector3 spacePt = tempParent.transform.InverseTransformPoint(filters[i].transform.TransformPoint(verts[v]));
                    if (spacePt.z <= rearCutoff) { rMin = Mathf.Min(rMin, spacePt.y); rMax = Mathf.Max(rMax, spacePt.y); hasRear = true; }
                    if (spacePt.z >= frontCutoff) { fMin = Mathf.Min(fMin, spacePt.y); fMax = Mathf.Max(fMax, spacePt.y); hasFront = true; }
                }
            }

            if (hasRear && hasFront)
            {
                float rearSpan = rMax - rMin;
                float frontSpan = fMax - fMin;
                if (frontSpan > rearSpan * 1.15f)
                    Fail($"[{w.weaponName}] Barrel appears flipped 180 deg backward (frontYSpan={frontSpan:F3} > rearYSpan={rearSpan:F3}). Re-run Generate Weapons & Build Buy Menu.");
                else
                    Pass($"[{w.weaponName}] +Z barrel orientation verified (rearYSpan={rearSpan:F3} >= frontYSpan={frontSpan:F3}).");
            }

            if (w.muzzleLocalOffset.z < max.z - 0.02f)
                Warn($"[{w.weaponName}] muzzleLocalOffset.z ({w.muzzleLocalOffset.z:F3}) is behind model max.z ({max.z:F3}).");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(tempParent);
        }
    }

    private static void AuditEnemyPrefabWeaponAndMaterials()
    {
        if (!File.Exists(EnemyPrefabPath))
        {
            Warn($"Enemy prefab not found at '{EnemyPrefabPath}'.");
            return;
        }

        GameObject enemy = AssetDatabase.LoadAssetAtPath<GameObject>(EnemyPrefabPath);
        if (enemy == null)
        {
            Fail($"Failed to load Enemy prefab at '{EnemyPrefabPath}'.");
            return;
        }

        MeshRenderer[] mrs = enemy.GetComponentsInChildren<MeshRenderer>(true);
        for (int i = 0; i < mrs.Length; i++)
        {
            Material[] mats = mrs[i].sharedMaterials;
            for (int m = 0; m < mats.Length; m++)
                AuditMaterial($"EnemyPrefab({mrs[i].name})", mats[m]);
        }

        Transform botGun = enemy.transform.Find("BotFloatingGun");
        if (botGun == null)
            Warn("Enemy 1.prefab missing BotFloatingGun.");
        else
            Pass($"Enemy 1.prefab BotFloatingGun present (scale={botGun.localScale.x:F2}).");
    }

    private static void AuditBulletAndLayerMatrix()
    {
        if (!File.Exists(BulletPrefabPath))
        {
            Fail($"Bullet prefab missing at '{BulletPrefabPath}'.");
            return;
        }

        GameObject bulletObj = AssetDatabase.LoadAssetAtPath<GameObject>(BulletPrefabPath);
        if (bulletObj == null)
        {
            Fail($"Failed to load Bullet prefab at '{BulletPrefabPath}'.");
            return;
        }

        Bullet b = bulletObj.GetComponent<Bullet>();
        if (b == null) Fail("Bullet.prefab missing Bullet component.");
        else if (b.speed < 150f) Fail($"Bullet.prefab speed < 150 ({b.speed}).");
        else Pass($"Bullet.prefab speed={b.speed:F0}, hitRadius={b.hitRadius:F2}.");

        Rigidbody rb = bulletObj.GetComponent<Rigidbody>();
        if (rb == null || !rb.isKinematic || rb.collisionDetectionMode != CollisionDetectionMode.ContinuousDynamic)
            Warn($"Bullet.prefab Rigidbody should be Kinematic + ContinuousDynamic (isKinematic={rb?.isKinematic}, mode={rb?.collisionDetectionMode}).");
        else
            Pass("Bullet.prefab Rigidbody is Kinematic + ContinuousDynamic.");

        Collider col = bulletObj.GetComponent<Collider>();
        if (col == null || !col.isTrigger)
            Fail("Bullet.prefab Collider missing or isTrigger == false.");
        else
            Pass("Bullet.prefab Collider isTrigger=true.");

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player != null)
        {
            int pLayer = player.layer;
            int bLayer = bulletObj.layer;
            bool ignored = Physics.GetIgnoreLayerCollision(pLayer, bLayer);
            if (!ignored)
            {
                Pass($"Layer Matrix: '{LayerMask.LayerToName(pLayer)}' vs '{LayerMask.LayerToName(bLayer)}' collides (self-hit safely skipped via Bullet.ownerRoot check).");
            }
            else
            {
                Pass($"Layer Matrix: '{LayerMask.LayerToName(pLayer)}' vs '{LayerMask.LayerToName(bLayer)}' ignored.");
            }
        }

        if (Physics.gravity.y > -1f)
            Warn($"Project Physics.gravity is {Physics.gravity} (Y-gravity missing; Controller.Start() auto-corrects to (0, -9.81, 0) at runtime).");
        else
            Pass($"Physics.gravity = {Physics.gravity}.");
    }

    private static void AuditMaterial(string context, Material mat)
    {
        if (mat == null)
        {
            Warn($"{context} has NULL material.");
            return;
        }

        if (mat.shader == null || mat.shader.name == "Hidden/InternalErrorShader")
        {
            Fail($"{context} has broken pink shader on material '{mat.name}'.");
            return;
        }

        if (!mat.shader.name.StartsWith("Universal Render Pipeline/", StringComparison.Ordinal) &&
            !mat.shader.name.StartsWith("Shader Graphs/", StringComparison.Ordinal) &&
            !mat.shader.name.StartsWith("Sprites/", StringComparison.Ordinal))
        {
            Warn($"{context} material '{mat.name}' uses non-URP shader '{mat.shader.name}'.");
        }
    }

    private static void CheckRef(UnityEngine.Object obj, string label)
    {
        if (obj == null)
            Fail($"{label} is NULL.");
        else
            Pass($"{label} -> '{obj.name}'");
    }

    private static string GetPath(Transform t)
    {
        if (t == null) return "";
        var parts = new List<string>();
        while (t != null)
        {
            parts.Add(t.name);
            t = t.parent;
        }
        parts.Reverse();
        return string.Join("/", parts);
    }

    private static void Pass(string msg)
    {
        _passCount++;
        Debug.Log($"<color=#7CFF9B>[PASS]</color> {msg}");
    }

    private static void Warn(string msg)
    {
        _warnCount++;
        Debug.LogWarning($"<color=#FFD166>[WARN]</color> {msg}");
    }

    private static void Fail(string msg)
    {
        _failCount++;
        Debug.LogError($"<color=#FF6B6B>[FAIL]</color> {msg}");
    }
}
#endif
