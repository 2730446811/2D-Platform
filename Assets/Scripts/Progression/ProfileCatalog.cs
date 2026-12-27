using System;

/// <summary>大厅技能页的一条基础属性节点。</summary>
[Serializable]
public sealed class BaseStatDefinition
{
    public readonly string Name;
    public readonly string Description;
    public readonly int MaxLevel;
    public readonly int BaseCost;
    public readonly int CostStep;
    public readonly int AmountPerLevel;

    public BaseStatDefinition(string name, string description, int maxLevel, int baseCost, int costStep, int amountPerLevel)
    {
        Name = name;
        Description = description;
        MaxLevel = maxLevel;
        BaseCost = baseCost;
        CostStep = costStep;
        AmountPerLevel = amountPerLevel;
    }

    public int CostAtLevel(int currentLevel)
    {
        return BaseCost + Math.Max(0, currentLevel) * CostStep;
    }
}

/// <summary>主动技能定义：初版只做两个，验证四向轮盘。</summary>
[Serializable]
public sealed class ActiveSkillDefinition
{
    public readonly int Id;
    public readonly string Name;
    public readonly string Description;
    public readonly int MaxRank;
    public readonly int BaseDamage;
    public readonly int DamagePerExtraRank;
    public readonly int ManaCost;
    public readonly float CooldownSeconds;
    public readonly float Radius;
    public readonly float Range;
    public readonly int BaseLearnCost;
    public readonly int UpgradeCostStep;

    public ActiveSkillDefinition(int id, string name, string description, int maxRank, int baseDamage,
        int damagePerExtraRank, int manaCost, float cooldownSeconds, float radius, float range,
        int baseLearnCost, int upgradeCostStep)
    {
        Id = id;
        Name = name;
        Description = description;
        MaxRank = maxRank;
        BaseDamage = baseDamage;
        DamagePerExtraRank = damagePerExtraRank;
        ManaCost = manaCost;
        CooldownSeconds = cooldownSeconds;
        Radius = radius;
        Range = range;
        BaseLearnCost = baseLearnCost;
        UpgradeCostStep = upgradeCostStep;
    }

    public int CostToReachNextRank(int currentRank)
    {
        if (currentRank <= 0) return BaseLearnCost;
        return BaseLearnCost + UpgradeCostStep * currentRank;
    }

    public int DamageAtRank(int rank)
    {
        return BaseDamage + Math.Max(0, rank - 1) * DamagePerExtraRank;
    }
}

/// <summary>P3 技能页的数据。ID = 数组下标；日后扩展四向最多 4 个主动技能。</summary>
public static class ProfileCatalog
{
    public static readonly BaseStatDefinition[] BaseStats =
    {
        new BaseStatDefinition("体魄", "最大生命 +1", 5, 15, 10, 1),
        new BaseStatDefinition("锋刃", "近战与狙击伤害 +1", 5, 20, 15, 1),
        new BaseStatDefinition("灵泉", "最大法力 +20", 5, 15, 10, 20),
        new BaseStatDefinition("回响", "每秒法力恢复 +1", 5, 20, 15, 1),
        new BaseStatDefinition("疾步", "移动速度 +5%", 5, 20, 10, 5),
    };

    public static readonly ActiveSkillDefinition[] ActiveSkills =
    {
        new ActiveSkillDefinition(0, "裂风斩", "以自身为中心斩击附近敌人。", 3, 2, 2, 30, 4f, 3.2f, 0f, 30, 15),
        new ActiveSkillDefinition(1, "星火坠", "朝鼠标位置落下星火，范围爆炸。", 3, 3, 2, 35, 5f, 2.6f, 9f, 40, 15),
    };

    public static BaseStatDefinition GetStat(int index)
    {
        return index >= 0 && index < BaseStats.Length ? BaseStats[index] : null;
    }

    public static ActiveSkillDefinition GetSkill(int index)
    {
        return index >= 0 && index < ActiveSkills.Length ? ActiveSkills[index] : null;
    }
}
