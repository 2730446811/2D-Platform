using System;

/// <summary>大厅任务台「成长」页的一条基础属性节点。</summary>
[Serializable]
public sealed class BaseStatDefinition
{
    public readonly string Name;
    public readonly string Description;
    public readonly int MaxLevel;
    public readonly int BaseCost;
    public readonly int CostStep;
    public readonly int AmountPerLevel;
    public readonly bool IsPercent;

    public BaseStatDefinition(string name, string description, int maxLevel, int baseCost, int costStep, int amountPerLevel, bool isPercent = false)
    {
        Name = name;
        Description = description;
        MaxLevel = maxLevel;
        BaseCost = baseCost;
        CostStep = costStep;
        AmountPerLevel = amountPerLevel;
        IsPercent = isPercent;
    }

    public int CostAtLevel(int currentLevel)
    {
        return BaseCost + Math.Max(0, currentLevel) * CostStep;
    }
}

/// <summary>局外档案里可购买的基础属性。</summary>
public static class ProfileCatalog
{
    public static readonly BaseStatDefinition[] BaseStats =
    {
        new BaseStatDefinition("体魄", "最大生命 +1", 10, 15, 10, 1),
        new BaseStatDefinition("锋刃", "近战与狙击伤害 +5%", 10, 20, 15, 5, isPercent: true),
        new BaseStatDefinition("灵泉", "最大法力 +20", 10, 15, 10, 20),
        new BaseStatDefinition("回响", "每秒法力恢复 +1", 10, 20, 15, 1),
        new BaseStatDefinition("疾步", "移动速度 +5%", 10, 20, 10, 5, isPercent: true),
        new BaseStatDefinition("暴击", "暴击率 +2%", 10, 25, 20, 2, isPercent: true),
    };

    public static BaseStatDefinition GetStat(int index)
    {
        return index >= 0 && index < BaseStats.Length ? BaseStats[index] : null;
    }
}