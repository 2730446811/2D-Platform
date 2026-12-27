using System;
using System.IO;
using UnityEngine;

/// <summary>
/// 成就服务入口。非编辑器且 Steam 初始化成功时走 Steamworks；否则用本地文件后端（每机一份）。
/// 也可以加启动参数 -dsh-achievement-file &lt;path&gt; 指定独立文件，方便自动测试。
/// </summary>
public static class AchievementRuntime
{
    private static AchievementService service;

    public static AchievementService Service
    {
        get
        {
            EnsureInitialized();
            return service;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        service = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    public static void EnsureInitialized()
    {
        if (service != null)
            return;

        string filePath = ResolveLocalFilePath();
        bool useSteam = false;
        if (!Application.isEditor && !HasLocalFileOverride())
        {
            useSteam = SteamManager.Initialized;
            if (!useSteam)
                Debug.LogWarning("[Achievements] Steam 未初始化（需 Steam 运行、有效 AppID 和 steam_appid.txt），改用本地成就文件：" + filePath);
        }

        if (useSteam)
        {
            service = new AchievementService(new SteamAchievementBackend());
            Debug.Log("[Achievements] 后端：Steamworks");
        }
        else
        {
            service = new AchievementService(new LocalAchievementBackend(filePath));
            Debug.Log("[Achievements] 本地成就文件：" + filePath);
        }

        service.Unlocked += OnUnlocked;
    }

    private static void OnUnlocked(string id)
    {
        Debug.Log("[Achievements] 解锁：" + id + " " + AchievementIds.GetTitle(id));
    }

    private static string ResolveLocalFilePath()
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "-dsh-achievement-file")
                return args[i + 1];
        }

        // v2 是新架构的成就文件；旧版尝试留下过 achievements.txt，不去覆盖它。
        return Path.Combine(Application.persistentDataPath, "achievements_v2.txt");
    }

    private static bool HasLocalFileOverride()
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "-dsh-achievement-file")
                return true;
        }

        return false;
    }
}
