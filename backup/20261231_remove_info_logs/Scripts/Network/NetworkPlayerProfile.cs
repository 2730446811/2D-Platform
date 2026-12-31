using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 局外基础属性同步（P3 遗留的档案成长部分）。
/// 客户端把自己的 PlayerProfile 属性等级上报给服务器，服务器算出加成并同步给所有人；
/// 法力恢复也在这里按服务器帧结算。
/// </summary>
public sealed partial class NetworkPlayer
{
    private readonly NetworkVariable<int> profileMaxHealthBonus = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    // 大厅“锋刃”每级 +5% 伤害：这里存的是百分比整数，直接并入全局伤害百分比乘区。
    private readonly NetworkVariable<int> profileDamagePercentBonus = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<int> profileMaxManaBonus = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<float> profileManaRegenBonus = new NetworkVariable<float>(
        0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<int> profileMoveSpeedPercentBonus = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<int> profileCritChancePercent = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    private bool profileStatsInitialized;

    public float ProfileManaRegenPerSecond => profileManaRegenBonus.Value;

    private void InitializeProfileStats()
    {
        if (profileStatsInitialized) return;
        profileStatsInitialized = true;

        profileMaxHealthBonus.OnValueChanged += HandleProfileIntStatChanged;
        profileDamagePercentBonus.OnValueChanged += HandleProfileIntStatChanged;
        profileMaxManaBonus.OnValueChanged += HandleProfileIntStatChanged;
        profileManaRegenBonus.OnValueChanged += HandleProfileFloatStatChanged;
        profileMoveSpeedPercentBonus.OnValueChanged += HandleProfileIntStatChanged;
        profileCritChancePercent.OnValueChanged += HandleProfileIntStatChanged;

        if (IsOwner)
        {
            // 大厅任务台面板由 LobbyRoom 场景里的 LobbyBoardHud 控制器负责，这里不再运行时挂组件。
            PublishProfileState();
        }
    }

    private void DisposeProfileStats()
    {
        if (!profileStatsInitialized) return;
        profileStatsInitialized = false;

        profileMaxHealthBonus.OnValueChanged -= HandleProfileIntStatChanged;
        profileDamagePercentBonus.OnValueChanged -= HandleProfileIntStatChanged;
        profileMaxManaBonus.OnValueChanged -= HandleProfileIntStatChanged;
        profileManaRegenBonus.OnValueChanged -= HandleProfileFloatStatChanged;
        profileMoveSpeedPercentBonus.OnValueChanged -= HandleProfileIntStatChanged;
        profileCritChancePercent.OnValueChanged -= HandleProfileIntStatChanged;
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
        int[] levels = profile.baseStatLevels;
        if (levels == null || levels.Length < ProfileCatalog.BaseStats.Length)
        {
            Debug.LogWarning("[Profile] 本地档案属性数组不完整，已跳过上报。", this);
            return;
        }
        PublishProfileServerRpc(
            levels[0], levels[1], levels[2],
            levels[3], levels[4], levels[5]);
    }

    [Rpc(SendTo.Server)]
    private void PublishProfileServerRpc(int healthLevel, int attackLevel, int manaLevel,
        int regenLevel, int speedLevel, int critLevel)
    {
        if (!IsServer || !IsSpawned) return;
        if (healthLevel < 0) healthLevel = 0;
        if (attackLevel < 0) attackLevel = 0;
        if (manaLevel < 0) manaLevel = 0;
        if (regenLevel < 0) regenLevel = 0;
        if (speedLevel < 0) speedLevel = 0;
        if (critLevel < 0) critLevel = 0;

        healthLevel = Mathf.Min(healthLevel, ProfileCatalog.BaseStats[0].MaxLevel);
        attackLevel = Mathf.Min(attackLevel, ProfileCatalog.BaseStats[1].MaxLevel);
        manaLevel = Mathf.Min(manaLevel, ProfileCatalog.BaseStats[2].MaxLevel);
        regenLevel = Mathf.Min(regenLevel, ProfileCatalog.BaseStats[3].MaxLevel);
        speedLevel = Mathf.Min(speedLevel, ProfileCatalog.BaseStats[4].MaxLevel);
        critLevel = Mathf.Min(critLevel, ProfileCatalog.BaseStats[5].MaxLevel);

        profileMaxHealthBonus.Value = healthLevel * ProfileCatalog.BaseStats[0].AmountPerLevel;
        profileDamagePercentBonus.Value = attackLevel * ProfileCatalog.BaseStats[1].AmountPerLevel;
        profileMaxManaBonus.Value = manaLevel * ProfileCatalog.BaseStats[2].AmountPerLevel;
        profileManaRegenBonus.Value = regenLevel * ProfileCatalog.BaseStats[3].AmountPerLevel;
        profileMoveSpeedPercentBonus.Value = speedLevel * ProfileCatalog.BaseStats[4].AmountPerLevel;
        profileCritChancePercent.Value = critLevel * ProfileCatalog.BaseStats[5].AmountPerLevel;
        Debug.Log("[Profile] player " + OwnerClientId + " profile applied: HP+" + profileMaxHealthBonus.Value
            + " DMG+" + profileDamagePercentBonus.Value + "% MP+" + profileMaxManaBonus.Value
            + " regen+" + profileManaRegenBonus.Value + " SPD+" + profileMoveSpeedPercentBonus.Value
            + " CRIT+" + profileCritChancePercent.Value + "%", this);
    }

    /// <summary>服务器帧：按「回响」等级缓慢恢复法力。</summary>
    private void TickProfileRegenServer(float deltaTime)
    {
        if (!IsServer || !IsSpawned || health == null || health.IsDead) return;
        if (profileManaRegenBonus.Value <= 0f) return;

        float next = Mathf.Min(MaxMana, mana.Value + profileManaRegenBonus.Value * deltaTime);
        if (next > mana.Value) mana.Value = next;
    }
}