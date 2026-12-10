using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

/// <summary>
/// Editor utility that configures the Warm Sunset Minimalist Glass theme assets,
/// rebuilds LoginUI.unity and MainMenuUI.unity safely, wires all SerializedObject
/// references, avoids double-bound OnClick listeners, and audits both scenes.
/// </summary>
public static class ApplyGameUITheme
{
    private const string ThemeRoot = "Assets/UI/Theme";
    private const string SpritesDir = ThemeRoot + "/Sprites";
    private const string IconsDir = ThemeRoot + "/Icons";
    private const string FontsDir = ThemeRoot + "/Fonts";

    private const string LoginScenePath = "Assets/Scenes/LoginUI.unity";
    private const string MainMenuScenePath = "Assets/Scenes/MainMenuUI.unity";

    private const string FallbackFontPath = "Assets/Font/SpaceGrotesk-VariableFont_wght.ttf";
    private const string MontserratRegularPath = FontsDir + "/Montserrat-Regular.ttf";
    private const string MontserratMediumPath = FontsDir + "/Montserrat-Medium.ttf";
    private const string MontserratBoldPath = FontsDir + "/Montserrat-Bold.ttf";

    private const string RegularFontAssetPath = FontsDir + "/Montserrat-Regular SDF.asset";
    private const string MediumFontAssetPath = FontsDir + "/Montserrat-Medium SDF.asset";
    private const string BoldFontAssetPath = FontsDir + "/Montserrat-Bold SDF.asset";

    // Design System Colors (Warm Sunset Minimalist Glass)
    private static readonly Color ColTextPrimary = new Color(1f, 1f, 1f, 1f);
    private static readonly Color ColTextMuted = new Color(1f, 1f, 1f, 0.70f);
    private static readonly Color ColTextSubtle = new Color(1f, 1f, 1f, 0.52f);
    private static readonly Color ColStatusWarm = new Color(1f, 0.894f, 0.839f, 0.95f); // #FFE4D6
    private static readonly Color ColCoralAccent = new Color(0.965f, 0.580f, 0.463f, 1f); // #F69476
    private static readonly Color ColCoralSoft = new Color(0.965f, 0.580f, 0.463f, 0.85f);
    private static readonly Color ColBackdropDim = new Color(0.071f, 0.043f, 0.027f, 0.78f); // #120B07 @ 78%

    private static readonly Color ColInputIdle = new Color(1f, 1f, 1f, 0.86f);
    private static readonly Color ColInputHover = new Color(1f, 1f, 1f, 0.95f);
    private static readonly Color ColInputFocus = new Color(1f, 0.97f, 0.95f, 1f);
    private static readonly Color ColIconIdle = new Color(1f, 1f, 1f, 0.68f);
    private static readonly Color ColIconFocus = new Color(1f, 1f, 1f, 0.96f);

    private static readonly Color ColOutlineIdle = new Color(1f, 1f, 1f, 0.94f);
    private static readonly Color ColOutlineHover = new Color(0.985f, 0.74f, 0.64f, 1f);
    private static readonly Color ColOutlinePressed = new Color(0.965f, 0.580f, 0.463f, 0.95f);
    private static readonly Color ColButtonDisabled = new Color(1f, 1f, 1f, 0.36f);

    private static readonly Color ColSecondaryIdle = new Color(1f, 1f, 1f, 0.85f);
    private static readonly Color ColSecondaryHover = new Color(1f, 0.94f, 0.90f, 1f);
    private static readonly Color ColExitHover = new Color(0.910f, 0.420f, 0.420f, 0.96f); // #E86B6B

    private class ThemeResources
    {
        public Sprite bgSunset;
        public Sprite pillFrosted;
        public Sprite pillOutline;
        public Sprite pillSolidSoft;
        public Sprite cardModalGlass;
        public Sprite dotCircle;
        public Sprite ringCircle;

        public Sprite iconName;
        public Sprite iconEmail;
        public Sprite iconPassword;
        public Sprite iconOtpKey;
        public Sprite iconUser;
        public Sprite iconPlay;
        public Sprite iconLogout;
        public Sprite iconExit;

        public TMP_FontAsset fontRegular;
        public TMP_FontAsset fontMedium;
        public TMP_FontAsset fontBold;
    }

    // ==================== MENU ITEMS ====================

    [MenuItem("Tools/UI/Apply Login & MainMenu Theme", priority = 10)]
    public static void ApplyAll()
    {
        if (!SaveModifiedScenesPrompt()) return;

        ThemeResources theme = PrepareThemeAssets();
        ApplyToLoginScene(theme);
        ApplyToMainMenuScene(theme);
        VerifyAllScenesInternal();
    }

    [MenuItem("Tools/UI/Apply LoginUI Theme Only", priority = 20)]
    public static void ApplyLoginOnly()
    {
        if (!SaveModifiedScenesPrompt()) return;

        ThemeResources theme = PrepareThemeAssets();
        ApplyToLoginScene(theme);
        VerifySceneInternal(LoginScenePath, isLoginScene: true);
    }

    [MenuItem("Tools/UI/Apply MainMenuUI Theme Only", priority = 21)]
    public static void ApplyMainMenuOnly()
    {
        if (!SaveModifiedScenesPrompt()) return;

        RebuildMainMenuSceneWithoutPrompt();
    }

    internal static void RebuildMainMenuSceneWithoutPrompt()
    {
        ThemeResources theme = PrepareThemeAssets();
        ApplyToMainMenuScene(theme);
        VerifySceneInternal(MainMenuScenePath, isLoginScene: false);
    }

    [MenuItem("Tools/UI/Verify Login & MainMenu References", priority = 40)]
    public static void VerifyAllScenes()
    {
        if (!SaveModifiedScenesPrompt()) return;
        VerifyAllScenesInternal();
    }

    private static bool SaveModifiedScenesPrompt()
    {
        return EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
    }

    // ==================== ASSET IMPORT & FONT SETUP ====================

    private static ThemeResources PrepareThemeAssets()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        ConfigureThemeSprites();

        var theme = new ThemeResources
        {
            bgSunset = LoadSprite(SpritesDir + "/BG_SunsetWarm.png"),
            pillFrosted = LoadSprite(SpritesDir + "/Pill_FrostedInput.png"),
            pillOutline = LoadSprite(SpritesDir + "/Pill_OutlineButton.png"),
            pillSolidSoft = LoadSprite(SpritesDir + "/Pill_SolidSoft.png"),
            cardModalGlass = LoadSprite(SpritesDir + "/Card_ModalGlass.png"),
            dotCircle = LoadSprite(SpritesDir + "/Dot_Circle.png"),
            ringCircle = LoadSprite(SpritesDir + "/Ring_Circle.png"),

            iconName = LoadSprite(IconsDir + "/Icon_Name.png"),
            iconEmail = LoadSprite(IconsDir + "/Icon_Email.png"),
            iconPassword = LoadSprite(IconsDir + "/Icon_Password.png"),
            iconOtpKey = LoadSprite(IconsDir + "/Icon_OtpKey.png"),
            iconUser = LoadSprite(IconsDir + "/Icon_User.png"),
            iconPlay = LoadSprite(IconsDir + "/Icon_Play.png"),
            iconLogout = LoadSprite(IconsDir + "/Icon_Logout.png"),
            iconExit = LoadSprite(IconsDir + "/Icon_Exit.png"),

            fontRegular = EnsureDynamicFontAsset(MontserratRegularPath, FallbackFontPath, RegularFontAssetPath),
            fontMedium = EnsureDynamicFontAsset(MontserratMediumPath, FallbackFontPath, MediumFontAssetPath),
            fontBold = EnsureDynamicFontAsset(MontserratBoldPath, FallbackFontPath, BoldFontAssetPath),
        };

        // Ensure bold falls back cleanly to regular/medium if needed
        if (theme.fontBold != null && theme.fontMedium != null)
        {
            theme.fontBold.fallbackFontAssetTable ??= new List<TMP_FontAsset>();
            if (!theme.fontBold.fallbackFontAssetTable.Contains(theme.fontMedium))
            {
                theme.fontBold.fallbackFontAssetTable.Add(theme.fontMedium);
                EditorUtility.SetDirty(theme.fontBold);
            }
        }

        AssetDatabase.SaveAssets();
        return theme;
    }

    private static void ConfigureThemeSprites()
    {
        ConfigureSprite(SpritesDir + "/BG_SunsetWarm.png", Vector4.zero, alphaIsTransparency: false);
        ConfigureSprite(SpritesDir + "/Pill_FrostedInput.png", new Vector4(64, 64, 64, 64), alphaIsTransparency: true);
        ConfigureSprite(SpritesDir + "/Pill_OutlineButton.png", new Vector4(64, 64, 64, 64), alphaIsTransparency: true);
        ConfigureSprite(SpritesDir + "/Pill_SolidSoft.png", new Vector4(64, 64, 64, 64), alphaIsTransparency: true);
        ConfigureSprite(SpritesDir + "/Card_ModalGlass.png", new Vector4(48, 48, 48, 48), alphaIsTransparency: true);
        ConfigureSprite(SpritesDir + "/Dot_Circle.png", Vector4.zero, alphaIsTransparency: true);
        ConfigureSprite(SpritesDir + "/Ring_Circle.png", Vector4.zero, alphaIsTransparency: true);

        string[] icons =
        {
            "Icon_Name.png", "Icon_Email.png", "Icon_Password.png", "Icon_OtpKey.png",
            "Icon_User.png", "Icon_Play.png", "Icon_Logout.png", "Icon_Exit.png"
        };
        foreach (string icon in icons)
        {
            ConfigureSprite(IconsDir + "/" + icon, Vector4.zero, alphaIsTransparency: true);
        }
    }

    private static void ConfigureSprite(string assetPath, Vector4 border, bool alphaIsTransparency)
    {
        if (!File.Exists(assetPath))
        {
            Debug.LogWarning($"[ApplyGameUITheme] Sprite not found at: {assetPath}");
            return;
        }

        var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (importer == null) return;

        bool dirty = false;
        if (importer.textureType != TextureImporterType.Sprite)
        {
            importer.textureType = TextureImporterType.Sprite;
            dirty = true;
        }
        if (importer.spriteImportMode != SpriteImportMode.Single)
        {
            importer.spriteImportMode = SpriteImportMode.Single;
            dirty = true;
        }
        if (!Mathf.Approximately(importer.spritePixelsPerUnit, 100f))
        {
            importer.spritePixelsPerUnit = 100f;
            dirty = true;
        }
        if (importer.mipmapEnabled)
        {
            importer.mipmapEnabled = false;
            dirty = true;
        }
        if (importer.alphaIsTransparency != alphaIsTransparency)
        {
            importer.alphaIsTransparency = alphaIsTransparency;
            dirty = true;
        }
        if (importer.filterMode != FilterMode.Bilinear)
        {
            importer.filterMode = FilterMode.Bilinear;
            dirty = true;
        }
        if (importer.textureCompression != TextureImporterCompression.Uncompressed)
        {
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            dirty = true;
        }
        if (importer.spriteBorder != border)
        {
            importer.spriteBorder = border;
            dirty = true;
        }

        if (dirty)
            importer.SaveAndReimport();
    }

    private static Sprite LoadSprite(string assetPath)
    {
        var sp = AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
        if (sp == null)
            Debug.LogWarning($"[ApplyGameUITheme] Failed to load Sprite: {assetPath}");
        return sp;
    }

    private static TMP_FontAsset EnsureDynamicFontAsset(string ttfPath, string fallbackTtfPath, string outputAssetPath)
    {
        string chosenTtf = File.Exists(ttfPath) ? ttfPath : fallbackTtfPath;
        Font sourceFont = AssetDatabase.LoadAssetAtPath<Font>(chosenTtf);
        if (sourceFont == null)
        {
            Debug.LogError($"[ApplyGameUITheme] Could not load source Font at {chosenTtf}");
            return null;
        }

        var existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(outputAssetPath);
        if (existing != null && existing.material != null && existing.atlasTexture != null && existing.sourceFontFile == sourceFont)
        {
            return existing;
        }

        if (existing != null)
        {
            AssetDatabase.DeleteAsset(outputAssetPath);
        }

        string dir = Path.GetDirectoryName(outputAssetPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        TMP_FontAsset fontAsset = TMP_FontAsset.CreateFontAsset(
            sourceFont,
            90,
            9,
            GlyphRenderMode.SDFAA,
            1024,
            1024,
            AtlasPopulationMode.Dynamic,
            true);

        if (fontAsset == null)
        {
            Debug.LogError($"[ApplyGameUITheme] TMP_FontAsset.CreateFontAsset returned null for {chosenTtf}");
            return null;
        }

        fontAsset.name = Path.GetFileNameWithoutExtension(outputAssetPath);
        AssetDatabase.CreateAsset(fontAsset, outputAssetPath);

        if (fontAsset.atlasTextures != null)
        {
            for (int i = 0; i < fontAsset.atlasTextures.Length; i++)
            {
                Texture2D atlas = fontAsset.atlasTextures[i];
                if (atlas == null) continue;
                atlas.name = $"{fontAsset.name} Atlas {i}";
                if (!AssetDatabase.Contains(atlas))
                    AssetDatabase.AddObjectToAsset(atlas, fontAsset);
            }
        }

        if (fontAsset.material != null)
        {
            fontAsset.material.name = $"{fontAsset.name} Material";
            if (!AssetDatabase.Contains(fontAsset.material))
                AssetDatabase.AddObjectToAsset(fontAsset.material, fontAsset);
        }

        EditorUtility.SetDirty(fontAsset);
        AssetDatabase.SaveAssets();
        return fontAsset;
    }

    // ==================== LOGIN UI SCENE BUILDER ====================

    private static void ApplyToLoginScene(ThemeResources theme)
    {
        Scene scene = EditorSceneManager.OpenScene(LoginScenePath, OpenSceneMode.Single);

        // Locate LoginUI and AuthManager (must preserve untouched)
        LoginUI loginUI = Object.FindFirstObjectByType<LoginUI>(FindObjectsInactive.Include);
        if (loginUI == null)
        {
            var managerGo = new GameObject("LoginManager");
            loginUI = managerGo.AddComponent<LoginUI>();
        }

        AuthManager authManager = Object.FindFirstObjectByType<AuthManager>(FindObjectsInactive.Include);
        if (authManager == null)
        {
            var authGo = new GameObject("AuthManager");
            authGo.AddComponent<AuthManager>();
        }

        NakamaManager nakamaManager = Object.FindFirstObjectByType<NakamaManager>(FindObjectsInactive.Include);
        if (nakamaManager == null)
        {
            var nakamaGo = new GameObject("NakamaManager");
            nakamaGo.AddComponent<NakamaManager>();
        }

        // Remove legacy broken canvases/panels & any previous LoginCanvas
        string[] legacyRootNames =
        {
            "LoginPanel", "RegisterPanel", "ForgottenPassword",
            "ChangePassword", "MessageBox", "LoginCanvas"
        };
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (string legacy in legacyRootNames)
            {
                if (root.name == legacy)
                {
                    Object.DestroyImmediate(root);
                    break;
                }
            }
        }

        // Create single responsive Canvas (1920x1080, Match 0.5)
        GameObject canvasGo = CreateResponsiveCanvas("LoginCanvas");
        RectTransform canvasRect = canvasGo.GetComponent<RectTransform>();

        // 1. Background layer
        CreateFullscreenBackground(canvasRect, theme.bgSunset);

        // 2. LoginFormGroup
        GameObject loginGroup = CreateFormGroup(canvasRect, "LoginFormGroup", active: true);
        RectTransform loginRect = loginGroup.GetComponent<RectTransform>();
        CreateStepper(loginRect, theme, activeIndex: 0, yOffset: 360f);
        CreateHeading(loginRect, "TitleText", "SIGN IN", theme.fontBold, 38f, 9f, yOffset: 215f);
        TMP_InputField loginEmailInput = CreateFrostedInput(
            loginRect, "LoginEmailInput", "Email", theme.iconEmail,
            TMP_InputField.ContentType.Standard, 0, theme, yOffset: 60f);
        TMP_InputField loginPasswordInput = CreateFrostedInput(
            loginRect, "LoginPasswordInput", "Password", theme.iconPassword,
            TMP_InputField.ContentType.Password, 0, theme, yOffset: -42f);
        Button loginButton = CreateOutlineButton(
            loginRect, "LoginButton", "Continue", 520f, 80f, theme, yOffset: -190f);

        // Secondary links on Login (persistent OnClick allowed!)
        CreateLoginFooterLinks(loginRect, theme, yOffset: -292f,
            out Button forgotLinkBtn, out Button switchToRegisterBtn);
        UnityEventTools.AddVoidPersistentListener(forgotLinkBtn.onClick, new UnityAction(loginUI.SwitchToForgotPassword));
        UnityEventTools.AddVoidPersistentListener(switchToRegisterBtn.onClick, new UnityAction(loginUI.SwitchToRegister));

        // 3. RegisterFormGroup
        GameObject registerGroup = CreateFormGroup(canvasRect, "RegisterFormGroup", active: false);
        RectTransform registerRect = registerGroup.GetComponent<RectTransform>();
        CreateStepper(registerRect, theme, activeIndex: 1, yOffset: 360f);
        CreateHeading(registerRect, "TitleText", "CREATE ACCOUNT", theme.fontBold, 38f, 9f, yOffset: 225f);
        TMP_InputField registerUsernameInput = CreateFrostedInput(
            registerRect, "RegisterUsernameInput", "Name", theme.iconName,
            TMP_InputField.ContentType.Standard, 0, theme, yOffset: 88f);
        TMP_InputField registerEmailInput = CreateFrostedInput(
            registerRect, "RegisterEmailInput", "Email", theme.iconEmail,
            TMP_InputField.ContentType.Standard, 0, theme, yOffset: -12f);
        TMP_InputField registerPasswordInput = CreateFrostedInput(
            registerRect, "RegisterPasswordInput", "Password", theme.iconPassword,
            TMP_InputField.ContentType.Password, 0, theme, yOffset: -112f);
        Button registerButton = CreateOutlineButton(
            registerRect, "RegisterButton", "Continue", 520f, 80f, theme, yOffset: -242f);
        Button switchToLoginBtn = CreateLinkButton(
            registerRect, "SwitchToLoginButton", "Already have an account?  Sign In",
            440f, 44f, theme, yOffset: -322f);
        UnityEventTools.AddVoidPersistentListener(switchToLoginBtn.onClick, new UnityAction(loginUI.SwitchToLogin));

        // 4. ForgotPasswordGroup
        GameObject forgotGroup = CreateFormGroup(canvasRect, "ForgotPasswordGroup", active: false);
        RectTransform forgotRect = forgotGroup.GetComponent<RectTransform>();
        CreateStepper(forgotRect, theme, activeIndex: 2, yOffset: 360f);
        CreateHeading(forgotRect, "TitleText", "FORGOT PASSWORD", theme.fontBold, 38f, 9f, yOffset: 215f);
        CreateSubtitle(forgotRect, "SubtitleText", "Enter your email to receive a verification code",
            theme.fontRegular, 18f, yOffset: 158f);
        TMP_InputField forgotPasswordEmailInput = CreateFrostedInput(
            forgotRect, "ForgotPasswordEmailInput", "Email", theme.iconEmail,
            TMP_InputField.ContentType.Standard, 0, theme, yOffset: 32f);
        Button sendForgotPasswordButton = CreateOutlineButton(
            forgotRect, "SendForgotPasswordButton", "Send Code", 520f, 80f, theme, yOffset: -116f);
        // ZERO persistent OnClick on backToLoginButton (LoginUI.Start binds it)
        Button backToLoginButton = CreateLinkButton(
            forgotRect, "BackToLoginButton", "Back to Sign In", 320f, 44f, theme, yOffset: -210f);

        // 5. ResetPasswordGroup
        GameObject resetGroup = CreateFormGroup(canvasRect, "ResetPasswordGroup", active: false);
        RectTransform resetRect = resetGroup.GetComponent<RectTransform>();
        CreateStepper(resetRect, theme, activeIndex: 2, yOffset: 360f);
        CreateHeading(resetRect, "TitleText", "RESET PASSWORD", theme.fontBold, 38f, 9f, yOffset: 225f);
        TMP_InputField resetCodeInput = CreateFrostedInput(
            resetRect, "ResetCodeInput", "6-Digit Code", theme.iconOtpKey,
            TMP_InputField.ContentType.Standard, 6, theme, yOffset: 88f);
        TMP_InputField newPasswordInput = CreateFrostedInput(
            resetRect, "NewPasswordInput", "New Password", theme.iconPassword,
            TMP_InputField.ContentType.Password, 0, theme, yOffset: -12f);
        TMP_InputField confirmPasswordInput = CreateFrostedInput(
            resetRect, "ConfirmPasswordInput", "Confirm Password", theme.iconPassword,
            TMP_InputField.ContentType.Password, 0, theme, yOffset: -112f);
        Button confirmResetPasswordButton = CreateOutlineButton(
            resetRect, "ConfirmResetPasswordButton", "Confirm", 520f, 80f, theme, yOffset: -242f);
        // ZERO persistent OnClick on resetBackToLoginButton (LoginUI.Start binds it)
        Button resetBackToLoginButton = CreateLinkButton(
            resetRect, "ResetBackToLoginButton", "Back to Sign In", 320f, 44f, theme, yOffset: -322f);

        // 6. Shared StatusText (errorText) safely anchored at bottom
        TextMeshProUGUI statusText = CreateStatusText(canvasRect, theme.fontMedium);

        // 7. MessageBoxPanel (Popup)
        CreateMessageBoxPopup(canvasRect, theme,
            out GameObject messageBoxPanel,
            out TextMeshProUGUI messageBoxText,
            out Button messageBoxConfirmButton);

        // Wire all 22 SerializedObject fields on LoginUI
        var so = new SerializedObject(loginUI);
        so.FindProperty("loginEmailInput").objectReferenceValue = loginEmailInput;
        so.FindProperty("loginPasswordInput").objectReferenceValue = loginPasswordInput;
        so.FindProperty("loginButton").objectReferenceValue = loginButton;
        so.FindProperty("loginFormGroup").objectReferenceValue = loginGroup;

        so.FindProperty("registerEmailInput").objectReferenceValue = registerEmailInput;
        so.FindProperty("registerUsernameInput").objectReferenceValue = registerUsernameInput;
        so.FindProperty("registerPasswordInput").objectReferenceValue = registerPasswordInput;
        so.FindProperty("registerButton").objectReferenceValue = registerButton;
        so.FindProperty("registerFormGroup").objectReferenceValue = registerGroup;

        so.FindProperty("forgotPasswordGroup").objectReferenceValue = forgotGroup;
        so.FindProperty("forgotPasswordEmailInput").objectReferenceValue = forgotPasswordEmailInput;
        so.FindProperty("sendForgotPasswordButton").objectReferenceValue = sendForgotPasswordButton;
        so.FindProperty("backToLoginButton").objectReferenceValue = backToLoginButton;

        so.FindProperty("resetPasswordGroup").objectReferenceValue = resetGroup;
        so.FindProperty("resetCodeInput").objectReferenceValue = resetCodeInput;
        so.FindProperty("newPasswordInput").objectReferenceValue = newPasswordInput;
        so.FindProperty("confirmPasswordInput").objectReferenceValue = confirmPasswordInput;
        so.FindProperty("confirmResetPasswordButton").objectReferenceValue = confirmResetPasswordButton;
        so.FindProperty("resetBackToLoginButton").objectReferenceValue = resetBackToLoginButton;

        so.FindProperty("errorText").objectReferenceValue = statusText;

        so.FindProperty("messageBoxPanel").objectReferenceValue = messageBoxPanel;
        so.FindProperty("messageBoxText").objectReferenceValue = messageBoxText;
        so.FindProperty("messageBoxConfirmButton").objectReferenceValue = messageBoxConfirmButton;
        so.ApplyModifiedPropertiesWithoutUndo();

        EditorUtility.SetDirty(loginUI);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[ApplyGameUITheme] Applied Warm Sunset Minimalist Glass theme to LoginUI.unity.");
    }

    // ==================== MAIN MENU UI SCENE BUILDER ====================

    private static void ApplyToMainMenuScene(ThemeResources theme)
    {
        Scene scene = EditorSceneManager.OpenScene(MainMenuScenePath, OpenSceneMode.Single);

        MainMenuUI mainMenuUI = Object.FindFirstObjectByType<MainMenuUI>(FindObjectsInactive.Include);
        if (mainMenuUI == null)
        {
            var mmGo = new GameObject("MainMenuUI");
            mainMenuUI = mmGo.AddComponent<MainMenuUI>();
        }

        string[] legacyRootNames = { "MenuForm", "MenuCanvas" };
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (string legacy in legacyRootNames)
            {
                if (root.name == legacy)
                {
                    Object.DestroyImmediate(root);
                    break;
                }
            }
        }

        GameObject canvasGo = CreateResponsiveCanvas("MenuCanvas");
        RectTransform canvasRect = canvasGo.GetComponent<RectTransform>();

        CreateFullscreenBackground(canvasRect, theme.bgSunset);

        // Centered container
        GameObject container = CreateFormGroup(canvasRect, "MenuContainer", active: true);
        RectTransform containerRect = container.GetComponent<RectTransform>();

        CreateStepper(containerRect, theme, activeIndex: 1, yOffset: 375f);
        CreateHeading(containerRect, "TitleText", "MAIN MENU", theme.fontBold, 42f, 10f, yOffset: 265f);

        // Frosted Player Badge
        TextMeshProUGUI playerNameText = CreatePlayerBadge(containerRect, theme, yOffset: 175f);

        // Action Buttons (with persistent OnClick listeners to MainMenuUI)
        Button playMatchBtn = CreateMenuActionButton(
            containerRect, "PlayMatchButton", "PLAY MATCH", theme.iconPlay, theme.pillOutline,
            480f, 68f, theme, yOffset: 88f,
            ColOutlineIdle, ColOutlineHover, ColOutlinePressed, ColTextPrimary, ColTextPrimary);
        UnityEventTools.AddVoidPersistentListener(playMatchBtn.onClick, new UnityAction(mainMenuUI.OnPlayMatchClicked));

        Button trainingBtn = CreateMenuActionButton(
            containerRect, "TestSceneButton", "TRAINING GROUND", theme.iconPlay, theme.pillSolidSoft,
            480f, 60f, theme, yOffset: 12f,
            ColSecondaryIdle, ColSecondaryHover, ColOutlinePressed, ColTextPrimary, ColTextPrimary);
        UnityEventTools.AddVoidPersistentListener(trainingBtn.onClick, new UnityAction(mainMenuUI.OnPlayGameClicked));

        Button leaderboardBtn = CreateMenuActionButton(
            containerRect, "LeaderboardButton", "LEADERBOARD", theme.iconUser, theme.pillSolidSoft,
            480f, 58f, theme, yOffset: -56f,
            ColSecondaryIdle, ColSecondaryHover, ColOutlinePressed, ColTextPrimary, ColTextPrimary);
        UnityEventTools.AddVoidPersistentListener(leaderboardBtn.onClick, new UnityAction(mainMenuUI.OnLeaderboardClicked));

        Button settingsBtn = CreateMenuActionButton(
            containerRect, "SettingsButton", "SETTINGS", theme.iconOtpKey, theme.pillSolidSoft,
            480f, 58f, theme, yOffset: -122f,
            ColSecondaryIdle, ColSecondaryHover, ColOutlinePressed, ColTextPrimary, ColTextPrimary);
        UnityEventTools.AddVoidPersistentListener(settingsBtn.onClick, new UnityAction(mainMenuUI.OnSettingsClicked));

        Button logoutBtn = CreateMenuActionButton(
            containerRect, "LogOutButton", "LOG OUT", theme.iconLogout, theme.pillSolidSoft,
            480f, 56f, theme, yOffset: -188f,
            ColSecondaryIdle, ColSecondaryHover, ColOutlinePressed, ColTextPrimary, ColTextPrimary);
        UnityEventTools.AddVoidPersistentListener(logoutBtn.onClick, new UnityAction(mainMenuUI.OnLogoutClicked));

        Button exitBtn = CreateMenuActionButton(
            containerRect, "ExitButton", "EXIT", theme.iconExit, theme.pillSolidSoft,
            480f, 54f, theme, yOffset: -252f,
            new Color(1f, 1f, 1f, 0.72f), ColExitHover, new Color(0.85f, 0.34f, 0.34f, 1f),
            new Color(1f, 1f, 1f, 0.85f), ColTextPrimary);
        UnityEventTools.AddVoidPersistentListener(exitBtn.onClick, new UnityAction(mainMenuUI.OnExitClicked));

        // Bottom subtle brand caption
        var captionGo = new GameObject("BrandCaption", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        captionGo.transform.SetParent(canvasRect, false);
        var captionRect = captionGo.GetComponent<RectTransform>();
        captionRect.anchorMin = new Vector2(0.5f, 0f);
        captionRect.anchorMax = new Vector2(0.5f, 0f);
        captionRect.pivot = new Vector2(0.5f, 0.5f);
        captionRect.anchoredPosition = new Vector2(0f, 68f);
        captionRect.sizeDelta = new Vector2(520f, 36f);
        var captionTmp = captionGo.GetComponent<TextMeshProUGUI>();
        captionTmp.font = theme.fontMedium;
        captionTmp.fontSize = 15f;
        captionTmp.characterSpacing = 6f;
        captionTmp.alignment = TextAlignmentOptions.Center;
        captionTmp.color = new Color(1f, 1f, 1f, 0.42f);
        captionTmp.text = "ISOMETRIC ARENA";
        captionTmp.raycastTarget = false;

        // Matchmaking Overlay (hidden by default, bound in MainMenuUI.Start)
        CreateMatchmakingOverlay(canvasRect, theme,
            out GameObject matchmakingPanel,
            out TextMeshProUGUI mmStatusText,
            out TextMeshProUGUI mmTimerText,
            out TextMeshProUGUI mmPlayersText,
            out Button cancelMmBtn,
            out Button soloTestBtn);

        // Leaderboard Overlay (hidden by default, bound in LeaderboardPanelController.Awake)
        CreateLeaderboardOverlay(canvasRect, theme, out LeaderboardPanelController leaderboardCtrl);

        // Settings Overlay (instantiated from Assets/Prefab/UI/SettingsMenuPanel.prefab)
        SettingsMenuController settingsCtrl = AttachMainMenuSettingsOverlay(canvasRect);

        // Wire SerializedObject on MainMenuUI
        var so = new SerializedObject(mainMenuUI);
        so.FindProperty("usernameText").objectReferenceValue = playerNameText;
        so.FindProperty("matchmakingPanel").objectReferenceValue = matchmakingPanel;
        so.FindProperty("matchmakingStatusText").objectReferenceValue = mmStatusText;
        so.FindProperty("matchmakingTimerText").objectReferenceValue = mmTimerText;
        so.FindProperty("matchmakingPlayersText").objectReferenceValue = mmPlayersText;
        so.FindProperty("cancelMatchmakingButton").objectReferenceValue = cancelMmBtn;
        so.FindProperty("soloTestButton").objectReferenceValue = soloTestBtn;
        so.FindProperty("leaderboardPanelController").objectReferenceValue = leaderboardCtrl;
        so.FindProperty("settingsMenuController").objectReferenceValue = settingsCtrl;
        so.ApplyModifiedPropertiesWithoutUndo();

        EditorUtility.SetDirty(mainMenuUI);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[ApplyGameUITheme] Applied Warm Sunset Minimalist Glass theme (with MatchmakingPanel + LeaderboardPanel + SettingsMenuPanel) to MainMenuUI.unity.");
    }

    private static void CreateMatchmakingOverlay(
        RectTransform parent,
        ThemeResources theme,
        out GameObject panelGo,
        out TextMeshProUGUI statusText,
        out TextMeshProUGUI timerText,
        out TextMeshProUGUI playersText,
        out Button cancelButton,
        out Button soloTestButton)
    {
        panelGo = new GameObject("MatchmakingPanel", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster), typeof(CanvasGroup));
        panelGo.transform.SetParent(parent, false);

        var panelRect = panelGo.GetComponent<RectTransform>();
        panelRect.anchorMin = Vector2.zero;
        panelRect.anchorMax = Vector2.one;
        panelRect.offsetMin = Vector2.zero;
        panelRect.offsetMax = Vector2.zero;

        var canvas = panelGo.GetComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = 5;

        var cg = panelGo.GetComponent<CanvasGroup>();
        cg.alpha = 1f;
        cg.interactable = true;
        cg.blocksRaycasts = true;

        // Dim Backdrop (#120B07 @ 78%)
        var backdropGo = new GameObject("Backdrop", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        backdropGo.transform.SetParent(panelRect, false);
        var backdropRect = backdropGo.GetComponent<RectTransform>();
        backdropRect.anchorMin = Vector2.zero;
        backdropRect.anchorMax = Vector2.one;
        backdropRect.offsetMin = Vector2.zero;
        backdropRect.offsetMax = Vector2.zero;
        var backdropImg = backdropGo.GetComponent<Image>();
        backdropImg.color = ColBackdropDim;
        backdropImg.raycastTarget = true;

        // Centered Glass Card (600x440)
        var cardGo = new GameObject("MatchmakingCard", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        cardGo.transform.SetParent(panelRect, false);
        var cardRect = cardGo.GetComponent<RectTransform>();
        cardRect.anchorMin = new Vector2(0.5f, 0.5f);
        cardRect.anchorMax = new Vector2(0.5f, 0.5f);
        cardRect.pivot = new Vector2(0.5f, 0.5f);
        cardRect.anchoredPosition = Vector2.zero;
        cardRect.sizeDelta = new Vector2(600f, 440f);

        var cardImg = cardGo.GetComponent<Image>();
        cardImg.sprite = theme.cardModalGlass;
        cardImg.type = Image.Type.Sliced;
        cardImg.pixelsPerUnitMultiplier = 1.5f;
        cardImg.color = Color.white;

        // Top Coral Accent Line
        var accentGo = new GameObject("TopAccent", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        accentGo.transform.SetParent(cardRect, false);
        var accentRect = accentGo.GetComponent<RectTransform>();
        accentRect.anchorMin = new Vector2(0.5f, 1f);
        accentRect.anchorMax = new Vector2(0.5f, 1f);
        accentRect.pivot = new Vector2(0.5f, 0.5f);
        accentRect.anchoredPosition = new Vector2(0f, -32f);
        accentRect.sizeDelta = new Vector2(64f, 4f);
        var accentImg = accentGo.GetComponent<Image>();
        accentImg.color = ColCoralSoft;
        accentImg.raycastTarget = false;

        // Title ("MATCHMAKING")
        CreateHeading(cardRect, "MatchmakingTitleText", "MATCHMAKING", theme.fontBold, 34f, 8f, yOffset: 152f);

        // Status ("Searching for players...")
        statusText = CreateMatchmakingLabel(cardRect, "MatchmakingStatusText", "Searching for players...",
            theme.fontMedium, 20f, ColStatusWarm, yOffset: 94f, size: new Vector2(520f, 36f));

        // Elapsed Timer ("00:00")
        timerText = CreateMatchmakingLabel(cardRect, "MatchmakingTimerText", "00:00",
            theme.fontBold, 44f, ColCoralAccent, yOffset: 30f, size: new Vector2(360f, 60f));

        // Players Pill Badge ("1 / 2 Players")
        var pillGo = new GameObject("PlayersPill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        pillGo.transform.SetParent(cardRect, false);
        var pillRect = pillGo.GetComponent<RectTransform>();
        pillRect.anchorMin = new Vector2(0.5f, 0.5f);
        pillRect.anchorMax = new Vector2(0.5f, 0.5f);
        pillRect.pivot = new Vector2(0.5f, 0.5f);
        pillRect.anchoredPosition = new Vector2(0f, -36f);
        pillRect.sizeDelta = new Vector2(280f, 48f);
        var pillImg = pillGo.GetComponent<Image>();
        pillImg.sprite = theme.pillFrosted;
        pillImg.type = Image.Type.Sliced;
        pillImg.pixelsPerUnitMultiplier = 128f / 48f;
        pillImg.color = new Color(1f, 1f, 1f, 0.85f);
        pillImg.raycastTarget = false;

        playersText = CreateMatchmakingLabel(pillRect, "MatchmakingPlayersText", "0 / 2 Players",
            theme.fontBold, 20f, ColTextPrimary, yOffset: 0f, size: new Vector2(260f, 40f));

        // Cancel Button (bound at runtime by MainMenuUI.Start)
        cancelButton = CreateOutlineButton(cardRect, "CancelMatchmakingButton", "CANCEL", 260f, 64f, theme, yOffset: -116f);

        // Subtle Solo Test link for single-PC dev verification (bound at runtime by MainMenuUI.Start)
        soloTestButton = CreateLinkButton(cardRect, "SoloTestButton", "Solo Test (1P)", 220f, 38f, theme, yOffset: -178f);

        panelGo.SetActive(false);
    }

    private static void CreateLeaderboardOverlay(
        RectTransform parent,
        ThemeResources theme,
        out LeaderboardPanelController controller)
    {
        var panelGo = new GameObject("LeaderboardPanel", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster), typeof(CanvasGroup), typeof(LeaderboardPanelController));
        panelGo.transform.SetParent(parent, false);

        var panelRect = panelGo.GetComponent<RectTransform>();
        panelRect.anchorMin = Vector2.zero;
        panelRect.anchorMax = Vector2.one;
        panelRect.offsetMin = Vector2.zero;
        panelRect.offsetMax = Vector2.zero;

        var canvas = panelGo.GetComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = 6;

        var cg = panelGo.GetComponent<CanvasGroup>();
        cg.alpha = 1f;
        cg.interactable = true;
        cg.blocksRaycasts = true;

        // Dim Backdrop (#120B07 @ 78%)
        var backdropGo = new GameObject("Backdrop", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        backdropGo.transform.SetParent(panelRect, false);
        var backdropRect = backdropGo.GetComponent<RectTransform>();
        backdropRect.anchorMin = Vector2.zero;
        backdropRect.anchorMax = Vector2.one;
        backdropRect.offsetMin = Vector2.zero;
        backdropRect.offsetMax = Vector2.zero;
        var backdropImg = backdropGo.GetComponent<Image>();
        backdropImg.color = ColBackdropDim;
        backdropImg.raycastTarget = true;

        // Glass Modal Card (860x640)
        var cardGo = new GameObject("LeaderboardCard", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        cardGo.transform.SetParent(panelRect, false);
        var cardRect = cardGo.GetComponent<RectTransform>();
        cardRect.anchorMin = new Vector2(0.5f, 0.5f);
        cardRect.anchorMax = new Vector2(0.5f, 0.5f);
        cardRect.pivot = new Vector2(0.5f, 0.5f);
        cardRect.anchoredPosition = Vector2.zero;
        cardRect.sizeDelta = new Vector2(860f, 640f);

        var cardImg = cardGo.GetComponent<Image>();
        cardImg.sprite = theme.cardModalGlass;
        cardImg.type = Image.Type.Sliced;
        cardImg.pixelsPerUnitMultiplier = 1.5f;
        cardImg.color = Color.white;

        // Top Coral Accent Line
        var accentGo = new GameObject("TopAccent", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        accentGo.transform.SetParent(cardRect, false);
        var accentRect = accentGo.GetComponent<RectTransform>();
        accentRect.anchorMin = new Vector2(0.5f, 1f);
        accentRect.anchorMax = new Vector2(0.5f, 1f);
        accentRect.pivot = new Vector2(0.5f, 0.5f);
        accentRect.anchoredPosition = new Vector2(0f, -28f);
        accentRect.sizeDelta = new Vector2(72f, 4f);
        var accentImg = accentGo.GetComponent<Image>();
        accentImg.color = ColCoralSoft;
        accentImg.raycastTarget = false;

        // Heading & Season Subtitle
        CreateHeading(cardRect, "LeaderboardTitleText", "LEADERBOARD", theme.fontBold, 34f, 8f, yOffset: 258f);
        TextMeshProUGUI subtitleTmp = CreateMatchmakingLabel(cardRect, "SeasonSubtitleText", "SEASON 1 • DEATHMATCH • TOP 20",
            theme.fontMedium, 17f, ColStatusWarm, yOffset: 214f, size: new Vector2(720f, 30f));
        subtitleTmp.overflowMode = TextOverflowModes.Truncate;

        // Mode Tabs (DEATHMATCH / TDM) + Refresh / Close Buttons
        // Tabs keep targetGraphic null on hover effect so LeaderboardPanelController owns active/inactive tab colors.
        Button dmTabBtn = CreatePillTabButton(cardRect, "DeathmatchTabButton", "DEATHMATCH", theme, new Vector2(-285f, 162f), new Vector2(180f, 42f), false, true, out Image dmTabBg);
        Button tdmTabBtn = CreatePillTabButton(cardRect, "TdmTabButton", "TDM", theme, new Vector2(-115f, 162f), new Vector2(130f, 42f), false, true, out Image tdmTabBg);
        Button refreshBtn = CreatePillTabButton(cardRect, "RefreshButton", "REFRESH", theme, new Vector2(165f, 162f), new Vector2(136f, 42f), false, false, out _);
        Button closeBtn = CreatePillTabButton(cardRect, "CloseButton", "CLOSE", theme, new Vector2(310f, 162f), new Vector2(126f, 42f), true, false, out _);

        // Column Headers (# | PLAYER | MMR | W / L)
        var headerGo = new GameObject("HeaderRow", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        headerGo.transform.SetParent(cardRect, false);
        var headerRect = headerGo.GetComponent<RectTransform>();
        headerRect.anchorMin = new Vector2(0.5f, 0.5f);
        headerRect.anchorMax = new Vector2(0.5f, 0.5f);
        headerRect.pivot = new Vector2(0.5f, 0.5f);
        headerRect.anchoredPosition = new Vector2(0f, 112f);
        headerRect.sizeDelta = new Vector2(780f, 34f);
        var headerImg = headerGo.GetComponent<Image>();
        headerImg.color = new Color(1f, 1f, 1f, 0.08f);
        headerImg.raycastTarget = false;

        CreateLeaderboardCell(headerRect, "RankHeader", "#", 12f, 80f, theme.fontBold, 15f, ColTextMuted, TextAlignmentOptions.Center);
        CreateLeaderboardCell(headerRect, "PlayerHeader", "PLAYER", 104f, 380f, theme.fontBold, 15f, ColTextMuted, TextAlignmentOptions.MidlineLeft);
        CreateLeaderboardCell(headerRect, "MmrHeader", "MMR", 496f, 120f, theme.fontBold, 15f, ColTextMuted, TextAlignmentOptions.Center);
        CreateLeaderboardCell(headerRect, "RecordHeader", "W / L", 628f, 136f, theme.fontBold, 15f, ColTextMuted, TextAlignmentOptions.Center);

        // ScrollRect Body
        var scrollGo = new GameObject("LeaderboardScroll", typeof(RectTransform), typeof(ScrollRect), typeof(Image));
        scrollGo.transform.SetParent(cardRect, false);
        var scrollRectTf = scrollGo.GetComponent<RectTransform>();
        scrollRectTf.anchorMin = new Vector2(0.5f, 0.5f);
        scrollRectTf.anchorMax = new Vector2(0.5f, 0.5f);
        scrollRectTf.pivot = new Vector2(0.5f, 0.5f);
        scrollRectTf.anchoredPosition = new Vector2(0f, -96f);
        scrollRectTf.sizeDelta = new Vector2(780f, 368f);

        var scrollBg = scrollGo.GetComponent<Image>();
        scrollBg.color = new Color(0.05f, 0.03f, 0.02f, 0.30f);

        var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
        viewportGo.transform.SetParent(scrollRectTf, false);
        var viewportRect = viewportGo.GetComponent<RectTransform>();
        viewportRect.anchorMin = Vector2.zero;
        viewportRect.anchorMax = Vector2.one;
        viewportRect.offsetMin = new Vector2(4f, 4f);
        viewportRect.offsetMax = new Vector2(-4f, -4f);

        var contentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        contentGo.transform.SetParent(viewportRect, false);
        var contentRect = contentGo.GetComponent<RectTransform>();
        contentRect.anchorMin = new Vector2(0f, 1f);
        contentRect.anchorMax = new Vector2(1f, 1f);
        contentRect.pivot = new Vector2(0.5f, 1f);
        contentRect.anchoredPosition = Vector2.zero;
        contentRect.sizeDelta = new Vector2(0f, 0f);

        var vlg = contentGo.GetComponent<VerticalLayoutGroup>();
        vlg.spacing = 6f;
        vlg.padding = new RectOffset(4, 4, 4, 4);
        vlg.childAlignment = TextAnchor.UpperCenter;
        vlg.childControlWidth = true;
        vlg.childControlHeight = false;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        var csf = contentGo.GetComponent<ContentSizeFitter>();
        csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var scrollRect = scrollGo.GetComponent<ScrollRect>();
        scrollRect.content = contentRect;
        scrollRect.viewport = viewportRect;
        scrollRect.horizontal = false;
        scrollRect.vertical = true;
        scrollRect.movementType = ScrollRect.MovementType.Clamped;
        scrollRect.scrollSensitivity = 28f;

        // Inactive RowTemplate
        var rowGo = new GameObject("RowTemplate", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
        rowGo.transform.SetParent(contentRect, false);
        var rowRect = rowGo.GetComponent<RectTransform>();
        rowRect.sizeDelta = new Vector2(0f, 44f);
        var rowLe = rowGo.GetComponent<LayoutElement>();
        rowLe.preferredHeight = 44f;
        rowLe.minHeight = 44f;
        var rowBg = rowGo.GetComponent<Image>();
        rowBg.color = new Color(1f, 1f, 1f, 0.06f);
        rowBg.raycastTarget = false;

        CreateLeaderboardCell(rowRect, "RankText", "#1", 12f, 80f, theme.fontBold, 17f, ColTextPrimary, TextAlignmentOptions.Center);
        CreateLeaderboardCell(rowRect, "PlayerText", "Player", 104f, 380f, theme.fontMedium, 17f, ColTextPrimary, TextAlignmentOptions.MidlineLeft);
        CreateLeaderboardCell(rowRect, "MmrText", "1000", 496f, 120f, theme.fontBold, 17f, ColTextPrimary, TextAlignmentOptions.Center);
        CreateLeaderboardCell(rowRect, "RecordText", "0 / 0", 628f, 136f, theme.fontMedium, 17f, ColTextPrimary, TextAlignmentOptions.Center);
        rowGo.SetActive(false);

        // Centered Status Text inside Scroll Viewport
        var statusTmp = CreateMatchmakingLabel(viewportRect, "StatusText", "Loading...",
            theme.fontMedium, 19f, ColStatusWarm, yOffset: 0f, size: new Vector2(720f, 44f));
        statusTmp.overflowMode = TextOverflowModes.Truncate;

        controller = panelGo.GetComponent<LeaderboardPanelController>();
        var lbSo = new SerializedObject(controller);
        lbSo.FindProperty("panelRoot").objectReferenceValue = panelGo;
        lbSo.FindProperty("seasonSubtitleText").objectReferenceValue = subtitleTmp;
        lbSo.FindProperty("statusText").objectReferenceValue = statusTmp;
        lbSo.FindProperty("deathmatchTabButton").objectReferenceValue = dmTabBtn;
        lbSo.FindProperty("tdmTabButton").objectReferenceValue = tdmTabBtn;
        lbSo.FindProperty("deathmatchTabBg").objectReferenceValue = dmTabBg;
        lbSo.FindProperty("tdmTabBg").objectReferenceValue = tdmTabBg;
        lbSo.FindProperty("refreshButton").objectReferenceValue = refreshBtn;
        lbSo.FindProperty("closeButton").objectReferenceValue = closeBtn;
        lbSo.FindProperty("rowsContainer").objectReferenceValue = contentRect;
        lbSo.FindProperty("scrollRect").objectReferenceValue = scrollRect;
        lbSo.FindProperty("rowTemplate").objectReferenceValue = rowGo;
        lbSo.ApplyModifiedPropertiesWithoutUndo();

        panelGo.SetActive(false);
    }

    private static SettingsMenuController AttachMainMenuSettingsOverlay(RectTransform parent)
    {
        GameObject prefab = ApplyTrainingGroundUI.EnsureSettingsMenuPrefabUpToDate();
        if (prefab == null)
        {
            Debug.LogWarning("[ApplyGameUITheme] Không thể tạo hoặc nạp 'Assets/Prefab/UI/SettingsMenuPanel.prefab'. Hãy chạy Tools/UI/Build SettingsMenuPanel Prefab Only để kiểm tra.");
            return null;
        }

        GameObject instance = PrefabUtility.InstantiatePrefab(prefab, parent) as GameObject;
        if (instance == null)
            instance = Object.Instantiate(prefab, parent);
        instance.name = "SettingsMenuPanel";

        var canvas = instance.GetComponent<Canvas>();
        if (canvas == null) canvas = instance.AddComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = 7;

        if (instance.GetComponent<GraphicRaycaster>() == null)
            instance.AddComponent<GraphicRaycaster>();

        var cg = instance.GetComponent<CanvasGroup>();
        if (cg != null)
        {
            cg.alpha = 0f;
            cg.interactable = false;
            cg.blocksRaycasts = false;
        }

        return instance.GetComponent<SettingsMenuController>();
    }

    private static Button CreatePillTabButton(
        RectTransform parent,
        string name,
        string labelText,
        ThemeResources theme,
        Vector2 anchoredPos,
        Vector2 size,
        bool useOutlineStyle,
        bool keepCustomBgColor,
        out Image bgImg)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(UIButtonHoverEffect));
        go.transform.SetParent(parent, false);

        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = anchoredPos;
        rect.sizeDelta = size;

        bgImg = go.GetComponent<Image>();
        bgImg.sprite = useOutlineStyle ? theme.pillOutline : theme.pillSolidSoft;
        bgImg.type = Image.Type.Sliced;
        bgImg.pixelsPerUnitMultiplier = 128f / size.y;
        bgImg.color = useOutlineStyle ? ColOutlineIdle : ColSecondaryIdle;

        var btn = go.GetComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.targetGraphic = bgImg;

        var lblGo = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        lblGo.transform.SetParent(rect, false);
        var lblRect = lblGo.GetComponent<RectTransform>();
        lblRect.anchorMin = Vector2.zero;
        lblRect.anchorMax = Vector2.one;
        lblRect.offsetMin = Vector2.zero;
        lblRect.offsetMax = Vector2.zero;

        var tmp = lblGo.GetComponent<TextMeshProUGUI>();
        tmp.font = theme.fontBold;
        tmp.fontSize = 15f;
        tmp.fontStyle = FontStyles.Bold;
        tmp.characterSpacing = 1.5f;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Truncate;
        tmp.color = ColTextPrimary;
        tmp.text = labelText;
        tmp.raycastTarget = false;

        Color idleBg = useOutlineStyle ? ColOutlineIdle : ColSecondaryIdle;
        Color hoverBg = useOutlineStyle ? ColOutlineHover : ColSecondaryHover;
        ConfigureHoverEffect(go.GetComponent<UIButtonHoverEffect>(),
            keepCustomBgColor ? null : bgImg,
            tmp,
            idleBg, hoverBg, ColOutlinePressed, ColButtonDisabled,
            ColTextPrimary, ColTextPrimary, new Color(1f, 1f, 1f, 0.45f));

        return btn;
    }

    private static TextMeshProUGUI CreateLeaderboardCell(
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

    private static TextMeshProUGUI CreateMatchmakingLabel(
        RectTransform parent,
        string name,
        string defaultText,
        TMP_FontAsset font,
        float fontSize,
        Color color,
        float yOffset,
        Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(0f, yOffset);
        rect.sizeDelta = size;

        var tmp = go.GetComponent<TextMeshProUGUI>();
        tmp.font = font;
        tmp.fontSize = fontSize;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.color = color;
        tmp.text = defaultText;
        tmp.raycastTarget = false;
        return tmp;
    }

    // ==================== UI FACTORY HELPERS ====================

    private static GameObject CreateResponsiveCanvas(string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.pixelPerfect = false;

        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        return go;
    }

    private static void CreateFullscreenBackground(RectTransform parent, Sprite bgSprite)
    {
        var go = new GameObject("Background", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        var img = go.GetComponent<Image>();
        img.sprite = bgSprite;
        img.type = Image.Type.Simple;
        img.preserveAspect = false;
        img.color = Color.white;
        img.raycastTarget = false;
    }

    private static GameObject CreateFormGroup(RectTransform parent, string name, bool active)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        var cg = go.GetComponent<CanvasGroup>();
        cg.alpha = active ? 1f : 0f;
        cg.interactable = active;
        cg.blocksRaycasts = active;

        go.SetActive(active);
        return go;
    }

    private static void CreateStepper(RectTransform parent, ThemeResources theme, int activeIndex, float yOffset)
    {
        var stepperGo = new GameObject("Stepper", typeof(RectTransform));
        stepperGo.transform.SetParent(parent, false);
        var rect = stepperGo.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(0f, yOffset);
        rect.sizeDelta = new Vector2(460f, 44f);

        float[] dotX = { -195f, 0f, 195f };

        // Thin horizontal connector lines between dots
        for (int i = 0; i < 2; i++)
        {
            var lineGo = new GameObject($"Line_{i}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            lineGo.transform.SetParent(rect, false);
            var lr = lineGo.GetComponent<RectTransform>();
            lr.anchorMin = new Vector2(0.5f, 0.5f);
            lr.anchorMax = new Vector2(0.5f, 0.5f);
            lr.pivot = new Vector2(0.5f, 0.5f);
            lr.anchoredPosition = new Vector2((dotX[i] + dotX[i + 1]) * 0.5f, 0f);
            lr.sizeDelta = new Vector2(138f, 1.5f);
            var li = lineGo.GetComponent<Image>();
            li.color = new Color(1f, 1f, 1f, 0.34f);
            li.raycastTarget = false;
        }

        // 3 Stepper Dots + Ring on active
        for (int i = 0; i < 3; i++)
        {
            if (i == activeIndex)
            {
                var ringGo = new GameObject($"Ring_{i}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                ringGo.transform.SetParent(rect, false);
                var rr = ringGo.GetComponent<RectTransform>();
                rr.anchorMin = new Vector2(0.5f, 0.5f);
                rr.anchorMax = new Vector2(0.5f, 0.5f);
                rr.pivot = new Vector2(0.5f, 0.5f);
                rr.anchoredPosition = new Vector2(dotX[i], 0f);
                rr.sizeDelta = new Vector2(36f, 36f);
                var ri = ringGo.GetComponent<Image>();
                ri.sprite = theme.ringCircle;
                ri.color = new Color(1f, 1f, 1f, 0.72f);
                ri.raycastTarget = false;
            }

            var dotGo = new GameObject($"Dot_{i}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            dotGo.transform.SetParent(rect, false);
            var dr = dotGo.GetComponent<RectTransform>();
            dr.anchorMin = new Vector2(0.5f, 0.5f);
            dr.anchorMax = new Vector2(0.5f, 0.5f);
            dr.pivot = new Vector2(0.5f, 0.5f);
            dr.anchoredPosition = new Vector2(dotX[i], 0f);
            dr.sizeDelta = i == activeIndex ? new Vector2(8f, 8f) : new Vector2(7f, 7f);
            var di = dotGo.GetComponent<Image>();
            di.sprite = theme.dotCircle;
            di.color = i == activeIndex ? ColTextPrimary : new Color(1f, 1f, 1f, 0.80f);
            di.raycastTarget = false;
        }
    }

    private static TextMeshProUGUI CreateHeading(RectTransform parent, string name, string text,
        TMP_FontAsset font, float fontSize, float charSpacing, float yOffset)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(0f, yOffset);
        rect.sizeDelta = new Vector2(760f, 64f);

        var tmp = go.GetComponent<TextMeshProUGUI>();
        tmp.font = font;
        tmp.fontSize = fontSize;
        tmp.fontStyle = FontStyles.Bold;
        tmp.characterSpacing = charSpacing;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.color = ColTextPrimary;
        tmp.text = text;
        tmp.raycastTarget = false;
        return tmp;
    }

    private static TextMeshProUGUI CreateSubtitle(RectTransform parent, string name, string text,
        TMP_FontAsset font, float fontSize, float yOffset)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(0f, yOffset);
        rect.sizeDelta = new Vector2(620f, 44f);

        var tmp = go.GetComponent<TextMeshProUGUI>();
        tmp.font = font;
        tmp.fontSize = fontSize;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.Normal;
        tmp.color = new Color(1f, 1f, 1f, 0.72f);
        tmp.text = text;
        tmp.raycastTarget = false;
        return tmp;
    }

    private static TMP_InputField CreateFrostedInput(
        RectTransform parent,
        string name,
        string placeholderText,
        Sprite iconSprite,
        TMP_InputField.ContentType contentType,
        int charLimit,
        ThemeResources theme,
        float yOffset)
    {
        const float width = 520f;
        const float height = 78f;

        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(TMP_InputField), typeof(UIInputFocusEffect));
        go.transform.SetParent(parent, false);

        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(0f, yOffset);
        rect.sizeDelta = new Vector2(width, height);

        var bgImg = go.GetComponent<Image>();
        bgImg.sprite = theme.pillFrosted;
        bgImg.type = Image.Type.Sliced;
        bgImg.pixelsPerUnitMultiplier = 128f / height;
        bgImg.color = ColInputIdle;

        // Left thin-line icon
        var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        iconGo.transform.SetParent(rect, false);
        var iconRect = iconGo.GetComponent<RectTransform>();
        iconRect.anchorMin = new Vector2(0f, 0.5f);
        iconRect.anchorMax = new Vector2(0f, 0.5f);
        iconRect.pivot = new Vector2(0.5f, 0.5f);
        iconRect.anchoredPosition = new Vector2(46f, 0f);
        iconRect.sizeDelta = new Vector2(30f, 30f);

        var iconImg = iconGo.GetComponent<Image>();
        iconImg.sprite = iconSprite;
        iconImg.preserveAspect = true;
        iconImg.color = ColIconIdle;
        iconImg.raycastTarget = false;

        // Text Area with RectMask2D
        var textAreaGo = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
        textAreaGo.transform.SetParent(rect, false);
        var textAreaRect = textAreaGo.GetComponent<RectTransform>();
        textAreaRect.anchorMin = Vector2.zero;
        textAreaRect.anchorMax = Vector2.one;
        textAreaRect.offsetMin = new Vector2(86f, 10f);
        textAreaRect.offsetMax = new Vector2(-32f, -10f);

        // Placeholder
        var phGo = new GameObject("Placeholder", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        phGo.transform.SetParent(textAreaRect, false);
        var phRect = phGo.GetComponent<RectTransform>();
        phRect.anchorMin = Vector2.zero;
        phRect.anchorMax = Vector2.one;
        phRect.offsetMin = Vector2.zero;
        phRect.offsetMax = Vector2.zero;

        var phTmp = phGo.GetComponent<TextMeshProUGUI>();
        phTmp.font = theme.fontMedium;
        phTmp.fontSize = 23f;
        phTmp.alignment = TextAlignmentOptions.MidlineLeft;
        phTmp.textWrappingMode = TextWrappingModes.NoWrap;
        phTmp.overflowMode = TextOverflowModes.Overflow;
        phTmp.color = new Color(1f, 1f, 1f, 0.72f);
        phTmp.text = placeholderText;
        phTmp.raycastTarget = false;

        // Input Text
        var txtGo = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        txtGo.transform.SetParent(textAreaRect, false);
        var txtRect = txtGo.GetComponent<RectTransform>();
        txtRect.anchorMin = Vector2.zero;
        txtRect.anchorMax = Vector2.one;
        txtRect.offsetMin = Vector2.zero;
        txtRect.offsetMax = Vector2.zero;

        var txtTmp = txtGo.GetComponent<TextMeshProUGUI>();
        txtTmp.font = theme.fontMedium;
        txtTmp.fontSize = 23f;
        txtTmp.alignment = TextAlignmentOptions.MidlineLeft;
        txtTmp.textWrappingMode = TextWrappingModes.NoWrap;
        txtTmp.overflowMode = TextOverflowModes.Overflow;
        txtTmp.color = ColTextPrimary;
        txtTmp.text = "";
        txtTmp.raycastTarget = false;

        // Configure TMP_InputField
        var input = go.GetComponent<TMP_InputField>();
        input.transition = Selectable.Transition.None;
        input.targetGraphic = bgImg;
        input.textViewport = textAreaRect;
        input.textComponent = txtTmp;
        input.placeholder = phTmp;
        input.fontAsset = theme.fontMedium;
        input.pointSize = 23f;
        input.contentType = contentType;
        input.asteriskChar = '\u2022';
        input.characterLimit = charLimit;
        input.customCaretColor = true;
        input.caretColor = new Color(1f, 0.96f, 0.94f, 1f);
        input.selectionColor = new Color(0.965f, 0.580f, 0.463f, 0.35f);

        // Configure UIInputFocusEffect via SerializedObject
        var focusEffect = go.GetComponent<UIInputFocusEffect>();
        var eso = new SerializedObject(focusEffect);
        eso.FindProperty("backgroundGraphic").objectReferenceValue = bgImg;
        eso.FindProperty("iconGraphic").objectReferenceValue = iconImg;
        eso.FindProperty("idleBgColor").colorValue = ColInputIdle;
        eso.FindProperty("hoverBgColor").colorValue = ColInputHover;
        eso.FindProperty("focusBgColor").colorValue = ColInputFocus;
        eso.FindProperty("idleIconColor").colorValue = ColIconIdle;
        eso.FindProperty("focusIconColor").colorValue = ColIconFocus;
        eso.ApplyModifiedPropertiesWithoutUndo();

        return input;
    }

    private static Button CreateOutlineButton(
        RectTransform parent,
        string name,
        string labelText,
        float width,
        float height,
        ThemeResources theme,
        float yOffset)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(UIButtonHoverEffect));
        go.transform.SetParent(parent, false);

        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(0f, yOffset);
        rect.sizeDelta = new Vector2(width, height);

        var img = go.GetComponent<Image>();
        img.sprite = theme.pillOutline;
        img.type = Image.Type.Sliced;
        img.pixelsPerUnitMultiplier = 128f / height;
        img.color = ColOutlineIdle;

        var btn = go.GetComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.targetGraphic = img;

        var lblGo = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        lblGo.transform.SetParent(rect, false);
        var lblRect = lblGo.GetComponent<RectTransform>();
        lblRect.anchorMin = Vector2.zero;
        lblRect.anchorMax = Vector2.one;
        lblRect.offsetMin = Vector2.zero;
        lblRect.offsetMax = Vector2.zero;

        var tmp = lblGo.GetComponent<TextMeshProUGUI>();
        tmp.font = theme.fontBold;
        tmp.fontSize = 23f;
        tmp.fontStyle = FontStyles.Bold;
        tmp.characterSpacing = 1.5f;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.color = ColTextPrimary;
        tmp.text = labelText;
        tmp.raycastTarget = false;

        ConfigureHoverEffect(go.GetComponent<UIButtonHoverEffect>(), img, tmp,
            ColOutlineIdle, ColOutlineHover, ColOutlinePressed, ColButtonDisabled,
            ColTextPrimary, ColTextPrimary, new Color(1f, 1f, 1f, 0.45f));

        return btn;
    }

    private static Button CreateMenuActionButton(
        RectTransform parent,
        string name,
        string labelText,
        Sprite iconSprite,
        Sprite bgSprite,
        float width,
        float height,
        ThemeResources theme,
        float yOffset,
        Color idleCol,
        Color hoverCol,
        Color pressedCol,
        Color idleLabelCol,
        Color hoverLabelCol)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(UIButtonHoverEffect));
        go.transform.SetParent(parent, false);

        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(0f, yOffset);
        rect.sizeDelta = new Vector2(width, height);

        var img = go.GetComponent<Image>();
        img.sprite = bgSprite;
        img.type = Image.Type.Sliced;
        img.pixelsPerUnitMultiplier = 128f / height;
        img.color = idleCol;

        var btn = go.GetComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.targetGraphic = img;

        // Subtle left icon inside pill
        var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        iconGo.transform.SetParent(rect, false);
        var iconRect = iconGo.GetComponent<RectTransform>();
        iconRect.anchorMin = new Vector2(0f, 0.5f);
        iconRect.anchorMax = new Vector2(0f, 0.5f);
        iconRect.pivot = new Vector2(0.5f, 0.5f);
        iconRect.anchoredPosition = new Vector2(44f, 0f);
        iconRect.sizeDelta = new Vector2(26f, 26f);

        var iconImg = iconGo.GetComponent<Image>();
        iconImg.sprite = iconSprite;
        iconImg.preserveAspect = true;
        iconImg.color = new Color(1f, 1f, 1f, 0.82f);
        iconImg.raycastTarget = false;

        // Centered Label
        var lblGo = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        lblGo.transform.SetParent(rect, false);
        var lblRect = lblGo.GetComponent<RectTransform>();
        lblRect.anchorMin = Vector2.zero;
        lblRect.anchorMax = Vector2.one;
        lblRect.offsetMin = Vector2.zero;
        lblRect.offsetMax = Vector2.zero;

        var tmp = lblGo.GetComponent<TextMeshProUGUI>();
        tmp.font = theme.fontBold;
        tmp.fontSize = 22f;
        tmp.fontStyle = FontStyles.Bold;
        tmp.characterSpacing = 4f;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.color = idleLabelCol;
        tmp.text = labelText;
        tmp.raycastTarget = false;

        ConfigureHoverEffect(go.GetComponent<UIButtonHoverEffect>(), img, tmp,
            idleCol, hoverCol, pressedCol, ColButtonDisabled,
            idleLabelCol, hoverLabelCol, new Color(1f, 1f, 1f, 0.45f));

        return btn;
    }

    private static Button CreateLinkButton(
        RectTransform parent,
        string name,
        string text,
        float width,
        float height,
        ThemeResources theme,
        float yOffset,
        float xOffset = 0f)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(UIButtonHoverEffect));
        go.transform.SetParent(parent, false);

        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(xOffset, yOffset);
        rect.sizeDelta = new Vector2(width, height);

        // Transparent hit target so link is comfortable to click
        var hitImg = go.GetComponent<Image>();
        hitImg.color = new Color(1f, 1f, 1f, 0f);

        var btn = go.GetComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.targetGraphic = hitImg;

        var lblGo = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        lblGo.transform.SetParent(rect, false);
        var lblRect = lblGo.GetComponent<RectTransform>();
        lblRect.anchorMin = Vector2.zero;
        lblRect.anchorMax = Vector2.one;
        lblRect.offsetMin = Vector2.zero;
        lblRect.offsetMax = Vector2.zero;

        var tmp = lblGo.GetComponent<TextMeshProUGUI>();
        tmp.font = theme.fontMedium;
        tmp.fontSize = 19f;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.color = ColTextMuted;
        tmp.text = text;
        tmp.raycastTarget = false;

        ConfigureHoverEffect(go.GetComponent<UIButtonHoverEffect>(), hitImg, tmp,
            new Color(1f, 1f, 1f, 0f), new Color(1f, 1f, 1f, 0f), new Color(1f, 1f, 1f, 0f), new Color(1f, 1f, 1f, 0f),
            ColTextMuted, ColCoralAccent, ColTextSubtle,
            hoverScale: 1.03f, pressedScale: 0.97f);

        return btn;
    }

    private static void CreateLoginFooterLinks(RectTransform parent, ThemeResources theme, float yOffset,
        out Button forgotBtn, out Button registerBtn)
    {
        forgotBtn = CreateLinkButton(parent, "ForgotPasswordLinkButton", "Forgot Password?", 210f, 44f, theme, yOffset, xOffset: -120f);

        // Subtle separator dot
        var dotGo = new GameObject("LinkSeparator", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        dotGo.transform.SetParent(parent, false);
        var dotRect = dotGo.GetComponent<RectTransform>();
        dotRect.anchorMin = new Vector2(0.5f, 0.5f);
        dotRect.anchorMax = new Vector2(0.5f, 0.5f);
        dotRect.pivot = new Vector2(0.5f, 0.5f);
        dotRect.anchoredPosition = new Vector2(0f, yOffset);
        dotRect.sizeDelta = new Vector2(5f, 5f);
        var dotImg = dotGo.GetComponent<Image>();
        dotImg.sprite = theme.dotCircle;
        dotImg.color = new Color(1f, 1f, 1f, 0.45f);
        dotImg.raycastTarget = false;

        registerBtn = CreateLinkButton(parent, "SwitchToRegisterButton", "Create Account", 200f, 44f, theme, yOffset, xOffset: 118f);
    }

    private static TextMeshProUGUI CreateStatusText(RectTransform parent, TMP_FontAsset font)
    {
        var go = new GameObject("StatusText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0f);
        rect.anchorMax = new Vector2(0.5f, 0f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(0f, 78f);
        rect.sizeDelta = new Vector2(860f, 48f);

        var tmp = go.GetComponent<TextMeshProUGUI>();
        tmp.font = font;
        tmp.fontSize = 20f;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.Normal;
        tmp.color = ColStatusWarm;
        tmp.text = "";
        tmp.raycastTarget = false;
        return tmp;
    }

    private static void CreateMessageBoxPopup(
        RectTransform parent,
        ThemeResources theme,
        out GameObject panelGo,
        out TextMeshProUGUI messageText,
        out Button confirmButton)
    {
        panelGo = new GameObject("MessageBoxPanel", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster), typeof(CanvasGroup));
        panelGo.transform.SetParent(parent, false);
        var panelRect = panelGo.GetComponent<RectTransform>();
        panelRect.anchorMin = Vector2.zero;
        panelRect.anchorMax = Vector2.one;
        panelRect.offsetMin = Vector2.zero;
        panelRect.offsetMax = Vector2.zero;

        var canvas = panelGo.GetComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = 0;

        var cg = panelGo.GetComponent<CanvasGroup>();
        cg.alpha = 0f;
        cg.interactable = false;
        cg.blocksRaycasts = false;

        // Dim Backdrop
        var backdropGo = new GameObject("Backdrop", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        backdropGo.transform.SetParent(panelRect, false);
        var backdropRect = backdropGo.GetComponent<RectTransform>();
        backdropRect.anchorMin = Vector2.zero;
        backdropRect.anchorMax = Vector2.one;
        backdropRect.offsetMin = Vector2.zero;
        backdropRect.offsetMax = Vector2.zero;
        var backdropImg = backdropGo.GetComponent<Image>();
        backdropImg.color = ColBackdropDim;
        backdropImg.raycastTarget = true;

        // Centered DialogCard (600x360)
        var cardGo = new GameObject("DialogCard", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        cardGo.transform.SetParent(panelRect, false);
        var cardRect = cardGo.GetComponent<RectTransform>();
        cardRect.anchorMin = new Vector2(0.5f, 0.5f);
        cardRect.anchorMax = new Vector2(0.5f, 0.5f);
        cardRect.pivot = new Vector2(0.5f, 0.5f);
        cardRect.anchoredPosition = Vector2.zero;
        cardRect.sizeDelta = new Vector2(600f, 360f);

        var cardImg = cardGo.GetComponent<Image>();
        cardImg.sprite = theme.cardModalGlass;
        cardImg.type = Image.Type.Sliced;
        cardImg.pixelsPerUnitMultiplier = 1.5f;
        cardImg.color = Color.white;

        // Top Accent Line
        var accentGo = new GameObject("TopAccent", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        accentGo.transform.SetParent(cardRect, false);
        var accentRect = accentGo.GetComponent<RectTransform>();
        accentRect.anchorMin = new Vector2(0.5f, 1f);
        accentRect.anchorMax = new Vector2(0.5f, 1f);
        accentRect.pivot = new Vector2(0.5f, 0.5f);
        accentRect.anchoredPosition = new Vector2(0f, -34f);
        accentRect.sizeDelta = new Vector2(56f, 3f);
        var accentImg = accentGo.GetComponent<Image>();
        accentImg.color = ColCoralSoft;
        accentImg.raycastTarget = false;

        // MessageBoxText
        var textGo = new GameObject("MessageBoxText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        textGo.transform.SetParent(cardRect, false);
        var textRect = textGo.GetComponent<RectTransform>();
        textRect.anchorMin = new Vector2(0.5f, 0.5f);
        textRect.anchorMax = new Vector2(0.5f, 0.5f);
        textRect.pivot = new Vector2(0.5f, 0.5f);
        textRect.anchoredPosition = new Vector2(0f, 36f);
        textRect.sizeDelta = new Vector2(512f, 168f);

        messageText = textGo.GetComponent<TextMeshProUGUI>();
        messageText.font = theme.fontMedium;
        messageText.fontSize = 22f;
        messageText.alignment = TextAlignmentOptions.Center;
        messageText.textWrappingMode = TextWrappingModes.Normal;
        messageText.lineSpacing = 6f;
        messageText.color = ColTextPrimary;
        messageText.text = "";
        messageText.raycastTarget = false;

        // MessageBoxConfirmButton (ZERO persistent OnClick - bound in LoginUI.Start)
        confirmButton = CreateOutlineButton(cardRect, "MessageBoxConfirmButton", "OK", 240f, 64f, theme, yOffset: -108f);

        panelGo.SetActive(false);
    }

    private static TextMeshProUGUI CreatePlayerBadge(RectTransform parent, ThemeResources theme, float yOffset)
    {
        const float width = 360f;
        const float height = 56f;

        var badgeGo = new GameObject("PlayerBadge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        badgeGo.transform.SetParent(parent, false);
        var badgeRect = badgeGo.GetComponent<RectTransform>();
        badgeRect.anchorMin = new Vector2(0.5f, 0.5f);
        badgeRect.anchorMax = new Vector2(0.5f, 0.5f);
        badgeRect.pivot = new Vector2(0.5f, 0.5f);
        badgeRect.anchoredPosition = new Vector2(0f, yOffset);
        badgeRect.sizeDelta = new Vector2(width, height);

        var badgeImg = badgeGo.GetComponent<Image>();
        badgeImg.sprite = theme.pillFrosted;
        badgeImg.type = Image.Type.Sliced;
        badgeImg.pixelsPerUnitMultiplier = 128f / height;
        badgeImg.color = new Color(1f, 1f, 1f, 0.85f);
        badgeImg.raycastTarget = false;

        // User icon
        var iconGo = new GameObject("UserIcon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        iconGo.transform.SetParent(badgeRect, false);
        var iconRect = iconGo.GetComponent<RectTransform>();
        iconRect.anchorMin = new Vector2(0f, 0.5f);
        iconRect.anchorMax = new Vector2(0f, 0.5f);
        iconRect.pivot = new Vector2(0.5f, 0.5f);
        iconRect.anchoredPosition = new Vector2(34f, 0f);
        iconRect.sizeDelta = new Vector2(24f, 24f);
        var iconImg = iconGo.GetComponent<Image>();
        iconImg.sprite = theme.iconUser;
        iconImg.preserveAspect = true;
        iconImg.color = new Color(1f, 1f, 1f, 0.85f);
        iconImg.raycastTarget = false;

        // PlayerNameDisplay
        var nameGo = new GameObject("PlayerNameDisplay", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        nameGo.transform.SetParent(badgeRect, false);
        var nameRect = nameGo.GetComponent<RectTransform>();
        nameRect.anchorMin = Vector2.zero;
        nameRect.anchorMax = Vector2.one;
        nameRect.offsetMin = new Vector2(58f, 4f);
        nameRect.offsetMax = new Vector2(-24f, -4f);

        var nameTmp = nameGo.GetComponent<TextMeshProUGUI>();
        nameTmp.font = theme.fontMedium;
        nameTmp.fontSize = 20f;
        nameTmp.alignment = TextAlignmentOptions.Center;
        nameTmp.textWrappingMode = TextWrappingModes.NoWrap;
        nameTmp.overflowMode = TextOverflowModes.Truncate;
        nameTmp.color = ColTextPrimary;
        nameTmp.text = "Player";
        nameTmp.raycastTarget = false;

        return nameTmp;
    }

    private static void ConfigureHoverEffect(
        UIButtonHoverEffect effect,
        Graphic targetGraphic,
        Graphic labelGraphic,
        Color idleColor,
        Color hoverColor,
        Color pressedColor,
        Color disabledColor,
        Color idleLabelColor,
        Color hoverLabelColor,
        Color disabledLabelColor,
        float hoverScale = 1.02f,
        float pressedScale = 0.985f)
    {
        var so = new SerializedObject(effect);
        so.FindProperty("targetGraphic").objectReferenceValue = targetGraphic;
        so.FindProperty("labelGraphic").objectReferenceValue = labelGraphic;
        so.FindProperty("idleColor").colorValue = idleColor;
        so.FindProperty("hoverColor").colorValue = hoverColor;
        so.FindProperty("pressedColor").colorValue = pressedColor;
        so.FindProperty("disabledColor").colorValue = disabledColor;
        so.FindProperty("idleLabelColor").colorValue = idleLabelColor;
        so.FindProperty("hoverLabelColor").colorValue = hoverLabelColor;
        so.FindProperty("disabledLabelColor").colorValue = disabledLabelColor;
        so.FindProperty("hoverScale").floatValue = hoverScale;
        so.FindProperty("pressedScale").floatValue = pressedScale;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    // ==================== VERIFICATION AUDIT ====================

    private static void VerifyAllScenesInternal()
    {
        bool okLogin = VerifySceneInternal(LoginScenePath, isLoginScene: true);
        bool okMenu = VerifySceneInternal(MainMenuScenePath, isLoginScene: false);

        if (okLogin && okMenu)
            Debug.Log("<color=#7CFF9B>[ApplyGameUITheme] AUDIT PASSED: LoginUI.unity and MainMenuUI.unity verified with 0 errors.</color>");
        else
            Debug.LogError("[ApplyGameUITheme] AUDIT FAILED: Check previous log lines for details.");
    }

    private static bool VerifySceneInternal(string scenePath, bool isLoginScene)
    {
        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        int issues = 0;

        // 1. Check Missing Scripts
        int missingScripts = 0;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                int count = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                if (count > 0)
                {
                    missingScripts += count;
                    Debug.LogError($"[Audit:{scene.name}] Missing script(s) ({count}) on {t.gameObject.name}");
                }
            }
        }
        if (missingScripts > 0) issues++;

        if (isLoginScene)
        {
            var loginUI = Object.FindFirstObjectByType<LoginUI>(FindObjectsInactive.Include);
            var auth = Object.FindFirstObjectByType<AuthManager>(FindObjectsInactive.Include);
            var nakama = Object.FindFirstObjectByType<NakamaManager>(FindObjectsInactive.Include);

            if (loginUI == null) { Debug.LogError("[Audit:LoginUI] Missing LoginUI component!"); issues++; }
            if (auth == null) { Debug.LogError("[Audit:LoginUI] Missing AuthManager component!"); issues++; }
            if (nakama == null) { Debug.LogError("[Audit:LoginUI] Missing NakamaManager component!"); issues++; }

            if (loginUI != null)
            {
                string[] requiredFields =
                {
                    "loginEmailInput", "loginPasswordInput", "loginButton", "loginFormGroup",
                    "registerEmailInput", "registerUsernameInput", "registerPasswordInput", "registerButton", "registerFormGroup",
                    "forgotPasswordGroup", "forgotPasswordEmailInput", "sendForgotPasswordButton", "backToLoginButton",
                    "resetPasswordGroup", "resetCodeInput", "newPasswordInput", "confirmPasswordInput",
                    "confirmResetPasswordButton", "resetBackToLoginButton",
                    "errorText", "messageBoxPanel", "messageBoxText", "messageBoxConfirmButton"
                };

                var so = new SerializedObject(loginUI);
                foreach (string f in requiredFields)
                {
                    if (so.FindProperty(f).objectReferenceValue == null)
                    {
                        Debug.LogError($"[Audit:LoginUI] Null field: LoginUI.{f}");
                        issues++;
                    }
                }

                // Check ZERO persistent OnClick on Start-bound buttons
                Button[] startBoundButtons =
                {
                    loginUI.loginButton,
                    loginUI.registerButton,
                    loginUI.sendForgotPasswordButton,
                    loginUI.backToLoginButton,
                    loginUI.confirmResetPasswordButton,
                    loginUI.resetBackToLoginButton,
                    loginUI.messageBoxConfirmButton
                };
                foreach (var b in startBoundButtons)
                {
                    if (b != null && b.onClick.GetPersistentEventCount() != 0)
                    {
                        Debug.LogError($"[Audit:LoginUI] Double-bind risk! {b.name} has persistent OnClick count = {b.onClick.GetPersistentEventCount()} (expected 0).");
                        issues++;
                    }
                }

                // Check 3 secondary switch buttons have persistent count == 1
                string[] switchButtonNames = { "ForgotPasswordLinkButton", "SwitchToRegisterButton", "SwitchToLoginButton" };
                foreach (string bn in switchButtonNames)
                {
                    var bGo = GameObject.Find(bn);
                    if (bGo == null)
                    {
                        // GameObject.Find skips inactive objects; search Canvas children
                        foreach (var btn in Object.FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                        {
                            if (btn.name == bn) { bGo = btn.gameObject; break; }
                        }
                    }
                    var btnComp = bGo != null ? bGo.GetComponent<Button>() : null;
                    if (btnComp == null || btnComp.onClick.GetPersistentEventCount() != 1)
                    {
                        Debug.LogError($"[Audit:LoginUI] Secondary button {bn} missing or persistent OnClick != 1.");
                        issues++;
                    }
                }

                // Check MessageBox components
                if (loginUI.messageBoxPanel != null)
                {
                    if (loginUI.messageBoxPanel.GetComponent<Canvas>() == null ||
                        loginUI.messageBoxPanel.GetComponent<GraphicRaycaster>() == null ||
                        loginUI.messageBoxPanel.GetComponent<CanvasGroup>() == null)
                    {
                        Debug.LogError("[Audit:LoginUI] MessageBoxPanel missing Canvas, GraphicRaycaster, or CanvasGroup.");
                        issues++;
                    }
                }

                // Check password ContentType & resetCodeInput not Password
                TMP_InputField[] pwFields =
                {
                    loginUI.loginPasswordInput,
                    loginUI.registerPasswordInput,
                    loginUI.newPasswordInput,
                    loginUI.confirmPasswordInput
                };
                foreach (var pf in pwFields)
                {
                    if (pf != null && pf.contentType != TMP_InputField.ContentType.Password)
                    {
                        Debug.LogError($"[Audit:LoginUI] {pf.name} must have ContentType.Password!");
                        issues++;
                    }
                }

                if (loginUI.resetCodeInput != null && loginUI.resetCodeInput.contentType == TMP_InputField.ContentType.Password)
                {
                    Debug.LogError("[Audit:LoginUI] resetCodeInput must NOT have ContentType.Password!");
                    issues++;
                }
            }
        }
        else
        {
            var menuUI = Object.FindFirstObjectByType<MainMenuUI>(FindObjectsInactive.Include);
            if (menuUI == null) { Debug.LogError("[Audit:MainMenuUI] Missing MainMenuUI component!"); issues++; }
            else
            {
                if (menuUI.usernameText == null) { Debug.LogError("[Audit:MainMenuUI] Null field: MainMenuUI.usernameText"); issues++; }
                if (menuUI.matchmakingPanel == null) { Debug.LogError("[Audit:MainMenuUI] Null field: MainMenuUI.matchmakingPanel"); issues++; }
                if (menuUI.matchmakingStatusText == null) { Debug.LogError("[Audit:MainMenuUI] Null field: MainMenuUI.matchmakingStatusText"); issues++; }
                if (menuUI.matchmakingTimerText == null) { Debug.LogError("[Audit:MainMenuUI] Null field: MainMenuUI.matchmakingTimerText"); issues++; }
                if (menuUI.matchmakingPlayersText == null) { Debug.LogError("[Audit:MainMenuUI] Null field: MainMenuUI.matchmakingPlayersText"); issues++; }
                if (menuUI.cancelMatchmakingButton == null) { Debug.LogError("[Audit:MainMenuUI] Null field: MainMenuUI.cancelMatchmakingButton"); issues++; }
                if (menuUI.soloTestButton == null) { Debug.LogError("[Audit:MainMenuUI] Null field: MainMenuUI.soloTestButton"); issues++; }
                if (menuUI.leaderboardPanelController == null) { Debug.LogError("[Audit:MainMenuUI] Null field: MainMenuUI.leaderboardPanelController"); issues++; }
                if (menuUI.settingsMenuController == null) { Debug.LogError("[Audit:MainMenuUI] Null field: MainMenuUI.settingsMenuController"); issues++; }
            }

            string[] menuButtons = { "PlayMatchButton", "TestSceneButton", "LeaderboardButton", "SettingsButton", "LogOutButton", "ExitButton" };
            foreach (string bn in menuButtons)
            {
                Button found = null;
                foreach (var btn in Object.FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (btn.name == bn) { found = btn; break; }
                }
                if (found == null || found.onClick.GetPersistentEventCount() != 1)
                {
                    Debug.LogError($"[Audit:MainMenuUI] Button {bn} missing or persistent OnClick != 1.");
                    issues++;
                }
            }
        }

        Debug.Log($"[Audit:{scene.name}] MissingScripts={missingScripts}, Issues={issues}");
        return issues == 0;
    }
}
