using Steamworks;
using UnityEngine;

/// <summary>
/// Steam 成就后端。只在非编辑器运行且 SteamAPI 初始化成功后使用；
/// 初始化失败时 AchievementRuntime 会继续使用本地文件后端。
/// Steam 后台的成就 API 名称必须与 AchievementIds 中的值一致。
/// </summary>
public sealed class SteamAchievementBackend : IAchievementBackend
{
    public bool IsUnlocked(string id)
    {
        if (string.IsNullOrEmpty(id) || !SteamManager.Initialized)
            return false;

        return SteamUserStats.GetAchievement(id, out bool unlocked) && unlocked;
    }

    public bool Unlock(string id)
    {
        if (string.IsNullOrEmpty(id) || !SteamManager.Initialized)
            return false;

        if (SteamUserStats.GetAchievement(id, out bool unlocked) && unlocked)
            return false;

        if (!SteamUserStats.SetAchievement(id))
        {
            Debug.LogWarning("[Achievements] Steam 拒绝解锁：" + id + "（检查后台是否已建立这个成就 API 名称）");
            return false;
        }

        if (!SteamUserStats.StoreStats())
        {
            Debug.LogWarning("[Achievements] Steam 成就写入未提交：" + id);
            return false;
        }

        return true;
    }
}
