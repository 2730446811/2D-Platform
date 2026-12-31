using System;

/// <summary>
/// 玩法与成就展示之间的唯一服务。先去重，再调用后端；只有后端确认新解锁才发 Unlocked。
/// 纯 C#，方便测试。
/// </summary>
public sealed class AchievementService
{
    private readonly IAchievementBackend backend;
    private readonly object gate = new object();

    public event Action<string> Unlocked;

    public AchievementService(IAchievementBackend backend)
    {
        this.backend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    public bool IsUnlocked(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return false;
        return backend.IsUnlocked(id);
    }

    public bool Unlock(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return false;

        bool newlyUnlocked;
        lock (gate)
        {
            if (backend.IsUnlocked(id))
                return false;
            newlyUnlocked = backend.Unlock(id);
        }

        if (newlyUnlocked)
            Unlocked?.Invoke(id);
        return newlyUnlocked;
    }
}
