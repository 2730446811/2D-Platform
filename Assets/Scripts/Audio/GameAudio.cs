using UnityEngine;

/// <summary>全工程统一的音效 ID。字符串资源路径集中在 GameAudioDirector 里。</summary>
public enum SfxId
{
    UiConfirm = 0,
    UiCancel,
    UiMove,
    SignRead,
    DialogPage,
    DoorTransition,

    PlayerJump,
    PlayerLand,
    PlayerLandHard,
    PlayerDash,
    PlayerAttack,
    PlayerHurt,
    PlayerDeath,
    SniperShot,

    EnemyHit,
    EnemyDefeat,
    EnemyBatFlap,
    EnemySlimeJump,

    CoinPickup,
    CoinDrop,

    SpikeHit,
    // 原 SplashWater 槽位（21）随 Water 2D 演示一并移除；保留后续枚举值。
    TileBreak = 22,
    TorchIgnite,

    WaveStart,
    WaveClear,
    CountdownTick,
    Explosion,
    EndingChime,

    // 第二批接线：玩家脚步。放在末尾，不改变已有枚举值。
    PlayerFootstep1,
    PlayerFootstep2,
    PlayerFootstep3,

    // 第三批外部音效包：升级、经验提示、狙击第二变体、四段受击、C4 提示。
    UpgradeReady,
    UpgradeChosen,
    ExperiencePickup1,
    ExperiencePickup2,
    PlayerHurt2,
    PlayerHurt3,
    PlayerHurt4,
    SniperShot2,
    C4Warning,

    // 第四批外部音效包：1~6 连杀、爆头/暴击、超连杀两段、下包提示。放在末尾，不改变已有枚举值。
    KillStreak1,
    KillStreak2,
    KillStreak3,
    KillStreak4,
    KillStreak5,
    KillStreak6,
    KillHeadshot,
    KillSuper1,
    KillSuper2,
    BombPlanted,

    // C4 倒计时音频补齐：第二段提示音。放在末尾，不改变已有枚举值。
    C4Warning2,
}

/// <summary>
/// 玩法代码只依赖这个静态入口；真正的 AudioSource、BGM 切换与音量缩放由
/// <see cref="GameAudioDirector"/> 这个常驻对象负责。
/// </summary>
public static class GameAudio
{
    public static void PlaySfx(SfxId id, float volume = 1f, float pitch = 1f, float pan = 0f)
    {
        GameAudioDirector director = GameAudioDirector.Instance;
        if (director != null)
            director.PlaySfx(id, volume, pitch, pan);
    }

    /// <summary>读取已加载音效的真实时长（秒），读不到时返回 0；用于让 UI 动效和音效对齐。</summary>
    public static float GetSfxLength(SfxId id)
    {
        GameAudioDirector director = GameAudioDirector.Instance;
        return director != null ? director.GetSfxLength(id) : 0f;
    }
}
