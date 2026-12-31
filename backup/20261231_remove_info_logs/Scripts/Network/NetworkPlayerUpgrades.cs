using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>跨武器/闪避/华尔兹的临时 Buff 位。服务器负责计时，客户端只读镜像用于冷却预估和后续 UI。</summary>
[Flags]
public enum UpgradeBuffFlags
{
    None = 0,
    GunSwap = 1 << 0,
    BladeSwap = 1 << 1,
    RangedMark = 1 << 2,
    MeleeMark = 1 << 3,
    DodgeShot = 1 << 4,
    Waltz = 1 << 5,
}

/// <summary>
/// 随机升级的实际效果与服务器权威结算。
/// 所有伤害、暴击、回血、复活甲、华尔兹、U 盘和击杀触发都只在服务器执行；
/// 客户端只读取同步后的层数来算卡面说明和本地冷却预估。
/// </summary>
public sealed partial class NetworkPlayer
{
    private const float MeleeReachLatencyTolerance = 2.5f;

    private readonly NetworkVariable<int> temporaryBuffMask = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    // ── 仅服务器使用的计时/累计状态 ──
    private float gunSwapBuffUntil;
    private float bladeSwapBuffUntil;
    private float rangedMarkBuffUntil;
    private float meleeMarkBuffUntil;
    private float dodgeShotBuffUntil;
    private float waltzReadyUntil;
    private float usbNextReadyServerTime;
    private float lastDamageServerTime = -9999f;
    private float pendingRegenHeal;
    private int battleGrowthKills;
    private int battleGrowthBonusHp;
    private bool reviveArmorConsumed;
    private bool legendaryGuaranteeUsed;

    private int lastMeleeSwingId = int.MinValue;
    private readonly HashSet<ulong> meleeSwingHitTargets = new HashSet<ulong>();
    private int bloodthirstSwingId = int.MinValue;
    private int bloodthirstTriggersInSwing;

    private System.Random combatRandom;

    // ───────────────────────── 数值读取（所有端一致） ─────────────────────────

    private UpgradeScaling CurrentUpgradeScaling()
    {
        return new UpgradeScaling(
            GetUpgradeStacks(UpgradeCatalog.IdNumbers) > 0,
            GetUpgradeStacks(UpgradeCatalog.IdOperation) > 0);
    }

    /// <summary>三选一 UI 用：卡面数值与服务器结算共用 UpgradeCatalog 的同一套缩放函数。</summary>
    public string DescribeUpgrade(UpgradeDefinition definition)
    {
        return UpgradeCatalog.Describe(definition, CurrentUpgradeScaling());
    }

    private float SumUpgradePrimary(UpgradeEffect effect)
    {
        UpgradeScaling scaling = CurrentUpgradeScaling();
        float total = 0f;
        foreach (UpgradeDefinition definition in UpgradeCatalog.All)
        {
            if (definition.Effect != effect) continue;
            int stacks = GetUpgradeStacks(definition.Id);
            if (stacks <= 0) continue;
            total += stacks * UpgradeCatalog.EffectivePrimaryPerStack(definition, scaling);
        }
        return total;
    }

    private int SumUpgradePrimaryInt(UpgradeEffect effect)
    {
        return Mathf.Max(0, Mathf.RoundToInt(SumUpgradePrimary(effect)));
    }

    private float ScaledPrimaryById(int upgradeId)
    {
        UpgradeDefinition definition = UpgradeCatalog.Find(upgradeId);
        if (definition == null || GetUpgradeStacks(upgradeId) <= 0) return 0f;
        return UpgradeCatalog.EffectivePrimaryPerStack(definition, CurrentUpgradeScaling());
    }

    private float ScaledSecondaryById(int upgradeId)
    {
        UpgradeDefinition definition = UpgradeCatalog.Find(upgradeId);
        if (definition == null || GetUpgradeStacks(upgradeId) <= 0) return 0f;
        return UpgradeCatalog.EffectiveSecondaryPerStack(definition, CurrentUpgradeScaling());
    }

    private float UnscaledPrimaryById(int upgradeId)
    {
        UpgradeDefinition definition = UpgradeCatalog.Find(upgradeId);
        return UpgradeCatalog.BasePrimaryAmount(definition);
    }

    private float UnscaledSecondaryById(int upgradeId)
    {
        UpgradeDefinition definition = UpgradeCatalog.Find(upgradeId);
        return UpgradeCatalog.BaseSecondaryAmount(definition);
    }

    private int ScaledIntPrimaryById(int upgradeId)
    {
        return Mathf.Max(0, Mathf.RoundToInt(ScaledPrimaryById(upgradeId)));
    }

    private float FlatDamageBonusTotal => SumUpgradePrimaryInt(UpgradeEffect.FlatDamage);
    private float DamagePercentBonusTotal => SumUpgradePrimary(UpgradeEffect.DamagePercent) + profileDamagePercentBonus.Value;
    private float CritChancePercentTotal => Mathf.Clamp(
        UpgradeCatalog.BaseCritChancePercent + profileCritChancePercent.Value + SumUpgradePrimary(UpgradeEffect.CritChance),
        0f, UpgradeCatalog.CritChanceCapPercent);
    private float CritDamagePercentTotal => Mathf.Clamp(
        UpgradeCatalog.BaseCritDamagePercent + SumUpgradePrimary(UpgradeEffect.CritDamage),
        100f, UpgradeCatalog.CritDamageCapPercent);

    public float CritChancePercent => CritChancePercentTotal;
    public float CritDamagePercent => CritDamagePercentTotal;

    /// <summary>把某个升级的每层数值作为独立乘区叠到当前间隔倍率上：每层都对当前间隔缩减一次，不相加。</summary>
    private float ApplyStackedIntervalReduction(float currentMultiplier, int upgradeId)
    {
        int stacks = GetUpgradeStacks(upgradeId);
        if (stacks <= 0) return currentMultiplier;

        float perStack = ScaledPrimaryById(upgradeId);
        for (int i = 0; i < stacks; i++)
            currentMultiplier = ProgressionTuning.ApplyIntervalReduction(currentMultiplier, perStack);
        return currentMultiplier;
    }

    /// <summary>近战攻击间隔倍率（1 = 原速；越小越快）。攻速提升每层与拔刀都按当前间隔乘算。</summary>
    public float MeleeAttackIntervalMultiplier
    {
        get
        {
            float multiplier = ApplyStackedIntervalReduction(1f, UpgradeCatalog.IdAttackSpeed);
            if (IsUpgradeBuffActive(UpgradeBuffFlags.BladeSwap, bladeSwapBuffUntil))
            {
                multiplier = ProgressionTuning.ApplyIntervalReduction(
                    multiplier, ScaledPrimaryById(UpgradeCatalog.IdSwapBlade));
            }
            return Mathf.Clamp(multiplier, UpgradeCatalog.MinMeleeAttackIntervalScale, 1f);
        }
    }

    /// <summary>近战判定盒倍率：每层独立乘区，设置总上限防止超出屏幕。</summary>
    public float MeleeRangeScale
    {
        get
        {
            int stacks = GetUpgradeStacks(UpgradeCatalog.IdMeleeRange);
            if (stacks <= 0) return 1f;
            float perStack = 1f + ScaledPrimaryById(UpgradeCatalog.IdMeleeRange) / 100f;
            float scale = Mathf.Pow(Mathf.Max(1f, perStack), stacks);
            return Mathf.Clamp(scale, 1f, UpgradeCatalog.MaxMeleeRangeScale);
        }
    }

    /// <summary>狙击最终间隔倍率：攻速提升/稳定瞄准逐层乘算后，再把生效中的临时 Buff 按当前间隔乘算。</summary>
    private float ComputeSniperIntervalMultiplier(bool includeTemporaryBuffs)
    {
        float multiplier = ApplyStackedIntervalReduction(1f, UpgradeCatalog.IdAttackSpeed);
        multiplier = ApplyStackedIntervalReduction(multiplier, UpgradeCatalog.IdSniperCooldown);

        if (includeTemporaryBuffs)
        {
            if (IsUpgradeBuffActive(UpgradeBuffFlags.GunSwap, gunSwapBuffUntil))
            {
                multiplier = ProgressionTuning.ApplyIntervalReduction(
                    multiplier, ScaledPrimaryById(UpgradeCatalog.IdSwapGun));
            }
            if (IsUpgradeBuffActive(UpgradeBuffFlags.DodgeShot, dodgeShotBuffUntil))
            {
                multiplier = ProgressionTuning.ApplyIntervalReduction(
                    multiplier, ScaledPrimaryById(UpgradeCatalog.IdDodgeShot));
            }
        }

        return Mathf.Clamp(multiplier, 0f, 1f);
    }

    /// <summary>与服务器 CurrentSniperCooldownSeconds 相同的口径；客户端读的是临时 Buff 镜像位。</summary>
    private float ComputeCurrentSniperCooldownSeconds()
    {
        return Tuning.EffectiveSniperCooldown(ComputeSniperIntervalMultiplier(true));
    }

    /// <summary>基础狙击间隔（不含 2 秒临时 Buff），用于 UI/卡面预估。</summary>
    private float ComputeBaseSniperCooldownSeconds()
    {
        return Tuning.EffectiveSniperCooldown(ComputeSniperIntervalMultiplier(false));
    }

    /// <summary>给后续 HUD 用的只读查询：本机玩家当前是否带着某个临时 Buff。</summary>
    public bool HasUpgradeBuff(UpgradeBuffFlags flag)
    {
        if (flag == UpgradeBuffFlags.None) return false;
        switch (flag)
        {
            case UpgradeBuffFlags.GunSwap: return IsUpgradeBuffActive(flag, gunSwapBuffUntil);
            case UpgradeBuffFlags.BladeSwap: return IsUpgradeBuffActive(flag, bladeSwapBuffUntil);
            case UpgradeBuffFlags.RangedMark: return IsUpgradeBuffActive(flag, rangedMarkBuffUntil);
            case UpgradeBuffFlags.MeleeMark: return IsUpgradeBuffActive(flag, meleeMarkBuffUntil);
            case UpgradeBuffFlags.DodgeShot: return IsUpgradeBuffActive(flag, dodgeShotBuffUntil);
            case UpgradeBuffFlags.Waltz: return IsUpgradeBuffActive(flag, waltzReadyUntil);
            default: return false;
        }
    }

    private bool IsUpgradeBuffActive(UpgradeBuffFlags flag, float serverExpiryTime)
    {
        if (IsServer) return Time.time < serverExpiryTime;
        return (temporaryBuffMask.Value & (int)flag) != 0;
    }

    private void ServerRefreshBuff(ref float expiryField, float duration)
    {
        expiryField = Mathf.Max(expiryField, Time.time + Mathf.Max(0f, duration));
    }

    private void ServerSyncTemporaryBuffMask()
    {
        if (!IsServer || !IsSpawned) return;
        float now = Time.time;
        int mask = 0;
        if (now < gunSwapBuffUntil) mask |= (int)UpgradeBuffFlags.GunSwap;
        if (now < bladeSwapBuffUntil) mask |= (int)UpgradeBuffFlags.BladeSwap;
        if (now < rangedMarkBuffUntil) mask |= (int)UpgradeBuffFlags.RangedMark;
        if (now < meleeMarkBuffUntil) mask |= (int)UpgradeBuffFlags.MeleeMark;
        if (now < dodgeShotBuffUntil) mask |= (int)UpgradeBuffFlags.DodgeShot;
        if (now < waltzReadyUntil) mask |= (int)UpgradeBuffFlags.Waltz;
        if (temporaryBuffMask.Value != mask)
            temporaryBuffMask.Value = mask;
    }

    private void ResetTransientUpgradeRuntimeServer()
    {
        gunSwapBuffUntil = 0f;
        bladeSwapBuffUntil = 0f;
        rangedMarkBuffUntil = 0f;
        meleeMarkBuffUntil = 0f;
        dodgeShotBuffUntil = 0f;
        waltzReadyUntil = 0f;
        usbNextReadyServerTime = 0f;
        lastDamageServerTime = -9999f;
        pendingRegenHeal = 0f;
        lastMeleeSwingId = int.MinValue;
        meleeSwingHitTargets.Clear();
        bloodthirstSwingId = int.MinValue;
        bloodthirstTriggersInSwing = 0;
        SyncTemporaryBuffMaskImmediate(0);
    }

    private void ResetUpgradeRuntimeStateServer()
    {
        ResetTransientUpgradeRuntimeServer();
        battleGrowthKills = 0;
        battleGrowthBonusHp = 0;
        reviveArmorConsumed = false;
        legendaryGuaranteeUsed = false;
    }

    private void SyncTemporaryBuffMaskImmediate(int value)
    {
        if (IsServer && IsSpawned && temporaryBuffMask.Value != value)
            temporaryBuffMask.Value = value;
    }

    // ───────────────────────── 服务器每帧：回血与临时状态 ─────────────────────────

    private void TickUpgradeEffectsServer(float deltaTime)
    {
        if (!IsServer || !IsSpawned) return;

        ServerSyncTemporaryBuffMask();

        if (health == null || health.IsDead)
        {
            pendingRegenHeal = 0f;
            return;
        }

        float rate = ComputeHealthRegenPerSecond();
        if (rate <= 0f)
        {
            pendingRegenHeal = 0f;
            return;
        }

        if (health.CurrentHp >= health.MaxHp)
        {
            pendingRegenHeal = 0f;
            return;
        }

        pendingRegenHeal += rate * Mathf.Max(0f, deltaTime);
        if (pendingRegenHeal < 1f) return;
        int whole = Mathf.FloorToInt(pendingRegenHeal);
        pendingRegenHeal -= whole;
        ApplyUpgradeHeal(whole);
    }

    /// <summary>
    /// 健壮肌肉：每秒 +0.1（受数值/操作影响）。
    /// 呼吸回血：未受伤 3 秒后额外按最大生命百分比回血（默认 5%/秒，按 10 点基础生命约 0.5 点/秒），并让健壮肌肉的回血翻倍。
    /// </summary>
    private float ComputeHealthRegenPerSecond()
    {
        if (health == null) return 0f;
        float vitalityRegen = SumUpgradePrimary(UpgradeEffect.Vitality) > 0f
            ? GetUpgradeStacks(UpgradeCatalog.IdVitality) * ScaledSecondaryById(UpgradeCatalog.IdVitality)
            : 0f;
        float total = vitalityRegen;
        if (GetUpgradeStacks(UpgradeCatalog.IdBreathRegen) > 0)
        {
            float idleSeconds = UnscaledSecondaryById(UpgradeCatalog.IdBreathRegen);
            if (Time.time - lastDamageServerTime >= idleSeconds)
            {
                float breathPercentPerSecond = ScaledPrimaryById(UpgradeCatalog.IdBreathRegen);
                total += health.MaxHp * Mathf.Max(0f, breathPercentPerSecond) / 100f;
                total += vitalityRegen; // “其他回血效果翻倍”：再补一份健壮肌肉
            }
        }
        return Mathf.Max(0f, total);
    }

    private void ServerMarkDamaged()
    {
        lastDamageServerTime = Time.time;
        pendingRegenHeal = 0f;
    }

    private void ServerHandleMeleeHitHeal(int swingId)
    {
        if (!IsServer) return;
        int heal = ScaledIntPrimaryById(UpgradeCatalog.IdBloodthirst);
        if (GetUpgradeStacks(UpgradeCatalog.IdBloodthirst) <= 0 || heal <= 0) return;

        if (swingId != bloodthirstSwingId)
        {
            bloodthirstSwingId = swingId;
            bloodthirstTriggersInSwing = 0;
        }
        if (bloodthirstTriggersInSwing >= UpgradeCatalog.BloodthirstMaxTriggersPerSwing) return;
        bloodthirstTriggersInSwing++;
        ApplyUpgradeHeal(heal);
    }

    private void ApplyUpgradeHeal(int amount)
    {
        if (!IsServer || !IsSpawned || health == null || health.IsDead || amount <= 0) return;
        int before = health.CurrentHp;
        int after = health.ServerHealBySupply(amount);
        if (after > before)
            UpgradeHealedRpc(after);
    }

    [Rpc(SendTo.NotServer)]
    private void UpgradeHealedRpc(int newHp)
    {
        if (IsServer) return;
        if (health != null)
            health.ClientReceiveSupplyHeal(newHp);
    }

    // ───────────────────────── 击杀触发（NetworkEnemy 在服务器调用） ─────────────────────────

    /// <summary>只有服务器在敌人死亡时调用一次。source 区分近战/狙击，criticalHit 只认实际暴击，不认爆头表现。</summary>
    internal void ServerHandleEnemyKilled(DamageSource source, bool criticalHit)
    {
        if (!IsServer || !IsSpawned) return;

        if (GetUpgradeStacks(UpgradeCatalog.IdBattleGrowth) > 0)
        {
            battleGrowthKills++;
            int killsPerStep = Mathf.Max(1, Mathf.RoundToInt(UnscaledSecondaryById(UpgradeCatalog.IdBattleGrowth)));
            int hpPerStep = Mathf.Max(1, Mathf.RoundToInt(UnscaledPrimaryById(UpgradeCatalog.IdBattleGrowth)));
            int targetBonus = Mathf.Min(
                UpgradeCatalog.BattleGrowthMaxHp,
                (battleGrowthKills / killsPerStep) * hpPerStep);
            if (targetBonus > battleGrowthBonusHp)
            {
                battleGrowthBonusHp = targetBonus;
                RebuildProgressionBonuses();
            }
        }

        if (source == DamageSource.Sniper)
        {
            if (GetUpgradeStacks(UpgradeCatalog.IdSniperKillHeal) > 0)
                ApplyUpgradeHeal(ScaledIntPrimaryById(UpgradeCatalog.IdSniperKillHeal));

            if (GetUpgradeStacks(UpgradeCatalog.IdSwapBlade) > 0)
                ServerRefreshBuff(ref bladeSwapBuffUntil, UnscaledSecondaryById(UpgradeCatalog.IdSwapBlade));
            if (GetUpgradeStacks(UpgradeCatalog.IdMeleeDamageMark) > 0)
                ServerRefreshBuff(ref meleeMarkBuffUntil, UnscaledSecondaryById(UpgradeCatalog.IdMeleeDamageMark));
        }
        else if (source == DamageSource.Melee)
        {
            if (GetUpgradeStacks(UpgradeCatalog.IdSwapGun) > 0)
                ServerRefreshBuff(ref gunSwapBuffUntil, UnscaledSecondaryById(UpgradeCatalog.IdSwapGun));
            if (GetUpgradeStacks(UpgradeCatalog.IdRangedDamageMark) > 0)
                ServerRefreshBuff(ref rangedMarkBuffUntil, UnscaledSecondaryById(UpgradeCatalog.IdRangedDamageMark));
        }

        if (criticalHit && GetUpgradeStacks(UpgradeCatalog.IdWaltz) > 0)
            ServerRefreshBuff(ref waltzReadyUntil, UnscaledPrimaryById(UpgradeCatalog.IdWaltz));

        ServerSyncTemporaryBuffMask();
    }

    // ───────────────────────── 伤害公式（服务器权威） ─────────────────────────

    private bool ServerRollCritical()
    {
        float chance = CritChancePercentTotal;
        if (chance <= 0f) return false;
        if (chance >= 100f) return true;
        if (combatRandom == null) combatRandom = new System.Random();
        return combatRandom.NextDouble() * 100.0 < chance;
    }

    private int ComputeMeleeDamage(bool critical)
    {
        float flat = (attack != null ? Mathf.Max(1, attack.damage) : 1) + FlatDamageBonusTotal;
        float percent = DamagePercentBonusTotal;
        if (IsUpgradeBuffActive(UpgradeBuffFlags.MeleeMark, meleeMarkBuffUntil))
            percent += ScaledPrimaryById(UpgradeCatalog.IdMeleeDamageMark);

        float raw = Mathf.Max(1f, flat) * (1f + Mathf.Max(0f, percent) / 100f);
        if (critical) raw *= CritDamagePercentTotal / 100f;
        return Mathf.Max(1, Mathf.CeilToInt(raw - 0.0001f));
    }

    private int ComputeSniperDamage(float bulletDamageFactor, bool critical)
    {
        float flat = Mathf.Max(1, Tuning.baseSniperDamage) + FlatDamageBonusTotal;
        float percent = DamagePercentBonusTotal;
        if (IsUpgradeBuffActive(UpgradeBuffFlags.RangedMark, rangedMarkBuffUntil))
            percent += ScaledPrimaryById(UpgradeCatalog.IdRangedDamageMark);

        float raw = Mathf.Max(1f, flat) * (1f + Mathf.Max(0f, percent) / 100f) *
                    Mathf.Max(0.05f, bulletDamageFactor);
        if (critical) raw *= CritDamagePercentTotal / 100f;
        return Mathf.Max(1, Mathf.CeilToInt(raw - 0.0001f));
    }

    // ───────────────────────── 近战命中请求（服务器结算） ─────────────────────────

    /// <summary>PlayerAttack 命中 NetworkEnemy 时由 Owner 调用；客户端发 RPC，房主直接结算。</summary>
    public void RequestMeleeHit(NetworkEnemy target, Vector2 from, Vector2 knockImpulse, int swingId)
    {
        if (!IsSpawned || !IsOwner || target == null) return;
        if (IsServer)
            ServerApplyMeleeHit(target, from, knockImpulse, swingId, OwnerClientId);
        else
            RequestMeleeHitServerRpc(target.NetworkObject, from, knockImpulse, swingId);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestMeleeHitServerRpc(
        NetworkObjectReference targetReference,
        Vector2 from,
        Vector2 knockImpulse,
        int swingId,
        RpcParams rpcParams = default)
    {
        if (!IsServer || !IsSpawned) return;
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
        if (!targetReference.TryGet(out NetworkObject targetObject) || targetObject == null) return;

        NetworkEnemy target = targetObject.GetComponent<NetworkEnemy>();
        if (target != null)
            ServerApplyMeleeHit(target, from, knockImpulse, swingId, rpcParams.Receive.SenderClientId);
    }

    private void ServerApplyMeleeHit(NetworkEnemy target, Vector2 from, Vector2 knockImpulse, int swingId, ulong senderClientId)
    {
        if (!IsServer || !IsSpawned || target == null || !target.IsSpawned || target.IsDead) return;
        if (senderClientId != OwnerClientId) return;
        if (health == null || health.IsDead) return;
        if (activeWeaponSlot.Value != 1) return;
        if (!IsMeleeTargetWithinReach(target)) return;

        if (swingId != lastMeleeSwingId)
        {
            // 不额外用固定 0.05 秒拦截新挥砍：攻速可以压到安全下限，只靠 swingId 去重同一次挥砍。
            lastMeleeSwingId = swingId;
            meleeSwingHitTargets.Clear();
        }
        if (!meleeSwingHitTargets.Add(target.NetworkObjectId)) return;

        bool critical = ServerRollCritical();
        int damage = ComputeMeleeDamage(critical);
        // 击退方向可以由客户端给（用于朝向），但力度上限以服务器配置的近战击退为准。
        float maxKnockback = attack != null ? Mathf.Max(0f, attack.knockback) : 0f;
        if (knockImpulse.sqrMagnitude > maxKnockback * maxKnockback && knockImpulse.sqrMagnitude > 0.0001f)
            knockImpulse = knockImpulse.normalized * maxKnockback;
        bool applied = target.ApplyAuthoritativeDamage(
            damage, from, knockImpulse, senderClientId, critical, DamageSource.Melee);
        if (!applied) return;

        ServerHandleMeleeHitHeal(swingId);

        if (attack != null && attack.debugHits)
        {
            Debug.Log($"[Upgrade] 服务器结算近战命中 {target.name}：{damage} 伤害{(critical ? "（暴击）" : "")}，swing={swingId}", this);
        }
    }

    private bool IsMeleeTargetWithinReach(NetworkEnemy target)
    {
        float baseReach = attack != null
            ? Mathf.Abs(attack.boxOffset.x) + Mathf.Abs(attack.boxSize.x) * 0.5f
            : 1.75f;
        float reach = Mathf.Max(0.5f, baseReach) * MeleeRangeScale + MeleeReachLatencyTolerance;
        Vector2 center = GetNetworkEnemyCenter(target);
        return Vector2.Distance((Vector2)transform.position, center) <= reach;
    }

    private static Vector2 GetNetworkEnemyCenter(NetworkEnemy enemy)
    {
        if (enemy == null) return Vector2.zero;
        Collider2D[] colliders = enemy.GetComponentsInChildren<Collider2D>();
        Vector2 fallback = enemy.transform.position;
        float bestArea = float.MaxValue;
        Vector2 best = fallback;
        for (int i = 0; i < colliders.Length; i++)
        {
            Collider2D col = colliders[i];
            if (col == null || col.isTrigger) continue;
            float area = col.bounds.size.x * col.bounds.size.y;
            if (area < bestArea)
            {
                bestArea = area;
                best = col.bounds.center;
            }
        }
        return bestArea < float.MaxValue ? best : fallback;
    }

    // ───────────────────────── 闪避射击触发 ─────────────────────────

    /// <summary>PlayerController 冲刺成功后由 Owner 调用；只有已经拥有“闪避射击”才会登记 1.5 秒窗口。</summary>
    public void NotifyLocalDashStarted()
    {
        if (!IsSpawned || !IsOwner) return;
        if (IsServer)
            ServerNotifyDashStarted(OwnerClientId);
        else
            NotifyDashStartedServerRpc();
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void NotifyDashStartedServerRpc(RpcParams rpcParams = default)
    {
        if (!IsServer || !IsSpawned) return;
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
        ServerNotifyDashStarted(rpcParams.Receive.SenderClientId);
    }

    private void ServerNotifyDashStarted(ulong senderClientId)
    {
        if (!IsServer || senderClientId != OwnerClientId) return;
        if (health == null || health.IsDead) return;
        if (GetUpgradeStacks(UpgradeCatalog.IdDodgeShot) <= 0) return;
        ServerRefreshBuff(ref dodgeShotBuffUntil, UnscaledSecondaryById(UpgradeCatalog.IdDodgeShot));
        ServerSyncTemporaryBuffMask();
    }

    // ───────────────────────── 受击防御：华尔兹 / 复活甲 ─────────────────────────

    /// <summary>在服务器真正扣血前调用；返回 true 表示这次伤害已经被完全挡下。</summary>
    private bool ServerTryConsumeWaltzDodge()
    {
        if (!IsServer || health == null) return false;
        if (Time.time >= waltzReadyUntil) return false;

        waltzReadyUntil = 0f;
        ServerMarkDamaged();
        ServerSyncTemporaryBuffMask();

        if (IsOwner)
        {
            if (health != null) health.PlayWaltzDodgeFeedback();
        }
        else
        {
            WaltzDodgedRpc();
        }
        Debug.Log($"[Upgrade] player {OwnerClientId} 华尔兹免疫了一次伤害。", this);
        return true;
    }

    [Rpc(SendTo.Owner)]
    private void WaltzDodgedRpc()
    {
        if (health != null)
            health.PlayWaltzDodgeFeedback();
    }

    /// <summary>致命伤害时检查复活甲；触发后返回 true，调用方不再执行普通扣血。</summary>
    private bool ServerTryPreventFatalDamage(int incomingDamage, out int restoredHp)
    {
        restoredHp = 0;
        if (!IsServer || health == null) return false;
        if (GetUpgradeStacks(UpgradeCatalog.IdReviveArmor) <= 0 || reviveArmorConsumed) return false;

        int safeDamage = Mathf.Max(1, incomingDamage);
        if (health.CurrentHp - safeDamage > 0) return false;

        reviveArmorConsumed = true;
        float healthPercent = Mathf.Max(1f, UnscaledPrimaryById(UpgradeCatalog.IdReviveArmor));
        float invincibleSeconds = Mathf.Max(0f, UnscaledSecondaryById(UpgradeCatalog.IdReviveArmor));
        restoredHp = Mathf.Clamp(Mathf.CeilToInt(health.MaxHp * healthPercent / 100f), 1, health.MaxHp);

        ServerMarkDamaged();
        health.ServerSetHealthForUpgrade(restoredHp, invincibleSeconds, true);
        ReviveArmorProcRpc(restoredHp, invincibleSeconds);
        Debug.Log($"[Upgrade] player {OwnerClientId} 复活甲触发：恢复 {restoredHp} 生命，无敌 {invincibleSeconds:0.#} 秒。", this);
        return true;
    }

    [Rpc(SendTo.NotServer)]
    private void ReviveArmorProcRpc(int restoredHp, float invincibleSeconds)
    {
        if (IsServer) return;
        if (health != null)
            health.ClientReceiveUpgradeFatalSave(restoredHp, invincibleSeconds);
    }

    // ───────────────────────── U 盘：下一次狙击锁定目标 ─────────────────────────

    private bool TryResolveUsbTarget(
        Vector2 origin,
        Vector2 aimPoint,
        float range,
        out Vector2 targetCenter,
        out Vector2 correctedDirection)
    {
        targetCenter = default;
        correctedDirection = default;

        if (GetUpgradeStacks(UpgradeCatalog.IdUsb) <= 0) return false;
        if (Time.time < usbNextReadyServerTime) return false;

        float aimRadius = Mathf.Max(0.5f, UnscaledSecondaryById(UpgradeCatalog.IdUsb));
        NetworkEnemy[] enemies = FindObjectsByType<NetworkEnemy>(FindObjectsInactive.Exclude);
        NetworkEnemy best = null;
        float bestAimDistance = float.MaxValue;
        Vector2 bestCenter = default;

        for (int i = 0; i < enemies.Length; i++)
        {
            NetworkEnemy enemy = enemies[i];
            if (enemy == null || !enemy.IsSpawned || enemy.IsDead) continue;

            Vector2 center = GetNetworkEnemyCenter(enemy);
            float aimDistance = Vector2.Distance(center, aimPoint);
            if (aimDistance > aimRadius) continue;
            if (Vector2.Distance(origin, center) > range + 0.5f) continue;

            if (aimDistance < bestAimDistance)
            {
                bestAimDistance = aimDistance;
                best = enemy;
                bestCenter = center;
            }
        }

        if (best == null) return false;
        Vector2 direction = bestCenter - origin;
        if (direction.sqrMagnitude < 0.0001f) return false;

        targetCenter = bestCenter;
        correctedDirection = direction.normalized;
        return true;
    }

    private float UsbCooldownSeconds => Mathf.Max(0.5f, UnscaledPrimaryById(UpgradeCatalog.IdUsb));

    private int ExtraSniperBulletCount => SumUpgradePrimaryInt(UpgradeEffect.ExtraSniperBullets);

    private float ExtraSniperBulletDamageFactor
    {
        get
        {
            UpgradeDefinition definition = UpgradeCatalog.Find(UpgradeCatalog.IdExtraSniperBullets);
            if (definition == null) return 1f;
            return Mathf.Clamp(UpgradeCatalog.BaseSecondaryAmount(definition) / 100f, 0.05f, 1f);
        }
    }
}
