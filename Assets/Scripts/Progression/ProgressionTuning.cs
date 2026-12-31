using System;
using UnityEngine;

/// <summary>
/// P1 的可调数值。挂在 Player_Network 预制体的 NetworkPlayer 组件上（Progression Tuning），
/// 改完保存即可，不需要改代码。所有端使用同一个玩家预制体，因此主客机读取的是同一套数值；
/// 请不要在运行时只改某一个玩家实例，否则服务器权威判定与本地 UI 提示会不一致。
/// </summary>
[Serializable]
public sealed class ProgressionTuning
{
    [Header("经验 / 升级")]
    [Tooltip("升到下一级所需的基础经验；1 级时就是它。")] [Min(1)]
    public int baseExperienceForLevel = 10;

    [Tooltip("每升一级，下一级所需经验增加多少。")] [Min(0)]
    public int experienceGrowthPerLevel = 5;

    [Tooltip("前几次升级（尚未解锁狙击枪时）固定给一个狙击枪选项；0 表示关闭保底。")] [Min(0)]
    public int guaranteedSniperLevelUps = 3;

    [Tooltip("每次选完升级给的无敌时间（秒）。")] [Min(0f)]
    public float upgradeInvincibilitySeconds = 2f;

    [Header("P2 补给 / 倒地救援")]
    [Min(0)] public int healthPotionPrice = 20;
    [Min(0)] public int manaPotionPrice = 20;
    [Tooltip("一瓶生命药水恢复最大生命的比例：0.5 = 恢复 50%。")]
    [Range(0.05f, 1f)] public float healthPotionHealFraction = 0.5f;
    [Tooltip("每次开始任务时赠送的生命药水数量。")]
    [Min(0)] public int startingHealthPotionCount = 3;
    [Min(1f)] public float manaPotionRestore = 40f;
    [Min(1f)] public float maxMana = 100f;
    [Min(1)] public int maxSupplyStack = 9;
    [Min(0.2f)] public float reviveHoldSeconds = 3f;
    [Min(0.1f)] public float reviveRange = 2.2f;
    [Range(0.05f, 1f)] public float reviveHealthFraction = 0.3f;
    [Tooltip("被队友救起后的无敌时间（秒）。")] [Min(0f)]
    public float reviveInvincibilitySeconds = 2f;

    [Header("狙击枪基础值（升级加成另算）")]
    [Min(1)] public int baseSniperDamage = 4;
    [Min(0.05f)] public float baseSniperCooldownSeconds = 1.4f;
    [Tooltip("狙击枪冷却的安全下限（秒）。默认 0.05 = 最多压到 20 发/秒，防止零冷却无限开火")]
    [Min(0.05f)] public float minSniperCooldownSeconds = 0.05f;
    [Min(1)] public int baseSniperPierce = 1;
    [Min(0.1f)] public float sniperRange = 32f;

    /// <summary>从当前等级升到下一级所需经验：base + (level - 1) * growth。</summary>
    public int ExperienceRequiredForLevel(int level)
    {
        return Mathf.Max(1, baseExperienceForLevel + Mathf.Max(0, level - 1) * experienceGrowthPerLevel);
    }

    /// <summary>把一次“攻击间隔 -X%”作用到当前间隔倍率上：按当前值乘算，不与其它来源相加。</summary>
    public static float ApplyIntervalReduction(float currentIntervalMultiplier, float reductionPercent)
    {
        float current = Mathf.Clamp(currentIntervalMultiplier, 0f, 1f);
        float percent = Mathf.Clamp(reductionPercent, 0f, 100f);
        return current * (1f - percent / 100f);
    }

    /// <summary>传入最终间隔倍率（1 = 原速，越小越快），换算成受安全下限保护的狙击冷却秒数。</summary>
    public float EffectiveSniperCooldown(float intervalMultiplier)
    {
        float baseCooldown = Mathf.Max(0.05f, baseSniperCooldownSeconds);
        float floor = Mathf.Clamp(minSniperCooldownSeconds, 0.05f, baseCooldown);
        float multiplier = Mathf.Clamp(intervalMultiplier, 0f, 1f);
        return Mathf.Max(floor, baseCooldown * multiplier);
    }

    public float EffectiveSniperRange => Mathf.Max(0.1f, sniperRange);
    public int EffectiveGuaranteedSniperLevelUps => Mathf.Max(0, guaranteedSniperLevelUps);
    public float EffectiveUpgradeInvincibilitySeconds => Mathf.Max(0f, upgradeInvincibilitySeconds);
}
