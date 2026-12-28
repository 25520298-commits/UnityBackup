using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Build bản Release Windows 64-bit sạch (không Development watermark, không thư mục DoNotShip)
/// và đóng gói thành file .zip sẵn sàng upload lên itch.io (TacticalShooting.exe nằm ở root file zip).
/// </summary>
public static class BuildItchReleaseTool
{
    private const string BuildsRootRelative = "Builds";
    private const string BuildFolderName = "TacticalShooting_Win64";
    private const string ExeName = "TacticalShooting.exe";
    private const string ZipFileName = "TacticalShooting_Win64_itch.zip";

    [MenuItem("Tools/Release/Build & Package Itch.io ZIP (Win64)", priority = 10)]
    public static void BuildAndPackageItchZip()
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string streamingConfigPath = Path.Combine(Application.dataPath, "StreamingAssets", "server_config.json");

        if (!File.Exists(streamingConfigPath))
        {
            EditorUtility.DisplayDialog(
                "Build Itch.io ZIP",
                "Không tìm thấy Assets/StreamingAssets/server_config.json.",
                "OK");
            return;
        }

        string configContent = File.ReadAllText(streamingConfigPath);
        if (configContent.IndexOf("tacticalgameshooting.dpdns.org", StringComparison.OrdinalIgnoreCase) < 0)
        {
            bool proceed = EditorUtility.DisplayDialog(
                "Cảnh báo server_config.json",
                "Assets/StreamingAssets/server_config.json hiện chưa trỏ tới domain public (tacticalgameshooting.dpdns.org).\nBạn vẫn muốn tiếp tục build?",
                "Tiếp tục",
                "Hủy");
            if (!proceed)
                return;
        }

        string[] scenes = CollectEnabledScenes();
        if (scenes.Length == 0)
        {
            EditorUtility.DisplayDialog("Build Itch.io ZIP", "Không có Scene nào được bật trong Build Settings.", "OK");
            return;
        }

        string buildsRoot = Path.Combine(projectRoot, BuildsRootRelative);
        string outputDir = Path.Combine(buildsRoot, BuildFolderName);
        string exePath = Path.Combine(outputDir, ExeName);
        string zipPath = Path.Combine(buildsRoot, ZipFileName);

        if (Directory.Exists(outputDir))
            Directory.Delete(outputDir, true);
        Directory.CreateDirectory(outputDir);

        var buildOptions = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = exePath,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        };

        BuildReport report = BuildPipeline.BuildPlayer(buildOptions);
        if (report.summary.result != BuildResult.Succeeded)
        {
            EditorUtility.DisplayDialog(
                "Build Thất Bại",
                $"Build Win64 thất bại ({report.summary.result}). Kiểm tra Console để xem chi tiết.",
                "OK");
            return;
        }

        CleanUpBuildFolder(outputDir);
        CreateZipFromFolder(outputDir, zipPath);
    }

    [MenuItem("Tools/Release/Re-Zip Existing Win64 Build Only", priority = 11)]
    public static void ReZipExistingBuild()
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string buildsRoot = Path.Combine(projectRoot, BuildsRootRelative);
        string outputDir = Path.Combine(buildsRoot, BuildFolderName);
        string exePath = Path.Combine(outputDir, ExeName);
        string zipPath = Path.Combine(buildsRoot, ZipFileName);

        if (!Directory.Exists(outputDir) || !File.Exists(exePath))
        {
            EditorUtility.DisplayDialog(
                "Re-Zip Build",
                $"Chưa thấy bản build tại:\n{outputDir}\n\nHãy chạy 'Build & Package Itch.io ZIP (Win64)' trước.",
                "OK");
            return;
        }

        CleanUpBuildFolder(outputDir);
        CreateZipFromFolder(outputDir, zipPath);
    }

    private static string[] CollectEnabledScenes()
    {
        var list = new List<string>();
        EditorBuildSettingsScene[] configured = EditorBuildSettings.scenes;
        for (int i = 0; i < configured.Length; i++)
        {
            if (configured[i] != null && configured[i].enabled && !string.IsNullOrEmpty(configured[i].path))
                list.Add(configured[i].path);
        }
        return list.ToArray();
    }

    private static void CleanUpBuildFolder(string outputDir)
    {
        // Xóa các thư mục debug/backup Unity tự sinh nếu có để file zip nhẹ hơn
        string[] subDirs = Directory.GetDirectories(outputDir);
        for (int i = 0; i < subDirs.Length; i++)
        {
            string name = Path.GetFileName(subDirs[i]);
            if (name.EndsWith("_BurstDebugInformation_DoNotShip", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("_BackUpThisFolder_ButDontShipItWithYourGame", StringComparison.OrdinalIgnoreCase))
            {
                Directory.Delete(subDirs[i], true);
            }
        }

        // Đảm bảo không bị sót file override server_config.json nằm cạnh .exe
        string strayRootConfig = Path.Combine(outputDir, "server_config.json");
        if (File.Exists(strayRootConfig))
            File.Delete(strayRootConfig);
    }

    private static void CreateZipFromFolder(string sourceDir, string zipPath)
    {
        if (File.Exists(zipPath))
            File.Delete(zipPath);

        ZipFile.CreateFromDirectory(sourceDir, zipPath, System.IO.Compression.CompressionLevel.Optimal, includeBaseDirectory: false);

        double sizeMb = new FileInfo(zipPath).Length / (1024.0 * 1024.0);
        string msg = $"Đã đóng gói thành công file upload itch.io:\n{zipPath}\n\nDung lượng: {sizeMb:0.0} MB";
        Debug.Log("[BuildItchReleaseTool] " + msg);
        EditorUtility.RevealInFinder(zipPath);
        EditorUtility.DisplayDialog("Itch.io ZIP Ready", msg, "OK");
    }
}
