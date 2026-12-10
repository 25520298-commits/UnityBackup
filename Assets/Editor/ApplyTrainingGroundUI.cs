using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

/// <summary>
/// Editor utility that configures tactical HUD sprites, builds the reusable
/// SettingsMenuPanel.prefab, redesigns TestPlace.unity's Training Ground HUD,
/// wires GameManager / TrainingManager / Shooting / GetHit / TrainingHUDController,
/// and audits all scene references.
/// </summary>
public static class ApplyTrainingGroundUI
{
    private const string SpritesDir = "Assets/UI/Theme/Sprites";
    private const string FontsDir = "Assets/UI/Theme/Fonts";
    private const string PrefabDir = "Assets/Prefab/UI";
    private const string SettingsPrefabPath = PrefabDir + "/SettingsMenuPanel.prefab";
    private const string TestPlaceScenePath = "Assets/Scenes/TestPlace.unity";

    private const string FallbackFontPath = "Assets/Font/SpaceGrotesk-VariableFont_wght.ttf";
    private const string MediumFontTtfPath = FontsDir + "/Montserrat-Medium.ttf";
    private const string BoldFontTtfPath = FontsDir + "/Montserrat-Bold.ttf";
    private const string MediumFontAssetPath = FontsDir + "/Montserrat-Medium SDF.asset";
    private const string BoldFontAssetPath = FontsDir + "/Montserrat-Bold SDF.asset";

    // Tactical Warm-Glass Palette (synced with LoginUI & MainMenuUI)
    private static readonly Color ColTextPrimary = Color.white;
    private static readonly Color ColTextMuted = new Color(1f, 1f, 1f, 0.72f);
    private static readonly Color ColCoral = new Color(0.965f, 0.580f, 0.463f, 1f);       // #F69476
    private static readonly Color ColCoralSoft = new Color(0.965f, 0.580f, 0.463f, 0.85f);
    private static readonly Color ColHealthGreen = new Color(0.298f, 0.878f, 0.541f, 1f);  // #4CE08A
    private static readonly Color ColBackdropDim = new Color(0.071f, 0.043f, 0.027f, 0.76f);
    private static readonly Color ColButtonIdle = new Color(1f, 1f, 1f, 0.92f);
    private static readonly Color ColButtonHover = new Color(0.985f, 0.74f, 0.64f, 1f);
    private static readonly Color ColButtonPressed = new Color(0.965f, 0.580f, 0.463f, 0.95f);
    private static readonly Color ColButtonDisabled = new Color(1f, 1f, 1f, 0.36f);

    private class HudAssets
    {
        public Sprite panelGlass;
        public Sprite barTrack;
        public Sprite barFill;
        public Sprite sliderKnob;
        public Sprite checkmark;
        public Sprite crosshair;
        public Sprite hitmarker;
        public Sprite ammoIcon;
        public Sprite pillOutline;
        public Sprite pillSolidSoft;
        public TMP_FontAsset fontMedium;
        public TMP_FontAsset fontBold;
    }

    // ==================== MENU ITEMS ====================

    [MenuItem("Tools/UI/Build Settings Prefab & Apply Training Ground UI", priority = 30)]
    public static void BuildAllAndApply()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        HudAssets assets = PrepareAssets();
        GameObject prefab = BuildSettingsMenuPrefabInternal(assets);
        ApplyToTestPlaceInternal(assets, prefab);
        VerifyTrainingGroundInternal();
    }

    [MenuItem("Tools/UI/Build SettingsMenuPanel Prefab Only", priority = 31)]
    public static void BuildSettingsPrefabOnly()
    {
        HudAssets assets = PrepareAssets();
        BuildSettingsMenuPrefabInternal(assets);
    }

    [MenuItem("Tools/UI/Apply Training Ground UI Only", priority = 32)]
    public static void ApplyTrainingGroundOnly()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        HudAssets assets = PrepareAssets();
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(SettingsPrefabPath);
        if (prefab == null)
            prefab = BuildSettingsMenuPrefabInternal(assets);

        ApplyToTestPlaceInternal(assets, prefab);
        VerifyTrainingGroundInternal();
    }

    [MenuItem("Tools/UI/Verify Training Ground References", priority = 45)]
    public static void VerifyTrainingGround()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        VerifyTrainingGroundInternal();
    }

    internal static void BuildAllAndApplyWithoutPrompt()
    {
        HudAssets assets = PrepareAssets();
        GameObject prefab = BuildSettingsMenuPrefabInternal(assets);
        ApplyToTestPlaceInternal(assets, prefab);
        VerifyTrainingGroundInternal();
    }

    internal static GameObject EnsureSettingsMenuPrefabUpToDate()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(SettingsPrefabPath);
        bool needsRebuild = prefab == null;

        if (!needsRebuild)
        {
            SettingsMenuController ctrl = prefab.GetComponent<SettingsMenuController>();
            if (ctrl == null)
            {
                needsRebuild = true;
            }
            else
            {
                var so = new SerializedObject(ctrl);
                SerializedProperty kbTabProp = so.FindProperty("keybindsTabButton");
                SerializedProperty kbContainerProp = so.FindProperty("keybindRowsContainer");
                if (kbTabProp == null || kbTabProp.objectReferenceValue == null ||
                    kbContainerProp == null || kbContainerProp.objectReferenceValue == null)
                {
                    needsRebuild = true;
                }
            }
        }

        if (needsRebuild)
        {
            HudAssets assets = PrepareAssets();
            prefab = BuildSettingsMenuPrefabInternal(assets);
        }

        return prefab;
    }

    // ==================== ASSET PREPARATION ====================

    private static HudAssets PrepareAssets()
    {
        Directory.CreateDirectory(PrefabDir);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        ConfigureSprite(SpritesDir + "/HUD_PanelGlass.png", new Vector4(28, 28, 28, 28));
        ConfigureSprite(SpritesDir + "/HUD_BarTrack.png", new Vector4(24, 24, 24, 24));
        ConfigureSprite(SpritesDir + "/HUD_BarFill.png", new Vector4(24, 24, 24, 24));
        ConfigureSprite(SpritesDir + "/HUD_SliderKnob.png", Vector4.zero);
        ConfigureSprite(SpritesDir + "/HUD_Checkmark.png", Vector4.zero);
        ConfigureSprite(SpritesDir + "/HUD_Crosshair.png", Vector4.zero);
        ConfigureSprite(SpritesDir + "/HUD_Hitmarker.png", Vector4.zero);
        ConfigureSprite(SpritesDir + "/HUD_AmmoIcon.png", Vector4.zero);
        ConfigureSprite(SpritesDir + "/Pill_OutlineButton.png", new Vector4(64, 64, 64, 64));
        ConfigureSprite(SpritesDir + "/Pill_SolidSoft.png", new Vector4(64, 64, 64, 64));

        var assets = new HudAssets
        {
            panelGlass = LoadSprite(SpritesDir + "/HUD_PanelGlass.png"),
            barTrack = LoadSprite(SpritesDir + "/HUD_BarTrack.png"),
            barFill = LoadSprite(SpritesDir + "/HUD_BarFill.png"),
            sliderKnob = LoadSprite(SpritesDir + "/HUD_SliderKnob.png"),
            checkmark = LoadSprite(SpritesDir + "/HUD_Checkmark.png"),
            crosshair = LoadSprite(SpritesDir + "/HUD_Crosshair.png"),
            hitmarker = LoadSprite(SpritesDir + "/HUD_Hitmarker.png"),
            ammoIcon = LoadSprite(SpritesDir + "/HUD_AmmoIcon.png"),
            pillOutline = LoadSprite(SpritesDir + "/Pill_OutlineButton.png"),
            pillSolidSoft = LoadSprite(SpritesDir + "/Pill_SolidSoft.png"),
            fontMedium = EnsureDynamicFont(MediumFontTtfPath, FallbackFontPath, MediumFontAssetPath),
            fontBold = EnsureDynamicFont(BoldFontTtfPath, FallbackFontPath, BoldFontAssetPath)
        };

        AssetDatabase.SaveAssets();
        return assets;
    }

    private static void ConfigureSprite(string assetPath, Vector4 border)
    {
        if (!File.Exists(assetPath)) return;
        var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (imp == null) return;

        bool dirty = false;
        if (imp.textureType != TextureImporterType.Sprite) { imp.textureType = TextureImporterType.Sprite; dirty = true; }
        if (imp.spriteImportMode != SpriteImportMode.Single) { imp.spriteImportMode = SpriteImportMode.Single; dirty = true; }
        if (!Mathf.Approximately(imp.spritePixelsPerUnit, 100f)) { imp.spritePixelsPerUnit = 100f; dirty = true; }
        if (imp.mipmapEnabled) { imp.mipmapEnabled = false; dirty = true; }
        if (!imp.alphaIsTransparency) { imp.alphaIsTransparency = true; dirty = true; }
        if (imp.filterMode != FilterMode.Bilinear) { imp.filterMode = FilterMode.Bilinear; dirty = true; }
        if (imp.textureCompression != TextureImporterCompression.Uncompressed) { imp.textureCompression = TextureImporterCompression.Uncompressed; dirty = true; }
        if (imp.spriteBorder != border) { imp.spriteBorder = border; dirty = true; }
        if (dirty) imp.SaveAndReimport();
    }

    private static Sprite LoadSprite(string path)
    {
        var sp = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        if (sp == null) Debug.LogWarning($"[ApplyTrainingGroundUI] Missing sprite: {path}");
        return sp;
    }

    private static TMP_FontAsset EnsureDynamicFont(string ttfPath, string fallbackPath, string outputPath)
    {
        var existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(outputPath);
        if (existing != null && existing.material != null && existing.atlasTexture != null)
            return existing;

        string chosen = File.Exists(ttfPath) ? ttfPath : fallbackPath;
        Font source = AssetDatabase.LoadAssetAtPath<Font>(chosen);
        if (source == null) return null;

        if (existing != null) AssetDatabase.DeleteAsset(outputPath);

        string dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        TMP_FontAsset fa = TMP_FontAsset.CreateFontAsset(
            source, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
        if (fa == null) return null;

        fa.name = Path.GetFileNameWithoutExtension(outputPath);
        AssetDatabase.CreateAsset(fa, outputPath);

        if (fa.atlasTextures != null)
        {
            for (int i = 0; i < fa.atlasTextures.Length; i++)
            {
                Texture2D atlas = fa.atlasTextures[i];
                if (atlas == null) continue;
                atlas.name = $"{fa.name} Atlas {i}";
                if (!AssetDatabase.Contains(atlas))
                    AssetDatabase.AddObjectToAsset(atlas, fa);
            }
        }
        if (fa.material != null)
        {
            fa.material.name = $"{fa.name} Material";
            if (!AssetDatabase.Contains(fa.material))
                AssetDatabase.AddObjectToAsset(fa.material, fa);
        }

        EditorUtility.SetDirty(fa);
        AssetDatabase.SaveAssets();
        return fa;
    }

    // ==================== SETTINGS MENU PREFAB BUILDER ====================

    private static GameObject BuildSettingsMenuPrefabInternal(HudAssets assets)
    {
        var root = new GameObject("SettingsMenuPanel", typeof(RectTransform), typeof(CanvasGroup), typeof(SettingsMenuController));
        try
        {
            var rootRect = root.GetComponent<RectTransform>();
            StretchFull(rootRect);

            var cg = root.GetComponent<CanvasGroup>();
            cg.alpha = 0f;
            cg.interactable = false;
            cg.blocksRaycasts = false;

            // Dim Backdrop
            var backdrop = CreateUIImage("Backdrop", rootRect, null, ColBackdropDim, raycast: true);
            StretchFull(backdrop.rectTransform);

            // Centered Modal Card (920x660)
            var modal = CreateUIImage("ModalCard", rootRect, assets.panelGlass, Color.white, raycast: true);
            modal.type = Image.Type.Sliced;
            modal.pixelsPerUnitMultiplier = 1.2f;
            var modalRect = modal.rectTransform;
            modalRect.anchorMin = new Vector2(0.5f, 0.5f);
            modalRect.anchorMax = new Vector2(0.5f, 0.5f);
            modalRect.pivot = new Vector2(0.5f, 0.5f);
            modalRect.anchoredPosition = Vector2.zero;
            modalRect.sizeDelta = new Vector2(920f, 660f);

            // Top coral accent line
            var accent = CreateUIImage("TopAccent", modalRect, null, ColCoralSoft, raycast: false);
            accent.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            accent.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            accent.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            accent.rectTransform.anchoredPosition = new Vector2(0f, -24f);
            accent.rectTransform.sizeDelta = new Vector2(72f, 3f);

            // Header Title
            CreateText("HeaderTitle", modalRect, "SETTINGS", assets.fontBold, 28f, FontStyles.Bold,
                8f, TextAlignmentOptions.Center, ColTextPrimary, new Vector2(0f, 272f), new Vector2(500f, 44f));

            // Tab Bar (4 tabs: CONTROLS | KEYBINDS | AUDIO | VIDEO)
            Button controlsTabBtn = CreateTabButton(modalRect, "ControlsTabButton", "CONTROLS", assets, new Vector2(-288f, 214f), 178f);
            Button keybindsTabBtn = CreateTabButton(modalRect, "KeybindsTabButton", "KEYBINDS", assets, new Vector2(-96f, 214f), 178f);
            Button audioTabBtn = CreateTabButton(modalRect, "AudioTabButton", "AUDIO", assets, new Vector2(96f, 214f), 178f);
            Button videoTabBtn = CreateTabButton(modalRect, "VideoTabButton", "VIDEO", assets, new Vector2(288f, 214f), 178f);

            // Content Area (4 Tab Panels)
            RectTransform controlsTab = CreateTabContent(modalRect, "ControlsTabContent", active: true);
            RectTransform keybindsTab = CreateTabContent(modalRect, "KeybindsTabContent", active: false);
            RectTransform audioTab = CreateTabContent(modalRect, "AudioTabContent", active: false);
            RectTransform videoTab = CreateTabContent(modalRect, "VideoTabContent", active: false);

            // --- Controls Tab ---
            Slider sensitivitySlider = CreateLabeledSlider(controlsTab, "SensitivityRow", "Độ nhạy chuột (Sensitivity)",
                0.1f, 5.0f, 1.0f, "1.00", assets, yOffset: 130f, out TextMeshProUGUI sensitivityValueText);
            Toggle invertYToggle = CreateLabeledToggle(controlsTab, "InvertYRow", "Đảo ngược trục Y (Invert Y)",
                true, assets, yOffset: 62f);

            // Training Section inside Controls Tab
            var trainingSection = new GameObject("TrainingSection", typeof(RectTransform));
            trainingSection.transform.SetParent(controlsTab, false);
            var tsRect = trainingSection.GetComponent<RectTransform>();
            tsRect.anchorMin = new Vector2(0.5f, 0.5f);
            tsRect.anchorMax = new Vector2(0.5f, 0.5f);
            tsRect.pivot = new Vector2(0.5f, 0.5f);
            tsRect.anchoredPosition = new Vector2(0f, -88f);
            tsRect.sizeDelta = new Vector2(820f, 215f);

            var divider = CreateUIImage("Divider", tsRect, null, new Color(1f, 1f, 1f, 0.14f), raycast: false);
            divider.rectTransform.anchoredPosition = new Vector2(0f, 96f);
            divider.rectTransform.sizeDelta = new Vector2(800f, 1.5f);

            CreateText("TrainingHeader", tsRect, "TRAINING GROUND", assets.fontBold, 15f, FontStyles.Bold,
                4f, TextAlignmentOptions.Left, ColCoral, new Vector2(-190f, 70f), new Vector2(420f, 28f));

            Toggle moveBotsToggle = CreateLabeledToggle(tsRect, "MoveBotsToggle", "Cho phép Bot di chuyển",
                true, assets, yOffset: 24f);
            Toggle shootBotsToggle = CreateLabeledToggle(tsRect, "ShootBotsToggle", "Cho phép Bot bắn",
                true, assets, yOffset: -30f);

            Button spawnBotBtn = CreateStyledButton(tsRect, "SpawnBotButton", "Đặt Bot (G)", assets.pillOutline,
                250f, 52f, assets, new Vector2(-145f, -86f), ColButtonIdle, ColButtonHover, ColButtonPressed);
            Button clearBotsBtn = CreateStyledButton(tsRect, "ClearBotsButton", "Xóa Bot (X)", assets.pillSolidSoft,
                250f, 52f, assets, new Vector2(145f, -86f), new Color(1f, 1f, 1f, 0.85f), new Color(0.91f, 0.42f, 0.42f, 1f), ColButtonPressed);

            // --- Keybinds Tab ---
            var kbScrollGo = new GameObject("KeybindsScroll", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(ScrollRect));
            kbScrollGo.transform.SetParent(keybindsTab, false);
            var kbScrollRectTf = kbScrollGo.GetComponent<RectTransform>();
            kbScrollRectTf.anchoredPosition = new Vector2(0f, 28f);
            kbScrollRectTf.sizeDelta = new Vector2(800f, 294f);
            var kbScrollBg = kbScrollGo.GetComponent<Image>();
            kbScrollBg.color = new Color(0.05f, 0.03f, 0.02f, 0.30f);

            var kbVpGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            kbVpGo.transform.SetParent(kbScrollRectTf, false);
            var kbVpRect = kbVpGo.GetComponent<RectTransform>();
            StretchFull(kbVpRect, 6f, 6f);

            var kbContentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            kbContentGo.transform.SetParent(kbVpRect, false);
            var kbContentRect = kbContentGo.GetComponent<RectTransform>();
            kbContentRect.anchorMin = new Vector2(0f, 1f);
            kbContentRect.anchorMax = new Vector2(1f, 1f);
            kbContentRect.pivot = new Vector2(0.5f, 1f);
            kbContentRect.anchoredPosition = Vector2.zero;
            kbContentRect.sizeDelta = new Vector2(0f, 0f);

            var kbVlg = kbContentGo.GetComponent<VerticalLayoutGroup>();
            kbVlg.spacing = 6f;
            kbVlg.padding = new RectOffset(4, 4, 4, 4);
            kbVlg.childAlignment = TextAnchor.UpperCenter;
            kbVlg.childControlWidth = true;
            kbVlg.childControlHeight = false;
            kbVlg.childForceExpandWidth = true;
            kbVlg.childForceExpandHeight = false;

            var kbCsf = kbContentGo.GetComponent<ContentSizeFitter>();
            kbCsf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            kbCsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var kbScroll = kbScrollGo.GetComponent<ScrollRect>();
            kbScroll.content = kbContentRect;
            kbScroll.viewport = kbVpRect;
            kbScroll.horizontal = false;
            kbScroll.vertical = true;
            kbScroll.movementType = ScrollRect.MovementType.Clamped;
            kbScroll.scrollSensitivity = 26f;

            TextMeshProUGUI keybindFeedbackText = CreateText("KeybindFeedbackText", keybindsTab,
                "Nhấn vào ô phím bất kỳ để đổi • Nhấn ESC để hủy", assets.fontMedium,
                15f, FontStyles.Normal, 0f, TextAlignmentOptions.Left, ColCoral,
                new Vector2(-120f, -150f), new Vector2(540f, 34f));

            Button resetKeybindsBtn = CreateStyledButton(keybindsTab, "ResetKeybindsButton", "Đặt lại phím", assets.pillSolidSoft,
                215f, 44f, assets, new Vector2(285f, -150f), new Color(1f, 1f, 1f, 0.86f), ColButtonHover, ColButtonPressed, 16f);

            // --- Audio Tab ---
            Slider masterSlider = CreateLabeledSlider(audioTab, "MasterVolumeRow", "Âm lượng tổng (Master)",
                0f, 1f, 1f, "100%", assets, yOffset: 110f, out TextMeshProUGUI masterValueText);
            Slider sfxSlider = CreateLabeledSlider(audioTab, "SfxVolumeRow", "Hiệu ứng (SFX)",
                0f, 1f, 1f, "100%", assets, yOffset: 25f, out TextMeshProUGUI sfxValueText);
            Slider bgmSlider = CreateLabeledSlider(audioTab, "BgmVolumeRow", "Nhạc nền (BGM)",
                0f, 1f, 0.8f, "80%", assets, yOffset: -60f, out TextMeshProUGUI bgmValueText);

            // --- Video Tab ---
            TMP_Dropdown resolutionDropdown = CreateLabeledDropdown(videoTab, "ResolutionRow", "Độ phân giải (Resolution)",
                assets, yOffset: 110f);
            TMP_Dropdown displayModeDropdown = CreateLabeledDropdown(videoTab, "DisplayModeRow", "Chế độ hiển thị (Display Mode)",
                assets, yOffset: 30f);
            Button applyVideoBtn = CreateStyledButton(videoTab, "ApplyVideoButton", "Áp dụng (Apply)", assets.pillOutline,
                260f, 56f, assets, new Vector2(0f, -68f), ColButtonIdle, ColButtonHover, ColButtonPressed);
            TextMeshProUGUI videoFeedbackText = CreateText("VideoFeedbackText", videoTab, "", assets.fontMedium,
                18f, FontStyles.Normal, 0f, TextAlignmentOptions.Center, ColCoral, new Vector2(0f, -124f), new Vector2(740f, 34f));

            // Ensure Video dropdown overlays sit above Apply button when expanded
            displayModeDropdown.transform.SetAsLastSibling();
            resolutionDropdown.transform.SetAsLastSibling();

            // Footer Action Bar
            Button resumeBtn = CreateStyledButton(modalRect, "ResumeButton", "Tiếp tục", assets.pillOutline,
                235f, 56f, assets, new Vector2(-275f, -274f), ColButtonIdle, ColButtonHover, ColButtonPressed);
            Button resetBtn = CreateStyledButton(modalRect, "ResetDefaultsButton", "Mặc định", assets.pillSolidSoft,
                235f, 56f, assets, new Vector2(0f, -274f), new Color(1f, 1f, 1f, 0.86f), ColButtonHover, ColButtonPressed);
            Button mainMenuBtn = CreateStyledButton(modalRect, "MainMenuButton", "Về Menu chính", assets.pillSolidSoft,
                235f, 56f, assets, new Vector2(275f, -274f), new Color(1f, 1f, 1f, 0.86f), new Color(0.91f, 0.42f, 0.42f, 1f), ColButtonPressed);

            // Wire SettingsMenuController SerializedObject
            var ctrl = root.GetComponent<SettingsMenuController>();
            var so = new SerializedObject(ctrl);
            so.FindProperty("controlsTabButton").objectReferenceValue = controlsTabBtn;
            so.FindProperty("keybindsTabButton").objectReferenceValue = keybindsTabBtn;
            so.FindProperty("audioTabButton").objectReferenceValue = audioTabBtn;
            so.FindProperty("videoTabButton").objectReferenceValue = videoTabBtn;
            so.FindProperty("controlsTabContent").objectReferenceValue = controlsTab.gameObject;
            so.FindProperty("keybindsTabContent").objectReferenceValue = keybindsTab.gameObject;
            so.FindProperty("audioTabContent").objectReferenceValue = audioTab.gameObject;
            so.FindProperty("videoTabContent").objectReferenceValue = videoTab.gameObject;

            so.FindProperty("keybindRowsContainer").objectReferenceValue = kbContentRect;
            so.FindProperty("keybindFeedbackText").objectReferenceValue = keybindFeedbackText;
            so.FindProperty("resetKeybindsButton").objectReferenceValue = resetKeybindsBtn;
            so.FindProperty("keybindFontAsset").objectReferenceValue = assets.fontMedium;

            so.FindProperty("sensitivitySlider").objectReferenceValue = sensitivitySlider;
            so.FindProperty("sensitivityValueText").objectReferenceValue = sensitivityValueText;
            so.FindProperty("invertYToggle").objectReferenceValue = invertYToggle;

            so.FindProperty("trainingSectionRoot").objectReferenceValue = trainingSection;
            so.FindProperty("moveBotsToggle").objectReferenceValue = moveBotsToggle;
            so.FindProperty("shootBotsToggle").objectReferenceValue = shootBotsToggle;
            so.FindProperty("spawnBotButton").objectReferenceValue = spawnBotBtn;
            so.FindProperty("clearBotsButton").objectReferenceValue = clearBotsBtn;

            so.FindProperty("masterSlider").objectReferenceValue = masterSlider;
            so.FindProperty("masterValueText").objectReferenceValue = masterValueText;
            so.FindProperty("sfxSlider").objectReferenceValue = sfxSlider;
            so.FindProperty("sfxValueText").objectReferenceValue = sfxValueText;
            so.FindProperty("bgmSlider").objectReferenceValue = bgmSlider;
            so.FindProperty("bgmValueText").objectReferenceValue = bgmValueText;

            so.FindProperty("resolutionDropdown").objectReferenceValue = resolutionDropdown;
            so.FindProperty("displayModeDropdown").objectReferenceValue = displayModeDropdown;
            so.FindProperty("applyVideoButton").objectReferenceValue = applyVideoBtn;
            so.FindProperty("videoFeedbackText").objectReferenceValue = videoFeedbackText;

            so.FindProperty("resumeButton").objectReferenceValue = resumeBtn;
            so.FindProperty("resetDefaultsButton").objectReferenceValue = resetBtn;
            so.FindProperty("mainMenuButton").objectReferenceValue = mainMenuBtn;
            so.ApplyModifiedPropertiesWithoutUndo();

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, SettingsPrefabPath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[ApplyTrainingGroundUI] Saved reusable SettingsMenuPanel prefab at: {SettingsPrefabPath}");
            return saved;
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    // ==================== TRAINING GROUND SCENE BUILDER ====================

    private static void ApplyToTestPlaceInternal(HudAssets assets, GameObject settingsPrefab)
    {
        Scene scene = EditorSceneManager.OpenScene(TestPlaceScenePath, OpenSceneMode.Single);

        // Remove legacy HUD/Menu objects & any previous TrainingCanvas
        string[] legacyNames = { "UIGameManage", "TestPlacePanel", "TrainingCanvas" };
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            for (int i = 0; i < legacyNames.Length; i++)
            {
                if (root.name == legacyNames[i])
                {
                    Object.DestroyImmediate(root);
                    break;
                }
            }
        }

        // Create single responsive TrainingCanvas (1920x1080, Match 0.5)
        var canvasGo = new GameObject("TrainingCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        var canvasRect = canvasGo.GetComponent<RectTransform>();

        // 1. InGameHUD
        var hudGo = new GameObject("InGameHUD", typeof(RectTransform), typeof(TrainingHUDController));
        hudGo.transform.SetParent(canvasRect, false);
        var hudRect = hudGo.GetComponent<RectTransform>();
        StretchFull(hudRect);

        // Crosshair (centered, wired to Shooting.crosshairUI)
        var crosshairImg = CreateUIImage("Crosshair", hudRect, assets.crosshair, Color.white, raycast: false);
        crosshairImg.rectTransform.anchoredPosition = Vector2.zero;
        crosshairImg.rectTransform.sizeDelta = new Vector2(40f, 40f);

        // Hitmarker (centered, CanvasGroup alpha=0)
        var hitmarkerImg = CreateUIImage("Hitmarker", hudRect, assets.hitmarker, Color.white, raycast: false);
        hitmarkerImg.rectTransform.anchoredPosition = Vector2.zero;
        hitmarkerImg.rectTransform.sizeDelta = new Vector2(44f, 44f);
        var hitmarkerCg = hitmarkerImg.gameObject.AddComponent<CanvasGroup>();
        hitmarkerCg.alpha = 0f;
        hitmarkerCg.interactable = false;
        hitmarkerCg.blocksRaycasts = false;

        // Bottom-Left: HealthPanel
        HealthBar healthBar = CreateHealthPanel(hudRect, assets);

        // Bottom-Right: AmmoPanel
        CreateAmmoPanel(hudRect, assets, out CanvasGroup ammoCg, out Image ammoIconImg, out TextMeshProUGUI ammoTxt);

        // Top-Right: TrainingStatsPanel
        CreateStatsPanel(hudRect, assets, out TextMeshProUGUI timerTxt, out TextMeshProUGUI killsTxt,
            out TextMeshProUGUI shotsHitsTxt, out TextMeshProUGUI accTxt, out Button resetStatsBtn);

        // Top-Left: KeybindHintsPanel
        GameObject hintsPanel = CreateHintsPanel(hudRect, assets);

        // Top-Center: PlacingModeBanner
        GameObject placingBanner = CreatePlacingBanner(hudRect, assets);

        // Wire TrainingHUDController
        var hudCtrl = hudGo.GetComponent<TrainingHUDController>();
        var hudSo = new SerializedObject(hudCtrl);
        hudSo.FindProperty("hitmarkerGroup").objectReferenceValue = hitmarkerCg;
        hudSo.FindProperty("hitmarkerImage").objectReferenceValue = hitmarkerImg;
        hudSo.FindProperty("timerText").objectReferenceValue = timerTxt;
        hudSo.FindProperty("killsText").objectReferenceValue = killsTxt;
        hudSo.FindProperty("shotsHitsText").objectReferenceValue = shotsHitsTxt;
        hudSo.FindProperty("accuracyText").objectReferenceValue = accTxt;
        hudSo.FindProperty("resetStatsButton").objectReferenceValue = resetStatsBtn;
        hudSo.FindProperty("hintsPanelRoot").objectReferenceValue = hintsPanel;
        hudSo.FindProperty("placingModeBanner").objectReferenceValue = placingBanner;
        hudSo.ApplyModifiedPropertiesWithoutUndo();

        // 2. Instantiate SettingsMenuPanel.prefab
        GameObject settingsInstance = PrefabUtility.InstantiatePrefab(settingsPrefab, canvasRect) as GameObject;
        if (settingsInstance == null)
        {
            Debug.LogError("[ApplyTrainingGroundUI] Failed to instantiate SettingsMenuPanel.prefab!");
            return;
        }
        settingsInstance.name = "SettingsMenuPanel";

        // 3. Wire GameManager, TrainingManager, Shooting, GetHit
        WireSceneManagers(settingsInstance, crosshairImg.rectTransform, ammoTxt, ammoIconImg, ammoCg, healthBar);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[ApplyTrainingGroundUI] Redesigned Training Ground HUD and wired all references in TestPlace.unity.");
    }

    private static void WireSceneManagers(
        GameObject settingsPanel,
        RectTransform crosshairRect,
        TextMeshProUGUI ammoText,
        Image ammoIcon,
        CanvasGroup ammoCg,
        HealthBar healthBar)
    {
        var ctrl = settingsPanel.GetComponent<SettingsMenuController>();
        var ctrlSo = new SerializedObject(ctrl);
        Slider sensSlider = ctrlSo.FindProperty("sensitivitySlider").objectReferenceValue as Slider;
        TextMeshProUGUI sensValTxt = ctrlSo.FindProperty("sensitivityValueText").objectReferenceValue as TextMeshProUGUI;
        Toggle moveToggle = ctrlSo.FindProperty("moveBotsToggle").objectReferenceValue as Toggle;
        Toggle shootToggle = ctrlSo.FindProperty("shootBotsToggle").objectReferenceValue as Toggle;
        Button spawnBtn = ctrlSo.FindProperty("spawnBotButton").objectReferenceValue as Button;
        Button clearBtn = ctrlSo.FindProperty("clearBotsButton").objectReferenceValue as Button;
        Button resumeBtn = ctrlSo.FindProperty("resumeButton").objectReferenceValue as Button;
        Button mainMenuBtn = ctrlSo.FindProperty("mainMenuButton").objectReferenceValue as Button;

        var gm = Object.FindFirstObjectByType<GameManager>(FindObjectsInactive.Include);
        if (gm != null)
        {
            var so = new SerializedObject(gm);
            so.FindProperty("trainingMenuPanel").objectReferenceValue = settingsPanel;
            so.FindProperty("sensitivitySlider").objectReferenceValue = sensSlider;
            so.FindProperty("sensitivityValueText").objectReferenceValue = sensValTxt;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(gm);
        }

        var tm = Object.FindFirstObjectByType<TrainingManager>(FindObjectsInactive.Include);
        if (tm != null)
        {
            var so = new SerializedObject(tm);
            so.FindProperty("trainingMenuPanel").objectReferenceValue = settingsPanel;
            so.FindProperty("moveToggle").objectReferenceValue = moveToggle;
            so.FindProperty("shootToggle").objectReferenceValue = shootToggle;
            so.FindProperty("spawnButton").objectReferenceValue = spawnBtn;
            so.FindProperty("clearBotsButton").objectReferenceValue = clearBtn;
            so.FindProperty("closeButton").objectReferenceValue = resumeBtn;
            so.FindProperty("exitButton").objectReferenceValue = mainMenuBtn;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(tm);
        }

        var shooting = Object.FindFirstObjectByType<Shooting>(FindObjectsInactive.Include);
        if (shooting != null)
        {
            var so = new SerializedObject(shooting);
            so.FindProperty("crosshairUI").objectReferenceValue = crosshairRect;
            so.FindProperty("ammoText").objectReferenceValue = ammoText;
            so.FindProperty("ammoIcon").objectReferenceValue = ammoIcon;
            so.FindProperty("ammoCanvasGroup").objectReferenceValue = ammoCg;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(shooting);
        }

        var getHit = Object.FindFirstObjectByType<GetHit>(FindObjectsInactive.Include);
        if (getHit != null)
        {
            var so = new SerializedObject(getHit);
            so.FindProperty("healthBar").objectReferenceValue = healthBar;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(getHit);
        }
    }

    // ==================== HUD PANEL FACTORIES ====================

    private static HealthBar CreateHealthPanel(RectTransform parent, HudAssets assets)
    {
        var panel = CreateAnchoredGlassCard("HealthPanel", parent, assets.panelGlass,
            new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(204f, 72f), new Vector2(360f, 96f));

        CreateText("HPLabel", panel, "HP", assets.fontBold, 16f, FontStyles.Bold,
            3f, TextAlignmentOptions.Left, ColCoral, new Vector2(-115f, 18f), new Vector2(80f, 24f));

        TextMeshProUGUI valTxt = CreateText("HealthValueText", panel, "100 / 100", assets.fontBold, 22f, FontStyles.Bold,
            1f, TextAlignmentOptions.Right, ColTextPrimary, new Vector2(60f, 18f), new Vector2(190f, 28f));

        // Health Slider
        var sliderGo = new GameObject("HealthSlider", typeof(RectTransform), typeof(Slider), typeof(HealthBar));
        sliderGo.transform.SetParent(panel, false);
        var sliderRect = sliderGo.GetComponent<RectTransform>();
        sliderRect.anchorMin = new Vector2(0.5f, 0.5f);
        sliderRect.anchorMax = new Vector2(0.5f, 0.5f);
        sliderRect.pivot = new Vector2(0.5f, 0.5f);
        sliderRect.anchoredPosition = new Vector2(0f, -18f);
        sliderRect.sizeDelta = new Vector2(312f, 22f);

        var track = CreateUIImage("Track", sliderRect, assets.barTrack, Color.white, raycast: false);
        track.type = Image.Type.Sliced;
        track.pixelsPerUnitMultiplier = 48f / 22f;
        StretchFull(track.rectTransform);

        var fillArea = new GameObject("Fill Area", typeof(RectTransform));
        fillArea.transform.SetParent(sliderRect, false);
        var fillAreaRect = fillArea.GetComponent<RectTransform>();
        StretchFull(fillAreaRect, 3f, 3f);

        var fill = CreateUIImage("Fill", fillAreaRect, assets.barFill, ColHealthGreen, raycast: false);
        fill.type = Image.Type.Sliced;
        fill.pixelsPerUnitMultiplier = 48f / 16f;
        StretchFull(fill.rectTransform);

        var slider = sliderGo.GetComponent<Slider>();
        slider.interactable = false;
        slider.transition = Selectable.Transition.None;
        slider.fillRect = fill.rectTransform;
        slider.minValue = 0f;
        slider.maxValue = 100f;
        slider.value = 100f;

        var hb = sliderGo.GetComponent<HealthBar>();
        var hbSo = new SerializedObject(hb);
        hbSo.FindProperty("slider").objectReferenceValue = slider;
        hbSo.FindProperty("healthText").objectReferenceValue = valTxt;
        hbSo.ApplyModifiedPropertiesWithoutUndo();

        return hb;
    }

    private static void CreateAmmoPanel(RectTransform parent, HudAssets assets,
        out CanvasGroup ammoCg, out Image ammoIcon, out TextMeshProUGUI ammoText)
    {
        var panel = CreateAnchoredGlassCard("AmmoPanel", parent, assets.panelGlass,
            new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-174f, 72f), new Vector2(300f, 96f));
        ammoCg = panel.gameObject.AddComponent<CanvasGroup>();
        ammoCg.alpha = 1f;

        ammoIcon = CreateUIImage("AmmoIcon", panel, assets.ammoIcon, new Color(1f, 1f, 1f, 0.88f), raycast: false);
        ammoIcon.preserveAspect = true;
        ammoIcon.rectTransform.anchoredPosition = new Vector2(-98f, 0f);
        ammoIcon.rectTransform.sizeDelta = new Vector2(44f, 44f);

        CreateText("AmmoLabel", panel, "AMMO", assets.fontBold, 13f, FontStyles.Bold,
            3f, TextAlignmentOptions.Right, ColCoral, new Vector2(45f, 20f), new Vector2(150f, 20f));

        ammoText = CreateText("AmmoText", panel, "30 / 100", assets.fontBold, 32f, FontStyles.Bold,
            1f, TextAlignmentOptions.Right, ColTextPrimary, new Vector2(38f, -10f), new Vector2(180f, 42f));
    }

    private static void CreateStatsPanel(RectTransform parent, HudAssets assets,
        out TextMeshProUGUI timerText, out TextMeshProUGUI killsText,
        out TextMeshProUGUI shotsHitsText, out TextMeshProUGUI accuracyText,
        out Button resetBtn)
    {
        var panel = CreateAnchoredGlassCard("TrainingStatsPanel", parent, assets.panelGlass,
            new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-189f, -132f), new Vector2(330f, 215f));

        CreateText("StatsHeader", panel, "TRAINING STATS", assets.fontBold, 14f, FontStyles.Bold,
            4f, TextAlignmentOptions.Left, ColCoral, new Vector2(-10f, 80f), new Vector2(270f, 24f));

        timerText = CreateStatRow(panel, "TIME", "00:00", assets, 44f);
        killsText = CreateStatRow(panel, "BOT KILLS", "0", assets, 12f);
        shotsHitsText = CreateStatRow(panel, "HITS / SHOTS", "0 / 0", assets, -20f);
        accuracyText = CreateStatRow(panel, "ACCURACY", "0.0%", assets, -52f);

        resetBtn = CreateStyledButton(panel, "ResetStatsButton", "Reset (F5)", assets.pillSolidSoft,
            148f, 34f, assets, new Vector2(0f, -84f),
            new Color(1f, 1f, 1f, 0.80f), ColButtonHover, ColButtonPressed, fontSize: 14f);
    }

    private static TextMeshProUGUI CreateStatRow(RectTransform parent, string label, string defaultValue, HudAssets assets, float y)
    {
        CreateText(label + "_Lbl", parent, label, assets.fontMedium, 15f, FontStyles.Normal,
            1f, TextAlignmentOptions.Left, ColTextMuted, new Vector2(-50f, y), new Vector2(180f, 24f));
        return CreateText(label + "_Val", parent, defaultValue, assets.fontBold, 17f, FontStyles.Bold,
            0.5f, TextAlignmentOptions.Right, ColTextPrimary, new Vector2(68f, y), new Vector2(150f, 24f));
    }

    private static GameObject CreateHintsPanel(RectTransform parent, HudAssets assets)
    {
        var panel = CreateAnchoredGlassCard("KeybindHintsPanel", parent, assets.panelGlass,
            new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(194f, -152f), new Vector2(340f, 255f));

        CreateText("HintsHeader", panel, "CONTROLS  (F1 HIDE)", assets.fontBold, 14f, FontStyles.Bold,
            3f, TextAlignmentOptions.Left, ColCoral, new Vector2(0f, 100f), new Vector2(292f, 24f));

        string[,] rows = new string[,]
        {
            { "WASD / Shift", "Di chuyển / Chạy" },
            { "Chuột trái", "Bắn" },
            { "R", "Thay đạn" },
            { "B / X", "Đặt Bot / Xóa Bot" },
            { "E", "Xoay góc Camera" },
            { "ESC", "Cài đặt / Tạm dừng" },
            { "F5", "Đặt lại thống kê" }
        };

        for (int i = 0; i < rows.GetLength(0); i++)
        {
            float y = 66f - i * 28f;
            CreateText($"Key_{i}", panel, rows[i, 0], assets.fontBold, 14f, FontStyles.Bold,
                0f, TextAlignmentOptions.Left, ColTextPrimary, new Vector2(-72f, y), new Vector2(148f, 24f));
            CreateText($"Desc_{i}", panel, rows[i, 1], assets.fontMedium, 14f, FontStyles.Normal,
                0f, TextAlignmentOptions.Right, ColTextMuted, new Vector2(56f, y), new Vector2(180f, 24f));
        }

        return panel.gameObject;
    }

    private static GameObject CreatePlacingBanner(RectTransform parent, HudAssets assets)
    {
        var panel = CreateAnchoredGlassCard("PlacingModeBanner", parent, assets.panelGlass,
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -52f), new Vector2(620f, 52f));

        CreateText("PlacingText", panel, "CHẾ ĐỘ ĐẶT BOT  •  Chuột trái: Đặt  |  Chuột phải / ESC: Hủy",
            assets.fontBold, 16f, FontStyles.Bold, 0.5f, TextAlignmentOptions.Center, ColCoral,
            Vector2.zero, new Vector2(590f, 36f));

        panel.gameObject.SetActive(false);
        return panel.gameObject;
    }

    // ==================== UI PRIMITIVE FACTORIES ====================

    private static RectTransform CreateAnchoredGlassCard(string name, RectTransform parent, Sprite glassSprite,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 anchoredPos, Vector2 size)
    {
        var img = CreateUIImage(name, parent, glassSprite, Color.white, raycast: false);
        img.type = Image.Type.Sliced;
        img.pixelsPerUnitMultiplier = 1.2f;
        var rect = img.rectTransform;
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = anchoredPos;
        rect.sizeDelta = size;
        return rect;
    }

    private static RectTransform CreateTabContent(RectTransform parent, string name, bool active)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(0f, -20f);
        rect.sizeDelta = new Vector2(840f, 390f);
        go.SetActive(active);
        return rect;
    }

    private static Button CreateTabButton(RectTransform parent, string name, string label, HudAssets assets, Vector2 pos, float width = 210f)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(UIButtonHoverEffect));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchoredPosition = pos;
        rect.sizeDelta = new Vector2(width, 44f);

        var img = go.GetComponent<Image>();
        img.sprite = assets.pillSolidSoft;
        img.type = Image.Type.Sliced;
        img.pixelsPerUnitMultiplier = 128f / 44f;
        img.color = new Color(1f, 1f, 1f, 0.08f);

        var btn = go.GetComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.targetGraphic = img;

        CreateText("Label", rect, label, assets.fontBold, 15f, FontStyles.Bold,
            2.0f, TextAlignmentOptions.Center, ColTextPrimary, Vector2.zero, new Vector2(width - 16f, 36f));

        // Hover scale only; SettingsMenuController drives active tab background & text colors
        var eff = go.GetComponent<UIButtonHoverEffect>();
        var so = new SerializedObject(eff);
        so.FindProperty("targetGraphic").objectReferenceValue = null;
        so.FindProperty("labelGraphic").objectReferenceValue = null;
        so.FindProperty("hoverScale").floatValue = 1.03f;
        so.FindProperty("pressedScale").floatValue = 0.97f;
        so.ApplyModifiedPropertiesWithoutUndo();

        return btn;
    }

    private static Slider CreateLabeledSlider(RectTransform parent, string name, string label,
        float min, float max, float val, string valStr, HudAssets assets, float yOffset, out TextMeshProUGUI valueText)
    {
        var row = new GameObject(name, typeof(RectTransform));
        row.transform.SetParent(parent, false);
        var rowRect = row.GetComponent<RectTransform>();
        rowRect.anchoredPosition = new Vector2(0f, yOffset);
        rowRect.sizeDelta = new Vector2(800f, 52f);

        CreateText("Label", rowRect, label, assets.fontMedium, 19f, FontStyles.Normal,
            0f, TextAlignmentOptions.Left, ColTextPrimary, new Vector2(-215f, 0f), new Vector2(360f, 36f));

        var sliderGo = new GameObject("Slider", typeof(RectTransform), typeof(Slider));
        sliderGo.transform.SetParent(rowRect, false);
        var sRect = sliderGo.GetComponent<RectTransform>();
        sRect.anchoredPosition = new Vector2(125f, 0f);
        sRect.sizeDelta = new Vector2(310f, 24f);

        var track = CreateUIImage("Background", sRect, assets.barTrack, Color.white, raycast: false);
        track.type = Image.Type.Sliced;
        track.pixelsPerUnitMultiplier = 48f / 14f;
        track.rectTransform.anchorMin = new Vector2(0f, 0.25f);
        track.rectTransform.anchorMax = new Vector2(1f, 0.75f);
        track.rectTransform.offsetMin = Vector2.zero;
        track.rectTransform.offsetMax = Vector2.zero;

        var fillArea = new GameObject("Fill Area", typeof(RectTransform));
        fillArea.transform.SetParent(sRect, false);
        var faRect = fillArea.GetComponent<RectTransform>();
        faRect.anchorMin = new Vector2(0f, 0.25f);
        faRect.anchorMax = new Vector2(1f, 0.75f);
        faRect.offsetMin = new Vector2(2f, 0f);
        faRect.offsetMax = new Vector2(-2f, 0f);

        var fill = CreateUIImage("Fill", faRect, assets.barFill, ColCoral, raycast: false);
        fill.type = Image.Type.Sliced;
        fill.pixelsPerUnitMultiplier = 48f / 14f;
        StretchFull(fill.rectTransform);

        var handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
        handleArea.transform.SetParent(sRect, false);
        var haRect = handleArea.GetComponent<RectTransform>();
        StretchFull(haRect, 8f, 0f);

        var handle = CreateUIImage("Handle", haRect, assets.sliderKnob, Color.white, raycast: true);
        handle.rectTransform.sizeDelta = new Vector2(24f, 24f);

        var slider = sliderGo.GetComponent<Slider>();
        slider.targetGraphic = handle;
        slider.fillRect = fill.rectTransform;
        slider.handleRect = handle.rectTransform;
        slider.minValue = min;
        slider.maxValue = max;
        slider.value = val;

        valueText = CreateText("ValueText", rowRect, valStr, assets.fontBold, 19f, FontStyles.Bold,
            0f, TextAlignmentOptions.Right, ColCoral, new Vector2(345f, 0f), new Vector2(95f, 36f));

        return slider;
    }

    private static Toggle CreateLabeledToggle(RectTransform parent, string name, string label,
        bool defaultOn, HudAssets assets, float yOffset)
    {
        var row = new GameObject(name, typeof(RectTransform), typeof(Toggle));
        row.transform.SetParent(parent, false);
        var rowRect = row.GetComponent<RectTransform>();
        rowRect.anchoredPosition = new Vector2(0f, yOffset);
        rowRect.sizeDelta = new Vector2(800f, 44f);

        CreateText("Label", rowRect, label, assets.fontMedium, 19f, FontStyles.Normal,
            0f, TextAlignmentOptions.Left, ColTextPrimary, new Vector2(-150f, 0f), new Vector2(490f, 36f));

        var box = CreateUIImage("Background", rowRect, assets.panelGlass, Color.white, raycast: true);
        box.type = Image.Type.Sliced;
        box.pixelsPerUnitMultiplier = 3f;
        box.rectTransform.anchoredPosition = new Vector2(360f, 0f);
        box.rectTransform.sizeDelta = new Vector2(34f, 34f);

        var check = CreateUIImage("Checkmark", box.rectTransform, assets.checkmark, ColCoral, raycast: false);
        check.rectTransform.sizeDelta = new Vector2(22f, 22f);

        var toggle = row.GetComponent<Toggle>();
        toggle.targetGraphic = box;
        toggle.graphic = check;
        toggle.isOn = defaultOn;

        return toggle;
    }

    private static TMP_Dropdown CreateLabeledDropdown(RectTransform parent, string name, string label,
        HudAssets assets, float yOffset)
    {
        var row = new GameObject(name, typeof(RectTransform));
        row.transform.SetParent(parent, false);
        var rowRect = row.GetComponent<RectTransform>();
        rowRect.anchoredPosition = new Vector2(0f, yOffset);
        rowRect.sizeDelta = new Vector2(800f, 54f);

        CreateText("Label", rowRect, label, assets.fontMedium, 19f, FontStyles.Normal,
            0f, TextAlignmentOptions.Left, ColTextPrimary, new Vector2(-200f, 0f), new Vector2(390f, 36f));

        // Dropdown root
        var ddGo = new GameObject("Dropdown", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(TMP_Dropdown));
        ddGo.transform.SetParent(rowRect, false);
        var ddRect = ddGo.GetComponent<RectTransform>();
        ddRect.anchoredPosition = new Vector2(190f, 0f);
        ddRect.sizeDelta = new Vector2(400f, 48f);

        var bgImg = ddGo.GetComponent<Image>();
        bgImg.sprite = assets.panelGlass;
        bgImg.type = Image.Type.Sliced;
        bgImg.pixelsPerUnitMultiplier = 2f;
        bgImg.color = Color.white;

        var captionTxt = CreateText("Label", ddRect, "1920 x 1080 (60Hz)", assets.fontMedium, 18f, FontStyles.Normal,
            0f, TextAlignmentOptions.Left, ColTextPrimary, new Vector2(-18f, 0f), new Vector2(325f, 36f));
        CreateText("Arrow", ddRect, "v", assets.fontBold, 16f, FontStyles.Bold,
            0f, TextAlignmentOptions.Center, ColCoral, new Vector2(174f, 0f), new Vector2(28f, 28f));

        // Template (required by TMP_Dropdown)
        var tplGo = new GameObject("Template", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(ScrollRect));
        tplGo.transform.SetParent(ddRect, false);
        var tplRect = tplGo.GetComponent<RectTransform>();
        tplRect.anchorMin = new Vector2(0f, 0f);
        tplRect.anchorMax = new Vector2(1f, 0f);
        tplRect.pivot = new Vector2(0.5f, 1f);
        tplRect.anchoredPosition = new Vector2(0f, -4f);
        tplRect.sizeDelta = new Vector2(0f, 210f);

        var tplImg = tplGo.GetComponent<Image>();
        tplImg.sprite = assets.panelGlass;
        tplImg.type = Image.Type.Sliced;
        tplImg.pixelsPerUnitMultiplier = 2f;
        tplImg.color = new Color(1f, 1f, 1f, 0.98f);

        var vpGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
        vpGo.transform.SetParent(tplRect, false);
        var vpRect = vpGo.GetComponent<RectTransform>();
        StretchFull(vpRect, 6f, 6f);

        var contentGo = new GameObject("Content", typeof(RectTransform));
        contentGo.transform.SetParent(vpRect, false);
        var contentRect = contentGo.GetComponent<RectTransform>();
        contentRect.anchorMin = new Vector2(0f, 1f);
        contentRect.anchorMax = new Vector2(1f, 1f);
        contentRect.pivot = new Vector2(0.5f, 1f);
        contentRect.anchoredPosition = Vector2.zero;
        contentRect.sizeDelta = new Vector2(0f, 44f);

        var sr = tplGo.GetComponent<ScrollRect>();
        sr.content = contentRect;
        sr.viewport = vpRect;
        sr.horizontal = false;
        sr.vertical = true;
        sr.movementType = ScrollRect.MovementType.Clamped;

        // Item inside Content
        var itemGo = new GameObject("Item", typeof(RectTransform), typeof(Toggle));
        itemGo.transform.SetParent(contentRect, false);
        var itemRect = itemGo.GetComponent<RectTransform>();
        itemRect.anchorMin = new Vector2(0f, 0.5f);
        itemRect.anchorMax = new Vector2(1f, 0.5f);
        itemRect.pivot = new Vector2(0.5f, 0.5f);
        itemRect.sizeDelta = new Vector2(0f, 40f);

        var itemBg = CreateUIImage("Item Background", itemRect, null, new Color(1f, 1f, 1f, 0.08f), raycast: true);
        StretchFull(itemBg.rectTransform);

        var itemCheck = CreateUIImage("Item Checkmark", itemRect, assets.checkmark, ColCoral, raycast: false);
        itemCheck.rectTransform.anchorMin = new Vector2(0f, 0.5f);
        itemCheck.rectTransform.anchorMax = new Vector2(0f, 0.5f);
        itemCheck.rectTransform.anchoredPosition = new Vector2(20f, 0f);
        itemCheck.rectTransform.sizeDelta = new Vector2(18f, 18f);

        var itemLabel = CreateText("Item Label", itemRect, "Option", assets.fontMedium, 17f, FontStyles.Normal,
            0f, TextAlignmentOptions.Left, ColTextPrimary, Vector2.zero, Vector2.zero);
        StretchFull(itemLabel.rectTransform, 40f, 2f);

        var itemToggle = itemGo.GetComponent<Toggle>();
        itemToggle.targetGraphic = itemBg;
        itemToggle.graphic = itemCheck;

        tplGo.SetActive(false);

        var dd = ddGo.GetComponent<TMP_Dropdown>();
        dd.targetGraphic = bgImg;
        dd.template = tplRect;
        dd.captionText = captionTxt;
        dd.itemText = itemLabel;

        return dd;
    }

    private static Button CreateStyledButton(RectTransform parent, string name, string text, Sprite sprite,
        float width, float height, HudAssets assets, Vector2 pos,
        Color idleCol, Color hoverCol, Color pressedCol, float fontSize = 18f)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(UIButtonHoverEffect));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchoredPosition = pos;
        rect.sizeDelta = new Vector2(width, height);

        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.type = Image.Type.Sliced;
        img.pixelsPerUnitMultiplier = 128f / height;
        img.color = idleCol;

        var btn = go.GetComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.targetGraphic = img;

        var lbl = CreateText("Label", rect, text, assets.fontBold, fontSize, FontStyles.Bold,
            1f, TextAlignmentOptions.Center, ColTextPrimary, Vector2.zero, new Vector2(width - 20f, height - 6f));

        var eff = go.GetComponent<UIButtonHoverEffect>();
        var so = new SerializedObject(eff);
        so.FindProperty("targetGraphic").objectReferenceValue = img;
        so.FindProperty("labelGraphic").objectReferenceValue = lbl;
        so.FindProperty("idleColor").colorValue = idleCol;
        so.FindProperty("hoverColor").colorValue = hoverCol;
        so.FindProperty("pressedColor").colorValue = pressedCol;
        so.FindProperty("disabledColor").colorValue = ColButtonDisabled;
        so.FindProperty("idleLabelColor").colorValue = ColTextPrimary;
        so.FindProperty("hoverLabelColor").colorValue = ColTextPrimary;
        so.FindProperty("disabledLabelColor").colorValue = new Color(1f, 1f, 1f, 0.45f);
        so.ApplyModifiedPropertiesWithoutUndo();

        return btn;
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
        float size, FontStyles style, float charSpacing, TextAlignmentOptions align, Color color, Vector2 pos, Vector2 sizeDelta)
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
        tmp.characterSpacing = charSpacing;
        tmp.alignment = align;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Truncate;
        tmp.color = color;
        tmp.text = text;
        tmp.raycastTarget = false;
        return tmp;
    }

    private static void StretchFull(RectTransform rect, float padX = 0f, float padY = 0f)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(padX, padY);
        rect.offsetMax = new Vector2(-padX, -padY);
    }

    // ==================== AUDIT ====================

    private static void VerifyTrainingGroundInternal()
    {
        Scene scene = EditorSceneManager.OpenScene(TestPlaceScenePath, OpenSceneMode.Single);
        int issues = 0;
        int missingScripts = 0;

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                int count = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                if (count > 0)
                {
                    missingScripts += count;
                    Debug.LogError($"[Audit:TestPlace] Missing script(s) ({count}) on {t.gameObject.name}");
                }
            }
        }
        if (missingScripts > 0) issues++;

        issues += CheckRequiredFields<GameManager>("GameManager", new[] { "trainingMenuPanel", "sensitivitySlider", "sensitivityValueText" });
        issues += CheckRequiredFields<TrainingManager>("TrainingManager", new[] { "trainingMenuPanel", "moveToggle", "shootToggle", "spawnButton", "clearBotsButton", "closeButton", "exitButton" });
        issues += CheckRequiredFields<Shooting>("Shooting", new[] { "crosshairUI", "ammoText", "ammoIcon", "ammoCanvasGroup" });
        issues += CheckRequiredFields<GetHit>("GetHit", new[] { "healthBar" });
        issues += CheckRequiredFields<TrainingHUDController>("TrainingHUDController", new[] { "hitmarkerGroup", "hitmarkerImage", "timerText", "killsText", "shotsHitsText", "accuracyText", "resetStatsButton", "hintsPanelRoot", "placingModeBanner" });
        issues += CheckRequiredFields<SettingsMenuController>("SettingsMenuController", new[]
        {
            "controlsTabButton", "keybindsTabButton", "audioTabButton", "videoTabButton",
            "controlsTabContent", "keybindsTabContent", "audioTabContent", "videoTabContent",
            "keybindRowsContainer", "keybindFeedbackText", "resetKeybindsButton",
            "sensitivitySlider", "sensitivityValueText", "invertYToggle",
            "trainingSectionRoot", "moveBotsToggle", "shootBotsToggle", "spawnBotButton", "clearBotsButton",
            "masterSlider", "masterValueText", "sfxSlider", "sfxValueText", "bgmSlider", "bgmValueText",
            "resolutionDropdown", "displayModeDropdown", "applyVideoButton", "videoFeedbackText",
            "resumeButton", "resetDefaultsButton", "mainMenuButton"
        });

        var settingsCtrl = Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
        if (settingsCtrl != null && !PrefabUtility.IsPartOfPrefabInstance(settingsCtrl.gameObject))
        {
            Debug.LogError("[Audit:TestPlace] SettingsMenuPanel is not linked as a Prefab instance!");
            issues++;
        }

        if (issues == 0)
            Debug.Log("<color=#7CFF9B>[ApplyTrainingGroundUI] AUDIT PASSED: TestPlace.unity & SettingsMenuPanel.prefab verified with 0 errors.</color>");
        else
            Debug.LogError($"[ApplyTrainingGroundUI] AUDIT FAILED with {issues} issue(s).");
    }

    private static int CheckRequiredFields<T>(string label, string[] fields) where T : Object
    {
        T comp = Object.FindFirstObjectByType<T>(FindObjectsInactive.Include);
        if (comp == null)
        {
            Debug.LogError($"[Audit:TestPlace] Missing component: {label}");
            return 1;
        }

        int issues = 0;
        var so = new SerializedObject(comp);
        for (int i = 0; i < fields.Length; i++)
        {
            var prop = so.FindProperty(fields[i]);
            if (prop == null || prop.objectReferenceValue == null)
            {
                Debug.LogError($"[Audit:TestPlace] Null/missing field {label}.{fields[i]}");
                issues++;
            }
        }
        return issues;
    }
}
