using System.Collections.Generic;
using System.IO;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Editor generator that builds the sunlit green-brick & brushed-metal 2-tier Training Ground
/// arena in TestPlace.unity (at 5x character scale), creates the procedural overhead circular
/// cutout canopy mesh, sets up URP daytime lighting/skybox, and rebakes NavMeshSurface.
/// </summary>
public static class BuildTrainingGroundArena
{
    private const string ArtRoot = "Assets/Art/TrainingGround";
    private const string TexDir = ArtRoot + "/Textures";
    private const string MatDir = ArtRoot + "/Materials";
    private const string CanopyMeshPath = ArtRoot + "/ArenaCanopyMesh.asset";
    private const string TestPlaceScenePath = "Assets/Scenes/TestPlace.unity";

    private const float ArenaWidth = 184f;
    private const float ArenaDepth = 154f;
    private const float WallHeight = 36f;
    private const float SecondFloorY = 14f;
    private const float CanopyY = 35f;

    private struct SkylightCircle
    {
        public float cx;
        public float cz;
        public float radius;

        public SkylightCircle(float x, float z, float r)
        {
            cx = x;
            cz = z;
            radius = r;
        }
    }

    [MenuItem("Tools/TrainingGround/Build Arena Layout", priority = 15)]
    public static void BuildArenaMenu()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        BuildArenaInternal();
    }

    public static void BuildArenaInternal()
    {
        EnsureDirectories();
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        ConfigureRepeatedTexture(TexDir + "/TG_GreenBrick_Albedo.png");
        ConfigureRepeatedTexture(TexDir + "/TG_FloorTile_Albedo.png");
        ConfigureRepeatedTexture(TexDir + "/TG_BrushedMetal_Albedo.png");

        Texture2D brickTex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/TG_GreenBrick_Albedo.png");
        Texture2D floorTex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/TG_FloorTile_Albedo.png");
        Texture2D metalTex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/TG_BrushedMetal_Albedo.png");

        Material brickWallXMat = EnsureUrpLitMat(MatDir + "/TG_GreenBrick_WallX.mat", brickTex, Color.white, 0.25f, 0f, new Vector2(18f, 4f));
        Material brickWallZMat = EnsureUrpLitMat(MatDir + "/TG_GreenBrick_WallZ.mat", brickTex, Color.white, 0.25f, 0f, new Vector2(15f, 4f));
        Material brickBlockMat = EnsureUrpLitMat(MatDir + "/TG_GreenBrick_Block.mat", brickTex, Color.white, 0.25f, 0f, new Vector2(4f, 2f));
        Material brickRimMat = EnsureUrpLitMat(MatDir + "/TG_GreenBrick_Rim.mat", brickTex, Color.white, 0.25f, 0f, new Vector2(8f, 0.6f));
        Material floorMat = EnsureUrpLitMat(MatDir + "/TG_ArenaFloor.mat", floorTex, Color.white, 0.28f, 0f, new Vector2(18f, 15f));
        Material deckMat = EnsureUrpLitMat(MatDir + "/TG_DeckFloor.mat", floorTex, Color.white, 0.28f, 0f, new Vector2(6f, 6f));
        Material canopyWhiteMat = EnsureUrpLitMat(MatDir + "/TG_CanopyWhite.mat", null, new Color(0.94f, 0.96f, 0.96f, 1f), 0.20f, 0f, Vector2.one);
        Material metalMat = EnsureUrpLitMat(MatDir + "/TG_BrushedMetal.mat", metalTex, Color.white, 0.60f, 0.80f, Vector2.one);
        Material stairStepMat = EnsureUrpLitMat(MatDir + "/TG_StairStep.mat", brickTex, new Color(0.95f, 0.98f, 0.95f, 1f), 0.28f, 0f, new Vector2(2f, 0.5f));
        Material skyboxMat = EnsureDaySkyboxMaterial(MatDir + "/TG_DaySkybox.mat");

        Mesh canopyMesh = BuildAndSaveCanopyMesh();
        AssetDatabase.SaveAssets();

        Scene scene = EditorSceneManager.OpenScene(TestPlaceScenePath, OpenSceneMode.Single);

        // Remove legacy map & previous TrainingGroundArena
        string[] oldMapRoots = { "IsometricMap", "BoundariesContaint", "TrainingGroundArena" };
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            for (int i = 0; i < oldMapRoots.Length; i++)
            {
                if (root.name == oldMapRoots[i])
                {
                    Object.DestroyImmediate(root);
                    break;
                }
            }
        }

        int envLayer = LayerMask.NameToLayer("Environment");
        if (envLayer < 0) envLayer = 6;

        GameObject arenaRoot = new GameObject("TrainingGroundArena");
        arenaRoot.layer = envLayer;

        // 1. Main Ground Floor (top surface at y = 0)
        CreateStaticBox("MainFloor", arenaRoot.transform,
            new Vector3(0f, -1f, 0f), new Vector3(ArenaWidth + 4f, 2f, ArenaDepth + 4f),
            floorMat, envLayer);

        // 2. 4 Green Brick Perimeter Walls
        float halfW = ArenaWidth * 0.5f;
        float halfD = ArenaDepth * 0.5f;
        CreateStaticBox("Wall_North", arenaRoot.transform,
            new Vector3(0f, WallHeight * 0.5f, halfD + 2f), new Vector3(ArenaWidth + 8f, WallHeight, 4f),
            brickWallXMat, envLayer);
        CreateStaticBox("Wall_South", arenaRoot.transform,
            new Vector3(0f, WallHeight * 0.5f, -halfD - 2f), new Vector3(ArenaWidth + 8f, WallHeight, 4f),
            brickWallXMat, envLayer);
        CreateStaticBox("Wall_West", arenaRoot.transform,
            new Vector3(-halfW - 2f, WallHeight * 0.5f, 0f), new Vector3(4f, WallHeight, ArenaDepth),
            brickWallZMat, envLayer);
        CreateStaticBox("Wall_East", arenaRoot.transform,
            new Vector3(halfW + 2f, WallHeight * 0.5f, 0f), new Vector3(4f, WallHeight, ArenaDepth),
            brickWallZMat, envLayer);

        // 3. Left 2nd-Floor Balcony (X: -92..-32, Z: -16..+50, Top y = 14) with Open Underpass
        CreateStaticBox("LeftBalcony_BrickSlab", arenaRoot.transform,
            new Vector3(-62f, SecondFloorY - 1.15f, 17f), new Vector3(60f, 1.7f, 66f),
            brickBlockMat, envLayer);
        CreateStaticBox("LeftBalcony_DeckTop", arenaRoot.transform,
            new Vector3(-62f, SecondFloorY - 0.15f, 17f), new Vector3(60f, 0.3f, 66f),
            deckMat, envLayer);
        // Underpass structural green pillar wall & 2 brushed metal support columns
        CreateStaticBox("LeftBalcony_PillarWall", arenaRoot.transform,
            new Vector3(-37f, (SecondFloorY - 2f) * 0.5f, 44f), new Vector3(8f, SecondFloorY - 2f, 10f),
            brickBlockMat, envLayer);
        CreateStaticBox("LeftUnderpass_MetalCol_A", arenaRoot.transform,
            new Vector3(-42f, (SecondFloorY - 2f) * 0.5f, -6f), new Vector3(10f, SecondFloorY - 2f, 10f),
            metalMat, envLayer);
        CreateStaticBox("LeftUnderpass_MetalCol_B", arenaRoot.transform,
            new Vector3(-72f, (SecondFloorY - 2f) * 0.5f, 12f), new Vector3(10f, SecondFloorY - 2f, 10f),
            metalMat, envLayer);

        // Front-Right Stairs up to Left Balcony (rising +Z to -Z? No: rising along -X from X=-8 to X=-32, Z=+34)
        CreateStairsWithSmoothRamp("LeftBalcony_FrontStairs", arenaRoot.transform,
            bottomCenter: new Vector3(-6f, 0f, 34f),
            topCenter: new Vector3(-32f, SecondFloorY, 34f),
            width: 12f, stepCount: 14, stairStepMat, envLayer);

        // Far-Back Corner Stairs up to Left Balcony (rising along -Z from Z=+75 to Z=+50 at X=-70)
        CreateStairsWithSmoothRamp("LeftBalcony_CornerStairs", arenaRoot.transform,
            bottomCenter: new Vector3(-70f, 0f, 75f),
            topCenter: new Vector3(-70f, SecondFloorY, 50f),
            width: 14f, stepCount: 14, stairStepMat, envLayer);

        // 4. Right 2nd-Floor Platform (X: +36..+92, Z: -45..+45, Top y = 14)
        CreateStaticBox("RightPlatform_GreenBase", arenaRoot.transform,
            new Vector3(64f, (SecondFloorY - 0.3f) * 0.5f, 0f), new Vector3(56f, SecondFloorY - 0.3f, 90f),
            brickBlockMat, envLayer);
        CreateStaticBox("RightPlatform_DeckTop", arenaRoot.transform,
            new Vector3(64f, SecondFloorY - 0.15f, 0f), new Vector3(56f, 0.3f, 90f),
            deckMat, envLayer);

        // Center-facing wide stairs up to Right Platform (rising along +X from X=+12 to X=+36)
        CreateStairsWithSmoothRamp("RightPlatform_Stairs", arenaRoot.transform,
            bottomCenter: new Vector3(12f, 0f, 0f),
            topCenter: new Vector3(36f, SecondFloorY, 0f),
            width: 16f, stepCount: 14, stairStepMat, envLayer);

        // Foreground Hero Metal Cover Cube near Right Stairs
        CreateStaticBox("Cover_RightHeroCube", arenaRoot.transform,
            new Vector3(26f, 6.5f, -26f), new Vector3(14f, 13f, 14f),
            metalMat, envLayer);

        // 5. Center Tactical Brushed-Metal Cover Cubes (single & 2-tier stacked)
        CreateStaticBox("Cover_LeftForeCube", arenaRoot.transform,
            new Vector3(-38f, 4.75f, -34f), new Vector3(10f, 9.5f, 10f),
            metalMat, envLayer);
        CreateStaticBox("Cover_LeftMidCube", arenaRoot.transform,
            new Vector3(-56f, 4.75f, -18f), new Vector3(10f, 9.5f, 10f),
            metalMat, envLayer);
        CreateStaticBox("Cover_CenterPeekCube", arenaRoot.transform,
            new Vector3(-16f, 4.75f, 6f), new Vector3(9.5f, 9.5f, 9.5f),
            metalMat, envLayer);

        // Center-Far 2-Tier Stacked Metal Cubes
        CreateStaticBox("Cover_StackBase", arenaRoot.transform,
            new Vector3(4f, 5.25f, 42f), new Vector3(10.5f, 10.5f, 10.5f),
            metalMat, envLayer);
        GameObject topStack = CreateStaticBox("Cover_StackTop", arenaRoot.transform,
            new Vector3(4f, 14.75f, 42f), new Vector3(8.5f, 8.5f, 8.5f),
            metalMat, envLayer);
        topStack.transform.localRotation = Quaternion.Euler(0f, 22f, 0f);

        CreateStaticBox("Cover_FarSideCube", arenaRoot.transform,
            new Vector3(20f, 4.5f, 46f), new Vector3(9f, 9f, 9f),
            metalMat, envLayer);
        CreateStaticBox("Cover_MidRightCube", arenaRoot.transform,
            new Vector3(20f, 4.5f, 22f), new Vector3(9f, 9f, 9f),
            metalMat, envLayer);

        // 6. Overhead Cutout Canopy (white ceiling + green brick circular cutout rims)
        GameObject canopyGo = new GameObject("OverheadCutoutCanopy", typeof(MeshFilter), typeof(MeshRenderer));
        canopyGo.layer = envLayer;
        canopyGo.transform.SetParent(arenaRoot.transform, false);
        canopyGo.transform.localPosition = new Vector3(0f, CanopyY, 0f);
        canopyGo.GetComponent<MeshFilter>().sharedMesh = canopyMesh;
        canopyGo.GetComponent<MeshRenderer>().sharedMaterials = new Material[] { canopyWhiteMat, brickRimMat };

        // 7. Daytime Sunny Lighting & Skybox
        ConfigureLightingAndSkybox(skyboxMat);

        // 8. Position Player at Spawn Point overlooking the arena
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player != null)
        {
            player.transform.position = new Vector3(0f, 5.1f, -54f);
            player.transform.rotation = Quaternion.identity;
            EditorUtility.SetDirty(player);
        }

        // 9. Attach NavMeshSurface and Rebake Bot Navigation
        NavMeshSurface surface = arenaRoot.AddComponent<NavMeshSurface>();
        surface.collectObjects = CollectObjects.Children;
        surface.layerMask = 1 << envLayer;
        surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
        surface.BuildNavMesh();

        // 10. Sync TrainingManager groundLayer & spawn key (G instead of B)
        TrainingManager tm = Object.FindFirstObjectByType<TrainingManager>(FindObjectsInactive.Include);
        if (tm != null)
        {
            var tmSo = new SerializedObject(tm);
            tmSo.FindProperty("groundLayer").intValue = 1 << envLayer;
            tmSo.FindProperty("spawnBotKey").intValue = (int)KeyCode.G;
            tmSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(tm);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[BuildTrainingGroundArena] Built Training Ground arena layout, cutout canopy, lighting, and rebaked NavMesh.");
    }

    // ==================== PROCEDURAL OVERHEAD CUTOUT CANOPY MESH ====================

    private static Mesh BuildAndSaveCanopyMesh()
    {
        const int segX = 76;
        const int segZ = 64;
        const float halfW = ArenaWidth * 0.5f;
        const float halfD = ArenaDepth * 0.5f;
        const float thickness = 2.8f;

        SkylightCircle[] holes = new SkylightCircle[]
        {
            new SkylightCircle(-42f, -34f, 24f),
            new SkylightCircle(-6f, -6f, 28f),
            new SkylightCircle(38f, -18f, 22f),
            new SkylightCircle(-28f, 34f, 22f),
            new SkylightCircle(30f, 36f, 24f),
        };

        float dx = ArenaWidth / segX;
        float dz = ArenaDepth / segZ;

        bool[,] solid = new bool[segX, segZ];
        for (int ix = 0; ix < segX; ix++)
        {
            float cx = -halfW + (ix + 0.5f) * dx;
            for (int iz = 0; iz < segZ; iz++)
            {
                float cz = -halfD + (iz + 0.5f) * dz;
                bool insideHole = false;
                for (int h = 0; h < holes.Length; h++)
                {
                    float ddx = cx - holes[h].cx;
                    float ddz = cz - holes[h].cz;
                    if (ddx * ddx + ddz * ddz < holes[h].radius * holes[h].radius)
                    {
                        insideHole = true;
                        break;
                    }
                }
                solid[ix, iz] = !insideHole;
            }
        }

        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var whiteTris = new List<int>();
        var greenTris = new List<int>();

        for (int ix = 0; ix < segX; ix++)
        {
            float x0 = -halfW + ix * dx;
            float x1 = x0 + dx;
            for (int iz = 0; iz < segZ; iz++)
            {
                if (!solid[ix, iz]) continue;
                float z0 = -halfD + iz * dz;
                float z1 = z0 + dz;

                // Top face (+Y) -> White
                AddQuad(verts, uvs, whiteTris,
                    new Vector3(x0, thickness, z0),
                    new Vector3(x0, thickness, z1),
                    new Vector3(x1, thickness, z1),
                    new Vector3(x1, thickness, z0),
                    0.1f);

                // Bottom face (-Y) -> White
                AddQuad(verts, uvs, whiteTris,
                    new Vector3(x0, 0f, z0),
                    new Vector3(x1, 0f, z0),
                    new Vector3(x1, 0f, z1),
                    new Vector3(x0, 0f, z1),
                    0.1f);

                // Exposed cutout edges -> Green Brick Rim (Submesh 1)
                if (ix == 0 || !solid[ix - 1, iz])
                {
                    AddVerticalWallQuad(verts, uvs, greenTris,
                        new Vector3(x0, 0f, z1), new Vector3(x0, 0f, z0), thickness, 0.2f);
                }
                if (ix == segX - 1 || !solid[ix + 1, iz])
                {
                    AddVerticalWallQuad(verts, uvs, greenTris,
                        new Vector3(x1, 0f, z0), new Vector3(x1, 0f, z1), thickness, 0.2f);
                }
                if (iz == 0 || !solid[ix, iz - 1])
                {
                    AddVerticalWallQuad(verts, uvs, greenTris,
                        new Vector3(x0, 0f, z0), new Vector3(x1, 0f, z0), thickness, 0.2f);
                }
                if (iz == segZ - 1 || !solid[ix, iz + 1])
                {
                    AddVerticalWallQuad(verts, uvs, greenTris,
                        new Vector3(x1, 0f, z1), new Vector3(x0, 0f, z1), thickness, 0.2f);
                }
            }
        }

        var mesh = new Mesh();
        mesh.name = "ArenaCanopyMesh";
        mesh.indexFormat = verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.subMeshCount = 2;
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(whiteTris, 0);
        mesh.SetTriangles(greenTris, 1);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(CanopyMeshPath);
        if (existing != null)
        {
            EditorUtility.CopySerialized(mesh, existing);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(mesh);
            AssetDatabase.SaveAssets();
            return existing;
        }

        AssetDatabase.CreateAsset(mesh, CanopyMeshPath);
        AssetDatabase.SaveAssets();
        return AssetDatabase.LoadAssetAtPath<Mesh>(CanopyMeshPath);
    }

    private static void AddQuad(List<Vector3> verts, List<Vector2> uvs, List<int> tris,
        Vector3 a, Vector3 b, Vector3 c, Vector3 d, float uvScale)
    {
        int i0 = verts.Count;
        verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
        uvs.Add(new Vector2(a.x * uvScale, a.z * uvScale));
        uvs.Add(new Vector2(b.x * uvScale, b.z * uvScale));
        uvs.Add(new Vector2(c.x * uvScale, c.z * uvScale));
        uvs.Add(new Vector2(d.x * uvScale, d.z * uvScale));
        tris.Add(i0); tris.Add(i0 + 1); tris.Add(i0 + 2);
        tris.Add(i0); tris.Add(i0 + 2); tris.Add(i0 + 3);
    }

    private static void AddVerticalWallQuad(List<Vector3> verts, List<Vector2> uvs, List<int> tris,
        Vector3 botA, Vector3 botB, float height, float uvScale)
    {
        int i0 = verts.Count;
        Vector3 topA = botA + Vector3.up * height;
        Vector3 topB = botB + Vector3.up * height;
        verts.Add(botA); verts.Add(topA); verts.Add(topB); verts.Add(botB);
        float len = Vector3.Distance(botA, botB) * uvScale;
        float hUv = height * uvScale;
        uvs.Add(new Vector2(0f, 0f));
        uvs.Add(new Vector2(0f, hUv));
        uvs.Add(new Vector2(len, hUv));
        uvs.Add(new Vector2(len, 0f));
        tris.Add(i0); tris.Add(i0 + 1); tris.Add(i0 + 2);
        tris.Add(i0); tris.Add(i0 + 2); tris.Add(i0 + 3);
    }

    // ==================== ARENA GEOMETRY & LIGHTING HELPERS ====================

    private static GameObject CreateStaticBox(string name, Transform parent, Vector3 pos, Vector3 size, Material mat, int layer)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.layer = layer;
        go.isStatic = true;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = size;

        var mr = go.GetComponent<MeshRenderer>();
        if (mr != null && mat != null)
            mr.sharedMaterial = mat;

        return go;
    }

    private static void CreateStairsWithSmoothRamp(string name, Transform parent, Vector3 bottomCenter, Vector3 topCenter,
        float width, int stepCount, Material stepMat, int layer)
    {
        GameObject stairsRoot = new GameObject(name);
        stairsRoot.layer = layer;
        stairsRoot.transform.SetParent(parent, false);

        Vector3 horiz = new Vector3(topCenter.x - bottomCenter.x, 0f, topCenter.z - bottomCenter.z);
        float run = horiz.magnitude;
        float rise = topCenter.y - bottomCenter.y;
        Vector3 forwardDir = horiz.normalized;
        Quaternion stairRot = Quaternion.LookRotation(forwardDir, Vector3.up);

        float stepDepth = run / stepCount;
        float stepHeight = rise / stepCount;

        // Visual steps (colliders removed so Player & NavMeshAgent glide on smooth ramp collider!)
        for (int i = 0; i < stepCount; i++)
        {
            float frac = (i + 0.5f) / stepCount;
            float h = (i + 1) * stepHeight;
            Vector3 pos = Vector3.Lerp(bottomCenter, new Vector3(topCenter.x, bottomCenter.y, topCenter.z), frac);
            pos.y = bottomCenter.y + h * 0.5f;

            GameObject step = GameObject.CreatePrimitive(PrimitiveType.Cube);
            step.name = $"Step_{i + 1}";
            step.layer = layer;
            step.isStatic = true;
            Collider col = step.GetComponent<Collider>();
            if (col != null) Object.DestroyImmediate(col);

            step.transform.SetParent(stairsRoot.transform, false);
            step.transform.position = pos;
            step.transform.rotation = stairRot;
            step.transform.localScale = new Vector3(width, h, stepDepth + 0.05f);

            var mr = step.GetComponent<MeshRenderer>();
            if (mr != null && stepMat != null)
                mr.sharedMaterial = stepMat;
        }

        // Smooth walkable ramp collider for Player Rigidbody & NavMeshAgent
        float hyp = Mathf.Sqrt(run * run + rise * rise);
        float slopeDeg = -Mathf.Atan2(rise, run) * Mathf.Rad2Deg;

        GameObject rampGo = new GameObject("SmoothWalkRamp");
        rampGo.layer = layer;
        rampGo.isStatic = true;
        rampGo.transform.SetParent(stairsRoot.transform, false);
        Vector3 mid = (bottomCenter + topCenter) * 0.5f;
        rampGo.transform.position = mid + Vector3.down * 0.15f;
        rampGo.transform.rotation = stairRot * Quaternion.Euler(slopeDeg, 0f, 0f);
        var box = rampGo.AddComponent<BoxCollider>();
        box.size = new Vector3(width, 0.4f, hyp + 1.2f);
    }

    private static void ConfigureLightingAndSkybox(Material skyboxMat)
    {
        Light[] lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        Light sun = null;
        for (int i = 0; i < lights.Length; i++)
        {
            if (lights[i].type == LightType.Directional)
            {
                sun = lights[i];
                break;
            }
        }
        if (sun == null)
        {
            var sunGo = new GameObject("Directional Light");
            sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
        }

        sun.color = new Color(1f, 0.968f, 0.910f, 1f); // #FFF7E8
        sun.intensity = 1.55f;
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = 0.85f;
        sun.transform.rotation = Quaternion.Euler(48f, -38f, 0f);
        EditorUtility.SetDirty(sun);

        if (skyboxMat != null)
            RenderSettings.skybox = skyboxMat;

        RenderSettings.sun = sun;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.78f, 0.88f, 0.96f, 1f);
        RenderSettings.ambientEquatorColor = new Color(0.62f, 0.74f, 0.72f, 1f);
        RenderSettings.ambientGroundColor = new Color(0.36f, 0.46f, 0.43f, 1f);
        RenderSettings.fog = false;
    }

    // ==================== MATERIAL & TEXTURE HELPERS ====================

    private static void EnsureDirectories()
    {
        Directory.CreateDirectory(TexDir);
        Directory.CreateDirectory(MatDir);
    }

    private static void ConfigureRepeatedTexture(string assetPath)
    {
        if (!File.Exists(assetPath)) return;
        var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (imp == null) return;

        bool dirty = false;
        if (!imp.sRGBTexture) { imp.sRGBTexture = true; dirty = true; }
        if (imp.filterMode != FilterMode.Bilinear) { imp.filterMode = FilterMode.Bilinear; dirty = true; }
        if (imp.wrapMode != TextureWrapMode.Repeat) { imp.wrapMode = TextureWrapMode.Repeat; dirty = true; }
        if (dirty) imp.SaveAndReimport();
    }

    private static Material EnsureUrpLitMat(string assetPath, Texture2D tex, Color color,
        float smoothness, float metallic, Vector2 tiling)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, assetPath);
        }
        else if (mat.shader != shader)
        {
            mat.shader = shader;
        }

        if (mat.HasProperty("_BaseMap"))
        {
            mat.SetTexture("_BaseMap", tex);
            mat.SetTextureScale("_BaseMap", tiling);
        }
        if (mat.HasProperty("_MainTex"))
        {
            mat.SetTexture("_MainTex", tex);
            mat.SetTextureScale("_MainTex", tiling);
        }
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);

        EditorUtility.SetDirty(mat);
        return mat;
    }

    private static Material EnsureDaySkyboxMaterial(string assetPath)
    {
        Shader shader = Shader.Find("Skybox/Procedural");
        if (shader == null) return null;

        Material mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, assetPath);
        }
        else if (mat.shader != shader)
        {
            mat.shader = shader;
        }

        if (mat.HasProperty("_SunSize")) mat.SetFloat("_SunSize", 0.04f);
        if (mat.HasProperty("_AtmosphereThickness")) mat.SetFloat("_AtmosphereThickness", 0.85f);
        if (mat.HasProperty("_SkyTint")) mat.SetColor("_SkyTint", new Color(0.42f, 0.66f, 0.92f, 1f));
        if (mat.HasProperty("_GroundColor")) mat.SetColor("_GroundColor", new Color(0.48f, 0.56f, 0.55f, 1f));
        if (mat.HasProperty("_Exposure")) mat.SetFloat("_Exposure", 1.25f);

        EditorUtility.SetDirty(mat);
        return mat;
    }
}
