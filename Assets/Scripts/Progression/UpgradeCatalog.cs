using System;
using System.Collections.Generic;

/// <summary>P1 升级池的品质。权重只影响随机抽取，狙击枪保底由 UpgradeRoller 单独处理。</summary>
public enum UpgradeRarity
{
    Common,
    Rare,
    Epic,
}

/// <summary>升级效果的类型。这里只放数据，真正的应用在 NetworkPlayer 的服务器代码里。</summary>
public enum UpgradeEffect
{
    UnlockSniper,
    MeleeDamage,
    MaxHealth,
    MoveSpeed,
    SniperDamage,
    SniperCooldown,
    SniperPierce,
}

/// <summary>
/// 一条升级选项的静态定义。Id 同时用作客户端/服务器通信的稳定编号，以及玩家已选层数的数组下标。
/// 不要随意改已有 Id；新增选项请追加新编号。
/// </summary>
public sealed class UpgradeDefinition
{
    public int Id { get; }
    public string Name { get; }
    public string Description { get; }
    public UpgradeRarity Rarity { get; }
    public UpgradeEffect Effect { get; }
    public int Amount { get; }
    public int MaxStacks { get; }
    public bool RequiresSniper { get; }

    public bool IsSniperUnlock => Effect == UpgradeEffect.UnlockSniper;

    public int SelectionWeight
    {
        get
        {
            switch (Rarity)
            {
                case UpgradeRarity.Rare: return 30;
                case UpgradeRarity.Epic: return 10;
                default: return 60;
            }
        }
    }

    public UpgradeDefinition(
        int id,
        string name,
        string description,
        UpgradeRarity rarity,
        UpgradeEffect effect,
        int amount,
        int maxStacks,
        bool requiresSniper = false)
    {
        Id = id;
        Name = name;
        Description = description;
        Rarity = rarity;
        Effect = effect;
        Amount = Math.Max(0, amount);
        MaxStacks = Math.Max(1, maxStacks);
        RequiresSniper = requiresSniper;
    }
}

/// <summary>
/// P1 的升级池。基础属性选项始终可有；狙击枪专属选项必须已经获得狙击枪。
/// 这些是可先跑通的纵切数据，后续可以继续往 All 里追加而不改网络协议。
/// </summary>
public static class UpgradeCatalog
{
    /// <summary>前三次升级（已选升级次数为 0、1、2）若尚未解锁狙击枪，则固定留一个选项。</summary>
    public const int SniperUnlockGuaranteedLevelUps = 3;

    public const int IdUnlockSniper = 1;
    public const int IdMeleeDamage = 2;
    public const int IdMaxHealth = 3;
    public const int IdMoveSpeed = 4;
    public const int IdSniperDamage = 5;
    public const int IdSniperCooldown = 6;
    public const int IdSniperPierce = 7;

    public static readonly UpgradeDefinition[] All =
    {
        new UpgradeDefinition(
            IdUnlockSniper,
            "狙击枪",
            "获得狙击枪：按 2 切换，鼠标瞄准，不消耗弹药。",
            UpgradeRarity.Epic,
            UpgradeEffect.UnlockSniper,
            1,
            1),
        new UpgradeDefinition(
            IdMeleeDamage,
            "磨利的刀锋",
            "近战伤害 +1。",
            UpgradeRarity.Common,
            UpgradeEffect.MeleeDamage,
            1,
            99),
        new UpgradeDefinition(
            IdMaxHealth,
            "强健体魄",
            "最大生命 +1，并回复 1 点生命。",
            UpgradeRarity.Common,
            UpgradeEffect.MaxHealth,
            1,
            99),
        new UpgradeDefinition(
            IdMoveSpeed,
            "轻快步伐",
            "移动速度 +8%。",
            UpgradeRarity.Common,
            UpgradeEffect.MoveSpeed,
            8,
            99),
        new UpgradeDefinition(
            IdSniperDamage,
            "穿甲弹",
            "狙击枪伤害 +1。",
            UpgradeRarity.Rare,
            UpgradeEffect.SniperDamage,
            1,
            9,
            true),
        new UpgradeDefinition(
            IdSniperCooldown,
            "稳定瞄准",
            "狙击枪冷却缩短 12%。",
            UpgradeRarity.Rare,
            UpgradeEffect.SniperCooldown,
            12,
            5,
            true),
        new UpgradeDefinition(
            IdSniperPierce,
            "贯穿弹",
            "狙击枪可多穿透 1 个敌人。",
            UpgradeRarity.Epic,
            UpgradeEffect.SniperPierce,
            1,
            4,
            true),
    };

    public static readonly int MaxId = ComputeMaxId();

    private static int ComputeMaxId()
    {
        int max = 0;
        foreach (UpgradeDefinition definition in All)
            if (definition.Id > max) max = definition.Id;
        return max;
    }

    public static UpgradeDefinition Find(int id)
    {
        foreach (UpgradeDefinition definition in All)
            if (definition.Id == id) return definition;
        return null;
    }
}

/// <summary>
/// 纯数据的三选一抽取器：不依赖 UnityEngine，方便在 EditMode/控制台测试。
    /// 保底规则：尚未解锁狙击枪且已选升级次数小于保底次数时，第一个选项固定为狙击枪；
/// 其余选项从可用池按品质权重无放回抽取。
/// </summary>
public static class UpgradeRoller
{
    public static int[] Roll(
        int[] stacksById,
        bool sniperUnlocked,
        int completedLevelUps,
        int choiceCount,
        Random random,
        int guaranteedSniperLevelUps = UpgradeCatalog.SniperUnlockGuaranteedLevelUps)
    {
        if (choiceCount <= 0) return Array.Empty<int>();
        if (random == null) random = new Random();

        List<UpgradeDefinition> candidates = new List<UpgradeDefinition>();
        foreach (UpgradeDefinition definition in UpgradeCatalog.All)
        {
            if (definition.IsSniperUnlock && sniperUnlocked) continue;
            if (definition.RequiresSniper && !sniperUnlocked) continue;

            int stack = stacksById != null && definition.Id < stacksById.Length
                ? stacksById[definition.Id]
                : 0;
            if (stack >= definition.MaxStacks) continue;
            candidates.Add(definition);
        }

        List<int> picked = new List<int>(choiceCount);
        if (!sniperUnlocked && completedLevelUps < Math.Max(0, guaranteedSniperLevelUps))
        {
            picked.Add(UpgradeCatalog.IdUnlockSniper);
            // 保底已经明确给了狙击枪，权重池里就不能再抽到同一条。
            candidates.RemoveAll(definition => definition.Id == UpgradeCatalog.IdUnlockSniper);
        }

        while (picked.Count < choiceCount && candidates.Count > 0)
        {
            int totalWeight = 0;
            for (int i = 0; i < candidates.Count; i++)
                totalWeight += Math.Max(0, candidates[i].SelectionWeight);

            if (totalWeight <= 0) break;

            int roll = random.Next(totalWeight);
            int selectedIndex = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                roll -= Math.Max(0, candidates[i].SelectionWeight);
                if (roll < 0)
                {
                    selectedIndex = i;
                    break;
                }
            }

            picked.Add(candidates[selectedIndex].Id);
            candidates.RemoveAt(selectedIndex);
        }

        return picked.ToArray();
    }

    public static int[] EmptyStacks()
    {
        return new int[UpgradeCatalog.MaxId + 1];
    }
}
