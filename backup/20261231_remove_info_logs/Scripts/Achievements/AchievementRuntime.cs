using System;
using System.IO;
using UnityEngine;

/// <summary>
/// 成就服务入口。成就使用本地文件后端保存（每机一份）。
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
        service = new AchievementService(new LocalAchievementBackend(filePath));
        Debug.Log("[Achievements] 本地成就文件：" + filePath);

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

}
