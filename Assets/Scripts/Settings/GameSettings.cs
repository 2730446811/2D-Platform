using System;

/// <summary>
/// 玩家偏好设置的数据模型。
/// 只放“改了以后要记住”的选项；关卡进度、角色状态、联机会话不在这里。
/// </summary>
[Serializable]
public sealed class GameSettings
{
    public const int CurrentVersion = 1;

    public int version = CurrentVersion;

    public float masterVolume = 1f;
    public float musicVolume = 0.8f;
    public float sfxVolume = 0.8f;

    public bool fullscreen = true;
    public int resolutionWidth = 1920;
    public int resolutionHeight = 1080;
    public bool vSync = true;

    /// <summary>0 = 不额外限帧；大于 0 是目标帧率。</summary>
    public int frameRateLimit = 0;

    public static GameSettings CreateDefault()
    {
        return new GameSettings();
    }

    /// <summary>返回独立副本，避免 UI、事件和存档共享同一个对象。</summary>
    public GameSettings Clone()
    {
        return (GameSettings)MemberwiseClone();
    }

    /// <summary>把磁盘或 UI 来的值拉回合法范围；坏数据不应该让游戏黑屏或没声音。</summary>
    public void Sanitize()
    {
        version = CurrentVersion;

        masterVolume = CleanVolume(masterVolume, 1f);
        musicVolume = CleanVolume(musicVolume, 0.8f);
        sfxVolume = CleanVolume(sfxVolume, 0.8f);

        if (resolutionWidth < 640 || resolutionWidth > 7680 ||
            resolutionHeight < 360 || resolutionHeight > 4320)
        {
            resolutionWidth = 1920;
            resolutionHeight = 1080;
        }

        if (frameRateLimit < 0) frameRateLimit = 0;
        else if (frameRateLimit > 360) frameRateLimit = 360;
    }

    private static float CleanVolume(float value, float fallback)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) return fallback;
        if (value < 0f) return 0f;
        if (value > 1f) return 1f;
        return value;
    }
}
