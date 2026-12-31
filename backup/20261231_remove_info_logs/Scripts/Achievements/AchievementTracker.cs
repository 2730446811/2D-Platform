using System;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 把现有玩法事件翻译成成就解锁；不依赖旧版 GameSession。
/// - 任意敌人死亡 → FirstBlood
/// - 一次任务成功 → MissionComplete
/// - 成功时在线人数 ≥2 / ≥4 → TeamPlayer / FourPlayerSquad
/// 每台机器按自己看到的玩家数结算；本地成就文件也是每机一份。
/// </summary>
public static class AchievementTracker
{
    private static bool subscribed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Unsubscribe();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Bootstrap()
    {
        EnsureInitialized();
    }

    private static void EnsureInitialized()
    {
        AchievementRuntime.EnsureInitialized();
        if (subscribed)
            return;

        Enemy.AnyEnemyDied += HandleEnemyDied;
        MissionRunTracker.Completed += HandleMissionCompleted;
        subscribed = true;
    }

    private static void HandleEnemyDied(Enemy enemy)
    {
        if (enemy == null)
            return;
        AchievementRuntime.Service.Unlock(AchievementIds.FirstBlood);
    }

    private static void HandleMissionCompleted(MissionResult result)
    {
        if (!result.Success)
            return;

        AchievementService service = AchievementRuntime.Service;
        service.Unlock(AchievementIds.MissionComplete);

        int players = CountPlayersForAchievements();
        if (players >= 2)
            service.Unlock(AchievementIds.TeamPlayer);
        if (players >= 4)
            service.Unlock(AchievementIds.FourPlayerSquad);
    }

    private static int CountPlayersForAchievements()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening)
            return Math.Max(1, manager.ConnectedClientsIds.Count);
        return 1;
    }

    private static void Unsubscribe()
    {
        if (!subscribed)
            return;

        Enemy.AnyEnemyDied -= HandleEnemyDied;
        MissionRunTracker.Completed -= HandleMissionCompleted;
        subscribed = false;
    }
}
