using System.Collections.Generic;
using System.IO;
using TMPro;
using Unity.AI.Navigation;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Editor builder that scans weapon models, creates/updates 6 balanced WeaponData assets,
/// builds the CS-style BuyMenuPanel.prefab, wires WeaponInventory + BuyMenu + Ammo HUD in
/// TestPlace.unity, and audits the entire Training Ground setup.
/// </summary>
public static class BuildWeaponsAndBuyMenu
{
    private const string WeaponsAssetDir = "Assets/ScriptableObjects/Weapons";
    private const string SpritesDir = "Assets/UI/Theme/Sprites";
    private const string FontsDir = "Assets/UI/Theme/Fonts";
    private const string PrefabDir = "Assets/Prefab/UI";
    private const string BuyMenuPrefabPath = PrefabDir + "/BuyMenuPanel.prefab";
    private const string SettingsPrefabPath = PrefabDir + "/SettingsMenuPanel.prefab";
    private const string TestPlaceScenePath = "Assets/Scenes/TestPlace.unity";

    private const string GunMaterialPath = "Assets/Free Gun/Materials/Props_FreeGun_M.mat";
    private const string MediumFontPath = FontsDir + "/Montserrat-Medium SDF.asset";
    private const string BoldFontPath = FontsDir + "/Montserrat-Bold SDF.asset";
    private const string FallbackFontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";

    // CS-style Dark Tactical Palette (Reference Image 2)
    private static readonly Color ColBackdrop = new Color(0.039f, 0.055f, 0.071f, 0.88f);   // #0A0E12 @ 88%
    private static readonly Color ColPanelLine = new Color(1f, 1f, 1f, 0.16f);
    private static readonly Color ColTextWhite = Color.white;
    private static readonly Color ColTextMuted = new Color(0.68f, 0.72f, 0.76f, 1f);
    private static readonly Color ColMoneyGreen = new Color(0.32f, 0.88f, 0.54f, 1f);
    private static readonly Color ColStatFill = new Color(0.22f, 0.83f, 0.47f, 1f);
    private static readonly Color ColStatTrack = new Color(1f, 1f, 1f, 0.12f);

    // ==================== MENU ITEMS ====================

    [MenuItem("Tools/TrainingGround/Build Full Training Ground (Arena + Weapons + Buy Menu)", priority = 10)]
    public static void BuildFullTrainingGround()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        BuildTrainingGroundArena.BuildArenaInternal();
        GenerateWeaponsAndBuyMenuInternal();
        VerifyFullTrainingGroundInternal();
    }

    [MenuItem("Tools/TrainingGround/Generate Weapons & Build Buy Menu", priority = 20)]
    public static void GenerateWeaponsAndBuyMenuOnly()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        GenerateWeaponsAndBuyMenuInternal();
        VerifyFullTrainingGroundInternal();
    }

    [MenuItem("Tools/TrainingGround/Verify Full Training Ground", priority = 40)]
    public static void VerifyFullTrainingGround()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        VerifyFullTrainingGroundInternal();
    }

    internal static void GenerateWeaponsAndBuyMenuWithoutPrompt()
    {
        GenerateWeaponsAndBuyMenuInternal();
    }

    internal static void FixAk47AndShotgunOnlyInternal()
    {
        Material propsGunMat = AssetDatabase.LoadAssetAtPath<Material>(GunMaterialPath);

        // Only update AK-47 and Combat Shotgun without touching the other 4 verified weapons
        CreateOrUpdateWeapon(
            "Weapon_AK47.asset",
            id: "ak47", name: "AK-47", subtitle: "Heavy Punch • High Spread",
            category: WeaponCategory.Rifles, price: 2700,
            prefabPath: "Assets/Free Gun/Prefabs/SM_Ak47.prefab", overrideMat: propsGunMat,
            damage: 38, hsMult: 2.5f, baseSpread: 0.45f, maxSpread: 6.2f, inc: 0.48f, dec: 8.5f,
            rof: 0.115f, auto: true, pellets: 1, mag: 30, reserve: 90, reload: 2.1f,
            kickBack: -0.15f, kickUp: -9.5f, bulletSpeed: 210f, targetWorldLength: 0.58f,
            verifiedEuler: new Vector3(0f, -90f, 0f));

        CreateOrUpdateWeapon(
            "Weapon_Shotgun.asset",
            id: "shotgun", name: "Combat Shotgun", subtitle: "6 Pellets • Devastating Close",
            category: WeaponCategory.Heavy, price: 1800,
            prefabPath: "Assets/Free Gun/Prefabs/Shotgun.gltf", overrideMat: null,
            damage: 16, hsMult: 1.8f, baseSpread: 2.20f, maxSpread: 6.5f, inc: 1.40f, dec: 6.5f,
            rof: 0.78f, auto: false, pellets: 6, mag: 8, reserve: 32, reload: 2.2f,
            kickBack: -0.22f, kickUp: -14.0f, bulletSpeed: 175f, targetWorldLength: 0.58f,
            verifiedEuler: new Vector3(-90f, -90f, 0f));

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        Debug.Log("[BuildWeaponsAndBuyMenu] Fixed AK-47 (0,-90,0) and Combat Shotgun (-90,-90,0) WeaponData assets.");
    }

    // ==================== WEAPON DATA GENERATION ====================

    private static void GenerateWeaponsAndBuyMenuInternal()
    {
        Directory.CreateDirectory(WeaponsAssetDir);
        Directory.CreateDirectory(PrefabDir);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        ConfigureBuyMenuSprite(SpritesDir + "/BuyMenu_CardIdle.png", new Vector4(12, 12, 12, 12));
        ConfigureBuyMenuSprite(SpritesDir + "/BuyMenu_CardHighlight.png", new Vector4(12, 12, 12, 12));
        ConfigureBuyMenuSprite(SpritesDir + "/BuyMenu_Emblem.png", Vector4.zero);

        List<string> weaponPaths = CreateAllWeaponAssets(out string defaultAk47Path);
        BuildBuyMenuPrefab();
        WireTestPlaceWeaponsAndBuyMenu(weaponPaths, defaultAk47Path, BuyMenuPrefabPath);
        SetupGameAudioTool.SetupAllSoundEffects();
    }

    private static List<string> CreateAllWeaponAssets(out string ak47AssetPath)
    {
        Material propsGunMat = AssetDatabase.LoadAssetAtPath<Material>(GunMaterialPath);
        var list = new List<string>();

        // 1. Pistols - FN Five-Seven
        list.Add(CreateOrUpdateWeapon(
            "Weapon_FN_Five_Seven.asset",
            id: "fn_five_seven", name: "FN Five-Seven", subtitle: "Semi-Auto • Precise Sidearm",
            category: WeaponCategory.Pistols, price: 500,
            prefabPath: "Assets/Free Gun/Prefabs/FN_Five_Seven.prefab", overrideMat: propsGunMat,
            damage: 28, hsMult: 2.2f, baseSpread: 0.35f, maxSpread: 3.2f, inc: 0.45f, dec: 10.0f,
            rof: 0.16f, auto: false, pellets: 1, mag: 20, reserve: 100, reload: 1.6f,
            kickBack: -0.10f, kickUp: -7.0f, bulletSpeed: 180f, targetWorldLength: 0.23f,
            verifiedEuler: new Vector3(0f, 0f, 0f)));

        // 2. SMGs - HK MP5
        list.Add(CreateOrUpdateWeapon(
            "Weapon_HK_MP5.asset",
            id: "hk_mp5", name: "HK MP5", subtitle: "High ROF • Close-Mid Mobility",
            category: WeaponCategory.SMGs, price: 1500,
            prefabPath: "Assets/Free Gun/Prefabs/SM_HK_MP5.prefab", overrideMat: propsGunMat,
            damage: 20, hsMult: 1.8f, baseSpread: 0.70f, maxSpread: 5.5f, inc: 0.35f, dec: 9.0f,
            rof: 0.085f, auto: true, pellets: 1, mag: 30, reserve: 120, reload: 1.8f,
            kickBack: -0.09f, kickUp: -5.5f, bulletSpeed: 175f, targetWorldLength: 0.45f,
            verifiedEuler: new Vector3(0f, 90f, 0f)));

        // 3. Rifles - M16A1
        list.Add(CreateOrUpdateWeapon(
            "Weapon_M16A1.asset",
            id: "m16a1", name: "M16A1", subtitle: "Balanced Rifle • Low Spread",
            category: WeaponCategory.Rifles, price: 2900,
            prefabPath: "Assets/Free Gun/Prefabs/SM_M16A1.prefab", overrideMat: propsGunMat,
            damage: 30, hsMult: 2.2f, baseSpread: 0.35f, maxSpread: 4.2f, inc: 0.28f, dec: 9.5f,
            rof: 0.10f, auto: true, pellets: 1, mag: 30, reserve: 90, reload: 2.0f,
            kickBack: -0.11f, kickUp: -6.5f, bulletSpeed: 215f, targetWorldLength: 0.62f,
            verifiedEuler: new Vector3(0f, 90f, 0f)));

        // 4. Rifles - AK-47 (Default — Ak47.fbx uses bakeAxisConversion=1)
        ak47AssetPath = CreateOrUpdateWeapon(
            "Weapon_AK47.asset",
            id: "ak47", name: "AK-47", subtitle: "Heavy Punch • High Spread",
            category: WeaponCategory.Rifles, price: 2700,
            prefabPath: "Assets/Free Gun/Prefabs/SM_Ak47.prefab", overrideMat: propsGunMat,
            damage: 38, hsMult: 2.5f, baseSpread: 0.45f, maxSpread: 6.2f, inc: 0.48f, dec: 8.5f,
            rof: 0.115f, auto: true, pellets: 1, mag: 30, reserve: 90, reload: 2.1f,
            kickBack: -0.15f, kickUp: -9.5f, bulletSpeed: 210f, targetWorldLength: 0.58f,
            verifiedEuler: new Vector3(0f, -90f, 0f));
        list.Add(ak47AssetPath);

        // 5. Heavy - Tactical Shotgun (Shotgun.gltf — rolled upright with Euler(-90, -90, 0))
        list.Add(CreateOrUpdateWeapon(
            "Weapon_Shotgun.asset",
            id: "shotgun", name: "Combat Shotgun", subtitle: "6 Pellets • Devastating Close",
            category: WeaponCategory.Heavy, price: 1800,
            prefabPath: "Assets/Free Gun/Prefabs/Shotgun.gltf", overrideMat: null,
            damage: 16, hsMult: 1.8f, baseSpread: 2.20f, maxSpread: 6.5f, inc: 1.40f, dec: 6.5f,
            rof: 0.78f, auto: false, pellets: 6, mag: 8, reserve: 32, reload: 2.2f,
            kickBack: -0.22f, kickUp: -14.0f, bulletSpeed: 175f, targetWorldLength: 0.58f,
            verifiedEuler: new Vector3(-90f, -90f, 0f)));

        // 6. Heavy - Barrett M82A1
        list.Add(CreateOrUpdateWeapon(
            "Weapon_Barrett_M82A1.asset",
            id: "barrett_m82a1", name: "Barrett M82A1", subtitle: "Anti-Materiel • Pinpoint 1-Tap",
            category: WeaponCategory.Heavy, price: 4750,
            prefabPath: "Assets/Free Gun/Prefabs/SM_Barrett_M82A1.prefab", overrideMat: propsGunMat,
            damage: 110, hsMult: 2.5f, baseSpread: 0.05f, maxSpread: 7.5f, inc: 4.50f, dec: 5.0f,
            rof: 1.15f, auto: false, pellets: 1, mag: 5, reserve: 25, reload: 2.6f,
            kickBack: -0.28f, kickUp: -16.0f, bulletSpeed: 260f, targetWorldLength: 0.77f,
            verifiedEuler: new Vector3(0f, 90f, 0f)));

        AssetDatabase.SaveAssets();
        SetupCombatAimTool.ApplyBalancedWeaponStatsInternal();
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        Debug.Log($"[BuildWeaponsAndBuyMenu] Created/updated {list.Count} WeaponData assets.");
        return list;
    }

    private static string CreateOrUpdateWeapon(
        string fileName,
        string id, string name, string subtitle, WeaponCategory category, int price,
        string prefabPath, Material overrideMat,
        int damage, float hsMult, float baseSpread, float maxSpread, float inc, float dec,
        float rof, bool auto, int pellets, int mag, int reserve, float reload,
        float kickBack, float kickUp, float bulletSpeed, float targetWorldLength, Vector3 verifiedEuler)
    {
        string path = WeaponsAssetDir + "/" + fileName;
        WeaponData data = AssetDatabase.LoadAssetAtPath<WeaponData>(path);
        if (data == null)
        {
            data = ScriptableObject.CreateInstance<WeaponData>();
            AssetDatabase.CreateAsset(data, path);
        }

        GameObject modelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);

        data.weaponId = id;
        data.weaponName = name;
        data.subtitle = subtitle;
        data.category = category;
        data.price = price;
        data.weaponPrefab = modelPrefab;
        data.overrideMaterial = overrideMat;

        data.damage = damage;
        data.headshotMultiplier = hsMult;
        data.baseSpread = baseSpread;
        data.maxSpread = maxSpread;
        data.spreadIncreasePerShot = inc;
        data.spreadDecreaseRate = dec;

        data.timeBetweenBullets = rof;
        data.isAutomatic = auto;
        data.bulletsPerShot = pellets;
        data.magazineSize = mag;
        data.maxReserveAmmo = reserve;
        data.reloadTime = reload;

        data.recoilKickBack = kickBack;
        data.recoilKickUp = kickUp;
        data.bulletSpeed = bulletSpeed;
        data.autoComputeMuzzleFromBounds = true;

        MeasureAndNormalizeModelAlignment(modelPrefab, targetWorldLength, verifiedEuler, out Vector3 rotEuler, out Vector3 normScale, out Vector3 localPosOffset, out Vector3 muzzleOffset);
        data.localPositionOffset = localPosOffset;
        data.localRotationOffset = rotEuler;
        data.localScale = normScale;
        data.muzzleLocalOffset = muzzleOffset;

        EditorUtility.SetDirty(data);
        Debug.Log($"[BuildWeaponsAndBuyMenu] Weapon '{data.weaponName}' -> rot={data.localRotationOffset}, pos={data.localPositionOffset}, scale={data.localScale.x:F4}, muzzle={data.muzzleLocalOffset}");
        return path;
    }

    private static void MeasureAndNormalizeModelAlignment(
        GameObject prefab,
        float targetLengthInGunSpace,
        Vector3 verifiedEuler,
        out Vector3 bestEuler,
        out Vector3 uniformScale,
        out Vector3 localPosOffset,
        out Vector3 muzzleOffset)
    {
        bestEuler = verifiedEuler;
        uniformScale = Vector3.one;
        localPosOffset = new Vector3(0f, -0.02f, 0f);
        muzzleOffset = new Vector3(0f, 0.05f, targetLengthInGunSpace * 0.5f);

        if (prefab == null) return;

        var tempParent = new GameObject("_TempWeaponMeasure");
        try
        {
            GameObject inst = PrefabUtility.InstantiatePrefab(prefab, tempParent.transform) as GameObject;
            if (inst == null) return;

            inst.transform.localPosition = Vector3.zero;
            inst.transform.localScale = Vector3.one;
            inst.transform.localRotation = Quaternion.Euler(bestEuler);

            // Uniform scale to target length along +Z in gun-local space
            Bounds chosen = ComputeLocalBounds(tempParent.transform, inst.transform);
            float rawLen = Mathf.Max(0.05f, chosen.size.z);
            float scaleFactor = Mathf.Clamp(targetLengthInGunSpace / rawLen, 0.0005f, 5.0f);
            uniformScale = Vector3.one * scaleFactor;
            inst.transform.localScale = uniformScale;

            // Center bounding box & apply right/forward clearance so long rifle stocks never clip into Sweet Potato body
            Bounds scaledBounds = ComputeLocalBounds(tempParent.transform, inst.transform);
            float extraZ = Mathf.Max(0f, (targetLengthInGunSpace - 0.45f) * 0.30f);
            localPosOffset = new Vector3(
                -scaledBounds.center.x + 0.04f,
                -scaledBounds.center.y - 0.02f,
                -scaledBounds.center.z + extraZ);
            inst.transform.localPosition = localPosOffset;

            // Compute clean +Z front barrel tip muzzle position
            Bounds finalBounds = ComputeLocalBounds(tempParent.transform, inst.transform);
            muzzleOffset = new Vector3(
                finalBounds.center.x,
                Mathf.Lerp(finalBounds.min.y, finalBounds.max.y, 0.68f),
                finalBounds.max.z + 0.03f);
        }
        finally
        {
            Object.DestroyImmediate(tempParent);
        }
    }

    private static void ComputeFrontRearVerticalProfile(
        Transform spaceRoot,
        Transform modelRoot,
        out float rearYSpan,
        out float frontYSpan,
        out float rearMinY,
        out float frontMinY)
    {
        rearYSpan = 0f;
        frontYSpan = 0f;
        rearMinY = 0f;
        frontMinY = 0f;

        Bounds full = ComputeLocalBounds(spaceRoot, modelRoot);
        float lenZ = Mathf.Max(0.001f, full.size.z);
        float rearCutoff = full.min.z + lenZ * 0.30f;
        float frontCutoff = full.max.z - lenZ * 0.30f;

        float rMin = float.MaxValue, rMax = float.MinValue;
        float fMin = float.MaxValue, fMax = float.MinValue;
        bool hasRear = false, hasFront = false;

        MeshFilter[] filters = modelRoot.GetComponentsInChildren<MeshFilter>(true);
        for (int i = 0; i < filters.Length; i++)
        {
            Mesh m = filters[i].sharedMesh;
            if (m == null) continue;

            if (m.isReadable && m.vertexCount > 0)
            {
                Vector3[] verts = m.vertices;
                int step = Mathf.Max(1, verts.Length / 800);
                for (int v = 0; v < verts.Length; v += step)
                {
                    Vector3 worldPt = filters[i].transform.TransformPoint(verts[v]);
                    Vector3 spacePt = spaceRoot.InverseTransformPoint(worldPt);
                    if (spacePt.z <= rearCutoff)
                    {
                        if (spacePt.y < rMin) rMin = spacePt.y;
                        if (spacePt.y > rMax) rMax = spacePt.y;
                        hasRear = true;
                    }
                    if (spacePt.z >= frontCutoff)
                    {
                        if (spacePt.y < fMin) fMin = spacePt.y;
                        if (spacePt.y > fMax) fMax = spacePt.y;
                        hasFront = true;
                    }
                }
            }
            else
            {
                Bounds mb = ComputeLocalBounds(spaceRoot, filters[i].transform);
                if (mb.center.z <= (rearCutoff + frontCutoff) * 0.5f)
                {
                    if (mb.min.y < rMin) rMin = mb.min.y;
                    if (mb.max.y > rMax) rMax = mb.max.y;
                    hasRear = true;
                }
                else
                {
                    if (mb.min.y < fMin) fMin = mb.min.y;
                    if (mb.max.y > fMax) fMax = mb.max.y;
                    hasFront = true;
                }
            }
        }

        if (hasRear)
        {
            rearMinY = rMin;
            rearYSpan = Mathf.Max(0f, rMax - rMin);
        }
        if (hasFront)
        {
            frontMinY = fMin;
            frontYSpan = Mathf.Max(0f, fMax - fMin);
        }
    }

    private static Vector3 ComputeVertexMuzzleTip(Transform spaceRoot, Transform modelRoot, Bounds finalBounds)
    {
        float tipCutoff = finalBounds.max.z - Mathf.Max(0.01f, finalBounds.size.z * 0.15f);
        float minX = float.MaxValue, maxX = float.MinValue;
        float minY = float.MaxValue, maxY = float.MinValue;
        bool hasTip = false;

        MeshFilter[] filters = modelRoot.GetComponentsInChildren<MeshFilter>(true);
        for (int i = 0; i < filters.Length; i++)
        {
            Mesh m = filters[i].sharedMesh;
            if (m == null || !m.isReadable || m.vertexCount == 0) continue;

            Vector3[] verts = m.vertices;
            int step = Mathf.Max(1, verts.Length / 1000);
            for (int v = 0; v < verts.Length; v += step)
            {
                Vector3 worldPt = filters[i].transform.TransformPoint(verts[v]);
                Vector3 spacePt = spaceRoot.InverseTransformPoint(worldPt);
                if (spacePt.z >= tipCutoff)
                {
                    if (spacePt.x < minX) minX = spacePt.x;
                    if (spacePt.x > maxX) maxX = spacePt.x;
                    if (spacePt.y < minY) minY = spacePt.y;
                    if (spacePt.y > maxY) maxY = spacePt.y;
                    hasTip = true;
                }
            }
        }

        if (hasTip)
        {
            return new Vector3(
                0.5f * (minX + maxX),
                0.5f * (minY + maxY),
                finalBounds.max.z + 0.02f);
        }

        return new Vector3(
            finalBounds.center.x,
            Mathf.Lerp(finalBounds.min.y, finalBounds.max.y, 0.68f),
            finalBounds.max.z + 0.02f);
    }

    private static Bounds ComputeLocalBounds(Transform spaceRoot, Transform modelRoot)
    {
        MeshFilter[] filters = modelRoot.GetComponentsInChildren<MeshFilter>(true);
        if (filters == null || filters.Length == 0)
            return new Bounds(Vector3.zero, Vector3.one * 0.5f);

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
                Vector3 localPt = c + new Vector3(e.x * sx, e.y * sy, e.z * sz);
                Vector3 worldPt = filters[i].transform.TransformPoint(localPt);
                Vector3 spacePt = spaceRoot.InverseTransformPoint(worldPt);
                min = Vector3.Min(min, spacePt);
                max = Vector3.Max(max, spacePt);
                any = true;
            }
        }

        if (!any) return new Bounds(Vector3.zero, Vector3.one * 0.5f);
        var result = new Bounds();
        result.SetMinMax(min, max);
        return result;
    }

    // ==================== BUY MENU PREFAB BUILDER (REFERENCE IMAGE 2) ====================

    private static GameObject BuildBuyMenuPrefab()
    {
        TMP_FontAsset fontMed = LoadFont(MediumFontPath);
        TMP_FontAsset fontBold = LoadFont(BoldFontPath);
        Sprite idleSprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpritesDir + "/BuyMenu_CardIdle.png");
        Sprite hiSprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpritesDir + "/BuyMenu_CardHighlight.png");
        Sprite emblemSprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpritesDir + "/BuyMenu_Emblem.png");
        Sprite trackSprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpritesDir + "/HUD_BarTrack.png");
        Sprite fillSprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpritesDir + "/HUD_BarFill.png");

        GameObject root = new GameObject("BuyMenuPanel", typeof(RectTransform), typeof(CanvasGroup), typeof(BuyMenuController));
        try
        {
            var rootRect = root.GetComponent<RectTransform>();
            StretchFull(rootRect);

            var cg = root.GetComponent<CanvasGroup>();
            cg.alpha = 0f;
            cg.interactable = false;
            cg.blocksRaycasts = false;

            // Dark tactical translucent full-screen backdrop (#0A0E12 @ 88%)
            Image backdrop = CreateUIImage("Backdrop", rootRect, null, ColBackdrop, raycast: true);
            StretchFull(backdrop.rectTransform);

            // Centered 1600x880 tactical grid frame
            var frame = new GameObject("ArmoryFrame", typeof(RectTransform));
            frame.transform.SetParent(rootRect, false);
            var frameRect = frame.GetComponent<RectTransform>();
            frameRect.anchorMin = new Vector2(0.5f, 0.5f);
            frameRect.anchorMax = new Vector2(0.5f, 0.5f);
            frameRect.pivot = new Vector2(0.5f, 0.5f);
            frameRect.anchoredPosition = Vector2.zero;
            frameRect.sizeDelta = new Vector2(1600f, 880f);

            // Header Emblem + Title + Money + Mode Badge
            Image emblem = CreateUIImage("Emblem", frameRect, emblemSprite, ColTextWhite, raycast: false);
            emblem.preserveAspect = true;
            emblem.rectTransform.anchoredPosition = new Vector2(-745f, 385f);
            emblem.rectTransform.sizeDelta = new Vector2(56f, 56f);

            CreateText("Title", frameRect, "TRAINING ARMORY", fontBold, 34f, FontStyles.Bold, 3f,
                TextAlignmentOptions.Left, ColTextWhite, new Vector2(-430f, 392f), new Vector2(520f, 44f));

            TextMeshProUGUI moneyText = CreateText("MoneyText", frameRect, "$16,000", fontBold, 30f, FontStyles.Bold, 1f,
                TextAlignmentOptions.Right, ColMoneyGreen, new Vector2(620f, 395f), new Vector2(280f, 40f));

            TextMeshProUGUI modeBadgeText = CreateText("ModeBadge", frameRect, "TRAINING FREE-BUY", fontBold, 14f, FontStyles.Bold, 3f,
                TextAlignmentOptions.Right, ColTextMuted, new Vector2(620f, 362f), new Vector2(280f, 24f));

            // Hairline divider under header
            Image headerLine = CreateUIImage("HeaderDivider", frameRect, null, ColPanelLine, raycast: false);
            headerLine.rectTransform.anchoredPosition = new Vector2(0f, 342f);
            headerLine.rectTransform.sizeDelta = new Vector2(1560f, 1.5f);

            // 5-Column Grid (Gear | Pistols | SMGs | Rifles | Heavy)
            string[] colNames = { "Gear", "Pistols", "SMGs", "Rifles", "Heavy" };
            Transform[] colContainers = new Transform[5];
            float startX = -620f;
            float stepX = 310f;

            for (int i = 0; i < colNames.Length; i++)
            {
                float x = startX + i * stepX;
                CreateText(colNames[i] + "_Header", frameRect, colNames[i], fontBold, 20f, FontStyles.Bold, 1f,
                    TextAlignmentOptions.Left, ColTextMuted, new Vector2(x, 310f), new Vector2(288f, 30f));

                var colGo = new GameObject(colNames[i] + "Column", typeof(RectTransform), typeof(VerticalLayoutGroup));
                colGo.transform.SetParent(frameRect, false);
                var colRect = colGo.GetComponent<RectTransform>();
                colRect.anchoredPosition = new Vector2(x, 22f);
                colRect.sizeDelta = new Vector2(292f, 536f);

                var vlg = colGo.GetComponent<VerticalLayoutGroup>();
                vlg.spacing = 10f;
                vlg.padding = new RectOffset(0, 0, 4, 4);
                vlg.childAlignment = TextAnchor.UpperCenter;
                vlg.childControlWidth = true;
                vlg.childControlHeight = false;
                vlg.childForceExpandWidth = true;
                vlg.childForceExpandHeight = false;

                colContainers[i] = colRect;
            }

            // Reusable CardTemplate (BuyMenuItemCard)
            BuyMenuItemCard templateCard = CreateCardTemplate(frameRect, fontMed, fontBold, idleSprite, hiSprite);

            // Bottom Stat Comparison Strip (4 horizontal bars)
            Image statsDivider = CreateUIImage("StatsDivider", frameRect, null, ColPanelLine, raycast: false);
            statsDivider.rectTransform.anchoredPosition = new Vector2(0f, -264f);
            statsDivider.rectTransform.sizeDelta = new Vector2(1560f, 1.5f);

            TextMeshProUGUI statWeaponName = CreateText("StatWeaponName", frameRect, "AK-47  •  Rifles", fontBold, 18f,
                FontStyles.Bold, 1.5f, TextAlignmentOptions.Left, ColTextWhite, new Vector2(-560f, -298f), new Vector2(440f, 30f));

            CreateStatBar(frameRect, "DamageStat", "DAMAGE", fontMed, fontBold, trackSprite, fillSprite,
                new Vector2(-210f, -310f), out Image dmgFill, out TextMeshProUGUI dmgVal);
            CreateStatBar(frameRect, "AccuracyStat", "ACCURACY", fontMed, fontBold, trackSprite, fillSprite,
                new Vector2(60f, -310f), out Image accFill, out TextMeshProUGUI accVal);
            CreateStatBar(frameRect, "FireRateStat", "FIRE RATE", fontMed, fontBold, trackSprite, fillSprite,
                new Vector2(330f, -310f), out Image rofFill, out TextMeshProUGUI rofVal);
            CreateStatBar(frameRect, "SpeedStat", "BULLET SPEED", fontMed, fontBold, trackSprite, fillSprite,
                new Vector2(600f, -310f), out Image spdFill, out TextMeshProUGUI spdVal);

            // Footer Hotkey Bar (matching Reference Image 2)
            Image footerLine = CreateUIImage("FooterDivider", frameRect, null, ColPanelLine, raycast: false);
            footerLine.rectTransform.anchoredPosition = new Vector2(0f, -364f);
            footerLine.rectTransform.sizeDelta = new Vector2(1560f, 1.5f);

            CreateText("Hotkey_Close", frameRect, "[B / ESC]  Close", fontMed, 18f, FontStyles.Normal, 0.5f,
                TextAlignmentOptions.Left, ColTextWhite, new Vector2(-560f, -402f), new Vector2(340f, 32f));
            CreateText("Hotkey_AutoBuy", frameRect, "[F3]  Auto Buy (AK-47)", fontMed, 18f, FontStyles.Normal, 0.5f,
                TextAlignmentOptions.Center, ColTextWhite, new Vector2(-60f, -402f), new Vector2(360f, 32f));
            CreateText("Hotkey_ReBuy", frameRect, "[F4]  Re-Buy Previous", fontMed, 18f, FontStyles.Normal, 0.5f,
                TextAlignmentOptions.Center, ColTextWhite, new Vector2(360f, -402f), new Vector2(360f, 32f));

            TextMeshProUGUI statusText = CreateText("StatusText", frameRect, "", fontMed, 16f, FontStyles.Normal, 0.5f,
                TextAlignmentOptions.Right, ColMoneyGreen, new Vector2(580f, -350f), new Vector2(400f, 26f));

            // Wire BuyMenuController
            var ctrl = root.GetComponent<BuyMenuController>();
            var so = new SerializedObject(ctrl);
            so.FindProperty("canvasGroup").objectReferenceValue = cg;
            so.FindProperty("moneyText").objectReferenceValue = moneyText;
            so.FindProperty("modeBadgeText").objectReferenceValue = modeBadgeText;
            so.FindProperty("statusText").objectReferenceValue = statusText;

            so.FindProperty("gearColumn").objectReferenceValue = colContainers[0];
            so.FindProperty("pistolsColumn").objectReferenceValue = colContainers[1];
            so.FindProperty("smgsColumn").objectReferenceValue = colContainers[2];
            so.FindProperty("riflesColumn").objectReferenceValue = colContainers[3];
            so.FindProperty("heavyColumn").objectReferenceValue = colContainers[4];
            so.FindProperty("cardTemplate").objectReferenceValue = templateCard;

            so.FindProperty("statWeaponNameText").objectReferenceValue = statWeaponName;
            so.FindProperty("damageBarFill").objectReferenceValue = dmgFill;
            so.FindProperty("damageValueText").objectReferenceValue = dmgVal;
            so.FindProperty("accuracyBarFill").objectReferenceValue = accFill;
            so.FindProperty("accuracyValueText").objectReferenceValue = accVal;
            so.FindProperty("fireRateBarFill").objectReferenceValue = rofFill;
            so.FindProperty("fireRateValueText").objectReferenceValue = rofVal;
            so.FindProperty("bulletSpeedBarFill").objectReferenceValue = spdFill;
            so.FindProperty("bulletSpeedValueText").objectReferenceValue = spdVal;
            so.ApplyModifiedPropertiesWithoutUndo();

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, BuyMenuPrefabPath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[BuildWeaponsAndBuyMenu] Saved BuyMenuPanel prefab at: {BuyMenuPrefabPath}");
            return saved;
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static BuyMenuItemCard CreateCardTemplate(RectTransform parent, TMP_FontAsset fontMed, TMP_FontAsset fontBold,
        Sprite idleSprite, Sprite hiSprite)
    {
        var go = new GameObject("CardTemplate", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(BuyMenuItemCard));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(292f, 84f);

        var bg = go.GetComponent<Image>();
        bg.sprite = idleSprite;
        bg.type = Image.Type.Sliced;
        bg.color = Color.white;

        TextMeshProUGUI priceTxt = CreateText("PriceText", rect, "$2,700", fontMed, 15f, FontStyles.Normal, 0.5f,
            TextAlignmentOptions.Left, ColTextMuted, new Vector2(0f, 22f), new Vector2(260f, 20f));
        TextMeshProUGUI nameTxt = CreateText("NameText", rect, "AK-47", fontBold, 20f, FontStyles.Bold, 0.5f,
            TextAlignmentOptions.Left, ColTextWhite, new Vector2(0f, 0f), new Vector2(260f, 26f));
        TextMeshProUGUI subTxt = CreateText("SubtitleText", rect, "Heavy Punch", fontMed, 13f, FontStyles.Normal, 0f,
            TextAlignmentOptions.Left, ColTextMuted, new Vector2(0f, -23f), new Vector2(260f, 18f));

        var card = go.GetComponent<BuyMenuItemCard>();
        var so = new SerializedObject(card);
        so.FindProperty("backgroundImage").objectReferenceValue = bg;
        so.FindProperty("priceText").objectReferenceValue = priceTxt;
        so.FindProperty("nameText").objectReferenceValue = nameTxt;
        so.FindProperty("subtitleText").objectReferenceValue = subTxt;
        so.FindProperty("idleSprite").objectReferenceValue = idleSprite;
        so.FindProperty("highlightSprite").objectReferenceValue = hiSprite;
        so.ApplyModifiedPropertiesWithoutUndo();

        go.SetActive(false);
        return card;
    }

    private static void CreateStatBar(RectTransform parent, string name, string label,
        TMP_FontAsset fontMed, TMP_FontAsset fontBold, Sprite trackSprite, Sprite fillSprite,
        Vector2 pos, out Image fillImg, out TextMeshProUGUI valTxt)
    {
        var box = new GameObject(name, typeof(RectTransform));
        box.transform.SetParent(parent, false);
        var boxRect = box.GetComponent<RectTransform>();
        boxRect.anchoredPosition = pos;
        boxRect.sizeDelta = new Vector2(240f, 48f);

        CreateText("Label", boxRect, label, fontMed, 13f, FontStyles.Bold, 1.5f,
            TextAlignmentOptions.Left, ColTextMuted, new Vector2(-45f, 12f), new Vector2(140f, 20f));
        valTxt = CreateText("Value", boxRect, "38", fontBold, 14f, FontStyles.Bold, 0.5f,
            TextAlignmentOptions.Right, ColTextWhite, new Vector2(58f, 12f), new Vector2(115f, 20f));

        Image track = CreateUIImage("Track", boxRect, trackSprite, ColStatTrack, raycast: false);
        track.type = Image.Type.Sliced;
        track.rectTransform.anchoredPosition = new Vector2(0f, -10f);
        track.rectTransform.sizeDelta = new Vector2(236f, 12f);

        fillImg = CreateUIImage("Fill", track.rectTransform, fillSprite, ColStatFill, raycast: false);
        fillImg.type = Image.Type.Filled;
        fillImg.fillMethod = Image.FillMethod.Horizontal;
        fillImg.fillOrigin = 0;
        fillImg.fillAmount = 0.5f;
        StretchFull(fillImg.rectTransform);
    }

    // ==================== WIRE INTO TESTPLACE SCENE ====================

    private static void WireTestPlaceWeaponsAndBuyMenu(List<string> weaponPaths, string defaultWeaponPath, string buyMenuPrefabPath)
    {
        Scene scene = EditorSceneManager.OpenScene(TestPlaceScenePath, OpenSceneMode.Single);

        // Reload assets AFTER OpenScene because EditorSettings.m_ForceAssetUnloadAndGCOnSceneLoad
        // unloads unreferenced ScriptableObjects/Prefabs during OpenSceneMode.Single.
        var weapons = new List<WeaponData>(weaponPaths.Count);
        for (int i = 0; i < weaponPaths.Count; i++)
        {
            WeaponData loaded = AssetDatabase.LoadAssetAtPath<WeaponData>(weaponPaths[i]);
            if (loaded != null)
                weapons.Add(loaded);
            else
                Debug.LogError($"[BuildWeaponsAndBuyMenu] Failed to load WeaponData at '{weaponPaths[i]}' after OpenScene.");
        }

        WeaponData defaultWeapon = !string.IsNullOrEmpty(defaultWeaponPath)
            ? AssetDatabase.LoadAssetAtPath<WeaponData>(defaultWeaponPath)
            : (weapons.Count > 0 ? weapons[0] : null);

        GameObject buyMenuPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(buyMenuPrefabPath);
        if (buyMenuPrefab == null)
            Debug.LogError($"[BuildWeaponsAndBuyMenu] Failed to load BuyMenuPanel prefab at '{buyMenuPrefabPath}' after OpenScene.");

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player != null)
        {
            WeaponInventory inv = player.GetComponent<WeaponInventory>();
            if (inv == null)
                inv = player.AddComponent<WeaponInventory>();

            var invSo = new SerializedObject(inv);
            SerializedProperty listProp = invSo.FindProperty("availableWeapons");
            listProp.ClearArray();
            for (int i = 0; i < weapons.Count; i++)
            {
                listProp.InsertArrayElementAtIndex(i);
                listProp.GetArrayElementAtIndex(i).objectReferenceValue = weapons[i];
            }
            invSo.FindProperty("defaultWeapon").objectReferenceValue = defaultWeapon;
            invSo.FindProperty("currentMoney").intValue = 16000;
            invSo.FindProperty("freeTrainingMode").boolValue = true;
            invSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(inv);

            Shooting shooting = player.GetComponentInChildren<Shooting>(true);
            if (shooting != null && defaultWeapon != null)
            {
                // Keep WeaponPivot +Z forward at standard SweetPotato offset (matches Map1.unity)
                shooting.transform.localPosition = new Vector3(0.88f, 0.25f, 0.98f);
                shooting.transform.localRotation = Quaternion.identity;

                var shootSo = new SerializedObject(shooting);
                shootSo.FindProperty("currentWeaponData").objectReferenceValue = defaultWeapon;
                shootSo.ApplyModifiedPropertiesWithoutUndo();

                // Sync Edit Mode weapon child transform & muzzle with defaultWeapon so Scene View matches Play Mode
                for (int i = 0; i < shooting.transform.childCount; i++)
                {
                    Transform child = shooting.transform.GetChild(i);
                    bool isMuzzleOrFlash =
                        (shooting.bulletTransform != null && (child == shooting.bulletTransform || shooting.bulletTransform.IsChildOf(child))) ||
                        (shooting.muzzleFlash != null && (child == shooting.muzzleFlash.transform || shooting.muzzleFlash.transform.IsChildOf(child)));
                    if (!isMuzzleOrFlash)
                    {
                        child.localPosition = defaultWeapon.localPositionOffset;
                        child.localRotation = Quaternion.Euler(defaultWeapon.localRotationOffset);
                        child.localScale = defaultWeapon.localScale;
                        EditorUtility.SetDirty(child);
                    }
                }

                if (shooting.bulletTransform != null)
                {
                    shooting.bulletTransform.localPosition = defaultWeapon.muzzleLocalOffset;
                    shooting.bulletTransform.localRotation = Quaternion.identity;
                    EditorUtility.SetDirty(shooting.bulletTransform);

                    if (shooting.muzzleFlash != null)
                    {
                        if (!shooting.muzzleFlash.transform.IsChildOf(shooting.bulletTransform))
                            shooting.muzzleFlash.transform.SetParent(shooting.bulletTransform, false);
                        shooting.muzzleFlash.transform.localPosition = Vector3.zero;
                        shooting.muzzleFlash.transform.localRotation = Quaternion.identity;
                        EditorUtility.SetDirty(shooting.muzzleFlash.transform);
                    }
                }

                EditorUtility.SetDirty(shooting);
            }

            // Keep any pre-placed Enemy 1 inside range (< 55u) on the arena floor
            EnemyController[] enemies = Object.FindObjectsByType<EnemyController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < enemies.Length; i++)
            {
                EnemyController enemy = enemies[i];
                if (enemy == null) continue;
                float horizDist = Vector2.Distance(
                    new Vector2(enemy.transform.position.x, enemy.transform.position.z),
                    new Vector2(player.transform.position.x, player.transform.position.z));
                if (horizDist > 55f)
                {
                    Vector3 targetPos = new Vector3(0f, 0.5f, -14f);
                    Quaternion targetRot = Quaternion.Euler(0f, 180f, 0f);
                    if (enemy.TryGetComponent<UnityEngine.AI.NavMeshAgent>(out var agent) && agent.isOnNavMesh)
                        agent.Warp(targetPos);
                    enemy.transform.SetPositionAndRotation(targetPos, targetRot);
                    EditorUtility.SetDirty(enemy.gameObject);
                    Debug.Log($"[BuildWeaponsAndBuyMenu] Repositioned out-of-range '{enemy.name}' ({horizDist:F1}u) to {targetPos}.");
                }
            }
        }

        // Instantiate BuyMenuPanel inside TrainingCanvas
        Canvas[] canvases = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        Transform trainingCanvasTf = null;
        for (int i = 0; i < canvases.Length; i++)
        {
            if (canvases[i].name == "TrainingCanvas")
            {
                trainingCanvasTf = canvases[i].transform;
                break;
            }
        }

        if (trainingCanvasTf != null && buyMenuPrefab != null)
        {
            // Remove previous BuyMenuPanel if any
            Transform oldBuy = trainingCanvasTf.Find("BuyMenuPanel");
            if (oldBuy != null) Object.DestroyImmediate(oldBuy.gameObject);

            GameObject buyInst = PrefabUtility.InstantiatePrefab(buyMenuPrefab, trainingCanvasTf) as GameObject;
            if (buyInst != null)
            {
                buyInst.name = "BuyMenuPanel";
                // Keep SettingsMenuPanel above BuyMenuPanel in sibling order
                Transform settingsTf = trainingCanvasTf.Find("SettingsMenuPanel");
                if (settingsTf != null)
                    settingsTf.SetAsLastSibling();
            }

            // Add WeaponNameText inside AmmoPanel and wire to Shooting.weaponNameText
            Transform ammoPanel = trainingCanvasTf.Find("InGameHUD/AmmoPanel");
            if (ammoPanel != null && player != null)
            {
                Transform oldName = ammoPanel.Find("WeaponNameText");
                if (oldName != null) Object.DestroyImmediate(oldName.gameObject);

                TMP_FontAsset fontBold = LoadFont(BoldFontPath);
                TextMeshProUGUI wNameTxt = CreateText("WeaponNameText", ammoPanel as RectTransform,
                    defaultWeapon != null ? defaultWeapon.weaponName.ToUpperInvariant() : "AK-47",
                    fontBold, 14f, FontStyles.Bold, 2f, TextAlignmentOptions.Left,
                    new Color(1f, 1f, 1f, 0.80f), new Vector2(-15f, 20f), new Vector2(150f, 20f));

                Shooting shooting = player.GetComponentInChildren<Shooting>(true);
                if (shooting != null)
                {
                    var shootSo = new SerializedObject(shooting);
                    shootSo.FindProperty("weaponNameText").objectReferenceValue = wNameTxt;
                    shootSo.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            // Update KeybindHintsPanel text so B = Buy Menu and G / X = Spawn/Clear Bot
            Transform hintsPanel = trainingCanvasTf.Find("InGameHUD/KeybindHintsPanel");
            if (hintsPanel != null)
            {
                UpdateHintRow(hintsPanel, "Key_3", "Desc_3", "B", "Buy Menu (Mua súng)");
                UpdateHintRow(hintsPanel, "Key_4", "Desc_4", "G / X", "Đặt Bot / Xóa Bot");
            }
        }

        // Update SettingsMenuPanel SpawnBotButton label if present
        Transform spawnLbl = trainingCanvasTf != null
            ? trainingCanvasTf.Find("SettingsMenuPanel/ModalCard/ControlsTabContent/TrainingSection/SpawnBotButton/Label")
            : null;
        if (spawnLbl != null && spawnLbl.TryGetComponent<TextMeshProUGUI>(out var spawnTmp))
            spawnTmp.text = "Đặt Bot (G)";

        // Ensure SettingsMenuPanel prefab also has updated label
        if (File.Exists(SettingsPrefabPath))
        {
            GameObject settingsRoot = PrefabUtility.LoadPrefabContents(SettingsPrefabPath);
            Transform sLbl = settingsRoot.transform.Find("ModalCard/ControlsTabContent/TrainingSection/SpawnBotButton/Label");
            if (sLbl != null && sLbl.TryGetComponent<TextMeshProUGUI>(out var sTmp))
            {
                sTmp.text = "Đặt Bot (G)";
                PrefabUtility.SaveAsPrefabAsset(settingsRoot, SettingsPrefabPath);
            }
            PrefabUtility.UnloadPrefabContents(settingsRoot);
        }

        ConfigureFreeLookCameraDeoccluder();
        SyncEnemyPrefabPistol(weapons);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[BuildWeaponsAndBuyMenu] Wired WeaponInventory, BuyMenuPanel.prefab, Deoccluder, and HUD in TestPlace.unity.");
    }

    private static void ConfigureFreeLookCameraDeoccluder()
    {
        CinemachineCamera[] vcams = Object.FindObjectsByType<CinemachineCamera>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        int envLayer = LayerMask.NameToLayer("Environment");
        LayerMask collideMask = envLayer >= 0 ? (1 << envLayer) : (~0 & ~(1 << 2) & ~(1 << 5));

        for (int i = 0; i < vcams.Length; i++)
        {
            CinemachineCamera vcam = vcams[i];
            if (vcam == null) continue;

            CinemachineDeoccluder deoccluder = vcam.GetComponent<CinemachineDeoccluder>();
            if (deoccluder == null)
                deoccluder = vcam.gameObject.AddComponent<CinemachineDeoccluder>();

            deoccluder.CollideAgainst = collideMask;
            deoccluder.IgnoreTag = "Player";
            deoccluder.TransparentLayers = 0;
            deoccluder.MinimumDistanceFromTarget = 1.5f;

            var ao = deoccluder.AvoidObstacles;
            ao.Enabled = true;
            ao.DistanceLimit = 0f;
            ao.MinimumOcclusionTime = 0f;
            ao.CameraRadius = 1.25f;
            ao.Strategy = CinemachineDeoccluder.ObstacleAvoidance.ResolutionStrategy.PullCameraForward;
            ao.MaximumEffort = 5;
            ao.SmoothingTime = 0f;
            ao.Damping = 0.2f;
            ao.DampingWhenOccluded = 0f;
            deoccluder.AvoidObstacles = ao;

            EditorUtility.SetDirty(deoccluder);
            Debug.Log($"[BuildWeaponsAndBuyMenu] Configured CinemachineDeoccluder on '{vcam.name}' (DistanceLimit=0, CameraRadius=1.25, LayerMask={collideMask.value}).");
        }

        if (Camera.main != null && Camera.main.nearClipPlane > 0.25f)
        {
            Camera.main.nearClipPlane = 0.25f;
            EditorUtility.SetDirty(Camera.main);
        }
    }

    private static void SyncEnemyPrefabPistol(List<WeaponData> weapons)
    {
        const string enemyPrefabPath = "Assets/Enemy 1.prefab";
        if (!File.Exists(enemyPrefabPath)) return;

        WeaponData pistolData = null;
        for (int i = 0; i < weapons.Count; i++)
        {
            if (weapons[i] != null && weapons[i].weaponId == "fn_five_seven")
            {
                pistolData = weapons[i];
                break;
            }
        }
        if (pistolData == null) return;

        GameObject botRoot = PrefabUtility.LoadPrefabContents(enemyPrefabPath);
        try
        {
            Transform botGun = botRoot.transform.Find("BotFloatingGun");
            if (botGun != null)
            {
                Transform pistol = botGun.Find("FN_Five_Seven");
                if (pistol != null)
                {
                    pistol.localRotation = Quaternion.Euler(pistolData.localRotationOffset);
                    Transform enemyMuzzle = botRoot.transform.Find("EnemyMuzzle");
                    if (enemyMuzzle != null)
                    {
                        Bounds b = ComputeLocalBounds(botGun, pistol);
                        Vector3 tipLocal = ComputeVertexMuzzleTip(botGun, pistol, b);
                        enemyMuzzle.localPosition = botRoot.transform.InverseTransformPoint(botGun.TransformPoint(tipLocal));
                        enemyMuzzle.localRotation = Quaternion.identity;
                    }
                    PrefabUtility.SaveAsPrefabAsset(botRoot, enemyPrefabPath);
                    Debug.Log($"[BuildWeaponsAndBuyMenu] Synced Enemy 1.prefab pistol rotation={pistolData.localRotationOffset}.");
                }
            }
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(botRoot);
        }
    }

    private static void UpdateHintRow(Transform hintsPanel, string keyName, string descName, string keyText, string descText)
    {
        Transform k = hintsPanel.Find(keyName);
        if (k != null && k.TryGetComponent<TextMeshProUGUI>(out var kTmp))
            kTmp.text = keyText;

        Transform d = hintsPanel.Find(descName);
        if (d != null && d.TryGetComponent<TextMeshProUGUI>(out var dTmp))
            dTmp.text = descText;
    }

    // ==================== VERIFICATION AUDIT ====================

    internal static void VerifyFullTrainingGroundInternal()
    {
        Scene scene = EditorSceneManager.OpenScene(TestPlaceScenePath, OpenSceneMode.Single);
        int issues = 0;

        // 1. Missing scripts
        foreach (GameObject r in scene.GetRootGameObjects())
        {
            foreach (Transform t in r.GetComponentsInChildren<Transform>(true))
            {
                int count = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                if (count > 0)
                {
                    Debug.LogError($"[VerifyTG] Missing script(s) ({count}) on {t.name}");
                    issues++;
                }
            }
        }

        // 2. NavMeshSurface baked
        var navSurface = Object.FindFirstObjectByType<NavMeshSurface>(FindObjectsInactive.Include);
        if (navSurface == null || navSurface.navMeshData == null)
        {
            Debug.LogError("[VerifyTG] NavMeshSurface missing or NavMesh not baked!");
            issues++;
        }

        // 3. TrainingManager keybind B conflict check
        var tm = Object.FindFirstObjectByType<TrainingManager>(FindObjectsInactive.Include);
        if (tm == null || tm.spawnBotKey == KeyCode.B)
        {
            Debug.LogError("[VerifyTG] TrainingManager missing or spawnBotKey still conflicts with KeyCode.B!");
            issues++;
        }

        // 4. WeaponInventory & all 6 WeaponData checks
        var inv = Object.FindFirstObjectByType<WeaponInventory>(FindObjectsInactive.Include);
        if (inv == null || inv.availableWeapons == null || inv.availableWeapons.Count < 6)
        {
            Debug.LogError($"[VerifyTG] WeaponInventory missing or weapon count < 6 ({(inv != null && inv.availableWeapons != null ? inv.availableWeapons.Count : 0)}).");
            issues++;
        }
        else
        {
            for (int i = 0; i < inv.availableWeapons.Count; i++)
            {
                WeaponData w = inv.availableWeapons[i];
                if (w == null || w.weaponPrefab == null || w.bulletSpeed < 160f || w.localScale.x < 0.0004f || w.localScale.x > 5.0f)
                {
                    Debug.LogError($"[VerifyTG] Invalid WeaponData at index {i}: {(w != null ? w.name : "null")}");
                    issues++;
                }
                else
                {
                    Debug.Log($"[VerifyTG] Weapon[{i}] {w.weaponName} | scale={w.localScale.x:F4} | bulletSpeed={w.bulletSpeed:F0}");
                }
            }
        }

        // 5. BuyMenuPanel instance & serialized fields
        var buyCtrl = Object.FindFirstObjectByType<BuyMenuController>(FindObjectsInactive.Include);
        if (buyCtrl == null || !PrefabUtility.IsPartOfPrefabInstance(buyCtrl.gameObject))
        {
            Debug.LogError("[VerifyTG] BuyMenuPanel missing or not linked as Prefab instance!");
            issues++;
        }
        else
        {
            var so = new SerializedObject(buyCtrl);
            string[] req = { "canvasGroup", "moneyText", "gearColumn", "pistolsColumn", "smgsColumn", "riflesColumn", "heavyColumn", "cardTemplate" };
            for (int i = 0; i < req.Length; i++)
            {
                if (so.FindProperty(req[i]).objectReferenceValue == null)
                {
                    Debug.LogError($"[VerifyTG] BuyMenuController.{req[i]} is null!");
                    issues++;
                }
            }
        }

        // 6. TrainingGround URP material check
        string[] matGuids = AssetDatabase.FindAssets("t:Material", new[] { "Assets/Art/TrainingGround/Materials" });
        for (int i = 0; i < matGuids.Length; i++)
        {
            string mp = AssetDatabase.GUIDToAssetPath(matGuids[i]);
            Material m = AssetDatabase.LoadAssetAtPath<Material>(mp);
            if (m == null || m.shader == null ||
                (!m.shader.name.StartsWith("Universal Render Pipeline/") && m.shader.name != "Skybox/Procedural"))
            {
                Debug.LogError($"[VerifyTG] Non-URP or broken shader on material: {mp}");
                issues++;
            }
        }

        if (issues == 0)
            Debug.Log("<color=#7CFF9B>[VerifyTG] AUDIT PASSED: Arena, Cutout Canopy, NavMesh, 6 Fast-Ballistic Weapons, and BuyMenuPanel.prefab verified with 0 errors.</color>");
        else
            Debug.LogError($"[VerifyTG] AUDIT FAILED with {issues} issue(s).");
    }

    // ==================== UI HELPERS ====================

    private static void ConfigureBuyMenuSprite(string path, Vector4 border)
    {
        if (!File.Exists(path)) return;
        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp == null) return;

        bool dirty = false;
        if (imp.textureType != TextureImporterType.Sprite) { imp.textureType = TextureImporterType.Sprite; dirty = true; }
        if (imp.spriteImportMode != SpriteImportMode.Single) { imp.spriteImportMode = SpriteImportMode.Single; dirty = true; }
        if (imp.mipmapEnabled) { imp.mipmapEnabled = false; dirty = true; }
        if (!imp.alphaIsTransparency) { imp.alphaIsTransparency = true; dirty = true; }
        if (imp.spriteBorder != border) { imp.spriteBorder = border; dirty = true; }
        if (dirty) imp.SaveAndReimport();
    }

    private static TMP_FontAsset LoadFont(string preferredPath)
    {
        TMP_FontAsset fa = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(preferredPath);
        return fa != null ? fa : AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FallbackFontPath);
    }

    private static Image CreateUIImage(string name, RectTransform parent, Sprite sprite, Color color, bool raycast)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.raycastTarget = raycast;
        return img;
    }

    private static TextMeshProUGUI CreateText(string name, RectTransform parent, string text, TMP_FontAsset font,
        float size, FontStyles style, float spacing, TextAlignmentOptions align, Color color, Vector2 pos, Vector2 sizeDelta)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchoredPosition = pos;
        rect.sizeDelta = sizeDelta;

        var tmp = go.GetComponent<TextMeshProUGUI>();
        tmp.font = font;
        tmp.fontSize = size;
        tmp.fontStyle = style;
        tmp.characterSpacing = spacing;
        tmp.alignment = align;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Truncate;
        tmp.color = color;
        tmp.text = text;
        tmp.raycastTarget = false;
        return tmp;
    }

    private static void StretchFull(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }
}
