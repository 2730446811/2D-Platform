using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class BuildDemoWindows
{
    private static readonly string[] Scenes =
    {
        "Assets/Scenes/MainMenu.unity",
        "Assets/Scenes/LobbyRoom.unity",
        "Assets/Scenes/Mission.unity"
    };

    private const string OutputFolder = "Build/Windows";
    private const string ExecutableName = "CoopDemo.exe";

    [MenuItem("Tools/Build Demo/Windows x64")]
    public static void BuildFromMenu()
    {
        Build();
    }

    public static void Build()
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string outputFolder = Path.Combine(projectRoot, OutputFolder);
        string executablePath = Path.Combine(outputFolder, ExecutableName);
        string steamAppIdPath = Path.Combine(projectRoot, "steam_appid.txt");

        if (!File.Exists(steamAppIdPath))
        {
            throw new FileNotFoundException("steam_appid.txt was not found at the project root.", steamAppIdPath);
        }

        foreach (string scene in Scenes)
        {
            if (!File.Exists(Path.Combine(projectRoot, scene)))
            {
                throw new FileNotFoundException("Build scene was not found.", scene);
            }
        }

        Directory.CreateDirectory(outputFolder);
        File.Copy(steamAppIdPath, Path.Combine(outputFolder, "steam_appid.txt"), true);

        BuildPlayerOptions options = new BuildPlayerOptions
        {
            scenes = Scenes,
            locationPathName = executablePath,
            target = BuildTarget.StandaloneWindows64,
            targetGroup = BuildTargetGroup.Standalone,
            options = BuildOptions.None
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        BuildSummary summary = report.summary;
        Debug.Log($"[BuildDemoWindows] result={summary.result} errors={summary.totalErrors} warnings={summary.totalWarnings} size={summary.totalSize} time={summary.totalTime} output={executablePath}");

        if (summary.result != BuildResult.Succeeded)
        {
            throw new Exception("Windows build failed: " + summary.result);
        }

        string[] nativeSteamDlls = Directory.GetFiles(outputFolder, "steam_api64.dll", SearchOption.AllDirectories);
        if (nativeSteamDlls.Length == 0)
        {
            throw new Exception("steam_api64.dll was not copied into the Windows build.");
        }

        if (!File.Exists(executablePath))
        {
            throw new FileNotFoundException("The Windows build finished without producing the executable.", executablePath);
        }

        Debug.Log("[BuildDemoWindows] OK; executable: " + executablePath + "; steam_api64: " + string.Join(", ", nativeSteamDlls));
    }
}
