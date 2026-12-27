using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// P3：局外基础属性上报 + 两个服务器权威主动技能。
/// 客户端只发施放请求；法力、冷却、伤害都只在服务器判定。等级从本地 PlayerProfile 上报。
/// </summary>
public sealed partial class NetworkPlayer
{
    private readonly NetworkVariable<int> profileMaxHealthBonus = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<int> profileAttackBonus = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<int> profileMaxManaBonus = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<float> profileManaRegenBonus = new NetworkVariable<float>(
        0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<int> profileMoveSpeedPercentBonus = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<int> profileSkillOneRank = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<int> profileSkillTwoRank = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    private readonly float[] skillServerReadyAt = new float[2];
    private readonly float[] skillLocalReadyAt = new float[2];
    private bool skillsInitialized;
    private SkillWheelHud skillWheelHud;

    public float ProfileManaRegenPerSecond => profileManaRegenBonus.Value;

    public int GetSkillRank(int skillIndex)
    {
        if (skillIndex == 0) return profileSkillOneRank.Value;
        if (skillIndex == 1) return profileSkillTwoRank.Value;
        return 0;
    }

    public float GetSkillCooldownRemaining(int skillIndex)
    {
        if (skillIndex < 0 || skillIndex >= skillLocalReadyAt.Length) return 0f;
        return Mathf.Max(0f, skillLocalReadyAt[skillIndex] - Time.time);
    }

    private void InitializeSkills()
    {
        if (skillsInitialized) return;
        skillsInitialized = true;

        profileMaxHealthBonus.OnValueChanged += HandleProfileIntStatChanged;
        profileAttackBonus.OnValueChanged += HandleProfileIntStatChanged;
        profileMaxManaBonus.OnValueChanged += HandleProfileIntStatChanged;
        profileManaRegenBonus.OnValueChanged += HandleProfileFloatStatChanged;
        profileMoveSpeedPercentBonus.OnValueChanged += HandleProfileIntStatChanged;
        profileSkillOneRank.OnValueChanged += HandleProfileIntStatChanged;
        profileSkillTwoRank.OnValueChanged += HandleProfileIntStatChanged;

        if (IsOwner)
        {
            skillWheelHud = gameObject.GetComponent<SkillWheelHud>();
            if (skillWheelHud == null) skillWheelHud = gameObject.AddComponent<SkillWheelHud>();
            skillWheelHud.Bind(this);
            PublishProfileState();
        }
    }

    private void DisposeSkills()
    {
        if (!skillsInitialized) return;
        skillsInitialized = false;

        profileMaxHealthBonus.OnValueChanged -= HandleProfileIntStatChanged;
        profileAttackBonus.OnValueChanged -= HandleProfileIntStatChanged;
        profileMaxManaBonus.OnValueChanged -= HandleProfileIntStatChanged;
        profileManaRegenBonus.OnValueChanged -= HandleProfileFloatStatChanged;
        profileMoveSpeedPercentBonus.OnValueChanged -= HandleProfileIntStatChanged;
        profileSkillOneRank.OnValueChanged -= HandleProfileIntStatChanged;
        profileSkillTwoRank.OnValueChanged -= HandleProfileIntStatChanged;

        if (skillWheelHud != null)
        {
            Destroy(skillWheelHud);
            skillWheelHud = null;
        }
    }

    private void HandleProfileIntStatChanged(int previous, int current)
    {
        if (IsSpawned) ApplyDerivedProgressionStats();
    }

    private void HandleProfileFloatStatChanged(float previous, float current)
    {
        if (IsSpawned) ApplyDerivedProgressionStats();
    }

    /// <summary>把本地档案里的成长结果上报给服务器。本地演示按设计文档 4.6：服务器信任客户端上报。</summary>
    public void PublishProfileState()
    {
        if (!IsOwner || !IsSpawned) return;
        PlayerProfileData profile = PlayerProfile.Data;
        PublishProfileServerRpc(
            profile.baseStatLevels[0], profile.baseStatLevels[1], profile.baseStatLevels[2],
            profile.baseStatLevels[3], profile.baseStatLevels[4],
            profile.skillRanks[0], profile.skillRanks[1]);
    }

    [Rpc(SendTo.Server)]
    private void PublishProfileServerRpc(int healthLevel, int attackLevel, int manaLevel,
        int regenLevel, int speedLevel, int skillOneRank, int skillTwoRank)
    {
        if (!IsServer || !IsSpawned) return;
        if (healthLevel < 0) healthLevel = 0;
        if (attackLevel < 0) attackLevel = 0;
        if (manaLevel < 0) manaLevel = 0;
        if (regenLevel < 0) regenLevel = 0;
        if (speedLevel < 0) speedLevel = 0;
        if (skillOneRank < 0) skillOneRank = 0;
        if (skillTwoRank < 0) skillTwoRank = 0;

        healthLevel = Mathf.Min(healthLevel, ProfileCatalog.BaseStats[0].MaxLevel);
        attackLevel = Mathf.Min(attackLevel, ProfileCatalog.BaseStats[1].MaxLevel);
        manaLevel = Mathf.Min(manaLevel, ProfileCatalog.BaseStats[2].MaxLevel);
        regenLevel = Mathf.Min(regenLevel, ProfileCatalog.BaseStats[3].MaxLevel);
        speedLevel = Mathf.Min(speedLevel, ProfileCatalog.BaseStats[4].MaxLevel);
        skillOneRank = Mathf.Min(skillOneRank, ProfileCatalog.ActiveSkills[0].MaxRank);
        skillTwoRank = Mathf.Min(skillTwoRank, ProfileCatalog.ActiveSkills[1].MaxRank);

        profileMaxHealthBonus.Value = healthLevel * ProfileCatalog.BaseStats[0].AmountPerLevel;
        profileAttackBonus.Value = attackLevel * ProfileCatalog.BaseStats[1].AmountPerLevel;
        profileMaxManaBonus.Value = manaLevel * ProfileCatalog.BaseStats[2].AmountPerLevel;
        profileManaRegenBonus.Value = regenLevel * ProfileCatalog.BaseStats[3].AmountPerLevel;
        profileMoveSpeedPercentBonus.Value = speedLevel * ProfileCatalog.BaseStats[4].AmountPerLevel;
        profileSkillOneRank.Value = skillOneRank;
        profileSkillTwoRank.Value = skillTwoRank;
        Debug.Log("[Skills] player " + OwnerClientId + " profile applied: HP+" + profileMaxHealthBonus.Value
            + " ATK+" + profileAttackBonus.Value + " MP+" + profileMaxManaBonus.Value
            + " regen+" + profileManaRegenBonus.Value + " SPD+" + profileMoveSpeedPercentBonus.Value
            + " skills=" + skillOneRank + "/" + skillTwoRank, this);
    }

    private void ResetSkillServerState()
    {
        if (!IsServer) return;
        skillServerReadyAt[0] = 0f;
        skillServerReadyAt[1] = 0f;
    }

    [Rpc(SendTo.Owner)]
    private void ResetSkillLocalCooldownsRpc()
    {
        skillLocalReadyAt[0] = 0f;
        skillLocalReadyAt[1] = 0f;
    }

    private void TickSkillsServer(float deltaTime)
    {
        if (!IsServer || !IsSpawned || health == null || health.IsDead) return;
        if (profileManaRegenBonus.Value <= 0f) return;

        float next = Mathf.Min(MaxMana, mana.Value + profileManaRegenBonus.Value * deltaTime);
        if (next > mana.Value) mana.Value = next;
    }

    public void RequestCastSkill(int skillIndex, Vector2 aimWorld)
    {
        if (!IsOwner || !IsSpawned || skillIndex < 0 || skillIndex > 1) return;
        RequestCastSkillServerRpc(skillIndex, aimWorld);
    }

    [Rpc(SendTo.Server)]
    private void RequestCastSkillServerRpc(int skillIndex, Vector2 aimWorld, RpcParams rpcParams = default)
    {
        ServerTryCastSkill(skillIndex, aimWorld, rpcParams.Receive.SenderClientId);
    }

    private void ServerTryCastSkill(int skillIndex, Vector2 aimWorld, ulong senderClientId)
    {
        if (!IsServer || !IsSpawned || senderClientId != OwnerClientId) return;
        if (health == null || health.IsDead) return;
        if (skillIndex < 0 || skillIndex >= ProfileCatalog.ActiveSkills.Length) return;
        ActiveSkillDefinition definition = ProfileCatalog.ActiveSkills[skillIndex];
        int rank = GetSkillRank(skillIndex);
        if (rank <= 0)
        {
            NotifySupplyOwner("尚未学习这个技能");
            return;
        }

        if (skillServerReadyAt[skillIndex] > Time.time)
        {
            NotifySupplyOwner(definition.Name + " 冷却中（" + Mathf.CeilToInt(skillServerReadyAt[skillIndex] - Time.time) + "秒）");
            return;
        }

        if (mana.Value + 0.001f < definition.ManaCost)
        {
            NotifySupplyOwner("法力不足，需要 " + definition.ManaCost + " 法力");
            return;
        }

        mana.Value = Mathf.Max(0f, mana.Value - definition.ManaCost);
        skillServerReadyAt[skillIndex] = Time.time + definition.CooldownSeconds;
        ApplySkillEffect(skillIndex, definition, rank, aimWorld, OwnerClientId);
        SkillCastSucceededRpc(skillIndex, definition.CooldownSeconds);
    }

    private void ApplySkillEffect(int skillIndex, ActiveSkillDefinition definition, int rank,
        Vector2 aimWorld, ulong senderClientId)
    {
        Vector2 origin = transform.position;
        Vector2 center = origin;
        if (skillIndex == 1)
        {
            Vector2 delta = aimWorld - origin;
            if (delta.sqrMagnitude < 0.0001f) delta = Vector2.right;
            if (delta.magnitude > definition.Range) delta = delta.normalized * definition.Range;
            center = origin + delta;
            SniperTracerRpc(origin, center);
        }
        else
        {
            SniperTracerRpc(origin - Vector2.right * definition.Radius, origin + Vector2.right * definition.Radius);
        }

        int damage = definition.DamageAtRank(rank);
        int hitCount = 0;
        if (attack != null)
        {
            Collider2D[] overlaps = Physics2D.OverlapCircleAll(center, definition.Radius, attack.hitLayers);
            HashSet<NetworkEnemy> damaged = new HashSet<NetworkEnemy>();
            for (int i = 0; i < overlaps.Length; i++)
            {
                NetworkEnemy enemy = overlaps[i].GetComponentInParent<NetworkEnemy>();
                if (enemy == null || enemy.IsDead || !damaged.Add(enemy)) continue;
                enemy.ApplyAuthoritativeDamage(damage, center, Vector2.zero, senderClientId);
                hitCount++;
            }
        }

        Debug.Log("[Skills] player " + senderClientId + " cast " + definition.Name + " rank " + rank
            + " center=" + center + " damage=" + damage + " hits=" + hitCount, this);
    }

    [Rpc(SendTo.Owner)]
    private void SkillCastSucceededRpc(int skillIndex, float cooldownSeconds)
    {
        if (skillIndex >= 0 && skillIndex < skillLocalReadyAt.Length)
            skillLocalReadyAt[skillIndex] = Time.time + Mathf.Max(0f, cooldownSeconds);
    }
}
