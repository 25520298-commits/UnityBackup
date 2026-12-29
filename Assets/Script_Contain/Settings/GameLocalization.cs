using UnityEngine;

/// <summary>
/// Lightweight Vietnamese / English localization helper driven by GameSettingsManager.Language.
/// </summary>
public static class GameLocalization
{
    public static GameLanguage CurrentLanguage =>
        GameSettingsManager.Instance != null
            ? GameSettingsManager.Instance.Language
            : (GameLanguage)PlayerPrefs.GetInt("Settings_Language", (int)GameSettingsManager.DefaultLanguage);

    public static bool IsEnglish => CurrentLanguage == GameLanguage.English;

    public static string T(string vi, string en) => IsEnglish ? en : vi;
}
