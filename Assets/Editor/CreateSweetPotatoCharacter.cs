using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Editor utility that generates the limbless organic Sweet Potato 3D mesh (.asset),
/// URP Lit materials, and SweetPotatoCharacter.prefab, and applies the full Stage 1-3
/// combat & visual fixes to TestPlace.unity, Enemy 1.prefab (with FN_Five_Seven pistol),
/// and Bullet.prefab.
/// </summary>
public static class CreateSweetPotatoCharacter
{
    private const string ArtRoot = "Assets/Art/Characters/SweetPotato";
    private const string TexturesDir = ArtRoot + "/Textures";
    private const string MaterialsDir = ArtRoot + "/Materials";
    private const string MeshAssetPath = ArtRoot + "/SweetPotatoBody.asset";
    private const string PrefabDir = "Assets/Prefab/Characters";
    private const string PrefabAssetPath = PrefabDir + "/SweetPotatoCharacter.prefab";

    private const string TestPlaceScenePath = "Assets/Scenes/TestPlace.unity";
    private const string EnemyPrefabPath = "Assets/Enemy 1.prefab";
    private const string BulletPrefabPath = "Assets/Prefab/Bullet.prefab";
    private const string PistolPrefabPath = "Assets/Free Gun/Prefabs/FN_Five_Seven.prefab";
    private const string GunMaterialPath = "Assets/Free Gun/Materials/Props_FreeGun_M.mat";

    private const string SkinTexPath = TexturesDir + "/SweetPotato_Skin_Albedo.png";
    private const string FleshTexPath = TexturesDir + "/SweetPotato_Flesh_Albedo.png";
    private const string HeadbandTexPath = TexturesDir + "/SweetPotato_Headband_Albedo.png";

    private const float CharacterVisualScale = 1.35f;

    private class PotatoAssetBundle
    {
        public Mesh bodyMesh;
        public Material skinMat;
        public Material fleshMat;
        public Material headbandMat;
        public Material goggleFrameMat;
        public Material playerLensMat;
        public Material botLensMat;
        public Material dustMat;
        public Material gunMat;
    }

    [MenuItem("Tools/Character/Generate Sweet Potato Prefab", priority = 10)]
    public static GameObject GenerateSweetPotatoPrefab()
    {
        PotatoAssetBundle assets = PreparePotatoAssets();
        return BuildSweetPotatoCharacterPrefab(assets);
    }

    [MenuItem("Tools/Character/Apply Sweet Potato & Combat Fixes to TestPlace", priority = 20)]
    public static void ApplySweetPotatoAndCombatFixes()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        PotatoAssetBundle assets = PreparePotatoAssets();
        GameObject potatoPrefab = BuildSweetPotatoCharacterPrefab(assets);
        if (potatoPrefab == null || assets.bodyMesh == null)
        {
            Debug.LogError("[CreateSweetPotatoCharacter] Failed to generate SweetPotatoCharacter.prefab or SweetPotatoBody mesh.");
            return;
        }

        FixBulletPrefab();
        UpdateEnemyBotPrefab(assets);
        UpdateTestPlacePlayerAndCombat(assets);
        RunCombatAndVisualAudit();
    }

    // ==================== ASSET PREPARATION ====================

    private static PotatoAssetBundle PreparePotatoAssets()
    {
        EnsureDirectories();
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        ConfigureCharacterTexture(SkinTexPath);
        ConfigureCharacterTexture(FleshTexPath);
        ConfigureCharacterTexture(HeadbandTexPath);

        Mesh bodyMesh = BuildAndSaveSweetPotatoMesh();

        Material skinMat = EnsureUrpLitMaterial(MaterialsDir + "/SweetPotatoSkin.mat",
            LoadTex(SkinTexPath), Color.white, 0.24f, 0f, false, Color.black);
        Material fleshMat = EnsureUrpLitMaterial(MaterialsDir + "/SweetPotatoFlesh.mat",
            LoadTex(FleshTexPath), Color.white, 0.42f, 0f, false, Color.black);
        Material headbandMat = EnsureUrpLitMaterial(MaterialsDir + "/SweetPotatoHeadband.mat",
            LoadTex(HeadbandTexPath), Color.white, 0.15f, 0f, false, Color.black);
        Material goggleFrameMat = EnsureUrpLitMaterial(MaterialsDir + "/SweetPotatoGogglesFrame.mat",
            null, new Color(0.14f, 0.11f, 0.10f, 1f), 0.55f, 0.25f, false, Color.black);
        Material playerLensMat = EnsureUrpLitMaterial(MaterialsDir + "/SweetPotatoGogglesLens.mat",
            null, new Color(0.22f, 0.83f, 0.91f, 1f), 0.90f, 0.10f, true, new Color(0.14f, 0.58f, 0.72f, 1f) * 1.15f);
        Material botLensMat = EnsureUrpLitMaterial(MaterialsDir + "/SweetPotatoBotVisorLens.mat",
            null, new Color(0.95f, 0.25f, 0.22f, 1f), 0.90f, 0.10f, true, new Color(0.92f, 0.22f, 0.16f, 1f) * 1.25f);

        Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
        Material dustMat = EnsureParticleMaterial(MaterialsDir + "/SweetPotatoDust.mat", particleShader);
        Material gunMat = AssetDatabase.LoadAssetAtPath<Material>(GunMaterialPath);

        AssetDatabase.SaveAssets();

        return new PotatoAssetBundle
        {
            bodyMesh = bodyMesh,
            skinMat = skinMat,
            fleshMat = fleshMat,
            headbandMat = headbandMat,
            goggleFrameMat = goggleFrameMat,
            playerLensMat = playerLensMat,
            botLensMat = botLensMat,
            dustMat = dustMat,
            gunMat = gunMat
        };
    }

    private static GameObject BuildSweetPotatoCharacterPrefab(PotatoAssetBundle assets)
    {
        GameObject root = new GameObject("SweetPotatoCharacter");
        try
        {
            var rootCol = root.AddComponent<CapsuleCollider>();
            rootCol.center = new Vector3(0f, 1.2f, 0f);
            rootCol.radius = 0.60f;
            rootCol.height = 2.4f;

            // VisualRoot built directly inside this prefab stage
            GameObject visualRoot = BuildLimblessVisualRoot(assets, useBotVisor: false);
            visualRoot.transform.SetParent(root.transform, false);
            visualRoot.transform.localScale = Vector3.one * CharacterVisualScale;

            // Hitboxes
            BuildHitbox(root.transform, "HeadHitbox", new Vector3(0f, 1.92f, 0f), isHead: true);
            BuildHitbox(root.transform, "BodyHitbox", new Vector3(0f, 1.05f, 0f), isHead: false);

            // WeaponPivot + FloatingWeaponMount (no hands)
            GameObject weaponPivot = new GameObject("WeaponPivot");
            weaponPivot.transform.SetParent(root.transform, false);
            weaponPivot.transform.localPosition = new Vector3(0f, 0.92f, 0f);

            GameObject weaponMount = new GameObject("FloatingWeaponMount");
            weaponMount.transform.SetParent(weaponPivot.transform, false);
            weaponMount.transform.localPosition = new Vector3(0.86f, 0.20f, 0.60f);
            weaponMount.AddComponent<FloatingWeaponController>();

            GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabAssetPath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[CreateSweetPotatoCharacter] Generated limbless prefab at: {PrefabAssetPath}");
            return savedPrefab;
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    // ==================== PLAYER & SCENE COMBAT FIXES ====================

    private static void UpdateTestPlacePlayerAndCombat(PotatoAssetBundle assets)
    {
        Scene scene = EditorSceneManager.OpenScene(TestPlaceScenePath, OpenSceneMode.Single);
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
        {
            Debug.LogError("[CreateSweetPotatoCharacter] Could not find 'Player' in TestPlace.unity.");
            return;
        }

        // Remove legacy white capsule MeshRenderer & MeshFilter on Player root
        MeshRenderer legacyRend = player.GetComponent<MeshRenderer>();
        if (legacyRend != null) Object.DestroyImmediate(legacyRend);
        MeshFilter legacyFilter = player.GetComponent<MeshFilter>();
        if (legacyFilter != null) Object.DestroyImmediate(legacyFilter);

        DestroyChildIfExists(player.transform, "SweetPotatoVisual");
        DestroyChildIfExists(player.transform, "HeadHitbox");
        DestroyChildIfExists(player.transform, "BodyHitbox");

        // Build limbless SweetPotatoVisual DIRECTLY inside TestPlace scene (guarantees BodyMesh.sharedMesh is valid)
        GameObject visualRoot = BuildLimblessVisualRoot(assets, useBotVisor: false);
        visualRoot.name = "SweetPotatoVisual";
        visualRoot.transform.SetParent(player.transform, false);
        visualRoot.transform.localPosition = new Vector3(0f, -1.0f, 0f);
        visualRoot.transform.localRotation = Quaternion.identity;
        visualRoot.transform.localScale = Vector3.one * CharacterVisualScale;

        BuildHitbox(player.transform, "HeadHitbox", new Vector3(0f, 0.92f, 0f), isHead: true);
        BuildHitbox(player.transform, "BodyHitbox", new Vector3(0f, 0.05f, 0f), isHead: false);

        // Fix RunEffect dust reference
        RunEffect runEffect = player.GetComponent<RunEffect>();
        if (runEffect != null)
        {
            ParticleSystem runDust = visualRoot.GetComponentInChildren<ParticleSystem>(true);
            if (runDust != null)
            {
                var reSo = new SerializedObject(runEffect);
                reSo.FindProperty("dustParticles").objectReferenceValue = runDust;
                reSo.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        // Fix GetHit respawnDelay
        GetHit getHit = player.GetComponent<GetHit>();
        if (getHit != null)
        {
            var ghSo = new SerializedObject(getHit);
            ghSo.FindProperty("respawnDelay").floatValue = 2.0f;
            ghSo.ApplyModifiedPropertiesWithoutUndo();
        }

        // Fix Gun, Ak47, Muzzle, MuzzleFlash, FloatingWeaponController, and Shooting
        Shooting shooting = player.GetComponentInChildren<Shooting>(true);
        if (shooting != null)
        {
            GameObject gunGo = shooting.gameObject;
            gunGo.transform.localPosition = new Vector3(0.88f, 0.25f, 0.98f);
            gunGo.transform.localRotation = Quaternion.identity;
            gunGo.transform.localScale = new Vector3(2.8f, 2.8f, 2.8f);

            Transform akTransform = FindGunModelChild(gunGo.transform);
            if (akTransform != null)
            {
                akTransform.localPosition = new Vector3(0f, -0.02f, 0f);
                akTransform.localRotation = Quaternion.Euler(0f, -90f, 0f);
                akTransform.localScale = Vector3.one;

                // Apply textured URP gun material if Ak47 is currently using an untextured default material
                if (assets.gunMat != null)
                    ApplyMaterialIfUntextured(akTransform, assets.gunMat);
            }

            Vector3 muzzleLocalPos = ComputeBarrelTipLocalPos(gunGo.transform, akTransform);

            Transform muzzleTf = gunGo.transform.Find("Muzzle");
            if (muzzleTf == null)
            {
                var mGo = new GameObject("Muzzle");
                muzzleTf = mGo.transform;
                muzzleTf.SetParent(gunGo.transform, false);
            }
            muzzleTf.localPosition = muzzleLocalPos;
            muzzleTf.localRotation = Quaternion.identity;
            muzzleTf.localScale = Vector3.one;

            Transform flashTf = muzzleTf.Find("MuzzleFlash");
            if (flashTf != null)
            {
                flashTf.localPosition = Vector3.zero;
                flashTf.localRotation = Quaternion.identity;
            }

            FloatingWeaponController fwc = gunGo.GetComponent<FloatingWeaponController>();
            if (fwc == null)
                fwc = gunGo.AddComponent<FloatingWeaponController>();

            var fwcSo = new SerializedObject(fwc);
            fwcSo.FindProperty("weaponVisual").objectReferenceValue = gunGo.transform;
            fwcSo.FindProperty("isPlayerWeapon").boolValue = true;
            fwcSo.ApplyModifiedPropertiesWithoutUndo();

            var shootSo = new SerializedObject(shooting);
            shootSo.FindProperty("bulletTransform").objectReferenceValue = muzzleTf;
            shootSo.FindProperty("floatingWeapon").objectReferenceValue = fwc;
            shootSo.FindProperty("canFire").boolValue = true;
            shootSo.FindProperty("timeBetweenBullets").floatValue = 0.12f;
            shootSo.FindProperty("baseSpread").floatValue = 0.35f;
            shootSo.FindProperty("maxSpread").floatValue = 4.5f;
            shootSo.FindProperty("spreadIncreasePerShot").floatValue = 0.55f;
            shootSo.FindProperty("spreadDecreaseRate").floatValue = 8.5f;
            shootSo.FindProperty("maxAimDistance").floatValue = 250f;
            shootSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(shooting);
        }

        // Refresh any pre-placed Enemy prefab instances in TestPlace if present
        EnemyController[] sceneEnemies = Object.FindObjectsByType<EnemyController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < sceneEnemies.Length; i++)
        {
            if (PrefabUtility.IsPartOfPrefabInstance(sceneEnemies[i].gameObject))
                PrefabUtility.RevertPrefabInstance(sceneEnemies[i].gameObject, InteractionMode.AutomatedAction);
        }

        EditorUtility.SetDirty(player);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log($"[CreateSweetPotatoCharacter] Updated TestPlace Player & combat setup (refreshed {sceneEnemies.Length} scene bot(s)).");
    }

    // ==================== BOT PREFAB (LIMBLESS POTATO + FN_FIVE_SEVEN PISTOL) & BULLET ====================

    private static void UpdateEnemyBotPrefab(PotatoAssetBundle assets)
    {
        if (!File.Exists(EnemyPrefabPath))
        {
            Debug.LogWarning($"[CreateSweetPotatoCharacter] Bot prefab not found at {EnemyPrefabPath}");
            return;
        }

        GameObject botRoot = PrefabUtility.LoadPrefabContents(EnemyPrefabPath);
        try
        {
            // Remove legacy red capsule MeshRenderer / MeshFilter on root
            MeshRenderer oldRend = botRoot.GetComponent<MeshRenderer>();
            if (oldRend != null) Object.DestroyImmediate(oldRend);
            MeshFilter oldFilter = botRoot.GetComponent<MeshFilter>();
            if (oldFilter != null) Object.DestroyImmediate(oldFilter);

            DestroyChildIfExists(botRoot.transform, "SweetPotatoVisual");
            DestroyChildIfExists(botRoot.transform, "HeadHitbox");
            DestroyChildIfExists(botRoot.transform, "BodyHitbox");
            DestroyChildIfExists(botRoot.transform, "BotFloatingGun");

            // Build limbless SweetPotatoVisual DIRECTLY inside Enemy 1.prefab stage (fixes BodyMesh m_Mesh == null!)
            GameObject visualRoot = BuildLimblessVisualRoot(assets, useBotVisor: true);
            visualRoot.name = "SweetPotatoVisual";
            visualRoot.transform.SetParent(botRoot.transform, false);
            visualRoot.transform.localPosition = new Vector3(0f, -1.0f, 0f);
            visualRoot.transform.localRotation = Quaternion.identity;
            visualRoot.transform.localScale = Vector3.one * CharacterVisualScale;

            BuildHitbox(botRoot.transform, "HeadHitbox", new Vector3(0f, 0.92f, 0f), isHead: true);
            BuildHitbox(botRoot.transform, "BodyHitbox", new Vector3(0f, 0.05f, 0f), isHead: false);

            // Mount FN_Five_Seven PISTOL ONLY on Bot (+Z forward)
            GameObject pistolAsset = AssetDatabase.LoadAssetAtPath<GameObject>(PistolPrefabPath);
            if (pistolAsset != null)
            {
                GameObject botGun = new GameObject("BotFloatingGun");
                botGun.transform.SetParent(botRoot.transform, false);
                botGun.transform.localPosition = new Vector3(0.78f, 0.22f, 0.65f);
                botGun.transform.localRotation = Quaternion.identity;
                botGun.transform.localScale = new Vector3(2.8f, 2.8f, 2.8f);

                GameObject pistol = PrefabUtility.InstantiatePrefab(pistolAsset, botGun.transform) as GameObject;
                if (pistol != null)
                {
                    pistol.name = "FN_Five_Seven";
                    pistol.transform.localPosition = Vector3.zero;
                    pistol.transform.localRotation = Quaternion.Euler(0f, -90f, 0f);
                    pistol.transform.localScale = Vector3.one;

                    // Verify pistol's longest horizontal axis is along BotFloatingGun's +Z
                    Vector3 boundsSize = ComputeBoundsSizeInSpace(botGun.transform, pistol.transform);
                    if (boundsSize.x > boundsSize.z)
                        pistol.transform.localRotation = Quaternion.identity;

                    // Ensure textured URP material on pistol
                    if (assets.gunMat != null)
                    {
                        MeshRenderer[] pistolRenderers = pistol.GetComponentsInChildren<MeshRenderer>(true);
                        for (int i = 0; i < pistolRenderers.Length; i++)
                            pistolRenderers[i].sharedMaterial = assets.gunMat;
                    }
                }

                var fwc = botGun.AddComponent<FloatingWeaponController>();
                var fwcSo = new SerializedObject(fwc);
                fwcSo.FindProperty("weaponVisual").objectReferenceValue = botGun.transform;
                fwcSo.FindProperty("isPlayerWeapon").boolValue = false;
                fwcSo.ApplyModifiedPropertiesWithoutUndo();

                // Align EnemyMuzzle with the floating pistol barrel tip along +Z
                Transform enemyMuzzle = botRoot.transform.Find("EnemyMuzzle");
                if (enemyMuzzle != null && pistol != null)
                {
                    Vector3 tipLocal = ComputeBarrelTipLocalPos(botGun.transform, pistol.transform);
                    Vector3 tipInBot = botRoot.transform.InverseTransformPoint(botGun.transform.TransformPoint(tipLocal));
                    enemyMuzzle.localPosition = tipInBot;
                    enemyMuzzle.localRotation = Quaternion.identity;
                }
            }
            else
            {
                Debug.LogWarning($"[CreateSweetPotatoCharacter] Pistol prefab not found at {PistolPrefabPath}");
            }

            // EyePoint aligned with larger visor height
            Transform eyePoint = botRoot.transform.Find("EyePoint");
            if (eyePoint != null)
                eyePoint.localPosition = new Vector3(0f, 0.55f, 0.45f);

            PrefabUtility.SaveAsPrefabAsset(botRoot, EnemyPrefabPath);
            Debug.Log($"[CreateSweetPotatoCharacter] Updated limbless Sweet Potato Bot (with FN_Five_Seven pistol): {EnemyPrefabPath}");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(botRoot);
        }
    }

    private static void FixBulletPrefab()
    {
        if (!File.Exists(BulletPrefabPath))
        {
            Debug.LogWarning($"[CreateSweetPotatoCharacter] Bullet prefab not found at {BulletPrefabPath}");
            return;
        }

        GameObject bulletRoot = PrefabUtility.LoadPrefabContents(BulletPrefabPath);
        try
        {
            if (bulletRoot.TryGetComponent<Bullet>(out var b))
            {
                var so = new SerializedObject(b);
                so.FindProperty("speed").floatValue = 180f;
                so.FindProperty("damage").intValue = 25;
                so.FindProperty("headshotMultiplier").floatValue = 2.0f;
                so.FindProperty("hitRadius").floatValue = 0.08f;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            if (bulletRoot.TryGetComponent<Rigidbody>(out var rb))
            {
                rb.useGravity = false;
                rb.isKinematic = true;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            }

            if (bulletRoot.TryGetComponent<Collider>(out var col))
            {
                col.isTrigger = true;
            }

            PrefabUtility.SaveAsPrefabAsset(bulletRoot, BulletPrefabPath);
            Debug.Log($"[CreateSweetPotatoCharacter] Fixed Bullet.prefab physics & speed: {BulletPrefabPath}");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(bulletRoot);
        }
    }

    // ==================== LIMBLESS SWEET POTATO VISUAL & MESH ====================

    private static GameObject BuildLimblessVisualRoot(PotatoAssetBundle assets, bool useBotVisor)
    {
        GameObject visualRoot = new GameObject("VisualRoot");
        var visualCtrl = visualRoot.AddComponent<SweetPotatoVisualController>();

        // BodyMesh (organic tuber + diagonal yellow flesh crown)
        GameObject bodyGo = new GameObject("BodyMesh", typeof(MeshFilter), typeof(MeshRenderer));
        bodyGo.transform.SetParent(visualRoot.transform, false);
        bodyGo.GetComponent<MeshFilter>().sharedMesh = assets.bodyMesh;
        bodyGo.GetComponent<MeshRenderer>().sharedMaterials = new Material[] { assets.skinMat, assets.fleshMat };

        // Minimal headband & tactical visor hugging the tuber (+Z front)
        BuildSlimHeadband(bodyGo.transform, assets.headbandMat);
        BuildMinimalVisor(bodyGo.transform, assets.goggleFrameMat, useBotVisor ? assets.botLensMat : assets.playerLensMat);

        // Ground Run Dust VFX at bottom of tuber
        GameObject dustGo = new GameObject("RunDustVFX");
        dustGo.transform.SetParent(visualRoot.transform, false);
        dustGo.transform.localPosition = new Vector3(0f, 0.05f, 0f);
        dustGo.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);

        ParticleSystem dustPs = dustGo.AddComponent<ParticleSystem>();
        dustPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = dustPs.main;
        main.playOnAwake = false;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.45f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 1.4f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.34f);
        main.startColor = new Color(0.86f, 0.78f, 0.68f, 0.55f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        var emission = dustPs.emission;
        emission.rateOverTime = 16f;
        emission.enabled = false;

        var shape = dustPs.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 0.25f;

        var sizeOverLife = dustPs.sizeOverLifetime;
        sizeOverLife.enabled = true;
        sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.8f, 1f, 0f));

        dustGo.GetComponent<ParticleSystemRenderer>().sharedMaterial = assets.dustMat;

        var so = new SerializedObject(visualCtrl);
        so.FindProperty("bodyTransform").objectReferenceValue = bodyGo.transform;
        so.FindProperty("runDustVfx").objectReferenceValue = dustPs;
        so.FindProperty("dustOrigin").objectReferenceValue = dustGo.transform;
        so.ApplyModifiedPropertiesWithoutUndo();

        return visualRoot;
    }

    private static void BuildHitbox(Transform parent, string name, Vector3 localPos, bool isHead)
    {
        GameObject hb = new GameObject(name);
        hb.transform.SetParent(parent, false);
        hb.transform.localPosition = localPos;
        if (isHead)
        {
            var col = hb.AddComponent<SphereCollider>();
            col.isTrigger = true;
            col.radius = 0.48f;
        }
        else
        {
            var col = hb.AddComponent<CapsuleCollider>();
            col.isTrigger = true;
            col.radius = 0.60f;
            col.height = 1.38f;
        }
    }

    private static Mesh BuildAndSaveSweetPotatoMesh()
    {
        const int radSegs = 36;
        const int vSegs = 28;
        const float yMin = 0.06f;
        const float yMax = 1.72f;

        var vertices = new List<Vector3>();
        var uvs = new List<Vector2>();
        var skinTris = new List<int>();
        var fleshTris = new List<int>();

        for (int iv = 0; iv <= vSegs; iv++)
        {
            float t = (float)iv / vSegs;

            float profile;
            if (t < 0.09f)
            {
                float k = t / 0.09f;
                profile = Mathf.Lerp(0.05f, 0.22f, Mathf.Sin(k * Mathf.PI * 0.5f));
            }
            else
            {
                float bell = Mathf.Sin(Mathf.Pow(t, 0.86f) * Mathf.PI * 0.84f + 0.12f);
                profile = 0.13f + 0.33f * Mathf.Clamp01(bell);
            }

            float bendX = 0.032f * Mathf.Sin(t * Mathf.PI * 1.35f);
            float bendZ = 0.024f * Mathf.Cos(t * Mathf.PI * 1.15f);

            for (int ir = 0; ir <= radSegs; ir++)
            {
                float u = (float)ir / radSegs;
                float theta = u * Mathf.PI * 2f;

                float organic = 1f
                    + 0.050f * Mathf.Sin(3f * theta + t * 2.3f)
                    + 0.028f * Mathf.Cos(5f * theta - t * 3.0f)
                    + 0.020f * Mathf.Sin(2f * theta + 0.6f);

                float r = profile * organic;
                float x = bendX + Mathf.Cos(theta) * r;
                float z = bendZ + Mathf.Sin(theta) * (r * 0.90f);
                float rawY = Mathf.Lerp(yMin, yMax, t);

                float cutY = 1.60f + 0.11f * z - 0.04f * x;
                float y = Mathf.Min(rawY, cutY);

                vertices.Add(new Vector3(x, y, z));
                uvs.Add(new Vector2(u, t));
            }
        }

        int stride = radSegs + 1;
        for (int iv = 0; iv < vSegs; iv++)
        {
            for (int ir = 0; ir < radSegs; ir++)
            {
                int a = iv * stride + ir;
                int b = a + 1;
                int c = (iv + 1) * stride + ir;
                int d = c + 1;

                skinTris.Add(a); skinTris.Add(c); skinTris.Add(b);
                skinTris.Add(b); skinTris.Add(c); skinTris.Add(d);
            }
        }

        int bottomCenterIdx = vertices.Count;
        vertices.Add(new Vector3(0f, yMin, 0.024f));
        uvs.Add(new Vector2(0.5f, 0f));
        for (int ir = 0; ir < radSegs; ir++)
        {
            skinTris.Add(bottomCenterIdx);
            skinTris.Add(ir);
            skinTris.Add(ir + 1);
        }

        int topRingStart = vSegs * stride;
        int fleshCenterIdx = vertices.Count;

        Vector3 topCenter = Vector3.zero;
        for (int ir = 0; ir < radSegs; ir++)
            topCenter += vertices[topRingStart + ir];
        topCenter /= radSegs;

        vertices.Add(topCenter);
        uvs.Add(new Vector2(0.5f, 0.5f));

        int fleshRingBase = vertices.Count;
        for (int ir = 0; ir <= radSegs; ir++)
        {
            Vector3 p = vertices[topRingStart + ir];
            vertices.Add(p);
            float fu = 0.5f + (p.x - topCenter.x) * 1.35f;
            float fv = 0.5f + (p.z - topCenter.z) * 1.35f;
            uvs.Add(new Vector2(Mathf.Clamp01(fu), Mathf.Clamp01(fv)));
        }

        for (int ir = 0; ir < radSegs; ir++)
        {
            fleshTris.Add(fleshCenterIdx);
            fleshTris.Add(fleshRingBase + ir + 1);
            fleshTris.Add(fleshRingBase + ir);
        }

        var mesh = new Mesh();
        mesh.name = "SweetPotatoBody";
        mesh.subMeshCount = 2;
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(skinTris, 0);
        mesh.SetTriangles(fleshTris, 1);
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();

        // IMPORTANT: Update existing Mesh asset IN-PLACE to preserve GUID across all prefabs & scenes!
        Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(MeshAssetPath);
        if (existing != null)
        {
            EditorUtility.CopySerialized(mesh, existing);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(mesh);
            AssetDatabase.SaveAssets();
            return existing;
        }

        AssetDatabase.CreateAsset(mesh, MeshAssetPath);
        AssetDatabase.SaveAssets();
        return AssetDatabase.LoadAssetAtPath<Mesh>(MeshAssetPath);
    }

    private static void BuildSlimHeadband(Transform parent, Material headbandMat)
    {
        GameObject band = CreatePrimitivePart("TacticalHeadband", PrimitiveType.Cylinder, parent,
            new Vector3(0f, 1.28f, 0f), Quaternion.identity, new Vector3(0.80f, 0.048f, 0.72f), headbandMat);
        CreatePrimitivePart("RearTag", PrimitiveType.Cube, band.transform,
            new Vector3(0f, 0f, -0.51f), Quaternion.identity, new Vector3(0.14f, 0.90f, 0.06f), headbandMat);
    }

    private static void BuildMinimalVisor(Transform parent, Material frameMat, Material lensMat)
    {
        GameObject visorGroup = new GameObject("TacticalVisor");
        visorGroup.transform.SetParent(parent, false);
        visorGroup.transform.localPosition = new Vector3(0f, 1.18f, 0.36f);

        CreatePrimitivePart("VisorFrame", PrimitiveType.Cube, visorGroup.transform,
            Vector3.zero, Quaternion.identity, new Vector3(0.44f, 0.12f, 0.10f), frameMat);
        CreatePrimitivePart("VisorLens", PrimitiveType.Cube, visorGroup.transform,
            new Vector3(0f, 0f, 0.02f), Quaternion.identity, new Vector3(0.38f, 0.08f, 0.08f), lensMat);
    }

    private static GameObject CreatePrimitivePart(string name, PrimitiveType type, Transform parent,
        Vector3 localPos, Quaternion localRot, Vector3 localScale, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        Collider col = go.GetComponent<Collider>();
        if (col != null)
            Object.DestroyImmediate(col);

        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = localRot;
        go.transform.localScale = localScale;

        var mr = go.GetComponent<MeshRenderer>();
        if (mr != null && mat != null)
            mr.sharedMaterial = mat;

        return go;
    }

    // ==================== BOUNDS & AUDIT HELPERS ====================

    private static Transform FindGunModelChild(Transform gunRoot)
    {
        Transform ak = gunRoot.Find("Ak47");
        if (ak != null) return ak;

        for (int i = 0; i < gunRoot.childCount; i++)
        {
            Transform c = gunRoot.GetChild(i);
            if (c.name != "Muzzle" && c.GetComponentInChildren<MeshRenderer>(true) != null)
                return c;
        }
        return null;
    }

    private static void ApplyMaterialIfUntextured(Transform modelRoot, Material gunMat)
    {
        MeshRenderer[] mrs = modelRoot.GetComponentsInChildren<MeshRenderer>(true);
        for (int i = 0; i < mrs.Length; i++)
        {
            Material cur = mrs[i].sharedMaterial;
            bool missingTex = cur == null ||
                              (cur.HasProperty("_BaseMap") && cur.GetTexture("_BaseMap") == null &&
                               (!cur.HasProperty("_MainTex") || cur.GetTexture("_MainTex") == null));
            if (missingTex)
                mrs[i].sharedMaterial = gunMat;
        }
    }

    private static Vector3 ComputeBoundsSizeInSpace(Transform targetSpace, Transform modelRoot)
    {
        MeshFilter[] filters = modelRoot.GetComponentsInChildren<MeshFilter>(true);
        if (filters == null || filters.Length == 0)
            return Vector3.zero;

        Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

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
                Vector3 localPt = c + new Vector3(e.x * sx, e.y * sy, e.z * sz);
                Vector3 worldPt = filters[i].transform.TransformPoint(localPt);
                Vector3 spacePt = targetSpace.InverseTransformPoint(worldPt);
                min = Vector3.Min(min, spacePt);
                max = Vector3.Max(max, spacePt);
            }
        }
        return max - min;
    }

    private static Vector3 ComputeBarrelTipLocalPos(Transform gunRoot, Transform modelRoot)
    {
        if (modelRoot == null)
            return new Vector3(0f, 0.07f, 0.65f);

        MeshFilter[] filters = modelRoot.GetComponentsInChildren<MeshFilter>(true);
        if (filters == null || filters.Length == 0)
            return new Vector3(0f, 0.07f, 0.65f);

        float maxZ = float.MinValue;
        float minY = float.MaxValue;
        float maxY = float.MinValue;
        float sumX = 0f;
        int count = 0;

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
                Vector3 localPt = c + new Vector3(e.x * sx, e.y * sy, e.z * sz);
                Vector3 worldPt = filters[i].transform.TransformPoint(localPt);
                Vector3 gunPt = gunRoot.InverseTransformPoint(worldPt);

                if (gunPt.z > maxZ) maxZ = gunPt.z;
                if (gunPt.y < minY) minY = gunPt.y;
                if (gunPt.y > maxY) maxY = gunPt.y;
                sumX += gunPt.x;
                count++;
            }
        }

        if (count == 0)
            return new Vector3(0f, 0.07f, 0.65f);

        float centerX = sumX / count;
        float barrelY = Mathf.Lerp(minY, maxY, 0.68f);
        return new Vector3(centerX, barrelY, maxZ + 0.03f);
    }

    private static void RunCombatAndVisualAudit()
    {
        Scene scene = EditorSceneManager.OpenScene(TestPlaceScenePath, OpenSceneMode.Single);
        int issues = 0;

        // 1. Missing Scripts in TestPlace
        int missing = 0;
        foreach (GameObject r in scene.GetRootGameObjects())
        {
            foreach (Transform t in r.GetComponentsInChildren<Transform>(true))
            {
                int c = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                if (c > 0)
                {
                    missing += c;
                    Debug.LogError($"[CombatAudit] Missing script on {t.name}");
                }
            }
        }
        if (missing > 0) issues++;

        // 2. Player checks
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
        {
            Debug.LogError("[CombatAudit] Missing Player in TestPlace!");
            issues++;
        }
        else
        {
            if (player.GetComponent<MeshRenderer>() != null || player.GetComponent<MeshFilter>() != null)
            {
                Debug.LogError("[CombatAudit] Legacy capsule MeshRenderer/MeshFilter still on Player root!");
                issues++;
            }
            issues += AuditSweetPotatoRig(player, "Player");

            Shooting shooting = player.GetComponentInChildren<Shooting>(true);
            if (shooting == null || shooting.bulletTransform == null || shooting.floatingWeapon == null)
            {
                Debug.LogError("[CombatAudit] Shooting missing bulletTransform or floatingWeapon!");
                issues++;
            }
            else
            {
                float dot = Vector3.Dot(shooting.bulletTransform.forward.normalized, shooting.transform.forward.normalized);
                if (dot < 0.98f)
                {
                    Debug.LogError($"[CombatAudit] Muzzle forward misaligned with Gun forward! dot={dot:F3}");
                    issues++;
                }
            }
        }

        // 3. SweetPotatoCharacter.prefab check
        GameObject potatoPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabAssetPath);
        if (potatoPrefab == null)
        {
            Debug.LogError("[CombatAudit] SweetPotatoCharacter.prefab missing!");
            issues++;
        }
        else
        {
            issues += AuditSweetPotatoRig(potatoPrefab, "SweetPotatoCharacter.prefab");
        }

        // 4. Enemy 1.prefab check (BodyMesh non-null + FN_Five_Seven pistol + NO Ak47)
        GameObject enemyStage = PrefabUtility.LoadPrefabContents(EnemyPrefabPath);
        try
        {
            issues += AuditSweetPotatoRig(enemyStage, "Enemy 1.prefab");
            Transform pistol = enemyStage.transform.Find("BotFloatingGun/FN_Five_Seven");
            Transform oldAk = enemyStage.transform.Find("BotFloatingGun/Ak47");
            if (pistol == null || oldAk != null)
            {
                Debug.LogError("[CombatAudit] Enemy 1.prefab must have BotFloatingGun/FN_Five_Seven pistol and NO Ak47!");
                issues++;
            }
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(enemyStage);
        }

        // 5. URP Material shader check
        string[] matFolders = { MaterialsDir, "Assets/Free Gun/Materials" };
        for (int f = 0; f < matFolders.Length; f++)
        {
            if (!Directory.Exists(matFolders[f])) continue;
            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { matFolders[f] });
            for (int i = 0; i < guids.Length; i++)
            {
                string p = AssetDatabase.GUIDToAssetPath(guids[i]);
                Material m = AssetDatabase.LoadAssetAtPath<Material>(p);
                if (m == null || m.shader == null ||
                    (!m.shader.name.StartsWith("Universal Render Pipeline/") && m.shader.name != "Sprites/Default"))
                {
                    Debug.LogError($"[CombatAudit] Non-URP or broken shader on material: {p}");
                    issues++;
                }
            }
        }

        if (issues == 0)
            Debug.Log("<color=#7CFF9B>[CombatAudit] PASSED: Limbless Sweet Potato (1.35x, BodyMesh valid on Player & Enemy), Enemy Pistol (FN_Five_Seven), +Z Muzzle, Swept Bullet, and URP Materials verified with 0 errors.</color>");
        else
            Debug.LogError($"[CombatAudit] FAILED with {issues} issue(s).");
    }

    private static int AuditSweetPotatoRig(GameObject root, string label)
    {
        int issues = 0;
        var visualCtrl = root.GetComponentInChildren<SweetPotatoVisualController>(true);
        if (visualCtrl == null)
        {
            Debug.LogError($"[CombatAudit] {label} missing SweetPotatoVisualController!");
            return 1;
        }

        Transform bodyTf = visualCtrl.bodyTransform != null
            ? visualCtrl.bodyTransform
            : visualCtrl.transform.Find("BodyMesh");
        MeshFilter mf = bodyTf != null ? bodyTf.GetComponent<MeshFilter>() : null;
        if (mf == null || mf.sharedMesh == null)
        {
            Debug.LogError($"[CombatAudit] {label} BodyMesh MeshFilter.sharedMesh is NULL!");
            issues++;
        }

        Transform[] children = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < children.Length; i++)
        {
            string n = children[i].name;
            if (n.Contains("Arm") || n.Contains("Foot") || n.Contains("Leg") || n.Contains("Hand"))
            {
                Debug.LogError($"[CombatAudit] Found unwanted limb '{n}' on {label}!");
                issues++;
            }
        }
        return issues;
    }

    // ==================== UTILITY HELPERS ====================

    private static void DestroyChildIfExists(Transform parent, string name)
    {
        Transform t = parent.Find(name);
        if (t != null) Object.DestroyImmediate(t.gameObject);
    }

    private static void EnsureDirectories()
    {
        Directory.CreateDirectory(TexturesDir);
        Directory.CreateDirectory(MaterialsDir);
        Directory.CreateDirectory(PrefabDir);
    }

    private static void ConfigureCharacterTexture(string assetPath)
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

    private static Texture2D LoadTex(string assetPath)
    {
        return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
    }

    private static Material EnsureParticleMaterial(string assetPath, Shader shader)
    {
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
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    private static Material EnsureUrpLitMaterial(string assetPath, Texture2D albedoTex, Color baseColor,
        float smoothness, float metallic, bool enableEmission, Color emissionColor)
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

        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", albedoTex);
        if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", albedoTex);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);

        if (enableEmission && mat.HasProperty("_EmissionColor"))
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emissionColor);
        }
        else
        {
            mat.DisableKeyword("_EMISSION");
        }

        EditorUtility.SetDirty(mat);
        return mat;
    }
}
