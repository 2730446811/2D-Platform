using System;
using System.Collections.Generic;
using System.Globalization;

/// <summary>升级品质。枚举顺序同时对应 UpgradeChoicePanel 的卡底图片下标，不要调整顺序。</summary>
public enum UpgradeRarity
{
    Common = 0,
    Rare = 1,
    Epic = 2,
    Legendary = 3,
}

/// <summary>升级所属分组，用于随机池保证至少有一张通用/生存牌。</summary>
public enum UpgradeCategory
{
    Universal,
    Ranged,
    Melee,
    CrossWeapon,
    Survival,
    Legendary,
}

/// <summary>升级效果类型。这里只放数据，真正的应用在 NetworkPlayer 的服务器代码里。</summary>
public enum UpgradeEffect
{
    UnlockSniper,
    FlatDamage,
    Vitality,
    MoveSpeed,
    DamagePercent,
    SniperCooldown,
    SniperPierce,
    AttackSpeed,
    CritChance,
    CritDamage,
    ExtraSniperBullets,
    SniperKillHeal,
    DodgeShot,
    MeleeRange,
    Bloodthirst,
    BattleGrowth,
    SwapGun,
    SwapBlade,
    RangedDamageMark,
    MeleeDamageMark,
    BreathRegen,
    ReviveArmor,
    Waltz,
    Usb,
    Numbers,
    Operation,
}

/// <summary>“数值！”与“操作！”的全局倍率开关；所有端都从已同步的层数计算，保证显示与实际一致。</summary>
public readonly struct UpgradeScaling
{
    public bool HasNumbers { get; }
    public bool HasOperation { get; }

    public UpgradeScaling(bool hasNumbers, bool hasOperation)
    {
        HasNumbers = hasNumbers;
        HasOperation = hasOperation;
    }

    /// <summary>固定结算顺序：先“数值！”×1.3，再“操作！”×2。</summary>
    public float Multiplier => (HasNumbers ? 1.3f : 1f) * (HasOperation ? 2f : 1f);
}

/// <summary>
/// 一条升级选项的静态定义。Id 同时用作客户端/服务器通信的稳定编号，以及玩家已选层数的数组下标。
/// 不要随意改已有 Id；新增选项请追加新编号。
/// Amount / SecondaryAmount 的具体含义由 Effect 决定，卡面说明和实际结算共用同一份数据。
/// </summary>
public sealed class UpgradeDefinition
{
    public int Id { get; }
    public string Name { get; }
    public UpgradeRarity Rarity { get; }
    public UpgradeCategory Category { get; }
    public UpgradeEffect Effect { get; }
    public float Amount { get; }
    public float SecondaryAmount { get; }
    public bool IntegerSteps { get; }
    public bool ScalesWithLegendary { get; }
    public int MaxStacks { get; }
    public bool RequiresSniper { get; }
    public bool RequiresCrit { get; }

    public bool IsSniperUnlock => Effect == UpgradeEffect.UnlockSniper;
    public bool IsLegendary => Rarity == UpgradeRarity.Legendary;

    /// <summary>“通用/生存”牌：随机池保底用，不含狙击枪解锁和传说牌。</summary>
    public bool IsAnchor => !IsSniperUnlock && !IsLegendary &&
                            (Category == UpgradeCategory.Universal || Category == UpgradeCategory.Survival);

    public int SelectionWeight
    {
        get
        {
            switch (Rarity)
            {
                case UpgradeRarity.Legendary: return 2;
                case UpgradeRarity.Epic: return 12;
                case UpgradeRarity.Rare: return 28;
                default: return 55;
            }
        }
    }

    public UpgradeDefinition(
        int id,
        string name,
        UpgradeRarity rarity,
        UpgradeCategory category,
        UpgradeEffect effect,
        float amount,
        int maxStacks,
        bool requiresSniper = false,
        bool requiresCrit = false,
        float secondaryAmount = 0f,
        bool integerSteps = true,
        bool scalesWithLegendary = true)
    {
        Id = id;
        Name = name;
        Rarity = rarity;
        Category = category;
        Effect = effect;
        Amount = Math.Max(0f, amount);
        SecondaryAmount = Math.Max(0f, secondaryAmount);
        MaxStacks = Math.Max(1, maxStacks);
        RequiresSniper = requiresSniper;
        RequiresCrit = requiresCrit;
        IntegerSteps = integerSteps;
        ScalesWithLegendary = scalesWithLegendary;
    }
}

/// <summary>
/// 随机升级池（26 项）。
/// 规则：
/// 1. 普通/稀有/史诗的数值每层先乘全局倍率（数值！1.3、操作！2，固定顺序），整数项向上取整且至少为原值；
/// 2. 规则/次数类升级（连射、越战越勇、复活甲）和传说升级不参与数值/操作倍率；
/// 3. 狙击专属必须已解锁狙击枪；暴击依赖项（暴击效果、华尔兹）必须已有暴击率；
/// 4. 前几次升级保底狙击枪；传说牌 10 级前不出现，达到 10 级时固定保底出现一次，之后每次三选一 2% 概率出现，单次最多 1 张。
/// </summary>
public static class UpgradeCatalog
{
    public const int SniperUnlockGuaranteedLevelUps = 3;
    public const int LegendaryGuaranteeLevel = 10;
    public const float LegendaryOfferChance = 0.02f;
    public const float BaseCritChancePercent = 0f;
    public const float BaseCritDamagePercent = 150f;
    public const float CritChanceCapPercent = 100f;
    public const float CritDamageCapPercent = 500f;
    /// <summary>攻速加成最多把间隔压到这个安全下限（防止零/负间隔与无限攻击）。</summary>
    public const float MinMeleeAttackIntervalScale = 0.05f;
    public const float MinSniperCooldownSeconds = 0.05f;
    public const float MaxMeleeRangeScale = 5f;
    public const int BloodthirstMaxTriggersPerSwing = 2;
    public const int BattleGrowthMaxHp = 10;

    public const int IdUnlockSniper = 1;
    public const int IdFlatDamage = 2;
    public const int IdVitality = 3;
    public const int IdMoveSpeed = 4;
    public const int IdDamagePercent = 5;
    public const int IdSniperCooldown = 6;
    public const int IdSniperPierce = 7;
    public const int IdAttackSpeed = 8;
    public const int IdCritChance = 9;
    public const int IdCritDamage = 10;
    public const int IdExtraSniperBullets = 11;
    public const int IdSniperKillHeal = 12;
    public const int IdDodgeShot = 13;
    public const int IdMeleeRange = 14;
    public const int IdBloodthirst = 15;
    public const int IdBattleGrowth = 16;
    public const int IdSwapGun = 17;
    public const int IdSwapBlade = 18;
    public const int IdRangedDamageMark = 19;
    public const int IdMeleeDamageMark = 20;
    public const int IdBreathRegen = 21;
    public const int IdReviveArmor = 22;
    public const int IdWaltz = 23;
    public const int IdUsb = 24;
    public const int IdNumbers = 25;
    public const int IdOperation = 26;

    public static readonly UpgradeDefinition[] All =
    {
        // 已有 1~7 号保留原编号，旧存档可平滑迁移；只调整了说明与平衡上限。
        new UpgradeDefinition(
            IdUnlockSniper,
            "狙击枪",
            UpgradeRarity.Epic,
            UpgradeCategory.Universal,
            UpgradeEffect.UnlockSniper,
            1, 1, integerSteps: false, scalesWithLegendary: false),
        new UpgradeDefinition(
            IdFlatDamage,
            "伤害提升",
            UpgradeRarity.Common,
            UpgradeCategory.Universal,
            UpgradeEffect.FlatDamage,
            1, 10),
        new UpgradeDefinition(
            IdVitality,
            "健壮肌肉",
            UpgradeRarity.Common,
            UpgradeCategory.Survival,
            UpgradeEffect.Vitality,
            1, 10, secondaryAmount: 0.1f),
        new UpgradeDefinition(
            IdMoveSpeed,
            "灵巧",
            UpgradeRarity.Common,
            UpgradeCategory.Survival,
            UpgradeEffect.MoveSpeed,
            10, 8, integerSteps: false),
        new UpgradeDefinition(
            IdDamagePercent,
            "伤害增幅",
            UpgradeRarity.Rare,
            UpgradeCategory.Universal,
            UpgradeEffect.DamagePercent,
            20, 10, integerSteps: false),
        new UpgradeDefinition(
            IdSniperCooldown,
            "稳定瞄准",
            UpgradeRarity.Rare,
            UpgradeCategory.Ranged,
            UpgradeEffect.SniperCooldown,
            30, 8, requiresSniper: true, integerSteps: false),
        new UpgradeDefinition(
            IdSniperPierce,
            "穿透弹",
            UpgradeRarity.Epic,
            UpgradeCategory.Ranged,
            UpgradeEffect.SniperPierce,
            1, 8, requiresSniper: true),
        new UpgradeDefinition(
            IdAttackSpeed,
            "攻速提升",
            UpgradeRarity.Rare,
            UpgradeCategory.Universal,
            UpgradeEffect.AttackSpeed,
            20, 5, integerSteps: false),
        new UpgradeDefinition(
            IdCritChance,
            "暴击率",
            UpgradeRarity.Rare,
            UpgradeCategory.Universal,
            UpgradeEffect.CritChance,
            10, 10, integerSteps: false),
        new UpgradeDefinition(
            IdCritDamage,
            "暴击效果",
            UpgradeRarity.Rare,
            UpgradeCategory.Universal,
            UpgradeEffect.CritDamage,
            20, 10, requiresCrit: true, integerSteps: false),
        new UpgradeDefinition(
            IdExtraSniperBullets,
            "连射",
            UpgradeRarity.Epic,
            UpgradeCategory.Ranged,
            UpgradeEffect.ExtraSniperBullets,
            1, 3, requiresSniper: true, secondaryAmount: 70f, scalesWithLegendary: false),
        new UpgradeDefinition(
            IdSniperKillHeal,
            "击杀回血",
            UpgradeRarity.Rare,
            UpgradeCategory.Ranged,
            UpgradeEffect.SniperKillHeal,
            1, 5, requiresSniper: true),
        new UpgradeDefinition(
            IdDodgeShot,
            "闪避射击",
            UpgradeRarity.Rare,
            UpgradeCategory.Ranged,
            UpgradeEffect.DodgeShot,
            50, 1, requiresSniper: true, secondaryAmount: 1.5f, integerSteps: false),
        new UpgradeDefinition(
            IdMeleeRange,
            "攻击范围",
            UpgradeRarity.Rare,
            UpgradeCategory.Melee,
            UpgradeEffect.MeleeRange,
            20, 8, integerSteps: false),
        new UpgradeDefinition(
            IdBloodthirst,
            "渴血",
            UpgradeRarity.Rare,
            UpgradeCategory.Melee,
            UpgradeEffect.Bloodthirst,
            1, 1),
        new UpgradeDefinition(
            IdBattleGrowth,
            "越战越勇",
            UpgradeRarity.Rare,
            UpgradeCategory.Melee,
            UpgradeEffect.BattleGrowth,
            1, 1, secondaryAmount: 5f, scalesWithLegendary: false),
        new UpgradeDefinition(
            IdSwapGun,
            "拔枪",
            UpgradeRarity.Rare,
            UpgradeCategory.CrossWeapon,
            UpgradeEffect.SwapGun,
            33.34f, 1, requiresSniper: true, secondaryAmount: 2f, integerSteps: false),
        new UpgradeDefinition(
            IdSwapBlade,
            "拔刀",
            UpgradeRarity.Rare,
            UpgradeCategory.CrossWeapon,
            UpgradeEffect.SwapBlade,
            33.34f, 1, requiresSniper: true, secondaryAmount: 2f, integerSteps: false),
        new UpgradeDefinition(
            IdRangedDamageMark,
            "近战印记",
            UpgradeRarity.Rare,
            UpgradeCategory.CrossWeapon,
            UpgradeEffect.RangedDamageMark,
            50, 1, requiresSniper: true, secondaryAmount: 2f, integerSteps: false),
        new UpgradeDefinition(
            IdMeleeDamageMark,
            "狙击印记",
            UpgradeRarity.Rare,
            UpgradeCategory.CrossWeapon,
            UpgradeEffect.MeleeDamageMark,
            50, 1, requiresSniper: true, secondaryAmount: 2f, integerSteps: false),
        new UpgradeDefinition(
            IdBreathRegen,
            "呼吸回血",
            UpgradeRarity.Rare,
            UpgradeCategory.Survival,
            UpgradeEffect.BreathRegen,
            5f, 1, secondaryAmount: 3f, integerSteps: false),
        new UpgradeDefinition(
            IdReviveArmor,
            "复活甲",
            UpgradeRarity.Epic,
            UpgradeCategory.Survival,
            UpgradeEffect.ReviveArmor,
            30f, 1, secondaryAmount: 3f, integerSteps: false, scalesWithLegendary: false),
        new UpgradeDefinition(
            IdWaltz,
            "华尔兹",
            UpgradeRarity.Legendary,
            UpgradeCategory.Legendary,
            UpgradeEffect.Waltz,
            6f, 1, requiresCrit: true, integerSteps: false, scalesWithLegendary: false),
        new UpgradeDefinition(
            IdUsb,
            "U盘",
            UpgradeRarity.Legendary,
            UpgradeCategory.Legendary,
            UpgradeEffect.Usb,
            8f, 1, requiresSniper: true, secondaryAmount: 8f, integerSteps: false, scalesWithLegendary: false),
        new UpgradeDefinition(
            IdNumbers,
            "数值！",
            UpgradeRarity.Legendary,
            UpgradeCategory.Legendary,
            UpgradeEffect.Numbers,
            1f, 1, integerSteps: false, scalesWithLegendary: false),
        new UpgradeDefinition(
            IdOperation,
            "操作！",
            UpgradeRarity.Legendary,
            UpgradeCategory.Legendary,
            UpgradeEffect.Operation,
            1f, 1, integerSteps: false, scalesWithLegendary: false),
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

    /// <summary>热更后的基础主数值；没有热更覆盖时就是 UpgradeDefinition.Amount。</summary>
    public static float BasePrimaryAmount(UpgradeDefinition definition)
    {
        if (definition == null) return 0f;
        return HotUpdateRuntime.GetUpgradeAmount(definition.Id, definition.Amount);
    }

    /// <summary>热更后的基础副数值；没有热更覆盖时就是 UpgradeDefinition.SecondaryAmount。</summary>
    public static float BaseSecondaryAmount(UpgradeDefinition definition)
    {
        if (definition == null) return 0f;
        return HotUpdateRuntime.GetUpgradeSecondary(definition.Id, definition.SecondaryAmount);
    }

    /// <summary>只乘一次全局倍率，不做取整；用于“数值值”显示和自定义倍率效果。</summary>
    public static float ScaleRaw(float baseValue, UpgradeDefinition definition, UpgradeScaling scaling)
    {
        if (definition == null || !definition.ScalesWithLegendary) return baseValue;
        return baseValue * scaling.Multiplier;
    }

    /// <summary>每层主数值：非整数步长直接乘倍率；整数步长向上取整且至少为 1（底数为 0 时仍为 0）。</summary>
    public static float EffectivePrimaryPerStack(UpgradeDefinition definition, UpgradeScaling scaling)
    {
        if (definition == null) return 0f;
        float value = ScaleRaw(BasePrimaryAmount(definition), definition, scaling);
        if (definition.IntegerSteps)
            value = value <= 0f ? 0f : (float)Math.Ceiling(value - 0.0001f);
        return Math.Max(0f, value);
    }

    public static float EffectiveSecondaryPerStack(UpgradeDefinition definition, UpgradeScaling scaling)
    {
        if (definition == null) return 0f;
        float baseValue = BaseSecondaryAmount(definition);
        float value = definition.ScalesWithLegendary
            ? baseValue * scaling.Multiplier
            : baseValue;
        return Math.Max(0f, value);
    }

    public static int EffectiveIntPerStack(UpgradeDefinition definition, UpgradeScaling scaling)
    {
        return (int)Math.Ceiling(EffectivePrimaryPerStack(definition, scaling) - 0.0001f);
    }

    /// <summary>按当前“数值/操作”状态生成与服务器结算完全一致的卡面说明。</summary>
    public static string Describe(UpgradeDefinition definition, UpgradeScaling scaling)
    {
        if (definition == null) return string.Empty;

        float primary = EffectivePrimaryPerStack(definition, scaling);
        float secondary = EffectiveSecondaryPerStack(definition, scaling);

        switch (definition.Effect)
        {
            case UpgradeEffect.UnlockSniper:
                return "获得狙击枪：按 2 切换，鼠标瞄准，不消耗弹药。";
            case UpgradeEffect.FlatDamage:
                return "所有武器伤害 +" + Format(primary, "0.#") + "。";
            case UpgradeEffect.Vitality:
                return "最大生命 +" + Format(primary, "0") + " 并回复等量生命；每秒回血 +" +
                       Format(secondary, "0.##") + "。";
            case UpgradeEffect.MoveSpeed:
                return "移动速度 +" + Format(primary, "0.#") + "%（同类相加）。";
            case UpgradeEffect.DamagePercent:
                return "所有武器伤害 +" + Format(primary, "0.#") + "%（同类相加）。";
            case UpgradeEffect.SniperCooldown:
                return "狙击枪攻击间隔 -" + Format(primary, "0.#") + "%（每层按当前间隔乘算，最低 0.05 秒）。";
            case UpgradeEffect.SniperPierce:
                return "狙击枪可额外穿透 " + Format(primary, "0") + " 个敌人。";
            case UpgradeEffect.AttackSpeed:
                return "所有武器攻击间隔 -" + Format(primary, "0.#") + "%（每层按当前间隔乘算，最低 0.05 倍 / 0.05 秒）。";
            case UpgradeEffect.CritChance:
                return "暴击率 +" + Format(primary, "0.#") + " 个百分点（最高 100%；基础暴击伤害 150%）。";
            case UpgradeEffect.CritDamage:
                return "暴击伤害 +" + Format(primary, "0.#") + " 个百分点（150% 起同类相加）。";
            case UpgradeEffect.ExtraSniperBullets:
                return "每次狙击额外射出 " + Format(primary, "0") + " 发精准子弹，每发造成 " +
                       Format(secondary, "0.#") + "% 伤害，分别判定暴击与穿透（不受数值！/操作！影响）。";
            case UpgradeEffect.SniperKillHeal:
                return "狙击枪击杀敌人回复 " + Format(primary, "0") + " 点生命。";
            case UpgradeEffect.DodgeShot:
                return "冲刺（闪避）后 " + Format(secondary, "0.#") + " 秒内，下一发狙击攻击间隔 -" +
                       Format(primary, "0.#") + "%（按当前间隔乘算，触发一次后消耗）。";
            case UpgradeEffect.MeleeRange:
                return "近战攻击范围 ×" + Format(1f + primary / 100f, "0.##") +
                       "（每次升级独立乘区，上限 ×" + Format(MaxMeleeRangeScale, "0.##") + "）。";
            case UpgradeEffect.Bloodthirst:
                return "近战每命中一名敌人回复 " + Format(primary, "0") + " 点生命，每次挥砍最多触发 " +
                       BloodthirstMaxTriggersPerSwing + " 次。";
            case UpgradeEffect.BattleGrowth:
                return "获得后每击杀 " + Format(secondary, "0") + " 名敌人，最大生命 +" + Format(primary, "0") +
                       "（最多 +" + BattleGrowthMaxHp + "；不受数值！/操作！影响）。";
            case UpgradeEffect.SwapGun:
                return "近战击杀后 " + Format(secondary, "0.#") + " 秒内，狙击枪攻击间隔 -" +
                       Format(primary, "0.#") + "%（按当前间隔乘算，重复触发只刷新时间）。";
            case UpgradeEffect.SwapBlade:
                return "狙击枪击杀后 " + Format(secondary, "0.#") + " 秒内，近战攻击间隔 -" +
                       Format(primary, "0.#") + "%（按当前间隔乘算，重复触发只刷新时间）。";
            case UpgradeEffect.RangedDamageMark:
                return "近战击杀后 " + Format(secondary, "0.#") + " 秒内，狙击枪伤害 +" +
                       Format(primary, "0.#") + "%（与伤害增幅同类相加，重复触发只刷新时间）。";
            case UpgradeEffect.MeleeDamageMark:
                return "狙击枪击杀后 " + Format(secondary, "0.#") + " 秒内，近战伤害 +" +
                       Format(primary, "0.#") + "%（与伤害增幅同类相加，重复触发只刷新时间）。";
            case UpgradeEffect.BreathRegen:
                return Format(secondary, "0.#") + " 秒未受伤后，每秒回复 " + Format(primary, "0.##") +
                       "% 最大生命，并使其他回血效果翻倍。";
            case UpgradeEffect.ReviveArmor:
                return "受到致命伤时免于死亡，生命恢复到 " + Format(primary, "0") + "% 最大生命并获得 " +
                       Format(secondary, "0.#") + " 秒无敌；每次任务仅触发 1 次，不可叠加。";
            case UpgradeEffect.Waltz:
                return "暴击击杀后 " + Format(primary, "0.#") + " 秒内，免疫下一次受到的伤害；重复触发只刷新时间，不可叠加。";
            case UpgradeEffect.Usb:
                return "每 " + Format(primary, "0.#") + " 秒，下一发狙击会锁定准星 " + Format(secondary, "0.#") +
                       " 单位内最近的敌人，子弹无视地形并必定命中该目标；未找到目标不消耗。";
            case UpgradeEffect.Numbers:
                return "所有已获得和之后获得的普通/稀有/史诗升级数值 ×1.3（不含规则/次数类与传说升级）。";
            case UpgradeEffect.Operation:
                return "所有已获得和之后获得的普通/稀有/史诗升级数值 ×2（不含规则/次数类与传说升级；与“数值！”按固定顺序乘算后向上取整）。";
            default:
                return string.Empty;
        }
    }

    private static string Format(float value, string format)
    {
        return value.ToString(format, CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// 纯数据的三选一抽取器：不依赖 UnityEngine，方便在 EditMode/控制台测试。
/// 保底规则：
/// 1. 尚未解锁狙击枪且已选升级次数小于保底次数时，第一个选项固定为狙击枪；
/// 2. 狙击枪专属必须已解锁；暴击依赖项必须已有暴击率；
/// 3. 传说牌 10 级前不出现；达到 10 级且本局未使用传说保底时，本次三选一固定包含 1 张可用传说牌；
///    保底触发后（或非保底时段），每次三选一有 2% 概率出现 1 张传说牌；单次最多 1 张；
/// 4. 若抽出的选项里没有通用/生存牌，且池中有可用候选，则把最后一个非保底、非传说选项替换为通用/生存牌。
/// </summary>
public static class UpgradeRoller
{
    public static int[] Roll(
        int[] stacksById,
        bool sniperUnlocked,
        int completedLevelUps,
        int choiceCount,
        Random random,
        int guaranteedSniperLevelUps = UpgradeCatalog.SniperUnlockGuaranteedLevelUps,
        int sharedLevel = 1,
        bool useLegendaryGuarantee = false,
        int baseCritChancePercent = 0)
    {
        if (choiceCount <= 0) return Array.Empty<int>();
        if (random == null) random = new Random();

        // 大厅档案提供的暴击率也能满足“需要暴击率”的前置条件。
        bool hasCritChance = GetStacks(stacksById, UpgradeCatalog.IdCritChance) > 0 || baseCritChancePercent > 0;
        bool legendaryPoolOpen = sharedLevel >= UpgradeCatalog.LegendaryGuaranteeLevel;

        List<UpgradeDefinition> candidates = new List<UpgradeDefinition>();
        List<UpgradeDefinition> legendaryCandidates = new List<UpgradeDefinition>();
        foreach (UpgradeDefinition definition in UpgradeCatalog.All)
        {
            if (definition.IsSniperUnlock && sniperUnlocked) continue;
            if (definition.RequiresSniper && !sniperUnlocked) continue;
            if (definition.RequiresCrit && !hasCritChance) continue;

            int stack = GetStacks(stacksById, definition.Id);
            if (stack >= definition.MaxStacks) continue;

            if (definition.IsLegendary)
            {
                if (legendaryPoolOpen) legendaryCandidates.Add(definition);
            }
            else
            {
                candidates.Add(definition);
            }
        }

        List<int> picked = new List<int>(choiceCount);
        if (!sniperUnlocked && completedLevelUps < Math.Max(0, guaranteedSniperLevelUps))
        {
            picked.Add(UpgradeCatalog.IdUnlockSniper);
            candidates.RemoveAll(definition => definition.Id == UpgradeCatalog.IdUnlockSniper);
        }

        // 传说牌不走普通权重池：10 级保底一次；保底用完后每次三选一 2% 概率；单次最多 1 张。
        if (picked.Count < choiceCount && legendaryPoolOpen && legendaryCandidates.Count > 0)
        {
            bool rollLegendary = useLegendaryGuarantee ||
                                 random.NextDouble() < UpgradeCatalog.LegendaryOfferChance;
            if (rollLegendary)
            {
                UpgradeDefinition legendary = PickWeighted(legendaryCandidates, random);
                if (legendary != null)
                {
                    picked.Add(legendary.Id);
                    legendaryCandidates.Remove(legendary);
                }
            }
        }

        while (picked.Count < choiceCount && candidates.Count > 0)
        {
            UpgradeDefinition selected = PickWeighted(candidates, random);
            if (selected == null) break;
            picked.Add(selected.Id);
            candidates.Remove(selected);
        }

        EnsureAnchorCard(picked, candidates, random);
        return picked.ToArray();
    }

    private static UpgradeDefinition PickWeighted(List<UpgradeDefinition> candidates, Random random)
    {
        int totalWeight = 0;
        for (int i = 0; i < candidates.Count; i++)
            totalWeight += Math.Max(0, candidates[i].SelectionWeight);
        if (totalWeight <= 0) return null;

        int roll = random.Next(totalWeight);
        for (int i = 0; i < candidates.Count; i++)
        {
            UpgradeDefinition definition = candidates[i];
            roll -= Math.Max(0, definition.SelectionWeight);
            if (roll < 0) return definition;
        }
        return null;
    }

    private static void EnsureAnchorCard(List<int> picked, List<UpgradeDefinition> candidates, Random random)
    {
        if (picked.Count == 0) return;
        foreach (int id in picked)
        {
            UpgradeDefinition definition = UpgradeCatalog.Find(id);
            if (definition != null && definition.IsAnchor) return;
        }

        List<UpgradeDefinition> anchors = new List<UpgradeDefinition>();
        foreach (UpgradeDefinition definition in candidates)
        {
            if (definition.IsAnchor && !picked.Contains(definition.Id))
                anchors.Add(definition);
        }
        if (anchors.Count == 0) return;

        int replaceIndex = -1;
        for (int i = picked.Count - 1; i >= 0; i--)
        {
            UpgradeDefinition current = UpgradeCatalog.Find(picked[i]);
            if (current == null) continue;
            if (current.IsSniperUnlock || current.IsLegendary) continue;
            replaceIndex = i;
            break;
        }
        if (replaceIndex < 0) return;

        int totalWeight = 0;
        for (int i = 0; i < anchors.Count; i++)
            totalWeight += Math.Max(0, anchors[i].SelectionWeight);
        if (totalWeight <= 0) return;

        int roll = random.Next(totalWeight);
        UpgradeDefinition replacement = anchors[0];
        for (int i = 0; i < anchors.Count; i++)
        {
            roll -= Math.Max(0, anchors[i].SelectionWeight);
            if (roll < 0)
            {
                replacement = anchors[i];
                break;
            }
        }

        int oldId = picked[replaceIndex];
        picked[replaceIndex] = replacement.Id;
        for (int i = candidates.Count - 1; i >= 0; i--)
        {
            if (candidates[i].Id == replacement.Id || candidates[i].Id == oldId)
                candidates.RemoveAt(i);
        }
        candidates.Add(UpgradeCatalog.Find(oldId));
    }

    public static int[] EmptyStacks()
    {
        return new int[UpgradeCatalog.MaxId + 1];
    }

    private static int GetStacks(int[] stacksById, int id)
    {
        if (stacksById == null || id < 0 || id >= stacksById.Length) return 0;
        return Math.Max(0, stacksById[id]);
    }
}
