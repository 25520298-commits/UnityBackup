using System;
using System.Collections.Generic;
using GameClient.Networking;
using Unity.Cinemachine;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Read-Only Pre-Demo Health Check tool.
/// Scans the currently open Scene and WeaponData assets without modifying or saving anything.
/// </summary>
public static class PreDemoHealthCheck
{
    private static readonly HashSet<string> OptionalNullFields = new HashSet<string>(StringComparer.Ordinal)
    {
        "m_Script",
        "remotePlayersRoot",
        "sensitivitySlider",
        "sensitivityValueText",
        "trainingMenuPanel",
        "bulletVisualPrefab",
        "targetCamera",
        "runAudioSource",
        "runClip",
        "muzzleFlash",
        "weaponVisualPrefab"
    };

    private static readonly Type[] KeyComponentTypes =
    {
        typeof(LoginUI),
        typeof(MainMenuUI),
        typeof(GameManager),
        typeof(Shooting),
        typeof(TrainingManager),
        typeof(NakamaManager),
        typeof(NakamaMatchSync),
        typeof(MatchGameplayBridge),
        typeof(MatchHUDController)
    };

    [MenuItem("Tools/Pre-Demo/Run Health Check (Active Scene)")]
    public static void RunHealthCheckOnActiveScene()
    {
        Scene activeScene = SceneManager.GetActiveScene();
        int criticalCount = 0;
        int warningCount = 0;

        Debug.Log($"<color=cyan>=== PRE-DEMO HEALTH CHECK: {activeScene.name} ({activeScene.path}) ===</color>");

        // 1 & 2. Missing Scripts & Missing Prefabs across all GameObjects in active scene
        GameObject[] allObjects = UnityEngine.Object.FindObjectsByType<GameObject>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        for (int i = 0; i < allObjects.Length; i++)
        {
            GameObject go = allObjects[i];
            if (go == null || go.scene != activeScene)
                continue;

            int missingScripts = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go);
            if (missingScripts > 0)
            {
                criticalCount++;
                Debug.LogError($"[CRITICAL][MissingScript] '{GetHierarchyPath(go.transform)}' has {missingScripts} missing script(s).", go);
            }

            if (PrefabUtility.IsPrefabAssetMissing(go))
            {
                criticalCount++;
                Debug.LogError($"[CRITICAL][MissingPrefab] '{GetHierarchyPath(go.transform)}' has a missing prefab asset.", go);
            }
        }

        // 3. Null serialized references on key components
        for (int t = 0; t < KeyComponentTypes.Length; t++)
        {
            Type compType = KeyComponentTypes[t];
            UnityEngine.Object[] comps = UnityEngine.Object.FindObjectsByType(
                compType, FindObjectsInactive.Include, FindObjectsSortMode.None);

            for (int c = 0; c < comps.Length; c++)
            {
                Component comp = comps[c] as Component;
                if (comp == null || comp.gameObject.scene != activeScene)
                    continue;

                SerializedObject so = new SerializedObject(comp);
                SerializedProperty prop = so.GetIterator();
                bool enterChildren = true;
                while (prop.NextVisible(enterChildren))
                {
                    enterChildren = false;
                    if (prop.propertyType != SerializedPropertyType.ObjectReference)
                        continue;
                    if (prop.objectReferenceValue != null)
                        continue;

                    if (OptionalNullFields.Contains(prop.name))
                    {
                        warningCount++;
                        Debug.LogWarning($"[WARNING][OptionalNull] {compType.Name}.{prop.name} on '{GetHierarchyPath(comp.transform)}' is null (runtime fallback expected).", comp);
                    }
                    else
                    {
                        criticalCount++;
                        Debug.LogError($"[CRITICAL][NullRef] {compType.Name}.{prop.name} on '{GetHierarchyPath(comp.transform)}' is null!", comp);
                    }
                }
            }
        }

        // 4. Convex MeshCollider check on Environment layer
        int envLayer = LayerMask.NameToLayer("Environment");
        MeshCollider[] meshColliders = UnityEngine.Object.FindObjectsByType<MeshCollider>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < meshColliders.Length; i++)
        {
            MeshCollider mc = meshColliders[i];
            if (mc == null || mc.gameObject.scene != activeScene)
                continue;
            if (mc.convex && (envLayer < 0 || mc.gameObject.layer == envLayer))
            {
                criticalCount++;
                Debug.LogError($"[CRITICAL][ConvexCollider] MeshCollider on '{GetHierarchyPath(mc.transform)}' has convex = true!", mc);
            }
        }

        // 5. SpawnPointMarker, Player, and Enemy floor raycast check
        SpawnPointMarker[] markers = UnityEngine.Object.FindObjectsByType<SpawnPointMarker>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < markers.Length; i++)
        {
            SpawnPointMarker m = markers[i];
            if (m == null || m.gameObject.scene != activeScene)
                continue;
            if (!HasFloorBelow(m.transform.position, m.transform.root))
            {
                criticalCount++;
                Debug.LogError($"[CRITICAL][SpawnFloor] SpawnPointMarker '{m.name}' at {m.transform.position} has no collider below!", m);
            }
        }

        GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
        if (playerObj != null && playerObj.scene == activeScene)
        {
            if (!HasFloorBelow(playerObj.transform.position, playerObj.transform.root))
            {
                warningCount++;
                Debug.LogWarning($"[WARNING][PlayerFloor] Player '{playerObj.name}' at {playerObj.transform.position} has no floor collider directly below.", playerObj);
            }
        }

        EnemyController[] bots = UnityEngine.Object.FindObjectsByType<EnemyController>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < bots.Length; i++)
        {
            EnemyController bot = bots[i];
            if (bot == null || bot.gameObject.scene != activeScene)
                continue;
            if (!HasFloorBelow(bot.transform.position, bot.transform.root))
            {
                warningCount++;
                Debug.LogWarning($"[WARNING][BotFloor] Bot '{bot.name}' at {bot.transform.position} has no floor collider directly below.", bot);
            }
        }

        // 6. CinemachineDeoccluder check
        CinemachineDeoccluder[] deoccluders = UnityEngine.Object.FindObjectsByType<CinemachineDeoccluder>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < deoccluders.Length; i++)
        {
            CinemachineDeoccluder dec = deoccluders[i];
            if (dec == null || dec.gameObject.scene != activeScene)
                continue;
            if (envLayer >= 0 && (dec.CollideAgainst.value & (1 << envLayer)) == 0)
            {
                warningCount++;
                Debug.LogWarning($"[WARNING][CameraDeoccluder] '{dec.name}' CollideAgainst does not include 'Environment' layer.", dec);
            }
            if (!string.Equals(dec.IgnoreTag, "Player", StringComparison.Ordinal))
            {
                warningCount++;
                Debug.LogWarning($"[WARNING][CameraDeoccluder] '{dec.name}' IgnoreTag is '{dec.IgnoreTag}' (expected 'Player').", dec);
            }
        }

        // 7. URP Material / Shader check on active scene Renderers
        Renderer[] renderers = UnityEngine.Object.FindObjectsByType<Renderer>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        HashSet<Material> checkedMats = new HashSet<Material>();
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null || r.gameObject.scene != activeScene)
                continue;
            Material[] mats = r.sharedMaterials;
            for (int m = 0; m < mats.Length; m++)
            {
                Material mat = mats[m];
                if (mat == null || !checkedMats.Add(mat))
                    continue;
                Shader sh = mat.shader;
                if (sh == null || string.Equals(sh.name, "Hidden/InternalErrorShader", StringComparison.Ordinal))
                {
                    criticalCount++;
                    Debug.LogError($"[CRITICAL][Shader] Material '{mat.name}' on '{r.name}' has a missing/error shader!", mat);
                }
                else if (string.Equals(sh.name, "Standard", StringComparison.Ordinal))
                {
                    criticalCount++;
                    Debug.LogError($"[CRITICAL][URPShader] Material '{mat.name}' on '{r.name}' uses Built-in 'Standard' shader (will render pink in URP)!", mat);
                }
            }
        }

        // 8. WeaponData assets audit
        string[] weaponGuids = AssetDatabase.FindAssets("t:WeaponData", new[] { "Assets/ScriptableObjects/Weapons" });
        if (weaponGuids.Length == 0)
        {
            warningCount++;
            Debug.LogWarning("[WARNING][WeaponData] No WeaponData assets found in Assets/ScriptableObjects/Weapons.");
        }
        for (int i = 0; i < weaponGuids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(weaponGuids[i]);
            WeaponData wd = AssetDatabase.LoadAssetAtPath<WeaponData>(path);
            if (wd == null)
                continue;

            if (wd.weaponPrefab == null)
            {
                criticalCount++;
                Debug.LogError($"[CRITICAL][WeaponData] '{wd.name}' is missing weaponPrefab!", wd);
            }
            if (wd.damage <= 0)
            {
                criticalCount++;
                Debug.LogError($"[CRITICAL][WeaponData] '{wd.name}' has invalid damage={wd.damage}!", wd);
            }
            if (wd.bulletSpeed <= 0f)
            {
                criticalCount++;
                Debug.LogError($"[CRITICAL][WeaponData] '{wd.name}' has invalid bulletSpeed={wd.bulletSpeed}!", wd);
            }
            if (wd.muzzleLocalOffset.sqrMagnitude <= 0.0001f)
            {
                warningCount++;
                Debug.LogWarning($"[WARNING][WeaponData] '{wd.name}' has near-zero muzzleLocalOffset.", wd);
            }
            if (wd.fireClip == null || wd.reloadClip == null)
            {
                warningCount++;
                Debug.LogWarning($"[WARNING][WeaponData] '{wd.name}' is missing fireClip or reloadClip.", wd);
            }
        }

        string summaryColor = criticalCount > 0 ? "red" : (warningCount > 0 ? "yellow" : "green");
        Debug.Log($"<color={summaryColor}>=== PRE-DEMO HEALTH CHECK DONE: {criticalCount} CRITICAL, {warningCount} WARNING(s) ===</color>");
    }

    private static bool HasFloorBelow(Vector3 pos, Transform ignoreRoot)
    {
        Vector3 origin = pos + Vector3.up * 2.0f;
        RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 12.0f, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hits.Length; i++)
        {
            Collider col = hits[i].collider;
            if (col == null) continue;
            if (ignoreRoot != null && (col.transform == ignoreRoot || col.transform.IsChildOf(ignoreRoot)))
                continue;
            return true;
        }
        return false;
    }

    private static string GetHierarchyPath(Transform tr)
    {
        if (tr == null) return string.Empty;
        string path = tr.name;
        while (tr.parent != null)
        {
            tr = tr.parent;
            path = tr.name + "/" + path;
        }
        return path;
    }
}
