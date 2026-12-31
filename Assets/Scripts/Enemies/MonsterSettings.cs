using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Mission 场景里的怪物数值统一入口：挂在 Hierarchy 根对象 MonsterSettings 上。
/// 波次导演生成敌人后、联网同步前，会按预制体找到这里的对应条目并把数值应用到这一只怪身上；
/// 预制体只负责外观、动画、碰撞体和 NGO 哈希，数值以这里为准（服务器权威）。
/// 修改后对新生成的敌人生效；已经场上的敌人需要重新开局或等下一次刷新。
/// </summary>
[DisallowMultipleComponent]
public sealed class MonsterSettings : MonoBehaviour
{
    [Serializable]
    public sealed class SlimeEntry
    {
        [Tooltip("只在 Inspector 里方便辨认，不参与逻辑")]
        public string label = "";
        [Tooltip("必须和波次导演 waves 里拖的史莱姆预制体一致（按引用或名字匹配）")]
        public Enemy prefab;
        [Min(1)] public int maxHp = 3;
        [Min(0)] public int experienceReward = 1;
        [Min(0)] public int contactDamage = 1;
        [Min(0.05f)] public float contactCooldown = 0.5f;
        [Tooltip("落地后停多久再起跳（秒）；越小跳得越频繁")]
        [Min(0.05f)] public float hopInterval = 2f;
        [Tooltip("起跳初速；越大跳得越高越远")]
        [Min(0.1f)] public float hopSpeed = 8f;
    }

    [Serializable]
    public sealed class BatEntry
    {
        [Tooltip("只在 Inspector 里方便辨认，不参与逻辑")]
        public string label = "";
        [Tooltip("必须和波次导演 waves 里拖的蝙蝠预制体一致（按引用或名字匹配）")]
        public Enemy prefab;
        [Min(1)] public int maxHp = 1;
        [Min(0)] public int experienceReward = 1;
        [Min(0)] public int contactDamage = 1;
        [Min(0.05f)] public float contactCooldown = 0.5f;
        [Tooltip("巡逻飞行速度")]
        [Min(0.05f)] public float patrolSpeed = 1.8f;
        [Tooltip("追击速度；普通波次也受这里控制，最终逃跑阶段另用 escapeBatChaseSpeed")]
        [Min(0.05f)] public float chaseSpeed = 3.2f;
        [Tooltip("发现玩家的视野半径")]
        [Min(0.1f)] public float sightRadius = 12f;
    }

    [Header("史莱姆（A 区 T1 / B 区 T2 / C1 T3 / C2 T4）")]
    [SerializeField] private SlimeEntry[] slimes = Array.Empty<SlimeEntry>();

    [Header("蝙蝠（A 区 T1 / B 区 T2 / C1 T3 / C2 T4 / 洞穴持续波次）")]
    [SerializeField] private BatEntry[] bats = Array.Empty<BatEntry>();

    [Header("最终逃跑阶段")]
    [Tooltip("C4 安放后洞穴蝙蝠的追击速度；玩家基础移速 6，默认 6.6 = 快 10%，靠冲刺拉开")]
    [Min(0f)]
    [SerializeField] private float escapeBatChaseSpeed = 6.6f;

    private readonly HashSet<string> missingWarned = new HashSet<string>();

    public float EscapeBatChaseSpeed => Mathf.Max(0f, escapeBatChaseSpeed);

    /// <summary>
    /// 服务器生成敌人后调用：按传入的波次预制体匹配并覆盖这一只怪的数值。
    /// 找不到对应条目时保留预制体默认值并只警告一次。
    /// </summary>
    public bool TryApplyToServer(Enemy sourcePrefab, Enemy instance)
    {
        if (instance == null) return false;

        for (int i = 0; i < slimes.Length; i++)
        {
            SlimeEntry entry = slimes[i];
            if (entry == null || !MatchesPrefab(entry.prefab, sourcePrefab)) continue;

            instance.ApplyServerStats(entry.maxHp, entry.experienceReward, entry.contactDamage, entry.contactCooldown);
            if (instance is EnemySlime slime)
                slime.ApplyServerTuning(entry.hopInterval, entry.hopSpeed);
            else
                Debug.LogWarning($"[MonsterSettings] 「{entry.label}」配置的是史莱姆，但生成出来的不是 EnemySlime，只应用了公共数值。", this);
            return true;
        }

        for (int i = 0; i < bats.Length; i++)
        {
            BatEntry entry = bats[i];
            if (entry == null || !MatchesPrefab(entry.prefab, sourcePrefab)) continue;

            instance.ApplyServerStats(entry.maxHp, entry.experienceReward, entry.contactDamage, entry.contactCooldown);
            if (instance is EnemyBat bat)
                bat.ApplyServerTuning(entry.patrolSpeed, entry.chaseSpeed, entry.sightRadius);
            else
                Debug.LogWarning($"[MonsterSettings] 「{entry.label}」配置的是蝙蝠，但生成出来的不是 EnemyBat，只应用了公共数值。", this);
            return true;
        }

        string missingName = sourcePrefab != null ? sourcePrefab.name : instance.name;
        if (missingWarned.Add(missingName))
            Debug.LogWarning($"[MonsterSettings] 没有找到「{missingName}」的配置，这只怪将沿用预制体默认数值，请在 Mission 场景根对象 MonsterSettings 中补一条。", this);
        return false;
    }

    private static bool MatchesPrefab(Enemy configured, Enemy sourcePrefab)
    {
        if (configured == null || sourcePrefab == null) return false;
        if (configured == sourcePrefab) return true;
        return string.Equals(configured.name, sourcePrefab.name, StringComparison.Ordinal);
    }
}
