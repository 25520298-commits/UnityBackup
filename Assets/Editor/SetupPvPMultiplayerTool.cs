#if UNITY_EDITOR
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using GameClient.Networking;
using TMPro;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

/// <summary>
/// Editor tool triển khai Giai đoạn 2 (Multiplayer PvP qua Nakama):
/// 1. Tạo Assets/Prefab/Characters/RemotePlayer.prefab từ SweetPotatoCharacter.prefab.
/// 2. Cấu hình Map1.unity với Player rig, Camera/HUD, NakamaMatchSync, MatchGameplayBridge và GetHit.serverControlledHealth.
/// 3. Thêm Map1.unity vào EditorBuildSettings và đồng bộ MainMenuUI.
/// </summary>
public static class SetupPvPMultiplayerTool
{
    private const string SweetPotatoPrefabPath = "Assets/Prefab/Characters/SweetPotatoCharacter.prefab";
    private const string RemotePlayerPrefabPath = "Assets/Prefab/Characters/RemotePlayer.prefab";
    private const string DefaultWeaponDataPath = "Assets/ScriptableObjects/Weapons/Weapon_AK47.asset";
    private const string FallbackGunPrefabPath = "Assets/Free Gun/Prefabs/SM_Ak47.prefab";
    private const string GunMaterialPath = "Assets/Free Gun/Materials/Props_FreeGun_M.mat";
    private const string BulletPrefabPath = "Assets/Prefab/Bullet.prefab";
    private const string BotVisorMatPath = "Assets/Art/Characters/SweetPotato/Materials/SweetPotatoBotVisorLens.mat";
    private const string RemoteVisorMatPath = "Assets/Materials/RemotePlayerVisor.mat";

    private const string TestPlaceScenePath = "Assets/Scenes/TestPlace.unity";
    private const string Map1ScenePath = "Assets/Scenes/Map1.unity";
    private const string Map1GltfPrimaryPath = "Assets/MapAssets/cs_death_match_map_minecraft/scene.gltf";
    private const string Map1GltfFallbackPath = "Assets/Scenes/MapContain/Prefab/scene.gltf";
    private const float Map1UniformScale = 3.4f;

    private const string DesertScenePath = "Assets/Scenes/Map_DesertArena.unity";
    private const string DesertGltfPrimaryPath = "Assets/MapAssets/desert_arena_environment__low_poly_game_asset/scene.gltf";
    private const float DesertUniformScale = 10.5f;

    private const string BuyMenuPrefabPath = "Assets/Prefab/UI/BuyMenuPanel.prefab";
    private const string WeaponsAssetDir = "Assets/ScriptableObjects/Weapons";
    private const string ZeroFrictionMaterialPath = "Assets/Materials/ZeroFrictionEnv.physicMaterial";
    private const bool EnableAutoTowerLaddersOnMap1 = false;
    private const string MapBoundaryLayerName = "MapBoundary";

    private const string ThemeSpritesDir = "Assets/UI/Theme/Sprites";
    private const string ThemeFontsDir = "Assets/UI/Theme/Fonts";
    private const string DamageVignetteSpritePath = ThemeSpritesDir + "/FX_DamageVignette.png";
    private const string DefaultNakamaLuaPath = @"C:\Users\datcf\NakamaBackend\data\modules\fps_match.lua";

    // Khớp 100% với MAP_SPAWN_POINTS.Map1 trong fps_match.lua (Scale 2.4x)
    private static readonly Vector4[] ServerMap1Spawns =
    {
        new Vector4(-28f, 1f, -28f,  45f),
        new Vector4( 28f, 1f, -28f, 315f),
        new Vector4( 28f, 1f,  28f, 225f),
        new Vector4(-28f, 1f,  28f, 135f),
        new Vector4(  0f, 1f, -36f,   0f),
        new Vector4( 36f, 1f,   0f, 270f),
        new Vector4(  0f, 1f,  36f, 180f),
        new Vector4(-36f, 1f,   0f,  90f)
    };

    private static readonly Vector4[] ServerMapRedSpawns =
    {
        new Vector4(-32f, 1f, -18f, 90f),
        new Vector4(-32f, 1f,   0f, 90f),
        new Vector4(-32f, 1f,  18f, 90f),
        new Vector4(-24f, 1f,  -9f, 90f)
    };

    private static readonly Vector4[] ServerMapBlueSpawns =
    {
        new Vector4( 32f, 1f, -18f, 270f),
        new Vector4( 32f, 1f,   0f, 270f),
        new Vector4( 32f, 1f,  18f, 270f),
        new Vector4( 24f, 1f,   9f, 270f)
    };

    // Khớp 100% với MAP_SPAWN_POINTS.Map_DesertArena trong fps_match.lua (Scale 10.5x)
    private static readonly Vector4[] ServerDesertSpawns =
    {
        new Vector4(-32f, 1f, -32f,  45f),
        new Vector4( 32f, 1f, -32f, 315f),
        new Vector4( 32f, 1f,  32f, 225f),
        new Vector4(-32f, 1f,  32f, 135f),
        new Vector4(  0f, 1f, -42f,   0f),
        new Vector4( 42f, 1f,   0f, 270f),
        new Vector4(  0f, 1f,  42f, 180f),
        new Vector4(-42f, 1f,   0f,  90f)
    };

    private static readonly Vector4[] ServerDesertRedSpawns =
    {
        new Vector4(-38f, 1f, -20f, 90f),
        new Vector4(-38f, 1f,   0f, 90f),
        new Vector4(-38f, 1f,  20f, 90f),
        new Vector4(-28f, 1f, -10f, 90f)
    };

    private static readonly Vector4[] ServerDesertBlueSpawns =
    {
        new Vector4( 38f, 1f, -20f, 270f),
        new Vector4( 38f, 1f,   0f, 270f),
        new Vector4( 38f, 1f,  20f, 270f),
        new Vector4( 28f, 1f,  10f, 270f)
    };

    [MenuItem("Tools/Multiplayer/Setup All PvP (RemotePlayer + Map1 + Map_DesertArena + MainMenu)", priority = 10)]
    public static void SetupAllPhase2PvP()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        GameObject remotePrefab = BuildRemotePlayerPrefabInternal();
        if (remotePrefab == null)
            return;

        bool map1Ok = SetupMap1PvPSceneInternal();
        bool desertOk = SetupDesertArenaPvPSceneInternal();
        ApplyGameUITheme.RebuildMainMenuSceneWithoutPrompt();

        if (map1Ok && desertOk)
            Debug.Log("<color=#7CFF9B>[SetupPvPMultiplayerTool] HOÀN TẤT PvP: RemotePlayer.prefab + Map1.unity + Map_DesertArena.unity + MainMenuUI.unity + Build Settings!</color>");
    }

    [MenuItem("Tools/Multiplayer/1. Build RemotePlayer Prefab", priority = 20)]
    public static void BuildRemotePlayerPrefab()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        BuildRemotePlayerPrefabInternal();
    }

    [MenuItem("Tools/Multiplayer/2. Setup Map1 PvP Scene", priority = 21)]
    public static void SetupMap1PvPScene()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        SetupMap1PvPSceneInternal();
    }

    [MenuItem("Tools/Multiplayer/3. Setup Map_DesertArena PvP Scene", priority = 22)]
    public static void SetupDesertArenaPvPScene()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        SetupDesertArenaPvPSceneInternal();
    }

    [MenuItem("Tools/Multiplayer/Spawn Points/1. Setup Spawn Points (Map1 & Map_DesertArena)", priority = 30)]
    public static void SetupSpawnPointsBothMaps()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        int count1 = SetupSpawnPointsOnlyInScene(Map1ScenePath, "Map1", "Map1ArenaRoot", forceReset: false);
        int count2 = SetupSpawnPointsOnlyInScene(DesertScenePath, "Map_DesertArena", "DesertArenaRoot", forceReset: false);
        Debug.Log($"<color=#7CFF9B>[SetupPvPMultiplayerTool] Đã cấu hình Spawn Points cho 2 map: Map1={count1} điểm, Map_DesertArena={count2} điểm. Kéo/xoay từng SpawnPointMarker trong Scene View rồi chạy Export sang fps_match.lua nếu cần!</color>");
    }

    [MenuItem("Tools/Multiplayer/Spawn Points/2. Snap All Spawn Points to Floor (Active Scene)", priority = 31)]
    public static void SnapAllSpawnPointsInActiveScene()
    {
        SpawnPointMarker[] markers = Object.FindObjectsByType<SpawnPointMarker>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        if (markers == null || markers.Length == 0)
        {
            Debug.LogWarning("[SetupPvPMultiplayerTool] Không tìm thấy SpawnPointMarker nào trong Scene hiện tại. Hãy chạy 'Setup Spawn Points' trước.");
            return;
        }

        Undo.RecordObjects(markers, "Snap Spawn Points To Floor");
        int snapped = 0;
        for (int i = 0; i < markers.Length; i++)
        {
            if (markers[i] == null) continue;
            Undo.RecordObject(markers[i].transform, "Snap Spawn Point Transform");
            float clearance = 0.04f;
            markers[i].groundClearance = clearance;
            markers[i].transform.position = MapSpawnPointsRegistry.SnapPositionToEnvironmentFloor(markers[i].transform.position, clearance);
            EditorUtility.SetDirty(markers[i]);
            EditorUtility.SetDirty(markers[i].transform);
            snapped++;
        }

        Scene active = SceneManager.GetActiveScene();
        if (active.IsValid())
            EditorSceneManager.MarkSceneDirty(active);

        Debug.Log($"[SetupPvPMultiplayerTool] Đã snap {snapped} SpawnPointMarker xuống mặt sàn Environment trong '{active.name}'.");
    }

    [MenuItem("Tools/Multiplayer/Spawn Points/3. Reset Spawn Points to Defaults (Active Scene)", priority = 32)]
    public static void ResetSpawnPointsInActiveScene()
    {
        Scene active = SceneManager.GetActiveScene();
        if (!active.IsValid())
            return;

        string mapName = active.name;
        string arenaRootName = mapName == "Map_DesertArena" ? "DesertArenaRoot" : "Map1ArenaRoot";
        int envLayer = LayerMask.NameToLayer("Environment");
        if (envLayer < 0) envLayer = 0;

        GameObject arenaRoot = GameObject.Find(arenaRootName) ?? GameObject.Find("Map1ArenaRoot") ?? GameObject.Find("DesertArenaRoot") ?? GameObject.Find("MapEnvironmentRoot");
        Bounds bounds = arenaRoot != null ? ComputeCombinedWorldBounds(arenaRoot) : new Bounds(Vector3.zero, new Vector3(80f, 15f, 80f));
        float mapMaxY = bounds.max.y;

        Physics.SyncTransforms();
        int totalCreated = RebuildMapSpawnPoints(mapName, bounds, envLayer, mapMaxY, forceReset: true, out _, out _, out Transform primaryMarker);

        GetHit playerGetHit = Object.FindFirstObjectByType<GetHit>(FindObjectsInactive.Include);
        if (playerGetHit != null && primaryMarker != null)
        {
            playerGetHit.spawnPoint = primaryMarker;
            EditorUtility.SetDirty(playerGetHit);
        }

        EditorSceneManager.MarkSceneDirty(active);
        Debug.Log($"[SetupPvPMultiplayerTool] Đã reset {totalCreated} Spawn Points mặc định cho Scene '{active.name}'.");
    }

    [MenuItem("Tools/Multiplayer/Spawn Points/4. Export Spawn Points to fps_match.lua", priority = 33)]
    public static void ExportSpawnPointsToNakamaLua()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        string luaPath = ResolveNakamaLuaPath();
        if (string.IsNullOrEmpty(luaPath) || !File.Exists(luaPath))
        {
            Debug.LogError($"[SetupPvPMultiplayerTool] Không tìm thấy file Lua tại '{luaPath}'.");
            return;
        }

        string luaContent = File.ReadAllText(luaPath, Encoding.UTF8);
        bool updatedAny = false;

        if (File.Exists(Map1ScenePath))
        {
            string map1Block = BuildLuaMapSpawnBlockFromScene(Map1ScenePath, "Map1");
            if (!string.IsNullOrEmpty(map1Block))
            {
                string next = Regex.Replace(luaContent, @"    Map1 = \{\r?\n[\s\S]*?\r?\n    \},", map1Block);
                if (next != luaContent)
                {
                    luaContent = next;
                    updatedAny = true;
                }
            }
        }

        if (File.Exists(DesertScenePath))
        {
            string desertBlock = BuildLuaMapSpawnBlockFromScene(DesertScenePath, "Map_DesertArena");
            if (!string.IsNullOrEmpty(desertBlock))
            {
                string next = Regex.Replace(luaContent, @"    Map_DesertArena = \{\r?\n[\s\S]*?\r?\n    \},", desertBlock);
                if (next != luaContent)
                {
                    luaContent = next;
                    updatedAny = true;
                }
            }
        }

        if (updatedAny)
        {
            File.WriteAllText(luaPath, luaContent, new UTF8Encoding(false));
            Debug.Log($"<color=#7CFF9B>[SetupPvPMultiplayerTool] Đã export Spawn Points của Map1 & Map_DesertArena sang '{luaPath}'. Hãy chạy 'docker compose restart nakama' để áp dụng trên server!</color>");
        }
        else
        {
            Debug.Log("[SetupPvPMultiplayerTool] fps_match.lua đã khớp với Spawn Points hiện tại hoặc chưa tìm thấy MapSpawnPointsRegistry.");
        }
    }

    internal static bool SetupAllPhase2PvPWithoutPrompt()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        GameObject remotePrefab = BuildRemotePlayerPrefabInternal();
        if (remotePrefab == null)
            return false;

        bool map1Ok = SetupMap1PvPSceneInternal();
        bool desertOk = SetupDesertArenaPvPSceneInternal();
        ApplyGameUITheme.RebuildMainMenuSceneWithoutPrompt();
        return map1Ok && desertOk;
    }

    // ==================== 1. BUILD REMOTE PLAYER PREFAB ====================

    internal static GameObject BuildRemotePlayerPrefabInternal()
    {
        GameObject sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SweetPotatoPrefabPath);
        if (sourcePrefab == null)
        {
            Debug.LogError($"[SetupPvPMultiplayerTool] Không tìm thấy '{SweetPotatoPrefabPath}'. Hãy chạy Tools/Character/Generate Sweet Potato Prefab trước.");
            return null;
        }

        Vector3 targetScale = ResolveReferencePlayerScale();
        Material opponentVisorMat = EnsureOpponentVisorMaterial();

        GameObject instance = Object.Instantiate(sourcePrefab);
        instance.name = "RemotePlayer";
        instance.tag = "Untagged";
        instance.layer = 0;
        instance.transform.position = Vector3.zero;
        instance.transform.rotation = Quaternion.identity;
        instance.transform.localScale = targetScale;

        try
        {
            // Gỡ toàn bộ component điều khiển local / AI / vật lý nặng
            StripComponents<Controller>(instance);
            StripComponents<ThirdPersonAimZoom>(instance);
            StripComponents<RunEffect>(instance);
            StripComponents<Shooting>(instance);
            StripComponents<WeaponInventory>(instance);
            StripComponents<CameraSnapRotate>(instance);
            StripComponents<GetHit>(instance);
            StripComponents<EnemyController>(instance);
            StripComponents<EnemyShooting>(instance);
            StripComponents<Camera>(instance);
            StripComponents<AudioListener>(instance);
            StripComponents<CinemachineCamera>(instance);
            StripComponents<Rigidbody>(instance);
            StripComponents<UnityEngine.AI.NavMeshAgent>(instance);

            Rigidbody remoteRb = instance.AddComponent<Rigidbody>();
            remoteRb.isKinematic = true;
            remoteRb.useGravity = false;
            remoteRb.interpolation = RigidbodyInterpolation.None;
            remoteRb.constraints = RigidbodyConstraints.FreezeRotation;

            // Đảm bảo HeadHitbox & BodyHitbox luôn là Trigger collider chuẩn cho Bullet raycast
            Collider[] cols = instance.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] == null) continue;
                string nm = cols[i].gameObject.name;
                if (nm.IndexOf("HeadHitbox", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    nm.IndexOf("BodyHitbox", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    cols[i].isTrigger = true;
                }
            }

            // Đổi màu kính nhân vật đối thủ sang đỏ nổi bật
            if (opponentVisorMat != null)
            {
                MeshRenderer[] mrs = instance.GetComponentsInChildren<MeshRenderer>(true);
                for (int i = 0; i < mrs.Length; i++)
                {
                    string rn = mrs[i].gameObject.name;
                    if (rn.IndexOf("Lens", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                        rn.IndexOf("Visor", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        mrs[i].sharedMaterial = opponentVisorMat;
                    }
                }
            }

            // Cấu hình FloatingWeaponController chế độ Remote (không dùng Camera input local) + gắn model súng nếu trống
            FloatingWeaponController fw = instance.GetComponentInChildren<FloatingWeaponController>(true);
            if (fw != null)
            {
                fw.isPlayerWeapon = false;
                fw.enableWallAvoidance = false;

                if (fw.GetComponentsInChildren<MeshRenderer>(true).Length == 0)
                {
                    WeaponData akData = AssetDatabase.LoadAssetAtPath<WeaponData>(DefaultWeaponDataPath);
                    GameObject gunPrefab = akData != null && akData.weaponPrefab != null
                        ? akData.weaponPrefab
                        : AssetDatabase.LoadAssetAtPath<GameObject>(FallbackGunPrefabPath);

                    if (gunPrefab != null)
                    {
                        GameObject gunVisual = Object.Instantiate(gunPrefab, fw.transform, false);
                        gunVisual.name = "RemoteGunVisual";
                        StripComponents<Collider>(gunVisual);
                        StripComponents<Rigidbody>(gunVisual);
                        StripComponents<Shooting>(gunVisual);

                        if (akData != null)
                        {
                            gunVisual.transform.localPosition = akData.localPositionOffset;
                            gunVisual.transform.localRotation = Quaternion.Euler(akData.localRotationOffset);
                            gunVisual.transform.localScale = akData.localScale;
                        }
                        else
                        {
                            gunVisual.transform.localPosition = Vector3.zero;
                            gunVisual.transform.localRotation = Quaternion.Euler(0f, -90f, 0f);
                            gunVisual.transform.localScale = Vector3.one;
                        }

                        Material gunMat = (akData != null && akData.overrideMaterial != null)
                            ? akData.overrideMaterial
                            : AssetDatabase.LoadAssetAtPath<Material>(GunMaterialPath);
                        if (gunMat != null)
                        {
                            MeshRenderer[] gmrs = gunVisual.GetComponentsInChildren<MeshRenderer>(true);
                            for (int g = 0; g < gmrs.Length; g++)
                                gmrs[g].sharedMaterial = gunMat;
                        }
                    }
                }
            }

            // Gắn RemotePlayerIdentity trên root
            if (instance.GetComponent<RemotePlayerIdentity>() == null)
                instance.AddComponent<RemotePlayerIdentity>();

            Directory.CreateDirectory(Path.GetDirectoryName(RemotePlayerPrefabPath) ?? "Assets/Prefab/Characters");
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(instance, RemotePlayerPrefabPath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[SetupPvPMultiplayerTool] Đã tạo '{RemotePlayerPrefabPath}' (Scale={targetScale}).");
            return saved;
        }
        finally
        {
            Object.DestroyImmediate(instance);
        }
    }

    private static Vector3 ResolveReferencePlayerScale()
    {
        Scene current = SceneManager.GetActiveScene();
        if (current.IsValid())
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null)
                return p.transform.localScale;
        }

        if (File.Exists(TestPlaceScenePath))
        {
            Scene tp = EditorSceneManager.OpenScene(TestPlaceScenePath, OpenSceneMode.Additive);
            try
            {
                GameObject[] roots = tp.GetRootGameObjects();
                for (int i = 0; i < roots.Length; i++)
                {
                    if (roots[i] != null && roots[i].CompareTag("Player"))
                        return roots[i].transform.localScale;
                }
            }
            finally
            {
                EditorSceneManager.CloseScene(tp, true);
                if (current.IsValid())
                    SceneManager.SetActiveScene(current);
            }
        }

        return Vector3.one * 5f;
    }

    private static Material EnsureOpponentVisorMaterial()
    {
        Material existingBotMat = AssetDatabase.LoadAssetAtPath<Material>(BotVisorMatPath);
        if (existingBotMat != null)
            return existingBotMat;

        Material cached = AssetDatabase.LoadAssetAtPath<Material>(RemoteVisorMatPath);
        if (cached != null)
            return cached;

        Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        Material mat = new Material(urpLit);
        mat.SetColor("_BaseColor", new Color(0.95f, 0.25f, 0.22f, 1f));
        if (mat.HasProperty("_EmissionColor"))
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", new Color(0.92f, 0.22f, 0.16f, 1f) * 1.25f);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(RemoteVisorMatPath) ?? "Assets/Materials");
        AssetDatabase.CreateAsset(mat, RemoteVisorMatPath);
        return mat;
    }

    // ==================== 2. SETUP PVP MAP SCENES (Map1 & Map_DesertArena) ====================

    private static bool SetupMap1PvPSceneInternal()
    {
        return SetupPvPMapSceneInternal(
            Map1ScenePath,
            "Map1",
            Map1GltfPrimaryPath,
            Map1GltfFallbackPath,
            Map1UniformScale,
            "Map1ArenaRoot");
    }

    private static bool SetupDesertArenaPvPSceneInternal()
    {
        return SetupPvPMapSceneInternal(
            DesertScenePath,
            "Map_DesertArena",
            DesertGltfPrimaryPath,
            string.Empty,
            DesertUniformScale,
            "DesertArenaRoot");
    }

    private static bool SetupPvPMapSceneInternal(
        string scenePath,
        string mapName,
        string gltfPrimaryPath,
        string gltfFallbackPath,
        float uniformScale,
        string arenaRootName)
    {
        if (!File.Exists(scenePath))
        {
            Debug.LogError($"[SetupPvPMultiplayerTool] Không tìm thấy '{scenePath}'.");
            return false;
        }

        Scene targetScene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

        // Đảm bảo SettingsMenuPanel.prefab luôn có đủ 4 tab (bao gồm KEYBINDS)
        ApplyTrainingGroundUI.EnsureSettingsMenuPrefabUpToDate();

        // Nạp lại asset SAU OpenScene vì m_ForceAssetUnloadAndGCOnSceneLoad=1 có thể giải phóng tham chiếu cũ
        GameObject remotePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RemotePlayerPrefabPath);
        if (remotePrefab == null)
            remotePrefab = BuildRemotePlayerPrefabInternal();
        GameObject bulletPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BulletPrefabPath);

        int envLayer = LayerMask.NameToLayer("Environment");
        if (envLayer < 0) envLayer = 0;

        // A. Dựng lại địa hình sạch từ glTF đặt chuẩn tâm (0,0,0) & đáy Y=0 + MeshCollider
        Bounds arenaBounds = RebuildCleanArenaGeometry(gltfPrimaryPath, gltfFallbackPath, uniformScale, arenaRootName, envLayer, out int colliderCount, out float mapMaxY);
        Physics.SyncTransforms();

        PhysicsMaterial zeroFrictionMat = EnsureZeroFrictionEnvMaterial();
        GameObject arenaRootGo = FindRootByName(targetScene, arenaRootName);
        if (arenaRootGo != null)
        {
            OptimizeArenaPropColliders(arenaRootGo, envLayer, zeroFrictionMat);
        }
        Physics.SyncTransforms();

        LadderZone.ClearAllLadderZones();
        LadderZone.ClearAllSmoothStairRamps();
        if (EnableAutoTowerLaddersOnMap1 && string.Equals(mapName, "Map1", System.StringComparison.OrdinalIgnoreCase))
        {
            LadderZone.AutoSetupSceneLadders();
            AssignPhysicsMaterialByPrefix(LadderZone.LadderBackWallPrefix, zeroFrictionMat);
        }
        Physics.SyncTransforms();

        // A2. Dựng Ranh giới Map (4 tường bao vô hình + trần + vùng an toàn MapSafetyBounds)
        EnsureLayerExists(MapBoundaryLayerName, out int boundaryLayer);
        RebuildMapBoundaries(arenaBounds, boundaryLayer);
        Physics.SyncTransforms();

        // B. Tạo hoặc cập nhật 8 điểm Spawn Solo + 4 Red + 4 Blue (giữ vị trí custom nếu đã có, luôn snap sát sàn 0.04m)
        int validSpawnCount = RebuildMapSpawnPoints(mapName, arenaBounds, envLayer, mapMaxY, forceReset: false, out Vector3 primarySpawnPos, out Quaternion primarySpawnRot, out Transform primarySpawnMarker);

        // C. Bổ sung Player rig, Camera, GameManager, HUD nếu Scene chưa có
        bool needsPlayerRig = Object.FindFirstObjectByType<Controller>(FindObjectsInactive.Include) == null ||
                              Object.FindFirstObjectByType<CinemachineCamera>(FindObjectsInactive.Include) == null ||
                              Object.FindFirstObjectByType<GameManager>(FindObjectsInactive.Include) == null;

        if (needsPlayerRig && File.Exists(TestPlaceScenePath))
        {
            CloneGameplayRigFromTestPlace(targetScene);
        }

        // D. Gỡ bỏ hệ thống & UI Training Ground khỏi Scene PvP (GIỮ LẠI BuyMenuPanel + WeaponInventory cho PvP)
        RemoveTrainingGroundFromMap1(targetScene);

        // E. Bật serverControlledHealth trên Player, trang bị WeaponInventory + BuyMenuPanel PvP & đặt tại điểm spawn
        Controller playerCtrl = Object.FindFirstObjectByType<Controller>(FindObjectsInactive.Include);
        GetHit playerGetHit = null;
        Shooting playerShooting = null;
        if (playerCtrl != null)
        {
            EnsurePvPWeaponInventoryAndBuyMenu(targetScene, playerCtrl.gameObject);
            playerGetHit = playerCtrl.GetComponent<GetHit>();
            playerShooting = playerCtrl.GetComponentInChildren<Shooting>(true);

            if (playerGetHit != null)
            {
                playerGetHit.serverControlledHealth = true;
                if (primarySpawnMarker != null)
                    playerGetHit.spawnPoint = primarySpawnMarker;
                EditorUtility.SetDirty(playerGetHit);
            }

            if (playerCtrl.TryGetComponent<Rigidbody>(out var rb))
            {
                rb.useGravity = true;
                rb.collisionDetectionMode = CollisionDetectionMode.Continuous;
                rb.constraints = RigidbodyConstraints.FreezeRotation;
                EditorUtility.SetDirty(rb);
            }

            if (playerCtrl.TryGetComponent<CapsuleCollider>(out var cap) && cap.radius >= 0.48f)
            {
                cap.radius = 0.42f;
                EditorUtility.SetDirty(cap);
            }

            playerCtrl.maxSlopeAngle = 50f;
            playerCtrl.maxStepHeight = 0.65f;
            playerCtrl.autoSetupRuntimeLadders = false;
            EditorUtility.SetDirty(playerCtrl);

            Physics.SyncTransforms();
            Vector3 safeFeetPos = validSpawnCount > 0
                ? primarySpawnPos
                : MapSpawnPointsRegistry.SnapPositionToEnvironmentFloor(new Vector3(0f, mapMaxY + 20f, 0f), 0.04f, playerCtrl.transform);
            Vector3 safeRootPos = MapSpawnPointsRegistry.FeetPositionToRootPosition(safeFeetPos, playerCtrl.transform);
            playerCtrl.transform.SetPositionAndRotation(safeRootPos, primarySpawnRot);
            EditorUtility.SetDirty(playerCtrl.gameObject);

            if (playerShooting != null)
            {
                playerShooting.transform.localPosition = new Vector3(0.88f, 0.25f, 0.98f);
                playerShooting.transform.localRotation = Quaternion.identity;

                WeaponData defaultWeapon = AssetDatabase.LoadAssetAtPath<WeaponData>(DefaultWeaponDataPath);
                if (defaultWeapon != null)
                {
                    var shootSo = new SerializedObject(playerShooting);
                    shootSo.FindProperty("currentWeaponData").objectReferenceValue = defaultWeapon;
                    shootSo.ApplyModifiedPropertiesWithoutUndo();

                    for (int i = 0; i < playerShooting.transform.childCount; i++)
                    {
                        Transform child = playerShooting.transform.GetChild(i);
                        bool isMuzzleOrFlash =
                            (playerShooting.bulletTransform != null && (child == playerShooting.bulletTransform || playerShooting.bulletTransform.IsChildOf(child))) ||
                            (playerShooting.muzzleFlash != null && (child == playerShooting.muzzleFlash.transform || playerShooting.muzzleFlash.transform.IsChildOf(child)));
                        if (!isMuzzleOrFlash)
                        {
                            child.localPosition = defaultWeapon.localPositionOffset;
                            child.localRotation = Quaternion.Euler(defaultWeapon.localRotationOffset);
                            child.localScale = defaultWeapon.localScale;
                            EditorUtility.SetDirty(child);
                        }
                    }

                    if (playerShooting.bulletTransform != null)
                    {
                        playerShooting.bulletTransform.localPosition = defaultWeapon.muzzleLocalOffset;
                        playerShooting.bulletTransform.localRotation = Quaternion.identity;
                        EditorUtility.SetDirty(playerShooting.bulletTransform);
                    }
                }

                EditorUtility.SetDirty(playerShooting);
            }
        }

        // Sanitize any Ellipsis TMP overflow modes in Map1
        TMPro.TMP_Text[] tmpTexts = Object.FindObjectsByType<TMPro.TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < tmpTexts.Length; i++)
        {
            if (tmpTexts[i] != null && tmpTexts[i].overflowMode == TMPro.TextOverflowModes.Ellipsis)
            {
                tmpTexts[i].overflowMode = TMPro.TextOverflowModes.Truncate;
                EditorUtility.SetDirty(tmpTexts[i]);
            }
        }

        // F. Đồng bộ Camera & CinemachineDeoccluder layer Environment
        ConfigureMap1Camera(envLayer);

        // G. Tạo / cập nhật NakamaNetworkRoot với NakamaMatchSync + MatchGameplayBridge
        WireNakamaNetworkRoot(targetScene, mapName, remotePrefab, bulletPrefab, playerGetHit, playerCtrl, playerShooting, out NakamaMatchSync matchSync, out MatchGameplayBridge bridge);

        // H. Dựng MatchHUDController (Task 3.1 + 3.2 Damage Vignette) và InMatchChatController (Task 3.5) trong PvPHUDCanvas
        BuildMap1PvPHudAndChat(targetScene, matchSync, bridge);

        // Sanitize lại toàn bộ TMP_Text mới tạo (tránh Ellipsis)
        TMPro.TMP_Text[] allTmps = Object.FindObjectsByType<TMPro.TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < allTmps.Length; i++)
        {
            if (allTmps[i] != null && allTmps[i].overflowMode == TMPro.TextOverflowModes.Ellipsis)
            {
                allTmps[i].overflowMode = TMPro.TextOverflowModes.Truncate;
                EditorUtility.SetDirty(allTmps[i]);
            }
        }

        // I. Thêm scene PvP vào EditorBuildSettings
        EnsureSceneInBuildSettings(scenePath);

        EditorSceneManager.MarkSceneDirty(targetScene);
        EditorSceneManager.SaveScene(targetScene, scenePath);

        int remTraining = Object.FindObjectsByType<TrainingManager>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
        int remTrainingHud = Object.FindObjectsByType<TrainingHUDController>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
        int buyMenuCount = Object.FindObjectsByType<BuyMenuController>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
        int boundaryCount = GameObject.Find("MapBoundaries") != null ? GameObject.Find("MapBoundaries").transform.childCount : 0;
        int missingScripts = CountMissingScriptsInScene(targetScene);
        Debug.Log($"[SetupPvPMultiplayerTool] {mapName} PvP Audit -> Scale={uniformScale}, Bounds={arenaBounds.size}, Colliders={colliderCount}, Boundaries={boundaryCount}, ValidSpawns={validSpawnCount}/8, BuyMenu={buyMenuCount}, TrainingLeft={remTraining}/{remTrainingHud}, MissingScripts={missingScripts}");
        return true;
    }

    private static Bounds RebuildCleanArenaGeometry(
        string gltfPrimaryPath,
        string gltfFallbackPath,
        float uniformScale,
        string arenaRootName,
        int envLayer,
        out int colliderCount,
        out float maxWorldY)
    {
        colliderCount = 0;
        maxWorldY = 20f;

        // Dọn toàn bộ map cũ bị lệch/scale khổng lồ (kể cả root Ground/Wall/Barrel hoặc object đang inactive)
        string[] exactLegacyNames = { "Map1ArenaRoot", "DesertArenaRoot", "MapEnvironmentRoot", "Map", "ColliderContain", "scene", "Ground", arenaRootName };
        string[] prefixLegacyNames = { "Wall", "Barrel" };
        Scene activeScene = SceneManager.GetActiveScene();
        GameObject[] sceneRoots = activeScene.GetRootGameObjects();
        for (int r = 0; r < sceneRoots.Length; r++)
        {
            GameObject rootGo = sceneRoots[r];
            if (rootGo == null) continue;

            bool shouldRemove = false;
            for (int i = 0; i < exactLegacyNames.Length; i++)
            {
                if (rootGo.name == exactLegacyNames[i])
                {
                    shouldRemove = true;
                    break;
                }
            }
            if (!shouldRemove)
            {
                for (int i = 0; i < prefixLegacyNames.Length; i++)
                {
                    if (rootGo.name == prefixLegacyNames[i] || rootGo.name.StartsWith(prefixLegacyNames[i] + " "))
                    {
                        shouldRemove = true;
                        break;
                    }
                }
            }

            if (shouldRemove)
                Object.DestroyImmediate(rootGo);
        }

        string gltfPath = File.Exists(gltfPrimaryPath) ? gltfPrimaryPath : gltfFallbackPath;
        GameObject mapAsset = !string.IsNullOrEmpty(gltfPath) ? AssetDatabase.LoadAssetAtPath<GameObject>(gltfPath) : null;
        if (mapAsset == null)
        {
            Debug.LogError($"[SetupPvPMultiplayerTool] Không nạp được map glTF từ '{gltfPath}'.");
            return new Bounds(Vector3.zero, new Vector3(80f, 10f, 80f));
        }

        GameObject arenaRoot = new GameObject(arenaRootName);
        arenaRoot.layer = envLayer;
        arenaRoot.transform.position = Vector3.zero;
        arenaRoot.transform.rotation = Quaternion.identity;
        arenaRoot.transform.localScale = Vector3.one * uniformScale;

        GameObject mapInstance = PrefabUtility.InstantiatePrefab(mapAsset, arenaRoot.transform) as GameObject;
        if (mapInstance == null)
            mapInstance = Object.Instantiate(mapAsset, arenaRoot.transform);
        mapInstance.name = "MapGeometry";
        mapInstance.transform.localPosition = Vector3.zero;

        EnsureMapHorizontalOnXZ(arenaRoot);
        Bounds alignedBounds = ComputeCombinedWorldBounds(arenaRoot);
        arenaRoot.transform.position += new Vector3(-alignedBounds.center.x, -alignedBounds.min.y, -alignedBounds.center.z);
        Bounds finalBounds = ComputeCombinedWorldBounds(arenaRoot);

        StaticEditorFlags staticFlags =
            StaticEditorFlags.ContributeGI |
            StaticEditorFlags.OccluderStatic |
            StaticEditorFlags.OccludeeStatic |
            StaticEditorFlags.BatchingStatic;

        Transform[] all = arenaRoot.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            GameObject go = all[i].gameObject;
            go.layer = envLayer;
            GameObjectUtility.SetStaticEditorFlags(go, staticFlags);

            Collider[] existingCols = go.GetComponents<Collider>();
            for (int c = 0; c < existingCols.Length; c++)
            {
                if (!(existingCols[c] is MeshCollider))
                    Object.DestroyImmediate(existingCols[c]);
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
                continue;

            MeshCollider mc = go.GetComponent<MeshCollider>();
            if (mc == null)
                mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = mf.sharedMesh;
            mc.convex = false;
            colliderCount++;
        }

        return finalBounds;
    }

    private static int SetupSpawnPointsOnlyInScene(string scenePath, string mapName, string arenaRootName, bool forceReset)
    {
        if (!File.Exists(scenePath))
        {
            Debug.LogWarning($"[SetupPvPMultiplayerTool] Bỏ qua vì chưa tìm thấy '{scenePath}'.");
            return 0;
        }

        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        int envLayer = LayerMask.NameToLayer("Environment");
        if (envLayer < 0) envLayer = 0;

        GameObject arenaRoot = GameObject.Find(arenaRootName) ?? GameObject.Find("Map1ArenaRoot") ?? GameObject.Find("DesertArenaRoot") ?? GameObject.Find("MapEnvironmentRoot");
        Bounds bounds = arenaRoot != null ? ComputeCombinedWorldBounds(arenaRoot) : new Bounds(Vector3.zero, new Vector3(80f, 15f, 80f));
        Physics.SyncTransforms();

        RebuildMapSpawnPoints(mapName, bounds, envLayer, bounds.max.y, forceReset, out _, out _, out Transform primaryMarker);

        GetHit playerGetHit = Object.FindFirstObjectByType<GetHit>(FindObjectsInactive.Include);
        if (playerGetHit != null && primaryMarker != null)
        {
            playerGetHit.spawnPoint = primaryMarker;
            EditorUtility.SetDirty(playerGetHit);
        }

        int totalMarkers = Object.FindObjectsByType<SpawnPointMarker>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, scenePath);
        return totalMarkers;
    }

    private static int RebuildMapSpawnPoints(
        string mapName,
        Bounds arenaBounds,
        int envLayer,
        float mapMaxY,
        bool forceReset,
        out Vector3 primaryPos,
        out Quaternion primaryRot,
        out Transform primaryMarker)
    {
        primaryPos = new Vector3(0f, 5f, 0f);
        primaryRot = Quaternion.identity;
        primaryMarker = null;

        GameObject existingContainer = GameObject.Find("MapSpawnPoints") ?? GameObject.Find("Map1SpawnPoints");
        if (!forceReset && existingContainer != null && existingContainer.transform.childCount > 0)
        {
            existingContainer.name = "MapSpawnPoints";
            MapSpawnPointsRegistry registry = existingContainer.GetComponent<MapSpawnPointsRegistry>();
            if (registry == null)
                registry = existingContainer.AddComponent<MapSpawnPointsRegistry>();
            registry.mapName = mapName;
            registry.useSceneSpawnPoints = true;
            registry.defaultGroundClearance = 0.04f;
            EditorUtility.SetDirty(registry);

            int soloCounter = 0;
            int redCounter = 0;
            int blueCounter = 0;
            int validExisting = 0;

            for (int i = 0; i < existingContainer.transform.childCount; i++)
            {
                Transform child = existingContainer.transform.GetChild(i);
                if (child == null) continue;

                SpawnPointMarker marker = child.GetComponent<SpawnPointMarker>();
                if (marker == null)
                {
                    marker = child.gameObject.AddComponent<SpawnPointMarker>();
                    if (child.name.StartsWith("Red_", System.StringComparison.OrdinalIgnoreCase))
                    {
                        marker.team = SpawnPointMarker.SpawnTeam.Red;
                        marker.spawnIndex = redCounter++;
                    }
                    else if (child.name.StartsWith("Blue_", System.StringComparison.OrdinalIgnoreCase))
                    {
                        marker.team = SpawnPointMarker.SpawnTeam.Blue;
                        marker.spawnIndex = blueCounter++;
                    }
                    else
                    {
                        marker.team = SpawnPointMarker.SpawnTeam.Solo;
                        marker.spawnIndex = soloCounter++;
                    }
                    marker.autoSnapToGround = true;
                }

                marker.groundClearance = 0.04f;
                if (marker.autoSnapToGround)
                {
                    child.position = MapSpawnPointsRegistry.SnapPositionToEnvironmentFloor(child.position, 0.04f);
                    EditorUtility.SetDirty(child);
                }
                EditorUtility.SetDirty(marker);

                if (primaryMarker == null || (marker.team == SpawnPointMarker.SpawnTeam.Solo && marker.spawnIndex == 0))
                {
                    primaryMarker = child;
                    primaryPos = child.position;
                    primaryRot = Quaternion.Euler(0f, child.eulerAngles.y, 0f);
                }
                validExisting++;
            }

            return validExisting;
        }

        if (existingContainer != null)
            Object.DestroyImmediate(existingContainer);

        GameObject oldLegacy = GameObject.Find("Map1SpawnPoints");
        if (oldLegacy != null)
            Object.DestroyImmediate(oldLegacy);

        GameObject spawnContainer = new GameObject("MapSpawnPoints");
        MapSpawnPointsRegistry newRegistry = spawnContainer.AddComponent<MapSpawnPointsRegistry>();
        newRegistry.mapName = mapName;
        newRegistry.useSceneSpawnPoints = true;
        newRegistry.defaultGroundClearance = 0.04f;

        float rayStartY = Mathf.Max(mapMaxY + 25f, arenaBounds.max.y + 15f);
        float rayDist = rayStartY + 80f;
        int envMask = 1 << envLayer;

        int validCount = 0;
        bool isDesert = string.Equals(mapName, "Map_DesertArena", System.StringComparison.OrdinalIgnoreCase);
        Vector4[] soloSpawns = isDesert ? ServerDesertSpawns : ServerMap1Spawns;
        Vector4[] redSpawns = isDesert ? ServerDesertRedSpawns : ServerMapRedSpawns;
        Vector4[] blueSpawns = isDesert ? ServerDesertBlueSpawns : ServerMapBlueSpawns;

        validCount += CreateSpawnMarkersForTeam(spawnContainer.transform, soloSpawns, SpawnPointMarker.SpawnTeam.Solo, "Spawn", envMask, rayStartY, rayDist, ref primaryPos, ref primaryRot, ref primaryMarker);
        CreateSpawnMarkersForTeam(spawnContainer.transform, redSpawns, SpawnPointMarker.SpawnTeam.Red, "Red", envMask, rayStartY, rayDist, ref primaryPos, ref primaryRot, ref primaryMarker);
        CreateSpawnMarkersForTeam(spawnContainer.transform, blueSpawns, SpawnPointMarker.SpawnTeam.Blue, "Blue", envMask, rayStartY, rayDist, ref primaryPos, ref primaryRot, ref primaryMarker);

        EditorUtility.SetDirty(spawnContainer);
        return validCount;
    }

    private static void EnsureLayerExists(string layerName, out int resolvedLayer)
    {
        resolvedLayer = LayerMask.NameToLayer(layerName);
        if (resolvedLayer >= 0)
            return;

        Object[] tagAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
        if (tagAssets != null && tagAssets.Length > 0)
        {
            var tagManager = new SerializedObject(tagAssets[0]);
            SerializedProperty layersProp = tagManager.FindProperty("layers");
            if (layersProp != null)
            {
                for (int i = 8; i < layersProp.arraySize; i++)
                {
                    SerializedProperty sp = layersProp.GetArrayElementAtIndex(i);
                    if (sp != null && string.IsNullOrEmpty(sp.stringValue))
                    {
                        sp.stringValue = layerName;
                        tagManager.ApplyModifiedPropertiesWithoutUndo();
                        AssetDatabase.SaveAssets();
                        resolvedLayer = i;
                        return;
                    }
                }
            }
        }

        resolvedLayer = LayerMask.NameToLayer("Ignore Raycast");
        if (resolvedLayer < 0) resolvedLayer = 2;
    }

    private static void RebuildMapBoundaries(Bounds arenaBounds, int boundaryLayer)
    {
        GameObject old = GameObject.Find("MapBoundaries");
        if (old != null)
            Object.DestroyImmediate(old);

        GameObject root = new GameObject("MapBoundaries");
        root.layer = boundaryLayer;
        MapSafetyBounds safety = root.AddComponent<MapSafetyBounds>();
        safety.ConfigureBounds(arenaBounds);

        float thickness = 4f;
        float wallHeight = 45f;
        float wallBottomY = arenaBounds.min.y - 5f;
        float wallCenterY = wallBottomY + wallHeight * 0.5f;
        float sizeX = Mathf.Max(20f, arenaBounds.size.x) + thickness * 2f;
        float sizeZ = Mathf.Max(20f, arenaBounds.size.z) + thickness * 2f;

        CreateBoundaryBox(root.transform, "NorthWall", boundaryLayer,
            new Vector3(arenaBounds.center.x, wallCenterY, arenaBounds.max.z + thickness * 0.5f),
            new Vector3(sizeX, wallHeight, thickness));

        CreateBoundaryBox(root.transform, "SouthWall", boundaryLayer,
            new Vector3(arenaBounds.center.x, wallCenterY, arenaBounds.min.z - thickness * 0.5f),
            new Vector3(sizeX, wallHeight, thickness));

        CreateBoundaryBox(root.transform, "EastWall", boundaryLayer,
            new Vector3(arenaBounds.max.x + thickness * 0.5f, wallCenterY, arenaBounds.center.z),
            new Vector3(thickness, wallHeight, sizeZ));

        CreateBoundaryBox(root.transform, "WestWall", boundaryLayer,
            new Vector3(arenaBounds.min.x - thickness * 0.5f, wallCenterY, arenaBounds.center.z),
            new Vector3(thickness, wallHeight, sizeZ));

        CreateBoundaryBox(root.transform, "CeilingWall", boundaryLayer,
            new Vector3(arenaBounds.center.x, wallBottomY + wallHeight + thickness * 0.5f, arenaBounds.center.z),
            new Vector3(sizeX, thickness, sizeZ));

        EditorUtility.SetDirty(root);
    }

    private struct QuantizedPosKey : System.IEquatable<QuantizedPosKey>
    {
        public readonly int X;
        public readonly int Y;
        public readonly int Z;

        public QuantizedPosKey(int x, int y, int z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public bool Equals(QuantizedPosKey other)
        {
            return X == other.X && Y == other.Y && Z == other.Z;
        }

        public override bool Equals(object obj)
        {
            return obj is QuantizedPosKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = X * 73856093;
                hash ^= Y * 19349663;
                hash ^= Z * 83492791;
                return hash;
            }
        }
    }

    private static PhysicsMaterial EnsureZeroFrictionEnvMaterial()
    {
        string dir = Path.GetDirectoryName(ZeroFrictionMaterialPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        PhysicsMaterial mat = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(ZeroFrictionMaterialPath);
        if (mat == null)
        {
            mat = new PhysicsMaterial("ZeroFrictionEnv");
            AssetDatabase.CreateAsset(mat, ZeroFrictionMaterialPath);
        }

        mat.dynamicFriction = 0f;
        mat.staticFriction = 0f;
        mat.bounciness = 0f;
        mat.frictionCombine = PhysicsMaterialCombine.Minimum;
        mat.bounceCombine = PhysicsMaterialCombine.Minimum;
        EditorUtility.SetDirty(mat);
        AssetDatabase.SaveAssets();
        return mat;
    }

    private static void AssignPhysicsMaterialByPrefix(string prefix, PhysicsMaterial mat)
    {
        if (mat == null || string.IsNullOrEmpty(prefix))
            return;

        Transform[] all = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < all.Length; i++)
        {
            Transform t = all[i];
            if (t == null || !t.gameObject.name.StartsWith(prefix, System.StringComparison.OrdinalIgnoreCase))
                continue;

            Collider[] cols = t.GetComponents<Collider>();
            for (int c = 0; c < cols.Length; c++)
            {
                if (cols[c] != null)
                {
                    cols[c].sharedMaterial = mat;
                    EditorUtility.SetDirty(cols[c]);
                }
            }
        }
    }

    private static void OptimizeArenaPropColliders(GameObject arenaRoot, int envLayer, PhysicsMaterial zeroFrictionMat)
    {
        if (arenaRoot == null)
            return;

        Transform existingContainer = arenaRoot.transform.Find("OptimizedPropColliders");
        if (existingContainer != null)
            Object.DestroyImmediate(existingContainer.gameObject);

        GameObject container = new GameObject("OptimizedPropColliders");
        container.layer = envLayer;
        container.transform.SetParent(arenaRoot.transform, false);

        MeshRenderer[] renderers = arenaRoot.GetComponentsInChildren<MeshRenderer>(true);
        bool hasPrimaryBarrel015 = false;
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] != null &&
                renderers[i].gameObject.name.IndexOf("Barrel_Material.015", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                hasPrimaryBarrel015 = true;
                break;
            }
        }

        int crateCount = 0;
        int barrelCount = 0;
        int stairRampCount = 0;
        int ladderWallCount = 0;
        int stairOrLadderStripped = 0;

        for (int i = 0; i < renderers.Length; i++)
        {
            MeshRenderer mr = renderers[i];
            if (mr == null)
                continue;

            GameObject go = mr.gameObject;
            string n = go.name;
            MeshFilter mf = go.GetComponent<MeshFilter>();

            bool isStairWhite = n.IndexOf("StairWhite", System.StringComparison.OrdinalIgnoreCase) >= 0;
            bool isLadder = n.IndexOf("Ladder", System.StringComparison.OrdinalIgnoreCase) >= 0;
            bool isCrate = n.IndexOf("Box_", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                           n.IndexOf("Crate", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                           HasMaterialWithToken(mr, "Crate");
            bool isBarrel = n.IndexOf("Barrel", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                            HasMaterialWithToken(mr, "Barrel");

            if (isStairWhite)
            {
                StripMeshColliders(go);
                stairOrLadderStripped++;
                List<VertexClusterData> stairClusters = SplitMeshIntoWorldVertexClusters(mf, go.transform, mr.bounds, 0.15f);
                for (int s = 0; s < stairClusters.Count; s++)
                {
                    if (BuildSolidStairRampAssembly(container.transform, stairRampCount, n, stairClusters[s], envLayer, zeroFrictionMat))
                    {
                        stairRampCount++;
                    }
                }
                continue;
            }

            if (isLadder)
            {
                StripMeshColliders(go);
                stairOrLadderStripped++;
                // Keep ladder decorative only (no LadderZone climb trigger on Map1); place flat backing wall BoxCollider behind rungs.
                List<Bounds> ladderBounds = SplitMeshIntoWorldClusterBounds(mf, go.transform, mr.bounds, 0.15f);
                for (int l = 0; l < ladderBounds.Count; l++)
                {
                    Bounds lb = ladderBounds[l];
                    if (lb.size.y < 1.0f) continue;

                    bool thinAlongX = lb.size.x <= lb.size.z;
                    Vector3 facingOut = thinAlongX
                        ? new Vector3(lb.center.x >= 0f ? -1f : 1f, 0f, 0f)
                        : new Vector3(0f, 0f, lb.center.z >= 0f ? -1f : 1f);

                    GameObject wallGo = new GameObject("LadderWallCol_" + ladderWallCount++);
                    wallGo.layer = envLayer;
                    wallGo.isStatic = true;
                    wallGo.transform.SetParent(container.transform, true);
                    wallGo.transform.position = lb.center - facingOut * 0.15f;
                    wallGo.transform.rotation = Quaternion.identity;

                    BoxCollider box = wallGo.AddComponent<BoxCollider>();
                    box.isTrigger = false;
                    box.sharedMaterial = zeroFrictionMat;
                    box.size = new Vector3(
                        thinAlongX ? 0.45f : Mathf.Max(0.8f, lb.size.x),
                        Mathf.Max(1f, lb.size.y),
                        thinAlongX ? Mathf.Max(0.8f, lb.size.z) : 0.45f);
                }
                continue;
            }

            if (isCrate)
            {
                StripMeshColliders(go);
                List<Bounds> crateBounds = SplitMeshIntoWorldClusterBounds(mf, go.transform, mr.bounds, 0.15f);
                for (int c = 0; c < crateBounds.Count; c++)
                {
                    Bounds b = crateBounds[c];
                    if (b.size.x < 0.2f || b.size.y < 0.2f || b.size.z < 0.2f)
                        continue;

                    GameObject colGo = new GameObject("CrateCol_" + crateCount++);
                    colGo.layer = envLayer;
                    colGo.isStatic = true;
                    colGo.transform.SetParent(container.transform, true);
                    colGo.transform.position = b.center;
                    colGo.transform.rotation = Quaternion.identity;

                    BoxCollider box = colGo.AddComponent<BoxCollider>();
                    box.isTrigger = false;
                    box.size = b.size;
                    box.sharedMaterial = zeroFrictionMat;
                }
                continue;
            }

            if (isBarrel)
            {
                StripMeshColliders(go);

                bool shouldCreateCapsule = true;
                if (hasPrimaryBarrel015)
                {
                    shouldCreateCapsule = n.IndexOf("Barrel_Material.015", System.StringComparison.OrdinalIgnoreCase) >= 0;
                }
                else if (mr.bounds.size.y < 0.5f)
                {
                    shouldCreateCapsule = false;
                }

                if (shouldCreateCapsule)
                {
                    List<Bounds> barrelBounds = SplitMeshIntoWorldClusterBounds(mf, go.transform, mr.bounds, 0.15f);
                    for (int c = 0; c < barrelBounds.Count; c++)
                    {
                        Bounds b = barrelBounds[c];
                        if (b.size.y < 0.5f)
                            continue;

                        float radius = Mathf.Max(0.25f, Mathf.Max(b.size.x, b.size.z) * 0.5f);
                        float height = Mathf.Max(b.size.y, radius * 2f);

                        GameObject colGo = new GameObject("BarrelCol_" + barrelCount++);
                        colGo.layer = envLayer;
                        colGo.isStatic = true;
                        colGo.transform.SetParent(container.transform, true);
                        colGo.transform.position = b.center;
                        colGo.transform.rotation = Quaternion.identity;

                        CapsuleCollider cap = colGo.AddComponent<CapsuleCollider>();
                        cap.isTrigger = false;
                        cap.direction = 1;
                        cap.radius = radius;
                        cap.height = height;
                        cap.sharedMaterial = zeroFrictionMat;
                    }
                }
                continue;
            }

            // Toàn bộ sàn, tường, nhà còn lại dùng ZeroFriction material để chống bám dính
            Collider[] cols = go.GetComponents<Collider>();
            for (int c = 0; c < cols.Length; c++)
            {
                if (cols[c] != null && !cols[c].isTrigger)
                {
                    cols[c].sharedMaterial = zeroFrictionMat;
                    EditorUtility.SetDirty(cols[c]);
                }
            }
        }

        EditorUtility.SetDirty(container);
        Debug.Log($"[SetupPvPMultiplayerTool] OptimizeArenaPropColliders -> Stripped={stairOrLadderStripped}, SolidStairRamps={stairRampCount}, LadderFlatWalls={ladderWallCount}, CrateBoxes={crateCount}, BarrelCapsules={barrelCount}");
    }

    private struct VertexClusterData
    {
        public Bounds Bounds;
        public List<Vector3> Points;
    }

    private static bool BuildSolidStairRampAssembly(
        Transform parent,
        int stairIndex,
        string sourceName,
        VertexClusterData cluster,
        int envLayer,
        PhysicsMaterial zeroFrictionMat)
    {
        Bounds cb = cluster.Bounds;
        List<Vector3> pts = cluster.Points;
        if (pts == null || pts.Count < 4)
            return false;

        float rise = cb.size.y;
        if (rise < 2.0f)
            return false;

        // Xác định hướng đi lên (bottomPoint -> topPoint) từ đỉnh mesh world-space, không đoán từ transform.forward
        float xDeltaY = ComputeAxisElevationDelta(pts, cb.min.x, cb.max.x, useX: true);
        float zDeltaY = ComputeAxisElevationDelta(pts, cb.min.z, cb.max.z, useX: false);
        bool alongX = Mathf.Abs(xDeltaY) > Mathf.Abs(zDeltaY) + 0.25f ||
                      (Mathf.Abs(Mathf.Abs(xDeltaY) - Mathf.Abs(zDeltaY)) <= 0.25f && cb.size.x >= cb.size.z);

        Vector3 horizDir = alongX
            ? new Vector3(xDeltaY >= 0f ? 1f : -1f, 0f, 0f)
            : new Vector3(0f, 0f, zDeltaY >= 0f ? 1f : -1f);
        Vector3 rightDir = Vector3.Cross(Vector3.up, horizDir).normalized;

        float minS = float.MaxValue;
        float maxS = float.MinValue;
        float minR = float.MaxValue;
        float maxR = float.MinValue;

        for (int i = 0; i < pts.Count; i++)
        {
            Vector3 p = pts[i];
            float s = Vector3.Dot(p, horizDir);
            float r = Vector3.Dot(p, rightDir);
            if (s < minS) minS = s;
            if (s > maxS) maxS = s;
            if (r < minR) minR = r;
            if (r > maxR) maxR = r;
        }

        float horizSpan = maxS - minS;
        float width = maxR - minR;
        if (horizSpan < 0.5f || width < 0.5f)
            return false;

        float theta = Mathf.Atan2(rise, horizSpan);
        float slopeDeg = theta * Mathf.Rad2Deg;
        if (slopeDeg < 15f || slopeDeg > 55f)
            return false;

        float sinT = Mathf.Sin(theta);
        float cosT = Mathf.Cos(theta);
        Vector3 normalUp = (-sinT * horizDir + cosT * Vector3.up).normalized;

        // Mặt trên của Ramp Collider bám tiếp tuyến qua toàn bộ mép ngoài từng bậc thang
        float maxD = float.MinValue;
        for (int i = 0; i < pts.Count; i++)
        {
            float d = Vector3.Dot(pts[i], normalUp);
            if (d > maxD) maxD = d;
        }
        maxD += 0.04f;

        float minY = cb.min.y;
        float maxY = cb.max.y;
        float sBottom = (cosT * minY - maxD) / sinT;
        float sTop = Mathf.Min((cosT * maxY - maxD) / sinT, maxS - 0.05f);
        float rCenter = (minR + maxR) * 0.5f;

        Vector3 pBottomExact = horizDir * sBottom + Vector3.up * minY + rightDir * rCenter;
        Vector3 pTopExact = horizDir * sTop + Vector3.up * maxY + rightDir * rCenter;

        // Kéo dài chân ramp xuống nhẹ để bước lên từ sàn êm, giữ đỉnh khớp cao độ maxY nối liền StairTopLanding
        Vector3 pBotExt = horizDir * (sBottom - 0.22f * cosT) + Vector3.up * (minY - 0.22f * sinT) + rightDir * rCenter;
        Vector3 slopeVec = pTopExact - pBotExt;
        float slopeLen = slopeVec.magnitude;
        if (slopeLen < 0.5f)
            return false;

        Vector3 slopeForward = slopeVec / slopeLen;
        float rampThickness = 2.4f;
        Vector3 rampMidTop = (pBotExt + pTopExact) * 0.5f;

        GameObject rampGo = new GameObject("SmoothStairRamp_" + stairIndex + "_" + sourceName);
        rampGo.layer = envLayer;
        rampGo.isStatic = true;
        rampGo.transform.SetParent(parent, true);
        rampGo.transform.position = rampMidTop - normalUp * (rampThickness * 0.5f);
        rampGo.transform.rotation = Quaternion.LookRotation(slopeForward, normalUp);

        BoxCollider rampBox = rampGo.AddComponent<BoxCollider>();
        rampBox.isTrigger = false;
        rampBox.sharedMaterial = zeroFrictionMat;
        rampBox.size = new Vector3(width, rampThickness, slopeLen);

        // Khối đỉnh nối liền mặt sàn tầng trên
        float landingStartS = Mathf.Max(minS, sTop - 0.15f);
        float landingEndS = maxS + 0.25f;
        float landingDepth = Mathf.Max(0.5f, landingEndS - landingStartS);
        GameObject landingGo = new GameObject("StairTopLanding_" + stairIndex + "_" + sourceName);
        landingGo.layer = envLayer;
        landingGo.isStatic = true;
        landingGo.transform.SetParent(parent, true);
        landingGo.transform.position = horizDir * ((landingStartS + landingEndS) * 0.5f)
                                     + Vector3.up * ((minY + maxY) * 0.5f)
                                     + rightDir * rCenter;
        landingGo.transform.rotation = Quaternion.LookRotation(horizDir, Vector3.up);

        BoxCollider landingBox = landingGo.AddComponent<BoxCollider>();
        landingBox.isTrigger = false;
        landingBox.sharedMaterial = zeroFrictionMat;
        landingBox.size = new Vector3(width, rise, landingDepth);

        // 4 khối đặc bên dưới gầm cầu thang bịt kín hoàn toàn khoảng rỗng
        float coreStartS = Mathf.Max(minS, sBottom);
        float coreEndS = sTop;
        int coreSlices = 4;
        float tanTheta = Mathf.Tan(theta);
        for (int k = 0; k < coreSlices; k++)
        {
            float t0 = k / (float)coreSlices;
            float t1 = (k + 1) / (float)coreSlices;
            float s0 = Mathf.Lerp(coreStartS, coreEndS, t0);
            float s1 = Mathf.Lerp(coreStartS, coreEndS, t1);
            float sliceDepth = s1 - s0;
            if (sliceDepth < 0.15f)
                continue;

            float surfaceAtStart = minY + (s0 - sBottom) * tanTheta;
            float sliceTopY = Mathf.Clamp(surfaceAtStart - 0.15f, minY + 0.25f, maxY - 0.05f);
            float sliceHeight = sliceTopY - minY;
            if (sliceHeight < 0.25f)
                continue;

            GameObject coreGo = new GameObject($"StairCoreBlock_{stairIndex}_{k}");
            coreGo.layer = envLayer;
            coreGo.isStatic = true;
            coreGo.transform.SetParent(parent, true);
            coreGo.transform.position = horizDir * ((s0 + s1) * 0.5f)
                                      + Vector3.up * (minY + sliceHeight * 0.5f)
                                      + rightDir * rCenter;
            coreGo.transform.rotation = Quaternion.LookRotation(horizDir, Vector3.up);

            BoxCollider coreBox = coreGo.AddComponent<BoxCollider>();
            coreBox.isTrigger = false;
            coreBox.sharedMaterial = zeroFrictionMat;
            coreBox.size = new Vector3(width, sliceHeight, sliceDepth);
        }

        // Tự kiểm chứng 5 tia Raycast từ trên xuống dọc theo cầu thang
        Physics.SyncTransforms();
        int envMask = 1 << envLayer;
        float rayStartY = maxY + 6f;
        float rayMaxDist = rise + 12f;
        float prevHitY = float.MinValue;
        bool allHit = true;
        bool monotonic = true;
        var sbHeights = new StringBuilder();

        for (int r = 0; r < 5; r++)
        {
            float t = 0.10f + 0.20f * r;
            Vector3 probePos = Vector3.Lerp(pBottomExact, pTopExact, t);
            Vector3 origin = new Vector3(probePos.x, rayStartY, probePos.z);

            if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, rayMaxDist, envMask, QueryTriggerInteraction.Ignore) &&
                hit.collider != null &&
                (hit.collider.gameObject.name.StartsWith("SmoothStairRamp_", System.StringComparison.OrdinalIgnoreCase) ||
                 hit.collider.gameObject.name.StartsWith("StairTopLanding_", System.StringComparison.OrdinalIgnoreCase)))
            {
                if (r > 0) sbHeights.Append(" -> ");
                sbHeights.Append(hit.point.y.ToString("F2", CultureInfo.InvariantCulture));
                if (hit.point.y <= prevHitY + 0.01f)
                    monotonic = false;
                prevHitY = hit.point.y;
            }
            else
            {
                allHit = false;
                if (r > 0) sbHeights.Append(" -> ");
                sbHeights.Append("MISS");
            }
        }

        string report = $"[StairVerify #{stairIndex}] {sourceName} | slope={slopeDeg:F1}° | center={rampGo.transform.position} | size={rampBox.size} | 5-Ray Y=[{sbHeights}]";
        if (allHit && monotonic)
            Debug.Log(report);
        else
            Debug.LogError(report + " (FAILED RAYCAST VERIFY!)");

        return true;
    }

    private static float ComputeAxisElevationDelta(List<Vector3> pts, float minCoord, float maxCoord, bool useX)
    {
        float span = maxCoord - minCoord;
        if (span < 0.01f)
            return 0f;

        float lowCut = minCoord + span * 0.25f;
        float highCut = maxCoord - span * 0.25f;
        float lowSum = 0f;
        float highSum = 0f;
        int lowCount = 0;
        int highCount = 0;

        for (int i = 0; i < pts.Count; i++)
        {
            Vector3 p = pts[i];
            float c = useX ? p.x : p.z;
            if (c <= lowCut)
            {
                lowSum += p.y;
                lowCount++;
            }
            if (c >= highCut)
            {
                highSum += p.y;
                highCount++;
            }
        }

        if (lowCount == 0 || highCount == 0)
            return 0f;

        return (highSum / highCount) - (lowSum / lowCount);
    }

    private static List<VertexClusterData> SplitMeshIntoWorldVertexClusters(
        MeshFilter mf,
        Transform tr,
        Bounds fallbackWorldBounds,
        float cellSize)
    {
        var result = new List<VertexClusterData>();
        if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable)
        {
            result.Add(new VertexClusterData
            {
                Bounds = fallbackWorldBounds,
                Points = new List<Vector3>()
            });
            return result;
        }

        Mesh mesh = mf.sharedMesh;
        Vector3[] verts = mesh.vertices;
        int[] tris = mesh.triangles;
        if (verts == null || verts.Length == 0 || tris == null || tris.Length < 3)
        {
            result.Add(new VertexClusterData
            {
                Bounds = fallbackWorldBounds,
                Points = new List<Vector3>()
            });
            return result;
        }

        int n = verts.Length;
        int[] parent = new int[n];
        Vector3[] worldVerts = new Vector3[n];
        var buckets = new Dictionary<QuantizedPosKey, int>(n);
        float invCell = 1f / Mathf.Max(0.01f, cellSize);

        for (int i = 0; i < n; i++)
        {
            parent[i] = i;
            Vector3 w = tr.TransformPoint(verts[i]);
            worldVerts[i] = w;

            var key = new QuantizedPosKey(
                Mathf.RoundToInt(w.x * invCell),
                Mathf.RoundToInt(w.y * invCell),
                Mathf.RoundToInt(w.z * invCell));

            if (buckets.TryGetValue(key, out int existingIdx))
            {
                UnionFindMerge(parent, existingIdx, i);
            }
            else
            {
                buckets[key] = i;
            }
        }

        for (int t = 0; t + 2 < tris.Length; t += 3)
        {
            int a = tris[t];
            int b = tris[t + 1];
            int c = tris[t + 2];
            if (a >= 0 && a < n && b >= 0 && b < n) UnionFindMerge(parent, a, b);
            if (a >= 0 && a < n && c >= 0 && c < n) UnionFindMerge(parent, a, c);
        }

        var clustersByRoot = new Dictionary<int, VertexClusterData>();
        for (int i = 0; i < n; i++)
        {
            int root = UnionFindRoot(parent, i);
            if (clustersByRoot.TryGetValue(root, out VertexClusterData vc))
            {
                Bounds gb = vc.Bounds;
                gb.Encapsulate(worldVerts[i]);
                vc.Bounds = gb;
                vc.Points.Add(worldVerts[i]);
                clustersByRoot[root] = vc;
            }
            else
            {
                clustersByRoot[root] = new VertexClusterData
                {
                    Bounds = new Bounds(worldVerts[i], Vector3.zero),
                    Points = new List<Vector3>(128) { worldVerts[i] }
                };
            }
        }

        foreach (var kvp in clustersByRoot)
        {
            result.Add(kvp.Value);
        }
        return result;
    }

    private static bool HasMaterialWithToken(Renderer rend, string token)
    {
        if (rend == null || string.IsNullOrEmpty(token))
            return false;

        Material[] mats = rend.sharedMaterials;
        if (mats == null)
            return false;

        for (int i = 0; i < mats.Length; i++)
        {
            if (mats[i] != null && mats[i].name.IndexOf(token, System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return false;
    }

    private static void StripMeshColliders(GameObject go)
    {
        if (go == null)
            return;

        Collider[] cols = go.GetComponents<Collider>();
        for (int i = 0; i < cols.Length; i++)
        {
            if (cols[i] != null)
                Object.DestroyImmediate(cols[i]);
        }
    }

    private static List<Bounds> SplitMeshIntoWorldClusterBounds(
        MeshFilter mf,
        Transform tr,
        Bounds fallbackWorldBounds,
        float cellSize)
    {
        List<VertexClusterData> clusters = SplitMeshIntoWorldVertexClusters(mf, tr, fallbackWorldBounds, cellSize);
        var result = new List<Bounds>(clusters.Count);
        for (int i = 0; i < clusters.Count; i++)
            result.Add(clusters[i].Bounds);
        return result;
    }

    private static int UnionFindRoot(int[] parent, int x)
    {
        while (parent[x] != x)
        {
            parent[x] = parent[parent[x]];
            x = parent[x];
        }
        return x;
    }

    private static void UnionFindMerge(int[] parent, int a, int b)
    {
        int ra = UnionFindRoot(parent, a);
        int rb = UnionFindRoot(parent, b);
        if (ra != rb)
            parent[rb] = ra;
    }

    private static void CreateBoundaryBox(Transform parent, string name, int layer, Vector3 center, Vector3 size)
    {
        var wall = new GameObject(name);
        wall.layer = layer;
        wall.isStatic = true;
        wall.transform.SetParent(parent, false);
        wall.transform.position = center;

        var box = wall.AddComponent<BoxCollider>();
        box.size = size;
        box.isTrigger = false;
    }

    private static void EnsurePvPWeaponInventoryAndBuyMenu(Scene targetScene, GameObject playerGo)
    {
        string[] orderedWeaponFiles =
        {
            "Weapon_AK47.asset",
            "Weapon_M16A1.asset",
            "Weapon_HK_MP5.asset",
            "Weapon_FN_Five_Seven.asset",
            "Weapon_Shotgun.asset",
            "Weapon_Barrett_M82A1.asset"
        };

        var loadedWeapons = new List<WeaponData>();
        WeaponData defaultStarter = null;
        WeaponData defaultAk = null;
        for (int i = 0; i < orderedWeaponFiles.Length; i++)
        {
            WeaponData wd = AssetDatabase.LoadAssetAtPath<WeaponData>(WeaponsAssetDir + "/" + orderedWeaponFiles[i]);
            if (wd != null)
            {
                loadedWeapons.Add(wd);
                if (defaultStarter == null && orderedWeaponFiles[i] == "Weapon_FN_Five_Seven.asset")
                    defaultStarter = wd;
                if (defaultAk == null && orderedWeaponFiles[i] == "Weapon_AK47.asset")
                    defaultAk = wd;
            }
        }

        if (playerGo != null && loadedWeapons.Count > 0)
        {
            WeaponInventory inv = playerGo.GetComponent<WeaponInventory>();
            if (inv == null)
                inv = playerGo.AddComponent<WeaponInventory>();

            inv.availableWeapons = loadedWeapons;
            inv.defaultWeapon = defaultStarter != null ? defaultStarter : (defaultAk != null ? defaultAk : loadedWeapons[0]);
            inv.freeTrainingMode = false;
            inv.currentMoney = 1000;
            inv.enabled = true;
            EditorUtility.SetDirty(inv);
        }

        GameObject canvasGo = FindRootByName(targetScene, "PvPHUDCanvas") ?? FindRootByName(targetScene, "TrainingCanvas");
        if (canvasGo != null && Object.FindFirstObjectByType<BuyMenuController>(FindObjectsInactive.Include) == null)
        {
            GameObject buyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BuyMenuPrefabPath);
            if (buyPrefab != null)
            {
                GameObject buyInstance = PrefabUtility.InstantiatePrefab(buyPrefab, canvasGo.transform) as GameObject;
                if (buyInstance == null)
                    buyInstance = Object.Instantiate(buyPrefab, canvasGo.transform);
                buyInstance.name = "BuyMenuPanel";

                var cg = buyInstance.GetComponent<CanvasGroup>();
                if (cg != null)
                {
                    cg.alpha = 0f;
                    cg.interactable = false;
                    cg.blocksRaycasts = false;
                }
                EditorUtility.SetDirty(buyInstance);
            }
            else
            {
                Debug.LogWarning($"[SetupPvPMultiplayerTool] Thiếu '{BuyMenuPrefabPath}'. Hãy chạy Tools/TrainingGround/Generate Weapons & Build Buy Menu trước.");
            }
        }
    }

    private static int CreateSpawnMarkersForTeam(
        Transform container,
        Vector4[] points,
        SpawnPointMarker.SpawnTeam team,
        string prefix,
        int envMask,
        float rayStartY,
        float rayDist,
        ref Vector3 primaryPos,
        ref Quaternion primaryRot,
        ref Transform primaryMarker)
    {
        int valid = 0;
        for (int i = 0; i < points.Length; i++)
        {
            Vector4 sp = points[i];
            Vector3 probeOrigin = new Vector3(sp.x, rayStartY, sp.z);
            Vector3 finalPos = new Vector3(sp.x, 1.5f, sp.z);
            bool foundFloor = false;

            RaycastHit[] hits = Physics.RaycastAll(probeOrigin, Vector3.down, rayDist, envMask, QueryTriggerInteraction.Ignore);
            if (hits != null && hits.Length > 0)
            {
                System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
                for (int h = hits.Length - 1; h >= 0; h--)
                {
                    if (Vector3.Angle(hits[h].normal, Vector3.up) > 25f)
                        continue;
                    finalPos = hits[h].point + Vector3.up * 0.04f;
                    foundFloor = true;
                    break;
                }
            }

            Quaternion finalRot = Quaternion.Euler(0f, sp.w, 0f);
            GameObject markerGo = new GameObject($"{prefix}_{i}");
            markerGo.transform.SetParent(container, false);
            markerGo.transform.SetPositionAndRotation(finalPos, finalRot);

            SpawnPointMarker marker = markerGo.AddComponent<SpawnPointMarker>();
            marker.team = team;
            marker.spawnIndex = i;
            marker.autoSnapToGround = true;
            marker.groundClearance = 0.04f;

            if (foundFloor)
                valid++;

            if (team == SpawnPointMarker.SpawnTeam.Solo && i == 0)
            {
                primaryPos = finalPos;
                primaryRot = finalRot;
                primaryMarker = markerGo.transform;
            }
        }

        return valid;
    }

    private static string ResolveNakamaLuaPath()
    {
        string relative = Path.GetFullPath(Path.Combine(Application.dataPath, "../../NakamaBackend/data/modules/fps_match.lua"));
        if (File.Exists(relative))
            return relative;
        return DefaultNakamaLuaPath;
    }

    private static string BuildLuaMapSpawnBlockFromScene(string scenePath, string luaKey)
    {
        EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        MapSpawnPointsRegistry registry = Object.FindFirstObjectByType<MapSpawnPointsRegistry>(FindObjectsInactive.Include);
        if (registry == null)
        {
            Debug.LogWarning($"[SetupPvPMultiplayerTool] Scene '{scenePath}' chưa có MapSpawnPointsRegistry. Hãy chạy Setup Spawn Points trước.");
            return null;
        }

        List<SpawnPointMarker> solo = registry.GetMarkersForTeam(SpawnPointMarker.SpawnTeam.Solo);
        List<SpawnPointMarker> red = FilterExactTeam(registry, SpawnPointMarker.SpawnTeam.Red);
        List<SpawnPointMarker> blue = FilterExactTeam(registry, SpawnPointMarker.SpawnTeam.Blue);

        if (red.Count == 0) red = solo;
        if (blue.Count == 0) blue = solo;

        var sb = new StringBuilder();
        sb.AppendLine($"    {luaKey} = {{");
        AppendLuaSpawnArray(sb, "Solo", solo);
        sb.AppendLine(",");
        AppendLuaSpawnArray(sb, "Red", red);
        sb.AppendLine(",");
        AppendLuaSpawnArray(sb, "Blue", blue);
        sb.AppendLine();
        sb.Append("    },");
        return sb.ToString();
    }

    private static List<SpawnPointMarker> FilterExactTeam(MapSpawnPointsRegistry registry, SpawnPointMarker.SpawnTeam team)
    {
        SpawnPointMarker[] all = registry.GetComponentsInChildren<SpawnPointMarker>(false);
        var list = new List<SpawnPointMarker>();
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] != null && all[i].gameObject.activeInHierarchy && all[i].team == team)
                list.Add(all[i]);
        }
        list.Sort((a, b) => a.spawnIndex.CompareTo(b.spawnIndex));
        return list;
    }

    private static void AppendLuaSpawnArray(StringBuilder sb, string teamKey, List<SpawnPointMarker> markers)
    {
        sb.AppendLine($"        {teamKey} = {{");
        for (int i = 0; i < markers.Count; i++)
        {
            Vector3 p = markers[i].transform.position;
            float ry = Mathf.Repeat(markers[i].transform.eulerAngles.y, 360f);
            string comma = i < markers.Count - 1 ? "," : string.Empty;
            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "            {{ x = {0:0.##}, y = {1:0.##}, z = {2:0.##}, ry = {3:0.##} }}{4}",
                p.x, p.y, p.z, ry, comma);
            sb.AppendLine();
        }
        sb.Append("        }");
    }

    private static void EnsureMapHorizontalOnXZ(GameObject arenaRoot)
    {
        Bounds initial = ComputeCombinedWorldBounds(arenaRoot);
        if (initial.size.y <= initial.size.x && initial.size.y <= initial.size.z)
            return;

        Quaternion bestRot = Quaternion.Euler(-90f, 0f, 0f);
        float bestScore = float.MinValue;
        Quaternion[] candidates = { Quaternion.Euler(-90f, 0f, 0f), Quaternion.Euler(90f, 0f, 0f) };

        for (int c = 0; c < candidates.Length; c++)
        {
            arenaRoot.transform.localRotation = candidates[c];
            Bounds b = ComputeCombinedWorldBounds(arenaRoot);
            if (b.size.y > b.size.x || b.size.y > b.size.z)
                continue;

            float largestArea = 0f;
            float groundCenterY = b.center.y;
            MeshRenderer[] mrs = arenaRoot.GetComponentsInChildren<MeshRenderer>(true);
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

        arenaRoot.transform.localRotation = bestRot;
    }

    private static Bounds ComputeCombinedWorldBounds(GameObject root)
    {
        MeshRenderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(true);
        if (renderers == null || renderers.Length == 0)
            return new Bounds(root.transform.position, new Vector3(80f, 10f, 80f));

        Bounds b = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            b.Encapsulate(renderers[i].bounds);
        return b;
    }

    private static bool ShouldSkipDecorativeCollider(string objName, Vector3 worldSize)
    {
        string[] skipTokens = { "leaf", "leaves", "foliage", "grass", "weed", "vine", "bush", "shrub", "flower", "particle" };
        for (int i = 0; i < skipTokens.Length; i++)
        {
            if (objName.IndexOf(skipTokens[i], System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return worldSize != Vector3.zero && worldSize.magnitude < 0.8f && worldSize.y < 0.35f;
    }

    private static void RemoveTrainingGroundFromMap1(Scene map1)
    {
        EnemyController[] bots = Object.FindObjectsByType<EnemyController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < bots.Length; i++)
        {
            if (bots[i] != null)
                Object.DestroyImmediate(bots[i].gameObject);
        }

        TrainingManager[] tms = Object.FindObjectsByType<TrainingManager>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < tms.Length; i++)
        {
            if (tms[i] != null)
                Object.DestroyImmediate(tms[i].gameObject);
        }

        TrainingHUDController[] thuds = Object.FindObjectsByType<TrainingHUDController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < thuds.Length; i++)
        {
            if (thuds[i] != null)
                Object.DestroyImmediate(thuds[i]);
        }

        // Dọn các Panel UI và object riêng của chế độ Training Ground (giữ lại BuyMenuPanel cho PvP!)
        string[] trainingObjectNames =
        {
            "TrainingGroundArena",
            "TestPlaceManager",
            "TrainingPanel",
            "TrainingStatsPanel",
            "KeybindHintsPanel",
            "PlacingModeBanner"
        };

        GameObject[] roots = map1.GetRootGameObjects();
        for (int r = 0; r < roots.Length; r++)
        {
            if (roots[r] == null) continue;
            if (roots[r].name == "TrainingCanvas")
                roots[r].name = "PvPHUDCanvas";

            Transform[] descendants = roots[r].GetComponentsInChildren<Transform>(true);
            for (int d = descendants.Length - 1; d >= 0; d--)
            {
                if (descendants[d] == null) continue;
                GameObject go = descendants[d].gameObject;
                for (int t = 0; t < trainingObjectNames.Length; t++)
                {
                    if (go.name == trainingObjectNames[t])
                    {
                        Object.DestroyImmediate(go);
                        break;
                    }
                }
            }
        }
    }

    private static void CloneGameplayRigFromTestPlace(Scene targetMap1)
    {
        Scene template = EditorSceneManager.OpenScene(TestPlaceScenePath, OpenSceneMode.Additive);
        try
        {
            // Xóa Main Camera trống mặc định của Map1 nếu đang dùng Main Camera từ TestPlace
            GameObject[] map1Roots = targetMap1.GetRootGameObjects();
            for (int i = 0; i < map1Roots.Length; i++)
            {
                if (map1Roots[i].name == "Main Camera" || map1Roots[i].name == "EventSystem")
                    Object.DestroyImmediate(map1Roots[i]);
            }

            string[] wantedRoots =
            {
                "Main Camera",
                "Player",
                "FreeLook Camera",
                "GameManager",
                "TrainingCanvas",
                "EventSystem",
                "Global Volume"
            };

            GameObject[] templateRoots = template.GetRootGameObjects();
            foreach (string wanted in wantedRoots)
            {
                // Tránh trùng lặp nếu đã tồn tại ở Map1
                if (FindRootByName(targetMap1, wanted) != null)
                    continue;

                for (int i = 0; i < templateRoots.Length; i++)
                {
                    if (templateRoots[i] != null && templateRoots[i].name == wanted)
                    {
                        SceneManager.MoveGameObjectToScene(templateRoots[i], targetMap1);
                        break;
                    }
                }
            }
        }
        finally
        {
            EditorSceneManager.CloseScene(template, true);
            SceneManager.SetActiveScene(targetMap1);
        }
    }

    private static GameObject FindRootByName(Scene scene, string rootName)
    {
        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            if (roots[i] != null && roots[i].name == rootName)
                return roots[i];
        }
        return null;
    }

    private static void ConfigureMap1Camera(int envLayer)
    {
        Camera mainCam = Camera.main;
        if (mainCam != null)
        {
            mainCam.nearClipPlane = 0.05f;
            if (mainCam.GetComponent<CinemachineBrain>() == null)
                mainCam.gameObject.AddComponent<CinemachineBrain>();
            EditorUtility.SetDirty(mainCam);
        }

        CinemachineDeoccluder[] deoccluders = Object.FindObjectsByType<CinemachineDeoccluder>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < deoccluders.Length; i++)
        {
            deoccluders[i].CollideAgainst = 1 << envLayer;
            deoccluders[i].MinimumDistanceFromTarget = 3.2f;
            var avoid = deoccluders[i].AvoidObstacles;
            avoid.Enabled = true;
            avoid.CameraRadius = 0.45f;
            avoid.Damping = 0.22f;
            avoid.DampingWhenOccluded = 0.08f;
            deoccluders[i].AvoidObstacles = avoid;
            EditorUtility.SetDirty(deoccluders[i]);
        }
    }

    private static void WireNakamaNetworkRoot(
        Scene scene,
        string mapName,
        GameObject remotePrefab,
        GameObject bulletPrefab,
        GetHit playerGetHit,
        Controller playerCtrl,
        Shooting playerShooting,
        out NakamaMatchSync sync,
        out MatchGameplayBridge bridge)
    {
        GameObject netRoot = FindRootByName(scene, "NakamaNetworkRoot");
        if (netRoot == null)
            netRoot = new GameObject("NakamaNetworkRoot");

        sync = netRoot.GetComponent<NakamaMatchSync>();
        if (sync == null)
            sync = netRoot.AddComponent<NakamaMatchSync>();

        bridge = netRoot.GetComponent<MatchGameplayBridge>();
        if (bridge == null)
            bridge = netRoot.AddComponent<MatchGameplayBridge>();

        var syncSo = new SerializedObject(sync);
        syncSo.FindProperty("defaultMode").stringValue = "deathmatch";
        syncSo.FindProperty("defaultMapName").stringValue = mapName;
        syncSo.FindProperty("localPlayerTransform").objectReferenceValue = playerCtrl != null ? playerCtrl.transform : null;
        syncSo.FindProperty("remotePlayerPrefab").objectReferenceValue = remotePrefab;
        syncSo.ApplyModifiedPropertiesWithoutUndo();

        var bridgeSo = new SerializedObject(bridge);
        bridgeSo.FindProperty("gameMode").stringValue = "deathmatch";
        bridgeSo.FindProperty("mapName").stringValue = mapName;
        bridgeSo.FindProperty("mainMenuSceneName").stringValue = "MainMenuUI";
        bridgeSo.FindProperty("autoJoinOnStart").boolValue = true;
        bridgeSo.FindProperty("useLegacyOnGui").boolValue = false;
        bridgeSo.FindProperty("matchSync").objectReferenceValue = sync;
        bridgeSo.FindProperty("localPlayerGetHit").objectReferenceValue = playerGetHit;
        bridgeSo.FindProperty("localPlayerController").objectReferenceValue = playerCtrl;
        bridgeSo.FindProperty("localPlayerShooting").objectReferenceValue = playerShooting;
        bridgeSo.FindProperty("bulletVisualPrefab").objectReferenceValue = bulletPrefab;
        bridgeSo.ApplyModifiedPropertiesWithoutUndo();

        EditorUtility.SetDirty(sync);
        EditorUtility.SetDirty(bridge);
    }

    // ==================== PvP HUD & IN-MATCH CHAT BUILDER ====================

    private static void BuildMap1PvPHudAndChat(Scene map1, NakamaMatchSync matchSync, MatchGameplayBridge bridge)
    {
        // Load Warm Sunset Glass theme resources
        Sprite pillFrosted = AssetDatabase.LoadAssetAtPath<Sprite>(ThemeSpritesDir + "/Pill_FrostedInput.png");
        Sprite pillOutline = AssetDatabase.LoadAssetAtPath<Sprite>(ThemeSpritesDir + "/Pill_OutlineButton.png");
        Sprite pillSolidSoft = AssetDatabase.LoadAssetAtPath<Sprite>(ThemeSpritesDir + "/Pill_SolidSoft.png");
        Sprite cardGlass = AssetDatabase.LoadAssetAtPath<Sprite>(ThemeSpritesDir + "/Card_ModalGlass.png");
        Sprite vignetteSprite = EnsureDamageVignetteSprite();

        TMP_FontAsset fontBold = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(ThemeFontsDir + "/Montserrat-Bold SDF.asset") ?? TMP_Settings.defaultFontAsset;
        TMP_FontAsset fontMedium = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(ThemeFontsDir + "/Montserrat-Medium SDF.asset") ?? fontBold;

        // Ensure PvPHUDCanvas
        GameObject canvasGo = FindRootByName(map1, "PvPHUDCanvas");
        if (canvasGo == null)
        {
            canvasGo = new GameObject("PvPHUDCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var c = canvasGo.GetComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;
        }

        var scaler = canvasGo.GetComponent<CanvasScaler>() ?? canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        RectTransform canvasRect = canvasGo.GetComponent<RectTransform>();

        // Remove any previous MatchHUD / InMatchChatPanel objects for clean rebuild
        MatchHUDController[] oldHuds = Object.FindObjectsByType<MatchHUDController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < oldHuds.Length; i++)
        {
            if (oldHuds[i] != null) Object.DestroyImmediate(oldHuds[i].gameObject);
        }
        InMatchChatController[] oldChats = Object.FindObjectsByType<InMatchChatController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < oldChats.Length; i++)
        {
            if (oldChats[i] != null) Object.DestroyImmediate(oldChats[i].gameObject);
        }

        Color colGlassDark = new Color(0.082f, 0.051f, 0.039f, 0.78f);
        Color colBackdropDim = new Color(0.071f, 0.043f, 0.027f, 0.78f);
        Color colCoral = new Color(0.965f, 0.580f, 0.463f, 1f);
        Color colWarmStatus = new Color(1f, 0.894f, 0.839f, 0.95f);

        // ---------- 1. MatchHUD ----------
        var hudGo = new GameObject("MatchHUD", typeof(RectTransform), typeof(MatchHUDController));
        hudGo.transform.SetParent(canvasRect, false);
        var hudRect = hudGo.GetComponent<RectTransform>();
        hudRect.anchorMin = Vector2.zero;
        hudRect.anchorMax = Vector2.one;
        hudRect.offsetMin = Vector2.zero;
        hudRect.offsetMax = Vector2.zero;
        // Put MatchHUD behind HP/Ammo/Crosshair or keep DamageVignette safely at index 0
        hudGo.transform.SetAsFirstSibling();

        // Damage Vignette (fullscreen Image, raycastTarget = false)
        var vigGo = new GameObject("DamageVignette", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        vigGo.transform.SetParent(hudRect, false);
        var vigRect = vigGo.GetComponent<RectTransform>();
        vigRect.anchorMin = Vector2.zero;
        vigRect.anchorMax = Vector2.one;
        vigRect.offsetMin = Vector2.zero;
        vigRect.offsetMax = Vector2.zero;
        var vigImg = vigGo.GetComponent<Image>();
        vigImg.sprite = vignetteSprite;
        vigImg.type = Image.Type.Simple;
        vigImg.preserveAspect = false;
        vigImg.color = new Color(1f, 1f, 1f, 0f);
        vigImg.raycastTarget = false;

        // Top-Center Match Pill + Status + Disconnect Row
        var topBarGo = new GameObject("TopMatchBar", typeof(RectTransform));
        topBarGo.transform.SetParent(hudRect, false);
        var topBarRect = topBarGo.GetComponent<RectTransform>();
        topBarRect.anchorMin = new Vector2(0.5f, 1f);
        topBarRect.anchorMax = new Vector2(0.5f, 1f);
        topBarRect.pivot = new Vector2(0.5f, 1f);
        topBarRect.anchoredPosition = new Vector2(0f, -14f);
        topBarRect.sizeDelta = new Vector2(620f, 130f);

        var pillGo = CreateGlassBox(topBarRect, "MatchPill", pillFrosted, colGlassDark, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(400f, 40f), 128f / 40f);
        TMP_Text matchPillTmp = CreateHudTmp(pillGo.GetComponent<RectTransform>(), "MatchPillText", "MAP1 • 05:00 • CONNECTING", fontBold, 16f, Color.white, TextAlignmentOptions.Center);

        var statusGo = CreateGlassBox(topBarRect, "StatusBanner", pillFrosted, colGlassDark, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -46f), new Vector2(580f, 34f), 128f / 34f);
        TMP_Text statusTmp = CreateHudTmp(statusGo.GetComponent<RectTransform>(), "StatusText", "", fontMedium, 14f, colWarmStatus, TextAlignmentOptions.Center);
        statusGo.SetActive(false);

        var discRowGo = new GameObject("DisconnectButtonsRow", typeof(RectTransform));
        discRowGo.transform.SetParent(topBarRect, false);
        var discRowRect = discRowGo.GetComponent<RectTransform>();
        discRowRect.anchorMin = new Vector2(0.5f, 1f);
        discRowRect.anchorMax = new Vector2(0.5f, 1f);
        discRowRect.pivot = new Vector2(0.5f, 1f);
        discRowRect.anchoredPosition = new Vector2(0f, -86f);
        discRowRect.sizeDelta = new Vector2(380f, 38f);
        Button reconnectBtn = CreateHudActionButton(discRowRect, "ReconnectButton", "RECONNECT", pillOutline, fontBold, 14f, new Vector2(-95f, 0f), new Vector2(170f, 36f), Color.white);
        Button discMenuBtn = CreateHudActionButton(discRowRect, "DisconnectMenuButton", "MAIN MENU", pillSolidSoft, fontBold, 14f, new Vector2(95f, 0f), new Vector2(170f, 36f), new Color(1f, 1f, 1f, 0.85f));
        discRowGo.SetActive(false);

        // Top-Right Kill Feed (5 prebuilt rows)
        var kfGo = new GameObject("KillFeedPanel", typeof(RectTransform));
        kfGo.transform.SetParent(hudRect, false);
        var kfRect = kfGo.GetComponent<RectTransform>();
        kfRect.anchorMin = new Vector2(1f, 1f);
        kfRect.anchorMax = new Vector2(1f, 1f);
        kfRect.pivot = new Vector2(1f, 1f);
        kfRect.anchoredPosition = new Vector2(-18f, -14f);
        kfRect.sizeDelta = new Vector2(380f, 200f);

        CanvasGroup[] kfGroups = new CanvasGroup[5];
        TMP_Text[] kfTexts = new TMP_Text[5];
        for (int i = 0; i < 5; i++)
        {
            var rowGo = CreateGlassBox(kfRect, $"KillFeedRow_{i}", pillFrosted, colGlassDark,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(0f, -i * 36f), new Vector2(380f, 30f), 128f / 30f);
            var cg = rowGo.AddComponent<CanvasGroup>();
            cg.interactable = false;
            cg.blocksRaycasts = false;
            kfGroups[i] = cg;
            kfTexts[i] = CreateHudTmp(rowGo.GetComponent<RectTransform>(), "Text", string.Empty, fontMedium, 14f, Color.white, TextAlignmentOptions.MidlineRight, 14f);
            rowGo.SetActive(false);
        }

        // Center Status Banner (Countdown / Waiting / Respawn)
        var centerBannerGo = CreateGlassBox(hudRect, "CenterStatusBanner", pillFrosted, colGlassDark,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0f, 215f), new Vector2(580f, 54f), 128f / 54f);
        TMP_Text centerBannerTmp = CreateHudTmp(centerBannerGo.GetComponent<RectTransform>(), "BannerText", string.Empty, fontBold, 20f, colCoral, TextAlignmentOptions.Center);
        centerBannerGo.SetActive(false);

        // Scoreboard & End-Match Modal Overlay
        var sbGo = new GameObject("ScoreboardPanel", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
        sbGo.transform.SetParent(hudRect, false);
        var sbRect = sbGo.GetComponent<RectTransform>();
        sbRect.anchorMin = Vector2.zero;
        sbRect.anchorMax = Vector2.one;
        sbRect.offsetMin = Vector2.zero;
        sbRect.offsetMax = Vector2.zero;
        var sbCanvas = sbGo.GetComponent<Canvas>();
        sbCanvas.overrideSorting = true;
        sbCanvas.sortingOrder = 5;

        var sbBackdrop = new GameObject("Backdrop", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        sbBackdrop.transform.SetParent(sbRect, false);
        var sbbRect = sbBackdrop.GetComponent<RectTransform>();
        sbbRect.anchorMin = Vector2.zero;
        sbbRect.anchorMax = Vector2.one;
        sbbRect.offsetMin = Vector2.zero;
        sbbRect.offsetMax = Vector2.zero;
        var sbbImg = sbBackdrop.GetComponent<Image>();
        sbbImg.color = colBackdropDim;
        sbbImg.raycastTarget = true;

        var sbCard = new GameObject("ScoreboardCard", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        sbCard.transform.SetParent(sbRect, false);
        var sbCardRect = sbCard.GetComponent<RectTransform>();
        sbCardRect.anchorMin = new Vector2(0.5f, 0.5f);
        sbCardRect.anchorMax = new Vector2(0.5f, 0.5f);
        sbCardRect.pivot = new Vector2(0.5f, 0.5f);
        sbCardRect.anchoredPosition = Vector2.zero;
        sbCardRect.sizeDelta = new Vector2(920f, 600f);
        var sbCardImg = sbCard.GetComponent<Image>();
        sbCardImg.sprite = cardGlass;
        sbCardImg.type = Image.Type.Sliced;
        sbCardImg.pixelsPerUnitMultiplier = 1.5f;
        sbCardImg.color = Color.white;

        var accent = new GameObject("TopAccent", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        accent.transform.SetParent(sbCardRect, false);
        var accentRect = accent.GetComponent<RectTransform>();
        accentRect.anchorMin = new Vector2(0.5f, 1f);
        accentRect.anchorMax = new Vector2(0.5f, 1f);
        accentRect.pivot = new Vector2(0.5f, 0.5f);
        accentRect.anchoredPosition = new Vector2(0f, -26f);
        accentRect.sizeDelta = new Vector2(72f, 4f);
        var accentImg = accent.GetComponent<Image>();
        accentImg.color = new Color(colCoral.r, colCoral.g, colCoral.b, 0.85f);
        accentImg.raycastTarget = false;

        TMP_Text sbTitleTmp = CreateFreeHudTmp(sbCardRect, "ScoreboardTitleText", "SCOREBOARD", fontBold, 32f, Color.white, TextAlignmentOptions.Center, new Vector2(0f, 240f), new Vector2(780f, 46f), 6f);
        TMP_Text sbSubTmp = CreateFreeHudTmp(sbCardRect, "ScoreboardSubtitleText", "DEATHMATCH • MAP1", fontMedium, 16f, colWarmStatus, TextAlignmentOptions.Center, new Vector2(0f, 198f), new Vector2(780f, 30f));

        // Header Row (PLAYER | K | D | A | SCORE | MMR)
        var sbHeaderGo = new GameObject("HeaderRow", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        sbHeaderGo.transform.SetParent(sbCardRect, false);
        var sbHeaderRect = sbHeaderGo.GetComponent<RectTransform>();
        sbHeaderRect.anchorMin = new Vector2(0.5f, 0.5f);
        sbHeaderRect.anchorMax = new Vector2(0.5f, 0.5f);
        sbHeaderRect.pivot = new Vector2(0.5f, 0.5f);
        sbHeaderRect.anchoredPosition = new Vector2(0f, 152f);
        sbHeaderRect.sizeDelta = new Vector2(840f, 34f);
        var sbHeaderImg = sbHeaderGo.GetComponent<Image>();
        sbHeaderImg.color = new Color(1f, 1f, 1f, 0.08f);
        sbHeaderImg.raycastTarget = false;

        CreateColumnTmp(sbHeaderRect, "PlayerHeader", "PLAYER", 14f, 300f, fontBold, 14f, new Color(1f, 1f, 1f, 0.70f), TextAlignmentOptions.MidlineLeft);
        CreateColumnTmp(sbHeaderRect, "KillsHeader", "K", 324f, 64f, fontBold, 14f, new Color(1f, 1f, 1f, 0.70f), TextAlignmentOptions.Center);
        CreateColumnTmp(sbHeaderRect, "DeathsHeader", "D", 394f, 64f, fontBold, 14f, new Color(1f, 1f, 1f, 0.70f), TextAlignmentOptions.Center);
        CreateColumnTmp(sbHeaderRect, "AssistsHeader", "A", 464f, 64f, fontBold, 14f, new Color(1f, 1f, 1f, 0.70f), TextAlignmentOptions.Center);
        CreateColumnTmp(sbHeaderRect, "ScoreHeader", "SCORE", 536f, 96f, fontBold, 14f, new Color(1f, 1f, 1f, 0.70f), TextAlignmentOptions.Center);
        TMP_Text mmrHeaderTmp = CreateColumnTmp(sbHeaderRect, "MmrHeader", "MMR", 640f, 190f, fontBold, 14f, new Color(1f, 1f, 1f, 0.70f), TextAlignmentOptions.Center);
        mmrHeaderTmp.gameObject.SetActive(false);

        // 8 Pre-built Score Rows
        var hudCtrl = hudGo.GetComponent<MatchHUDController>();
        var hudSo = new SerializedObject(hudCtrl);

        SerializedProperty rowsProp = hudSo.FindProperty("rowSlots");
        rowsProp.arraySize = 8;

        for (int i = 0; i < 8; i++)
        {
            var rGo = new GameObject($"ScoreRow_{i}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            rGo.transform.SetParent(sbCardRect, false);
            var rRect = rGo.GetComponent<RectTransform>();
            rRect.anchorMin = new Vector2(0.5f, 0.5f);
            rRect.anchorMax = new Vector2(0.5f, 0.5f);
            rRect.pivot = new Vector2(0.5f, 0.5f);
            rRect.anchoredPosition = new Vector2(0f, 108f - i * 44f);
            rRect.sizeDelta = new Vector2(840f, 38f);
            var rBg = rGo.GetComponent<Image>();
            rBg.color = new Color(1f, 1f, 1f, 0.05f);
            rBg.raycastTarget = false;

            TMP_Text nameT = CreateColumnTmp(rRect, "NameText", "Player", 14f, 300f, fontMedium, 16f, Color.white, TextAlignmentOptions.MidlineLeft);
            TMP_Text kT = CreateColumnTmp(rRect, "KillsText", "0", 324f, 64f, fontBold, 16f, Color.white, TextAlignmentOptions.Center);
            TMP_Text dT = CreateColumnTmp(rRect, "DeathsText", "0", 394f, 64f, fontMedium, 16f, Color.white, TextAlignmentOptions.Center);
            TMP_Text aT = CreateColumnTmp(rRect, "AssistsText", "0", 464f, 64f, fontMedium, 16f, Color.white, TextAlignmentOptions.Center);
            TMP_Text sT = CreateColumnTmp(rRect, "ScoreText", "0", 536f, 96f, fontBold, 16f, Color.white, TextAlignmentOptions.Center);
            TMP_Text mT = CreateColumnTmp(rRect, "MmrText", "-", 640f, 190f, fontBold, 15f, Color.white, TextAlignmentOptions.Center);
            mT.richText = true;
            mT.gameObject.SetActive(false);

            SerializedProperty elem = rowsProp.GetArrayElementAtIndex(i);
            elem.FindPropertyRelative("root").objectReferenceValue = rGo;
            elem.FindPropertyRelative("rowBg").objectReferenceValue = rBg;
            elem.FindPropertyRelative("nameText").objectReferenceValue = nameT;
            elem.FindPropertyRelative("killsText").objectReferenceValue = kT;
            elem.FindPropertyRelative("deathsText").objectReferenceValue = dT;
            elem.FindPropertyRelative("assistsText").objectReferenceValue = aT;
            elem.FindPropertyRelative("scoreText").objectReferenceValue = sT;
            elem.FindPropertyRelative("mmrText").objectReferenceValue = mT;

            rGo.SetActive(false);
        }

        TMP_Text mmrSyncTmp = CreateFreeHudTmp(sbCardRect, "MmrSyncStatusText", "MMR Syncing...", fontMedium, 14f, colWarmStatus, TextAlignmentOptions.MidlineLeft, new Vector2(-280f, -252f), new Vector2(280f, 32f));
        mmrSyncTmp.gameObject.SetActive(false);

        var footerGo = new GameObject("EndMatchFooter", typeof(RectTransform));
        footerGo.transform.SetParent(sbCardRect, false);
        var footerRect = footerGo.GetComponent<RectTransform>();
        footerRect.anchorMin = new Vector2(0.5f, 0.5f);
        footerRect.anchorMax = new Vector2(0.5f, 0.5f);
        footerRect.pivot = new Vector2(0.5f, 0.5f);
        footerRect.anchoredPosition = new Vector2(0f, -252f);
        footerRect.sizeDelta = new Vector2(320f, 52f);
        Button returnMenuBtn = CreateHudActionButton(footerRect, "ReturnToMenuButton", "RETURN TO MAIN MENU", pillOutline, fontBold, 16f, Vector2.zero, new Vector2(290f, 48f), Color.white);
        footerGo.SetActive(false);

        sbGo.SetActive(false);

        // Wire MatchHUDController SerializedObject
        hudSo.FindProperty("bridge").objectReferenceValue = bridge;
        hudSo.FindProperty("matchPillText").objectReferenceValue = matchPillTmp;
        hudSo.FindProperty("statusContainer").objectReferenceValue = statusGo;
        hudSo.FindProperty("statusText").objectReferenceValue = statusTmp;
        hudSo.FindProperty("disconnectButtonsRow").objectReferenceValue = discRowGo;
        hudSo.FindProperty("reconnectButton").objectReferenceValue = reconnectBtn;
        hudSo.FindProperty("disconnectMenuButton").objectReferenceValue = discMenuBtn;

        SerializedProperty kfGroupsProp = hudSo.FindProperty("killFeedGroups");
        kfGroupsProp.arraySize = 5;
        SerializedProperty kfTextsProp = hudSo.FindProperty("killFeedTexts");
        kfTextsProp.arraySize = 5;
        for (int i = 0; i < 5; i++)
        {
            kfGroupsProp.GetArrayElementAtIndex(i).objectReferenceValue = kfGroups[i];
            kfTextsProp.GetArrayElementAtIndex(i).objectReferenceValue = kfTexts[i];
        }

        hudSo.FindProperty("damageVignetteImage").objectReferenceValue = vigImg;
        hudSo.FindProperty("centerBannerPanel").objectReferenceValue = centerBannerGo;
        hudSo.FindProperty("centerBannerText").objectReferenceValue = centerBannerTmp;
        hudSo.FindProperty("scoreboardPanel").objectReferenceValue = sbGo;
        hudSo.FindProperty("scoreboardTitleText").objectReferenceValue = sbTitleTmp;
        hudSo.FindProperty("scoreboardSubtitleText").objectReferenceValue = sbSubTmp;
        hudSo.FindProperty("mmrHeaderText").objectReferenceValue = mmrHeaderTmp;
        hudSo.FindProperty("mmrSyncStatusText").objectReferenceValue = mmrSyncTmp;
        hudSo.FindProperty("endMatchFooter").objectReferenceValue = footerGo;
        hudSo.FindProperty("returnToMenuButton").objectReferenceValue = returnMenuBtn;
        hudSo.ApplyModifiedPropertiesWithoutUndo();

        // ---------- 2. InMatchChatPanel (bottom-left above HealthPanel) ----------
        var chatGo = new GameObject("InMatchChatPanel", typeof(RectTransform), typeof(CanvasGroup), typeof(CanvasRenderer), typeof(Image), typeof(InMatchChatController));
        chatGo.transform.SetParent(canvasRect, false);
        var chatRect = chatGo.GetComponent<RectTransform>();
        chatRect.anchorMin = new Vector2(0f, 0f);
        chatRect.anchorMax = new Vector2(0f, 0f);
        chatRect.pivot = new Vector2(0f, 0f);
        chatRect.anchoredPosition = new Vector2(24f, 175f);
        chatRect.sizeDelta = new Vector2(460f, 250f);

        var chatCg = chatGo.GetComponent<CanvasGroup>();
        chatCg.alpha = 1f;
        chatCg.interactable = false;
        chatCg.blocksRaycasts = false;

        var chatCardImg = chatGo.GetComponent<Image>();
        chatCardImg.sprite = cardGlass;
        chatCardImg.type = Image.Type.Sliced;
        chatCardImg.pixelsPerUnitMultiplier = 1.5f;
        chatCardImg.color = new Color(0.085f, 0.055f, 0.045f, 0.72f);
        chatCardImg.raycastTarget = false;

        // MessagesText
        var msgGo = new GameObject("MessagesText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        msgGo.transform.SetParent(chatRect, false);
        var msgRect = msgGo.GetComponent<RectTransform>();
        msgRect.anchorMin = new Vector2(0f, 0f);
        msgRect.anchorMax = new Vector2(1f, 1f);
        msgRect.offsetMin = new Vector2(14f, 52f);
        msgRect.offsetMax = new Vector2(-14f, -28f);
        var msgTmp = msgGo.GetComponent<TextMeshProUGUI>();
        msgTmp.font = fontMedium;
        msgTmp.fontSize = 15f;
        msgTmp.alignment = TextAlignmentOptions.BottomLeft;
        msgTmp.textWrappingMode = TextWrappingModes.Normal;
        msgTmp.overflowMode = TextOverflowModes.Truncate;
        msgTmp.richText = true;
        msgTmp.lineSpacing = 4f;
        msgTmp.color = Color.white;
        msgTmp.text = string.Empty;
        msgTmp.raycastTarget = false;

        // HintText at top of chat box
        var hintGo = new GameObject("HintText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        hintGo.transform.SetParent(chatRect, false);
        var hintRect = hintGo.GetComponent<RectTransform>();
        hintRect.anchorMin = new Vector2(0f, 1f);
        hintRect.anchorMax = new Vector2(1f, 1f);
        hintRect.pivot = new Vector2(0.5f, 1f);
        hintRect.anchoredPosition = new Vector2(0f, -6f);
        hintRect.sizeDelta = new Vector2(-24f, 20f);
        var hintTmp = hintGo.GetComponent<TextMeshProUGUI>();
        hintTmp.font = fontMedium;
        hintTmp.fontSize = 12f;
        hintTmp.alignment = TextAlignmentOptions.MidlineLeft;
        hintTmp.textWrappingMode = TextWrappingModes.NoWrap;
        hintTmp.overflowMode = TextOverflowModes.Truncate;
        hintTmp.color = new Color(1f, 1f, 1f, 0.56f);
        hintTmp.text = "Press T or ENTER to chat";
        hintTmp.raycastTarget = false;

        // InputBar (hidden by default)
        var inputBarGo = new GameObject("InputBar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(TMP_InputField));
        inputBarGo.transform.SetParent(chatRect, false);
        var inputBarRect = inputBarGo.GetComponent<RectTransform>();
        inputBarRect.anchorMin = new Vector2(0f, 0f);
        inputBarRect.anchorMax = new Vector2(1f, 0f);
        inputBarRect.pivot = new Vector2(0.5f, 0f);
        inputBarRect.anchoredPosition = new Vector2(0f, 8f);
        inputBarRect.sizeDelta = new Vector2(-20f, 36f);

        var inputBgImg = inputBarGo.GetComponent<Image>();
        inputBgImg.sprite = pillFrosted;
        inputBgImg.type = Image.Type.Sliced;
        inputBgImg.pixelsPerUnitMultiplier = 128f / 36f;
        inputBgImg.color = new Color(1f, 1f, 1f, 0.90f);

        var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
        viewportGo.transform.SetParent(inputBarRect, false);
        var viewportRect = viewportGo.GetComponent<RectTransform>();
        viewportRect.anchorMin = Vector2.zero;
        viewportRect.anchorMax = Vector2.one;
        viewportRect.offsetMin = new Vector2(14f, 4f);
        viewportRect.offsetMax = new Vector2(-14f, -4f);

        var phGo = new GameObject("Placeholder", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        phGo.transform.SetParent(viewportRect, false);
        var phRect = phGo.GetComponent<RectTransform>();
        phRect.anchorMin = Vector2.zero;
        phRect.anchorMax = Vector2.one;
        phRect.offsetMin = Vector2.zero;
        phRect.offsetMax = Vector2.zero;
        var phTmp = phGo.GetComponent<TextMeshProUGUI>();
        phTmp.font = fontMedium;
        phTmp.fontSize = 15f;
        phTmp.alignment = TextAlignmentOptions.MidlineLeft;
        phTmp.textWrappingMode = TextWrappingModes.NoWrap;
        phTmp.overflowMode = TextOverflowModes.Overflow;
        phTmp.color = new Color(1f, 1f, 1f, 0.55f);
        phTmp.text = "Type a message...";
        phTmp.raycastTarget = false;

        var inTxtGo = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        inTxtGo.transform.SetParent(viewportRect, false);
        var inTxtRect = inTxtGo.GetComponent<RectTransform>();
        inTxtRect.anchorMin = Vector2.zero;
        inTxtRect.anchorMax = Vector2.one;
        inTxtRect.offsetMin = Vector2.zero;
        inTxtRect.offsetMax = Vector2.zero;
        var inTxtTmp = inTxtGo.GetComponent<TextMeshProUGUI>();
        inTxtTmp.font = fontMedium;
        inTxtTmp.fontSize = 15f;
        inTxtTmp.alignment = TextAlignmentOptions.MidlineLeft;
        inTxtTmp.textWrappingMode = TextWrappingModes.NoWrap;
        inTxtTmp.overflowMode = TextOverflowModes.Overflow;
        inTxtTmp.color = Color.white;
        inTxtTmp.text = string.Empty;
        inTxtTmp.raycastTarget = false;

        var chatInput = inputBarGo.GetComponent<TMP_InputField>();
        chatInput.transition = Selectable.Transition.None;
        chatInput.targetGraphic = inputBgImg;
        chatInput.textViewport = viewportRect;
        chatInput.textComponent = inTxtTmp;
        chatInput.placeholder = phTmp;
        chatInput.fontAsset = fontMedium;
        chatInput.pointSize = 15f;
        chatInput.characterLimit = 160;
        chatInput.customCaretColor = true;
        chatInput.caretColor = Color.white;
        chatInput.selectionColor = new Color(0.965f, 0.580f, 0.463f, 0.35f);
        inputBarGo.SetActive(false);

        var chatCtrl = chatGo.GetComponent<InMatchChatController>();
        var chatSo = new SerializedObject(chatCtrl);
        chatSo.FindProperty("matchSync").objectReferenceValue = matchSync;
        chatSo.FindProperty("panelCanvasGroup").objectReferenceValue = chatCg;
        chatSo.FindProperty("messagesText").objectReferenceValue = msgTmp;
        chatSo.FindProperty("hintText").objectReferenceValue = hintTmp;
        chatSo.FindProperty("inputBarRoot").objectReferenceValue = inputBarGo;
        chatSo.FindProperty("chatInputField").objectReferenceValue = chatInput;
        chatSo.ApplyModifiedPropertiesWithoutUndo();

        EditorUtility.SetDirty(hudCtrl);
        EditorUtility.SetDirty(chatCtrl);
        EditorUtility.SetDirty(canvasGo);
    }

    private static GameObject CreateGlassBox(
        RectTransform parent,
        string name,
        Sprite sprite,
        Color color,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 pivot,
        Vector2 anchoredPos,
        Vector2 size,
        float ppuMultiplier)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = pivot;
        rect.anchoredPosition = anchoredPos;
        rect.sizeDelta = size;

        var img = go.GetComponent<Image>();
        if (sprite != null)
        {
            img.sprite = sprite;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = ppuMultiplier;
        }
        img.color = color;
        img.raycastTarget = false;
        return go;
    }

    private static TMP_Text CreateHudTmp(
        RectTransform parent,
        string name,
        string text,
        TMP_FontAsset font,
        float fontSize,
        Color color,
        TextAlignmentOptions align,
        float horizontalPadding = 10f)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(horizontalPadding, 2f);
        rect.offsetMax = new Vector2(-horizontalPadding, -2f);

        var tmp = go.GetComponent<TextMeshProUGUI>();
        tmp.font = font;
        tmp.fontSize = fontSize;
        tmp.alignment = align;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Truncate;
        tmp.color = color;
        tmp.text = text;
        tmp.raycastTarget = false;
        return tmp;
    }

    private static TMP_Text CreateFreeHudTmp(
        RectTransform parent,
        string name,
        string text,
        TMP_FontAsset font,
        float fontSize,
        Color color,
        TextAlignmentOptions align,
        Vector2 anchoredPos,
        Vector2 size,
        float charSpacing = 0f)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = anchoredPos;
        rect.sizeDelta = size;

        var tmp = go.GetComponent<TextMeshProUGUI>();
        tmp.font = font;
        tmp.fontSize = fontSize;
        tmp.characterSpacing = charSpacing;
        tmp.alignment = align;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Truncate;
        tmp.color = color;
        tmp.text = text;
        tmp.raycastTarget = false;
        return tmp;
    }

    private static TMP_Text CreateColumnTmp(
        RectTransform parent,
        string name,
        string text,
        float xPos,
        float width,
        TMP_FontAsset font,
        float fontSize,
        Color color,
        TextAlignmentOptions align)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, 0f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.anchoredPosition = new Vector2(xPos, 0f);
        rect.sizeDelta = new Vector2(width, 0f);

        var tmp = go.GetComponent<TextMeshProUGUI>();
        tmp.font = font;
        tmp.fontSize = fontSize;
        tmp.alignment = align;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Truncate;
        tmp.color = color;
        tmp.text = text;
        tmp.raycastTarget = false;
        return tmp;
    }

    private static Button CreateHudActionButton(
        RectTransform parent,
        string name,
        string labelText,
        Sprite bgSprite,
        TMP_FontAsset font,
        float fontSize,
        Vector2 anchoredPos,
        Vector2 size,
        Color idleColor)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(UIButtonHoverEffect));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = anchoredPos;
        rect.sizeDelta = size;

        var img = go.GetComponent<Image>();
        if (bgSprite != null)
        {
            img.sprite = bgSprite;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 128f / size.y;
        }
        img.color = idleColor;

        var btn = go.GetComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.targetGraphic = img;

        TMP_Text lbl = CreateHudTmp(rect, "Label", labelText, font, fontSize, Color.white, TextAlignmentOptions.Center, 6f);

        var effect = go.GetComponent<UIButtonHoverEffect>();
        var eso = new SerializedObject(effect);
        eso.FindProperty("targetGraphic").objectReferenceValue = img;
        eso.FindProperty("labelGraphic").objectReferenceValue = lbl;
        eso.FindProperty("idleColor").colorValue = idleColor;
        eso.FindProperty("hoverColor").colorValue = new Color(0.985f, 0.74f, 0.64f, 1f);
        eso.FindProperty("pressedColor").colorValue = new Color(0.965f, 0.580f, 0.463f, 0.95f);
        eso.FindProperty("disabledColor").colorValue = new Color(1f, 1f, 1f, 0.36f);
        eso.FindProperty("idleLabelColor").colorValue = Color.white;
        eso.FindProperty("hoverLabelColor").colorValue = Color.white;
        eso.FindProperty("disabledLabelColor").colorValue = new Color(1f, 1f, 1f, 0.45f);
        eso.FindProperty("hoverScale").floatValue = 1.02f;
        eso.FindProperty("pressedScale").floatValue = 0.985f;
        eso.ApplyModifiedPropertiesWithoutUndo();

        return btn;
    }

    private static Sprite EnsureDamageVignetteSprite()
    {
        Sprite existing = AssetDatabase.LoadAssetAtPath<Sprite>(DamageVignetteSpritePath);
        if (existing != null)
            return existing;

        string dir = Path.GetDirectoryName(DamageVignetteSpritePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        const int size = 256;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        float half = (size - 1) * 0.5f;
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = (x - half) / half;
                float ny = (y - half) / half;
                float dist = Mathf.Sqrt(nx * nx + ny * ny);
                float edge = Mathf.InverseLerp(0.45f, 1.05f, dist);
                float alpha = Mathf.Pow(Mathf.Clamp01(edge), 1.65f);
                pixels[y * size + x] = new Color32(225, 42, 42, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply();
        File.WriteAllBytes(DamageVignetteSpritePath, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);

        AssetDatabase.ImportAsset(DamageVignetteSpritePath, ImportAssetOptions.ForceSynchronousImport);
        var importer = AssetImporter.GetAtPath(DamageVignetteSpritePath) as TextureImporter;
        if (importer != null)
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();
        }

        return AssetDatabase.LoadAssetAtPath<Sprite>(DamageVignetteSpritePath);
    }

    private static int CountMissingScriptsInScene(Scene scene)
    {
        int total = 0;
        GameObject[] roots = scene.GetRootGameObjects();
        for (int r = 0; r < roots.Length; r++)
        {
            if (roots[r] == null) continue;
            Transform[] trs = roots[r].GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < trs.Length; i++)
            {
                if (trs[i] != null)
                    total += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(trs[i].gameObject);
            }
        }
        return total;
    }

    private static Vector3 FindSafeFloorPoint(Vector3 probeStart, int envLayer)
    {
        if (Physics.Raycast(probeStart, Vector3.down, out RaycastHit hit, 120f, 1 << envLayer, QueryTriggerInteraction.Ignore))
            return hit.point + Vector3.up * 0.35f;

        if (Physics.Raycast(probeStart, Vector3.down, out RaycastHit anyHit, 120f, ~0, QueryTriggerInteraction.Ignore))
            return anyHit.point + Vector3.up * 0.35f;

        return new Vector3(0f, 2f, 0f);
    }

    private static void EnsureSceneInBuildSettings(string scenePath)
    {
        List<EditorBuildSettingsScene> scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        for (int i = 0; i < scenes.Count; i++)
        {
            if (scenes[i].path == scenePath)
            {
                if (!scenes[i].enabled)
                {
                    scenes[i].enabled = true;
                    EditorBuildSettings.scenes = scenes.ToArray();
                }
                return;
            }
        }

        scenes.Add(new EditorBuildSettingsScene(scenePath, true));
        EditorBuildSettings.scenes = scenes.ToArray();
    }

    private static void SetLayerRecursive(GameObject root, int layer)
    {
        if (root == null) return;
        Transform[] trs = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < trs.Length; i++)
            trs[i].gameObject.layer = layer;
    }

    private static void StripComponents<T>(GameObject root) where T : Component
    {
        T[] found = root.GetComponentsInChildren<T>(true);
        for (int i = 0; i < found.Length; i++)
        {
            if (found[i] != null)
                Object.DestroyImmediate(found[i]);
        }
    }
}
#endif
