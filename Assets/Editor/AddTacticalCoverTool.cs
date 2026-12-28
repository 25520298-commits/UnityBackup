using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Tự động bố trí các cụm vật cản chiến thuật 3-lane đối xứng (kiểu Valorant/CS2)
/// bằng cách nhân bản prop sẵn có ngay trong Scene (không sửa file gốc trong Assets/MapAssets/).
/// Đồng thời chuẩn hóa BoxCollider phẳng, né MapSpawnPoints và xuất lại map_occluders.lua cho Nakama.
/// </summary>
public static class AddTacticalCoverTool
{
    private const string Map1ScenePath = "Assets/Scenes/Map1.unity";
    private const string DesertArenaScenePath = "Assets/Scenes/Map_DesertArena.unity";
    private const string CoverRootName = "TacticalCover_Auto";
    private const string ZeroFrictionMaterialPath = "Assets/Materials/ZeroFrictionEnv.physicMaterial";
    private const float SpawnClearanceRadius = 12f;

    private struct CoverSpec
    {
        public string Name;
        public Vector2 PosXZ;
        public float Yaw;
        public string[] Keywords;
        public Vector3 FallbackSize;
        public Vector3 ScaleMultiplier;

        public CoverSpec(string name, float x, float z, float yaw, string[] keywords, Vector3 fallbackSize, Vector3 scaleMult)
        {
            Name = name;
            PosXZ = new Vector2(x, z);
            Yaw = yaw;
            Keywords = keywords;
            FallbackSize = fallbackSize;
            ScaleMultiplier = scaleMult;
        }
    }

    private static readonly string[] CrateKeywords = { "crate", "box", "cube" };
    private static readonly string[] BarrelKeywords = { "barrel", "drum" };
    private static readonly string[] ContainerKeywords = { "container", "crate", "wall", "block" };
    private static readonly string[] WallKeywords = { "wall", "block", "container", "crate" };

    [MenuItem("Tools/Maps/Add 3-Lane Tactical Cover (Map1 + DesertArena) + Export Occluders", priority = 30)]
    public static void ApplyToAllPvPMaps()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        string originalScenePath = SceneManager.GetActiveScene().path;
        int map1Count = ProcessSceneByPath(Map1ScenePath, isMap1: true);
        int desertCount = ProcessSceneByPath(DesertArenaScenePath, isMap1: false);

        if (!string.IsNullOrEmpty(originalScenePath))
            EditorSceneManager.OpenScene(originalScenePath, OpenSceneMode.Single);

        string summary = $"Hoàn tất bố trí vật cản 3-lane:\n- Map1: {map1Count} cụm vật cản\n- Map_DesertArena: {desertCount} cụm vật cản\n\nĐã tự động xuất lại map_occluders.lua cho Nakama!";
        Debug.Log("[AddTacticalCoverTool] " + summary);
        EditorUtility.DisplayDialog("Add 3-Lane Tactical Cover", summary, "OK");
    }

    [MenuItem("Tools/Maps/Add 3-Lane Tactical Cover (Current Scene)", priority = 31)]
    public static void ApplyToCurrentScene()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (string.IsNullOrEmpty(scene.name))
        {
            EditorUtility.DisplayDialog("Add Tactical Cover", "Hãy mở Map1.unity hoặc Map_DesertArena.unity trước.", "OK");
            return;
        }

        bool isMap1 = scene.name.IndexOf("Map1", StringComparison.OrdinalIgnoreCase) >= 0;
        bool isDesert = scene.name.IndexOf("Desert", StringComparison.OrdinalIgnoreCase) >= 0;
        if (!isMap1 && !isDesert)
        {
            EditorUtility.DisplayDialog("Add Tactical Cover", $"Scene '{scene.name}' không phải Map1 hoặc Map_DesertArena.", "OK");
            return;
        }

        int placed = BuildCoverInActiveScene(isMap1);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        int exported = ExportMapOccludersTool.ExportActiveSceneBoxes(showDialog: false);

        string msg = $"Đã đặt {placed} cụm vật cản trong '{scene.name}' và xuất {exported} BoxCollider vào map_occluders.lua.";
        Debug.Log("[AddTacticalCoverTool] " + msg);
        EditorUtility.DisplayDialog("Add 3-Lane Tactical Cover", msg, "OK");
    }

    [MenuItem("Tools/Maps/Remove Auto Tactical Cover (Current Scene)", priority = 32)]
    public static void RemoveFromCurrentScene()
    {
        Scene scene = SceneManager.GetActiveScene();
        int removed = RemoveExistingCoverRoot(scene);
        if (removed > 0)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            ExportMapOccludersTool.ExportActiveSceneBoxes(showDialog: false);
        }
        EditorUtility.DisplayDialog("Remove Auto Tactical Cover", $"Đã xóa {removed} object '{CoverRootName}' trong '{scene.name}'.", "OK");
    }

    private static int ProcessSceneByPath(string scenePath, bool isMap1)
    {
        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        int placed = BuildCoverInActiveScene(isMap1);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        ExportMapOccludersTool.ExportActiveSceneBoxes(showDialog: false);
        return placed;
    }

    private static int BuildCoverInActiveScene(bool isMap1)
    {
        Scene scene = SceneManager.GetActiveScene();
        RemoveExistingCoverRoot(scene);

        int envLayer = LayerMask.NameToLayer("Environment");
        if (envLayer < 0) envLayer = 0;

        PhysicsMaterial zeroFrictionMat = EnsureZeroFrictionMaterial();
        List<Vector3> spawnPositions = CollectSpawnPositions(scene);
        List<MeshRenderer> sceneProps = CollectCandidateProps(scene);
        Material fallbackMat = FindFallbackMaterial(sceneProps);

        GameObject coverRoot = new GameObject(CoverRootName);
        coverRoot.layer = envLayer;

        CoverSpec[] specs = isMap1 ? GetMap1Specs() : GetDesertArenaSpecs();
        int placed = 0;

        for (int i = 0; i < specs.Length; i++)
        {
            CoverSpec spec = specs[i];
            if (IsTooCloseToSpawn(spec.PosXZ, spawnPositions))
            {
                Debug.Log($"[AddTacticalCoverTool] Bỏ qua '{spec.Name}' tại {spec.PosXZ} vì quá gần SpawnPoint.");
                continue;
            }

            if (!TryRaycastGroundY(spec.PosXZ.x, spec.PosXZ.y, coverRoot.transform, out float groundY))
            {
                Debug.LogWarning($"[AddTacticalCoverTool] Không tìm thấy mặt sàn tại {spec.PosXZ} cho '{spec.Name}'.");
                continue;
            }

            GameObject instance = CreateCoverInstance(spec, sceneProps, fallbackMat, coverRoot.transform, envLayer, zeroFrictionMat);
            if (instance == null)
                continue;

            PlaceFlushOnGround(instance, spec.PosXZ.x, groundY, spec.PosXZ.y, spec.Yaw);
            placed++;
        }

        return placed;
    }

    private static CoverSpec[] GetMap1Specs()
    {
        return new[]
        {
            // Mid lane: chặn góc bắn thẳng từ Spawn sang Spawn + tạo góc peek trung tâm
            new CoverSpec("Mid_Center_Crate", 0f, 0f, 0f, CrateKeywords, new Vector3(4.5f, 3.2f, 4.5f), new Vector3(1.1f, 1.0f, 1.1f)),
            new CoverSpec("Mid_Peek_NorthWest", -14f, 26f, 20f, CrateKeywords, new Vector3(3.8f, 2.8f, 3.8f), Vector3.one),
            new CoverSpec("Mid_Peek_SouthEast", 14f, -26f, 20f, CrateKeywords, new Vector3(3.8f, 2.8f, 3.8f), Vector3.one),
            new CoverSpec("Mid_Peek_NorthEast", 15f, -24f, -15f, BarrelKeywords, new Vector3(2.4f, 2.6f, 2.4f), Vector3.one),
            new CoverSpec("Mid_Peek_SouthWest", -15f, 24f, -15f, BarrelKeywords, new Vector3(2.4f, 2.6f, 2.4f), Vector3.one),
            new CoverSpec("Mid_Blocker_Red", 0f, 58f, 90f, WallKeywords, new Vector3(6.0f, 3.6f, 2.6f), new Vector3(1.25f, 1.0f, 1.0f)),
            new CoverSpec("Mid_Blocker_Blue", 0f, -58f, 90f, WallKeywords, new Vector3(6.0f, 3.6f, 2.6f), new Vector3(1.25f, 1.0f, 1.0f)),

            // Left lane (West)
            new CoverSpec("West_Center_Crate", -48f, 0f, 12f, CrateKeywords, new Vector3(4.2f, 3.0f, 4.2f), Vector3.one),
            new CoverSpec("West_North_Cover", -52f, 38f, 0f, CrateKeywords, new Vector3(4.0f, 3.0f, 4.0f), Vector3.one),
            new CoverSpec("West_South_Cover", -52f, -38f, 0f, CrateKeywords, new Vector3(4.0f, 3.0f, 4.0f), Vector3.one),
            new CoverSpec("West_Flank_Red", -30f, 72f, 25f, BarrelKeywords, new Vector3(2.6f, 2.6f, 2.6f), Vector3.one),

            // Right lane (East)
            new CoverSpec("East_Center_Crate", 48f, 0f, -12f, CrateKeywords, new Vector3(4.2f, 3.0f, 4.2f), Vector3.one),
            new CoverSpec("East_North_Cover", 52f, 38f, 0f, CrateKeywords, new Vector3(4.0f, 3.0f, 4.0f), Vector3.one),
            new CoverSpec("East_South_Cover", 52f, -38f, 0f, CrateKeywords, new Vector3(4.0f, 3.0f, 4.0f), Vector3.one),
            new CoverSpec("East_Flank_Blue", 30f, -72f, 25f, BarrelKeywords, new Vector3(2.6f, 2.6f, 2.6f), Vector3.one)
        };
    }

    private static CoverSpec[] GetDesertArenaSpecs()
    {
        return new[]
        {
            // Mid lane: Red ở -X, Blue ở +X
            new CoverSpec("Mid_Center_Container", 0f, 0f, 0f, ContainerKeywords, new Vector3(5.0f, 3.4f, 6.5f), Vector3.one),
            new CoverSpec("Mid_Peek_WestSouth", -28f, -14f, 18f, CrateKeywords, new Vector3(3.8f, 2.8f, 3.8f), Vector3.one),
            new CoverSpec("Mid_Peek_EastNorth", 28f, 14f, 18f, CrateKeywords, new Vector3(3.8f, 2.8f, 3.8f), Vector3.one),
            new CoverSpec("Mid_Peek_WestNorth", -26f, 16f, -20f, CrateKeywords, new Vector3(3.4f, 2.8f, 3.4f), Vector3.one),
            new CoverSpec("Mid_Peek_EastSouth", 26f, -16f, -20f, CrateKeywords, new Vector3(3.4f, 2.8f, 3.4f), Vector3.one),
            new CoverSpec("Mid_Blocker_Red", -60f, 0f, 0f, WallKeywords, new Vector3(2.8f, 3.6f, 6.5f), Vector3.one),
            new CoverSpec("Mid_Blocker_Blue", 60f, 0f, 0f, WallKeywords, new Vector3(2.8f, 3.6f, 6.5f), Vector3.one),

            // North lane (+Z)
            new CoverSpec("North_Center_Crate", 0f, 44f, 0f, CrateKeywords, new Vector3(4.4f, 3.0f, 4.4f), Vector3.one),
            new CoverSpec("North_West_Cover", -38f, 48f, 15f, CrateKeywords, new Vector3(4.0f, 3.0f, 4.0f), Vector3.one),
            new CoverSpec("North_East_Cover", 38f, 48f, -15f, CrateKeywords, new Vector3(4.0f, 3.0f, 4.0f), Vector3.one),
            new CoverSpec("North_Flank_West", -66f, 30f, 0f, WallKeywords, new Vector3(3.6f, 3.0f, 3.6f), Vector3.one),

            // South lane (-Z)
            new CoverSpec("South_Center_Crate", 0f, -44f, 0f, CrateKeywords, new Vector3(4.4f, 3.0f, 4.4f), Vector3.one),
            new CoverSpec("South_West_Cover", -38f, -48f, -15f, CrateKeywords, new Vector3(4.0f, 3.0f, 4.0f), Vector3.one),
            new CoverSpec("South_East_Cover", 38f, -48f, 15f, CrateKeywords, new Vector3(4.0f, 3.0f, 4.0f), Vector3.one),
            new CoverSpec("South_Flank_East", 66f, -30f, 0f, WallKeywords, new Vector3(3.6f, 3.0f, 3.6f), Vector3.one)
        };
    }

    private static int RemoveExistingCoverRoot(Scene scene)
    {
        int count = 0;
        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            if (roots[i] != null && string.Equals(roots[i].name, CoverRootName, StringComparison.Ordinal))
            {
                Undo.DestroyObjectImmediate(roots[i]);
                count++;
            }
        }
        return count;
    }

    private static List<Vector3> CollectSpawnPositions(Scene scene)
    {
        var list = new List<Vector3>();
        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            if (roots[i] == null) continue;
            SpawnPointMarker[] markers = roots[i].GetComponentsInChildren<SpawnPointMarker>(true);
            for (int j = 0; j < markers.Length; j++)
            {
                if (markers[j] != null)
                    list.Add(markers[j].transform.position);
            }
        }
        return list;
    }

    private static bool IsTooCloseToSpawn(Vector2 posXZ, List<Vector3> spawns)
    {
        for (int i = 0; i < spawns.Count; i++)
        {
            Vector2 sp = new Vector2(spawns[i].x, spawns[i].z);
            if (Vector2.Distance(posXZ, sp) < SpawnClearanceRadius)
                return true;
        }
        return false;
    }

    private static List<MeshRenderer> CollectCandidateProps(Scene scene)
    {
        var result = new List<MeshRenderer>();
        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            GameObject r = roots[i];
            if (r == null || string.Equals(r.name, CoverRootName, StringComparison.Ordinal))
                continue;
            if (r.GetComponentInChildren<Rigidbody>(true) != null)
                continue;

            MeshRenderer[] renderers = r.GetComponentsInChildren<MeshRenderer>(true);
            for (int j = 0; j < renderers.Length; j++)
            {
                MeshRenderer mr = renderers[j];
                if (mr == null || !mr.enabled || !mr.gameObject.activeInHierarchy)
                    continue;
                Vector3 sz = mr.bounds.size;
                if (sz.x < 1.0f || sz.y < 1.0f || sz.z < 1.0f)
                    continue;
                if (sz.x > 18f || sz.y > 14f || sz.z > 18f)
                    continue;
                result.Add(mr);
            }
        }
        return result;
    }

    private static Material FindFallbackMaterial(List<MeshRenderer> props)
    {
        for (int i = 0; i < props.Count; i++)
        {
            if (props[i] != null && props[i].sharedMaterial != null)
                return props[i].sharedMaterial;
        }
        return null;
    }

    private static GameObject CreateCoverInstance(
        CoverSpec spec,
        List<MeshRenderer> props,
        Material fallbackMat,
        Transform parent,
        int envLayer,
        PhysicsMaterial zeroFrictionMat)
    {
        MeshRenderer template = FindTemplateRenderer(props, spec.Keywords);
        GameObject go;

        if (template != null)
        {
            go = UnityEngine.Object.Instantiate(template.gameObject, parent, true);
            go.name = spec.Name;
            // Giữ đúng kích thước world trước khi nhân scaleMultiplier
            go.transform.localScale = Vector3.Scale(template.transform.lossyScale, spec.ScaleMultiplier);
        }
        else
        {
            go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = spec.Name;
            go.transform.SetParent(parent, false);
            go.transform.localScale = spec.FallbackSize;
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null && fallbackMat != null)
                mr.sharedMaterial = fallbackMat;
        }

        // Xóa mọi collider cũ (đặc biệt MeshCollider răng cưa) và thay bằng BoxCollider phẳng
        Collider[] oldCols = go.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < oldCols.Length; i++)
        {
            if (oldCols[i] != null)
                UnityEngine.Object.DestroyImmediate(oldCols[i]);
        }

        SetLayerRecursive(go, envLayer);

        MeshFilter mf = go.GetComponent<MeshFilter>();
        BoxCollider box = go.AddComponent<BoxCollider>();
        if (mf != null && mf.sharedMesh != null)
        {
            Bounds localBounds = mf.sharedMesh.bounds;
            box.center = localBounds.center;
            box.size = localBounds.size;
        }
        box.isTrigger = false;
        if (zeroFrictionMat != null)
            box.sharedMaterial = zeroFrictionMat;

        return go;
    }

    private static MeshRenderer FindTemplateRenderer(List<MeshRenderer> props, string[] keywords)
    {
        if (props == null || props.Count == 0 || keywords == null)
            return null;

        for (int k = 0; k < keywords.Length; k++)
        {
            string kw = keywords[k];
            for (int i = 0; i < props.Count; i++)
            {
                MeshRenderer mr = props[i];
                if (mr == null) continue;
                if (mr.gameObject.name.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    return mr;
            }
        }
        return null;
    }

    private static void PlaceFlushOnGround(GameObject go, float x, float groundY, float z, float yaw)
    {
        go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        go.transform.position = new Vector3(x, groundY, z);

        Renderer r = go.GetComponentInChildren<Renderer>();
        if (r != null)
        {
            float deltaY = groundY - r.bounds.min.y;
            go.transform.position += new Vector3(0f, deltaY, 0f);
        }
    }

    private static bool TryRaycastGroundY(float x, float z, Transform ignoreRoot, out float groundY)
    {
        groundY = 0f;
        int boundaryLayer = LayerMask.NameToLayer("MapBoundary");
        int mask = boundaryLayer >= 0 ? ~(1 << boundaryLayer) : Physics.DefaultRaycastLayers;

        RaycastHit[] hits = Physics.RaycastAll(new Vector3(x, 120f, z), Vector3.down, 260f, mask, QueryTriggerInteraction.Ignore);
        if (hits == null || hits.Length == 0)
            return false;

        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        for (int i = 0; i < hits.Length; i++)
        {
            Collider c = hits[i].collider;
            if (c == null) continue;
            if (ignoreRoot != null && c.transform.IsChildOf(ignoreRoot)) continue;
            if (c.GetComponentInParent<Rigidbody>() != null) continue;
            if (hits[i].normal.y < 0.7f) continue;

            groundY = hits[i].point.y;
            return true;
        }
        return false;
    }

    private static void SetLayerRecursive(GameObject go, int layer)
    {
        go.layer = layer;
        for (int i = 0; i < go.transform.childCount; i++)
        {
            Transform child = go.transform.GetChild(i);
            if (child != null)
                SetLayerRecursive(child.gameObject, layer);
        }
    }

    private static PhysicsMaterial EnsureZeroFrictionMaterial()
    {
        PhysicsMaterial mat = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(ZeroFrictionMaterialPath);
        if (mat != null)
            return mat;

        if (!AssetDatabase.IsValidFolder("Assets/Materials"))
            AssetDatabase.CreateFolder("Assets", "Materials");

        mat = new PhysicsMaterial("ZeroFrictionEnv")
        {
            dynamicFriction = 0f,
            staticFriction = 0f,
            bounciness = 0f,
            frictionCombine = PhysicsMaterialCombine.Minimum,
            bounceCombine = PhysicsMaterialCombine.Minimum
        };
        AssetDatabase.CreateAsset(mat, ZeroFrictionMaterialPath);
        AssetDatabase.SaveAssets();
        return mat;
    }
}
