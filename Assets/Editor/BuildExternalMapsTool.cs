#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using Unity.AI.Navigation;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// Sets up playable map scenes strictly from the two read-only glTF asset folders
/// under Assets/MapAssets/ without altering any source assets, existing scenes, or gameplay scripts.
/// </summary>
public static class BuildExternalMapsTool
{
    private const string TemplateScenePath = "Assets/Scenes/TestPlace.unity";

    private const string DesertGltfPath = "Assets/MapAssets/desert_arena_environment__low_poly_game_asset/scene.gltf";
    private const string DesertScenePath = "Assets/Scenes/Map_DesertArena.unity";

    private const string CsGltfPath = "Assets/MapAssets/cs_death_match_map_minecraft/scene.gltf";
    private const string CsScenePath = "Assets/Scenes/Map_CSDeathmatch.unity";

    private struct MapSpec
    {
        public string label;
        public string gltfPath;
        public string targetScenePath;
        public float uniformScale;
    }

    private static MapSpec DesertSpec => new MapSpec
    {
        label = "Desert Arena",
        gltfPath = DesertGltfPath,
        targetScenePath = DesertScenePath,
        uniformScale = 10.5f
    };

    private static MapSpec CsDeathmatchSpec => new MapSpec
    {
        label = "CS Deathmatch Minecraft",
        gltfPath = CsGltfPath,
        targetScenePath = CsScenePath,
        uniformScale = 2.4f
    };

    [MenuItem("Tools/Maps/Setup Both Maps (Desert Arena + CS Deathmatch)", priority = 10)]
    public static void SetupBothMaps()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        bool ok1 = BuildMapScene(DesertSpec);
        bool ok2 = BuildMapScene(CsDeathmatchSpec);

        if (ok1 && ok2)
            AuditExternalMapScenesInternal();
    }

    [MenuItem("Tools/Maps/Setup Desert Arena (Map_DesertArena.unity)", priority = 20)]
    public static void SetupDesertArenaOnly()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        if (BuildMapScene(DesertSpec))
            AuditSingleMapScene(DesertSpec.targetScenePath, DesertSpec.label);
    }

    [MenuItem("Tools/Maps/Setup CS Deathmatch (Map_CSDeathmatch.unity)", priority = 21)]
    public static void SetupCsDeathmatchOnly()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        if (BuildMapScene(CsDeathmatchSpec))
            AuditSingleMapScene(CsDeathmatchSpec.targetScenePath, CsDeathmatchSpec.label);
    }

    [MenuItem("Tools/Maps/Audit External Map Scenes", priority = 40)]
    public static void AuditExternalMapScenes()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        AuditExternalMapScenesInternal();
    }

    private static void AuditExternalMapScenesInternal()
    {
        int totalIssues = 0;
        if (File.Exists(DesertScenePath))
            totalIssues += AuditSingleMapScene(DesertScenePath, DesertSpec.label);
        else
            Debug.LogWarning($"[BuildExternalMapsTool] Scene not found yet: {DesertScenePath}");

        if (File.Exists(CsScenePath))
            totalIssues += AuditSingleMapScene(CsScenePath, CsDeathmatchSpec.label);
        else
            Debug.LogWarning($"[BuildExternalMapsTool] Scene not found yet: {CsScenePath}");

        if (totalIssues == 0)
            Debug.Log("<color=#7CFF9B>[MapAudit] ALL EXTERNAL MAP SCENES PASSED WITH 0 ISSUES.</color>");
        else
            Debug.LogError($"[MapAudit] COMPLETED WITH {totalIssues} ISSUE(S).");
    }

    private static bool BuildMapScene(MapSpec spec)
    {
        if (!File.Exists(TemplateScenePath))
        {
            Debug.LogError($"[BuildExternalMapsTool] Template scene missing at '{TemplateScenePath}'.");
            return false;
        }

        if (!File.Exists(spec.gltfPath))
        {
            Debug.LogError($"[BuildExternalMapsTool] glTF file missing on disk at '{spec.gltfPath}'.");
            return false;
        }

        // Open TestPlace as template and immediately save to the new scene path (never modifies TestPlace.unity)
        Scene scene = EditorSceneManager.OpenScene(TemplateScenePath, OpenSceneMode.Single);
        EditorSceneManager.SaveScene(scene, spec.targetScenePath);

        // Load glTF AFTER OpenScene so EditorSettings.m_ForceAssetUnloadAndGCOnSceneLoad never unloads it
        GameObject mapAsset = AssetDatabase.LoadAssetAtPath<GameObject>(spec.gltfPath);
        if (mapAsset == null)
        {
            Debug.LogError($"[BuildExternalMapsTool] Failed to load glTF asset at '{spec.gltfPath}'. Wait for Unity import to finish and retry.");
            return false;
        }

        // 1. Remove old TrainingGroundArena and pre-placed bots from cloned scene
        GameObject oldArena = GameObject.Find("TrainingGroundArena");
        if (oldArena != null) Object.DestroyImmediate(oldArena);

        GameObject oldMapRoot = GameObject.Find("MapEnvironmentRoot");
        if (oldMapRoot != null) Object.DestroyImmediate(oldMapRoot);

        EnemyController[] oldBots = Object.FindObjectsByType<EnemyController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < oldBots.Length; i++)
        {
            if (oldBots[i] != null)
                Object.DestroyImmediate(oldBots[i].gameObject);
        }

        // 2. Instantiate read-only map prefab/glTF inside MapEnvironmentRoot
        // PRESERVE native glTF prefab rotation & scale so Z-up/Y-up Sketchfab imports stay flat on XZ!
        int envLayer = LayerMask.NameToLayer("Environment");
        if (envLayer < 0) envLayer = 0;

        GameObject envRoot = new GameObject("MapEnvironmentRoot");
        envRoot.layer = envLayer;
        envRoot.transform.position = Vector3.zero;
        envRoot.transform.rotation = Quaternion.identity;
        envRoot.transform.localScale = Vector3.one * spec.uniformScale;

        GameObject mapInstance = PrefabUtility.InstantiatePrefab(mapAsset, envRoot.transform) as GameObject;
        if (mapInstance == null)
            mapInstance = Object.Instantiate(mapAsset, envRoot.transform);
        mapInstance.transform.localPosition = Vector3.zero;

        // Self-verify flat XZ orientation and snap center to (0,0), floor base to Y=0
        EnsureMapHorizontalOnXZ(envRoot);
        Bounds alignedBounds = ComputeCombinedWorldBounds(envRoot);
        envRoot.transform.position += new Vector3(-alignedBounds.center.x, -alignedBounds.min.y, -alignedBounds.center.z);
        Bounds finalBounds = ComputeCombinedWorldBounds(envRoot);

        Debug.Log($"[BuildExternalMapsTool] '{spec.label}' Orientation -> rootRot={envRoot.transform.localEulerAngles}, mapRot={mapInstance.transform.localEulerAngles}, worldSize={finalBounds.size}");

        // 3. Attach non-convex MeshColliders, static flags, and Environment layer
        int colliderCount = ConfigureStaticEnvironmentAndColliders(envRoot, envLayer, out float mapMaxY);
        Physics.SyncTransforms();

        // 4. Configure Player physics and raycast-verified safe spawn point
        Vector3 spawnPos = PlacePlayerSafely(envRoot.transform, envLayer, mapMaxY);

        // 5. Configure CinemachineDeoccluder, Main Camera near clip, and Unity lighting
        ConfigureCameraAndLighting(envLayer);

        // 6. Bake NavMeshSurface and sync TrainingManager groundLayer
        NavMeshSurface surface = envRoot.AddComponent<NavMeshSurface>();
        surface.collectObjects = CollectObjects.Children;
        surface.layerMask = 1 << envLayer;
        surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
        surface.BuildNavMesh();

        TrainingManager tm = Object.FindFirstObjectByType<TrainingManager>(FindObjectsInactive.Include);
        if (tm != null)
        {
            var tmSo = new SerializedObject(tm);
            tmSo.FindProperty("groundLayer").intValue = 1 << envLayer;
            tmSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(tm);
        }

        EnsureSceneInBuildSettings(spec.targetScenePath);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, spec.targetScenePath);

        Debug.Log($"[BuildExternalMapsTool] Built '{spec.label}' at '{spec.targetScenePath}' | Colliders={colliderCount} | Spawn={spawnPos} | EnvLayer={envLayer} ({LayerMask.LayerToName(envLayer)})");
        return true;
    }

    private static void EnsureMapHorizontalOnXZ(GameObject envRoot)
    {
        Bounds initial = ComputeCombinedWorldBounds(envRoot);
        if (initial.size.y <= initial.size.x && initial.size.y <= initial.size.z)
            return;

        // Map is standing vertically — test -90 deg vs +90 deg around X and pick right-side-up on XZ
        Quaternion bestRot = Quaternion.Euler(-90f, 0f, 0f);
        float bestScore = float.MinValue;
        Quaternion[] candidates = { Quaternion.Euler(-90f, 0f, 0f), Quaternion.Euler(90f, 0f, 0f) };

        for (int c = 0; c < candidates.Length; c++)
        {
            envRoot.transform.localRotation = candidates[c];
            Bounds b = ComputeCombinedWorldBounds(envRoot);
            if (b.size.y > b.size.x || b.size.y > b.size.z)
                continue;

            // Find mesh with largest XZ footprint; on a right-side-up map, the ground plane sits BELOW center.y
            float largestArea = 0f;
            float groundCenterY = b.center.y;
            MeshRenderer[] mrs = envRoot.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < mrs.Length; i++)
            {
                float area = mrs[i].bounds.size.x * mrs[i].bounds.size.z;
                if (area > largestArea)
                {
                    largestArea = area;
                    groundCenterY = mrs[i].bounds.center.y;
                }
            }

            float score = b.center.y - groundCenterY;
            if (score > bestScore)
            {
                bestScore = score;
                bestRot = candidates[c];
            }
        }

        envRoot.transform.localRotation = bestRot;
    }

    private static Bounds ComputeCombinedWorldBounds(GameObject root)
    {
        MeshRenderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(true);
        if (renderers == null || renderers.Length == 0)
            return new Bounds(root.transform.position, Vector3.one * 10f);

        Bounds b = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            b.Encapsulate(renderers[i].bounds);
        return b;
    }

    private static int ConfigureStaticEnvironmentAndColliders(GameObject envRoot, int envLayer, out float maxWorldY)
    {
        maxWorldY = 20f;
        int addedColliders = 0;

        StaticEditorFlags staticFlags =
            StaticEditorFlags.ContributeGI |
            StaticEditorFlags.OccluderStatic |
            StaticEditorFlags.OccludeeStatic |
            StaticEditorFlags.BatchingStatic;

        Transform[] all = envRoot.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            GameObject go = all[i].gameObject;
            go.layer = envLayer;
            GameObjectUtility.SetStaticEditorFlags(go, staticFlags);

            // Strip any stray Box/Sphere/Capsule colliders that create giant enclosing wireframe boxes
            Collider[] nonMeshCols = go.GetComponents<Collider>();
            for (int c = 0; c < nonMeshCols.Length; c++)
            {
                if (!(nonMeshCols[c] is MeshCollider))
                    Object.DestroyImmediate(nonMeshCols[c]);
            }

            if (!go.TryGetComponent<MeshFilter>(out var mf) || mf.sharedMesh == null || mf.sharedMesh.vertexCount < 3)
                continue;

            Vector3 worldSize = Vector3.zero;
            if (go.TryGetComponent<MeshRenderer>(out var mr))
            {
                worldSize = mr.bounds.size;
                if (mr.bounds.max.y > maxWorldY)
                    maxWorldY = mr.bounds.max.y;
            }

            if (ShouldSkipDecorativeCollider(go.name, worldSize))
            {
                Collider existing = go.GetComponent<Collider>();
                if (existing != null) Object.DestroyImmediate(existing);
                continue;
            }

            MeshCollider mc = go.GetComponent<MeshCollider>();
            if (mc == null)
                mc = go.AddComponent<MeshCollider>();

            mc.sharedMesh = mf.sharedMesh;
            mc.convex = false;
            mc.isTrigger = false;
            EditorUtility.SetDirty(mc);
            addedColliders++;
        }

        return addedColliders;
    }

    private static bool ShouldSkipDecorativeCollider(string objName, Vector3 worldSize)
    {
        if (string.IsNullOrEmpty(objName)) return false;

        string[] skipTokens =
        {
            "leaf", "leaves", "foliage", "grass", "wire", "cable",
            "decal", "fx", "particle", "bottm", "bottom"
        };

        for (int i = 0; i < skipTokens.Length; i++)
        {
            if (objName.IndexOf(skipTokens[i], StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }

        if (worldSize != Vector3.zero && worldSize.magnitude < 0.8f && worldSize.y < 0.35f)
            return true;

        return false;
    }

    private static Vector3 PlacePlayerSafely(Transform envRoot, int envLayer, float mapMaxY)
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
        {
            Debug.LogWarning("[BuildExternalMapsTool] Player (Tag='Player') not found in scene.");
            return Vector3.up * 5f;
        }

        if (player.TryGetComponent<Rigidbody>(out var rb))
        {
            rb.useGravity = false;
            rb.collisionDetectionMode = CollisionDetectionMode.Continuous;
            rb.constraints = RigidbodyConstraints.FreezeRotation;
            EditorUtility.SetDirty(rb);
        }

        Collider playerCol = player.GetComponent<Collider>();
        float halfHeight = playerCol != null ? Mathf.Max(2.0f, playerCol.bounds.extents.y) : 5.0f;
        float capsuleRadius = playerCol != null
            ? Mathf.Clamp(Mathf.Min(playerCol.bounds.extents.x, playerCol.bounds.extents.z) * 0.9f, 0.5f, 3.0f)
            : 2.0f;

        int envMask = 1 << envLayer;
        float rayStartY = mapMaxY + 25f;
        float rayDist = rayStartY + 100f;

        float[] radii = { 0f, 6f, 12f, 18f, 25f, 34f, 45f };
        Vector3 bestOpenSpawn = Vector3.zero;
        bool foundOpen = false;
        Vector3 bestInteriorSpawn = Vector3.zero;
        bool foundInterior = false;

        for (int r = 0; r < radii.Length && !foundOpen; r++)
        {
            int angleSteps = radii[r] <= 0.01f ? 1 : 8;
            for (int a = 0; a < angleSteps; a++)
            {
                float rad = (a * 360f / angleSteps) * Mathf.Deg2Rad;
                float x = Mathf.Cos(rad) * radii[r];
                float z = Mathf.Sin(rad) * radii[r];

                RaycastHit[] hits = Physics.RaycastAll(
                    new Vector3(x, rayStartY, z),
                    Vector3.down,
                    rayDist,
                    envMask,
                    QueryTriggerInteraction.Ignore);

                if (hits == null || hits.Length == 0) continue;
                Array.Sort(hits, (h1, h2) => h1.distance.CompareTo(h2.distance));

                for (int h = 0; h < hits.Length; h++)
                {
                    RaycastHit hit = hits[h];
                    if (Vector3.Angle(hit.normal, Vector3.up) > 20f)
                        continue;

                    // Compute ceiling headroom directly above this hit
                    float headroom = h == 0 ? 100f : (hits[h - 1].point.y - hit.point.y);
                    if (headroom < halfHeight * 2.35f)
                        continue;

                    Vector3 candidatePos = new Vector3(hit.point.x, hit.point.y + halfHeight + 0.15f, hit.point.z);
                    Vector3 capBottom = candidatePos - Vector3.up * Mathf.Max(0.2f, halfHeight - capsuleRadius);
                    Vector3 capTop = candidatePos + Vector3.up * Mathf.Max(0.2f, halfHeight - capsuleRadius);

                    if (Physics.CheckCapsule(capBottom, capTop, capsuleRadius, envMask, QueryTriggerInteraction.Ignore))
                        continue;

                    if (h == 0)
                    {
                        bestOpenSpawn = candidatePos;
                        foundOpen = true;
                        break;
                    }

                    if (!foundInterior)
                    {
                        bestInteriorSpawn = candidatePos;
                        foundInterior = true;
                    }
                }

                if (foundOpen) break;
            }
        }

        Vector3 chosenSpawn = foundOpen
            ? bestOpenSpawn
            : (foundInterior ? bestInteriorSpawn : new Vector3(0f, halfHeight + 1.0f, 0f));

        player.transform.position = chosenSpawn;
        player.transform.rotation = Quaternion.identity;
        EditorUtility.SetDirty(player);

        // Create/update MapSafeSpawnPoint and bind GetHit.spawnPoint
        GameObject spawnObj = GameObject.Find("MapSafeSpawnPoint");
        if (spawnObj == null)
            spawnObj = new GameObject("MapSafeSpawnPoint");
        spawnObj.transform.position = chosenSpawn;
        spawnObj.transform.rotation = Quaternion.identity;
        EditorUtility.SetDirty(spawnObj);

        if (player.TryGetComponent<GetHit>(out var getHit))
        {
            var ghSo = new SerializedObject(getHit);
            ghSo.FindProperty("spawnPoint").objectReferenceValue = spawnObj.transform;
            ghSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(getHit);
        }

        return chosenSpawn;
    }

    private static void ConfigureCameraAndLighting(int envLayer)
    {
        int envMask = 1 << envLayer;

        CinemachineCamera[] vcams = Object.FindObjectsByType<CinemachineCamera>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        for (int i = 0; i < vcams.Length; i++)
        {
            CinemachineCamera vcam = vcams[i];
            if (vcam == null) continue;

            CinemachineDeoccluder deoccluder = vcam.GetComponent<CinemachineDeoccluder>();
            if (deoccluder == null)
                deoccluder = vcam.gameObject.AddComponent<CinemachineDeoccluder>();

            // Collide ONLY against Environment (excludes Player, Bullet, Ignore Raycast, UI)
            deoccluder.CollideAgainst = envMask;
            deoccluder.IgnoreTag = "Player";
            deoccluder.TransparentLayers = 0;
            deoccluder.MinimumDistanceFromTarget = 1.5f;

            var ao = deoccluder.AvoidObstacles;
            ao.Enabled = true;
            ao.DistanceLimit = 0f;
            ao.MinimumOcclusionTime = 0f;
            ao.CameraRadius = 0.35f;
            ao.Strategy = CinemachineDeoccluder.ObstacleAvoidance.ResolutionStrategy.PullCameraForward;
            ao.MaximumEffort = 5;
            ao.SmoothingTime = 0f;
            ao.Damping = 0.3f;
            ao.DampingWhenOccluded = 0f;
            deoccluder.AvoidObstacles = ao;

            EditorUtility.SetDirty(deoccluder);
        }

        if (Camera.main != null)
        {
            Camera.main.nearClipPlane = 0.08f;
            EditorUtility.SetDirty(Camera.main);
        }

        // Standard Unity Directional Light + Trilight Ambient (no new material/texture assets)
        Light dirLight = null;
        Light[] lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < lights.Length; i++)
        {
            if (lights[i].type == LightType.Directional)
            {
                dirLight = lights[i];
                break;
            }
        }

        if (dirLight == null)
        {
            var lightGo = new GameObject("Directional Light");
            dirLight = lightGo.AddComponent<Light>();
            dirLight.type = LightType.Directional;
        }

        dirLight.color = new Color(1.0f, 0.96f, 0.89f);
        dirLight.intensity = 1.35f;
        dirLight.shadows = LightShadows.Soft;
        dirLight.transform.rotation = Quaternion.Euler(48f, -32f, 0f);
        EditorUtility.SetDirty(dirLight);

        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.68f, 0.78f, 0.90f);
        RenderSettings.ambientEquatorColor = new Color(0.54f, 0.52f, 0.48f);
        RenderSettings.ambientGroundColor = new Color(0.32f, 0.29f, 0.25f);
    }

    private static void EnsureSceneInBuildSettings(string scenePath)
    {
        EditorBuildSettingsScene[] existing = EditorBuildSettings.scenes;
        for (int i = 0; i < existing.Length; i++)
        {
            if (string.Equals(existing[i].path, scenePath, StringComparison.OrdinalIgnoreCase))
                return;
        }

        var updated = new List<EditorBuildSettingsScene>(existing);
        updated.Add(new EditorBuildSettingsScene(scenePath, true));
        EditorBuildSettings.scenes = updated.ToArray();
    }

    private static int AuditSingleMapScene(string scenePath, string label)
    {
        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        int issues = 0;

        // 1. Missing scripts
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                int mCount = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                if (mCount > 0)
                {
                    Debug.LogError($"[MapAudit:{label}] Missing script(s) ({mCount}) on '{t.name}'.");
                    issues++;
                }
            }
        }

        // 2. MapEnvironmentRoot colliders & URP materials
        GameObject envRoot = GameObject.Find("MapEnvironmentRoot");
        if (envRoot == null)
        {
            Debug.LogError($"[MapAudit:{label}] MapEnvironmentRoot missing.");
            return issues + 1;
        }

        MeshRenderer[] renderers = envRoot.GetComponentsInChildren<MeshRenderer>(true);
        MeshCollider[] colliders = envRoot.GetComponentsInChildren<MeshCollider>(true);
        int pinkMats = 0;

        for (int i = 0; i < renderers.Length; i++)
        {
            Material[] mats = renderers[i].sharedMaterials;
            for (int m = 0; m < mats.Length; m++)
            {
                if (mats[m] == null || mats[m].shader == null || mats[m].shader.name == "Hidden/InternalErrorShader")
                {
                    Debug.LogError($"[MapAudit:{label}] Broken/Missing material on '{renderers[i].name}'.");
                    pinkMats++;
                    issues++;
                }
            }
        }

        if (colliders.Length == 0)
        {
            Debug.LogError($"[MapAudit:{label}] No MeshColliders attached under MapEnvironmentRoot.");
            issues++;
        }

        Bounds envBounds = ComputeCombinedWorldBounds(envRoot);
        if (envBounds.size.y > envBounds.size.x || envBounds.size.y > envBounds.size.z)
        {
            Debug.LogError($"[MapAudit:{label}] Map appears vertical instead of flat XZ! Size={envBounds.size}");
            issues++;
        }

        BoxCollider[] strayBoxes = envRoot.GetComponentsInChildren<BoxCollider>(true);
        if (strayBoxes != null && strayBoxes.Length > 0)
        {
            Debug.LogError($"[MapAudit:{label}] Found {strayBoxes.Length} stray BoxCollider(s) under MapEnvironmentRoot.");
            issues++;
        }

        for (int i = 0; i < colliders.Length; i++)
        {
            if (colliders[i].convex)
            {
                Debug.LogError($"[MapAudit:{label}] MeshCollider '{colliders[i].name}' has convex=true!");
                issues++;
            }
        }

        // 3. NavMesh & Deoccluder & Camera parent check
        NavMeshSurface nav = envRoot.GetComponent<NavMeshSurface>();
        if (nav == null || nav.navMeshData == null)
        {
            Debug.LogError($"[MapAudit:{label}] NavMeshSurface missing or not baked.");
            issues++;
        }

        CinemachineCamera vcam = Object.FindFirstObjectByType<CinemachineCamera>(FindObjectsInactive.Include);
        if (vcam != null && vcam.transform.parent != null)
        {
            Debug.LogError($"[MapAudit:{label}] CinemachineCamera '{vcam.name}' is parented under '{vcam.transform.parent.name}' instead of scene root!");
            issues++;
        }

        CinemachineDeoccluder deoccluder = Object.FindFirstObjectByType<CinemachineDeoccluder>(FindObjectsInactive.Include);
        if (deoccluder == null || !deoccluder.AvoidObstacles.Enabled)
        {
            Debug.LogError($"[MapAudit:{label}] CinemachineDeoccluder missing or AvoidObstacles disabled.");
            issues++;
        }

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        Vector3 pPos = player != null ? player.transform.position : Vector3.zero;
        if (player != null)
        {
            int envLayer = LayerMask.NameToLayer("Environment");
            int envMask = envLayer >= 0 ? (1 << envLayer) : ~0;
            if (!Physics.Raycast(pPos, Vector3.down, out RaycastHit floorHit, 30f, envMask, QueryTriggerInteraction.Ignore) || floorHit.normal.y < 0.85f)
            {
                Debug.LogError($"[MapAudit:{label}] Player spawn {pPos} does not have a valid flat floor collider underneath!");
                issues++;
            }
        }

        if (issues == 0)
        {
            Debug.Log($"<color=#7CFF9B>[MapAudit:{label}] PASS -> Renderers={renderers.Length}, MeshColliders={colliders.Length}, BrokenMats={pinkMats}, PlayerSpawn={pPos}, DeoccluderLayerMask={deoccluder.CollideAgainst.value}</color>");
        }
        else
        {
            Debug.LogError($"[MapAudit:{label}] FAILED with {issues} issue(s).");
        }

        return issues;
    }
}
#endif
