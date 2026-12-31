using UnityEngine;

/// <summary>
/// 自动检查点的玩家部分：只服务 Host 单人恢复，不走发奖/花费接口，避免重复修改永久档案。
/// 和 Progression / Supplies 的私有字段同属 NetworkPlayer 这个 partial 类。
/// </summary>
public sealed partial class NetworkPlayer
{
    /// <summary>把本局中的临时成长、药水与法力写入存档数据。只在服务器单人 Host 调用。</summary>
    public void CaptureRunSave(MissionSaveData data)
    {
        if (data == null) return;

        data.sharedLevel = sharedLevel.Value;
        data.sharedExperience = sharedExperience.Value;
        data.sniperUnlocked = sniperUnlocked.Value;
        data.activeWeaponSlot = activeWeaponSlot.Value;

        data.upgradeStacks = new int[upgradeStacks.Count];
        for (int i = 0; i < upgradeStacks.Count; i++)
            data.upgradeStacks[i] = Mathf.Max(0, upgradeStacks[i]);

        data.upgradeOffers = new[]
        {
            upgradeOfferA.Value,
            upgradeOfferB.Value,
            upgradeOfferC.Value,
        };

        data.personalCoins = personalCoins.Value;
        data.healthPotionCount = healthPotionCount.Value;
        data.manaPotionCount = manaPotionCount.Value;
        data.mana = mana.Value;

        // 升级系统的局内累计状态（越战越勇、复活甲是否已消耗、U 盘冷却剩余秒数）。
        data.battleGrowthKills = Mathf.Max(0, battleGrowthKills);
        data.battleGrowthBonusHp = Mathf.Clamp(battleGrowthBonusHp, 0, UpgradeCatalog.BattleGrowthMaxHp);
        data.reviveArmorConsumed = reviveArmorConsumed;
        data.usbCooldownRemaining = Mathf.Max(0f, usbNextReadyServerTime - Time.time);
        data.legendaryGuaranteeUsed = legendaryGuaranteeUsed;
    }

    /// <summary>
    /// 服务器读档：先整体校验，再写回；不发经验、不加减 Profile 金币。
    /// 等级/升级加成/武器槽/药水/法力全部恢复，并让全员满血回到检查点。
    /// </summary>
    public bool ServerApplyRunSave(MissionSaveData data)
    {
        if (!IsServer || !IsSpawned || data == null) return false;

        int expectedStackCount = upgradeStacks.Count;
        if (data.upgradeStacks == null || data.upgradeStacks.Length <= 0 ||
            data.upgradeStacks.Length > expectedStackCount)
        {
            Debug.LogWarning("[MissionSave] 升级层数数组超出当前版本范围，已拒绝读档。", this);
            return false;
        }

        if (data.upgradeOffers == null || data.upgradeOffers.Length != 3)
        {
            Debug.LogWarning("[MissionSave] 升级三选一槽位数据不完整，已拒绝读档。", this);
            return false;
        }

        bool hasLegendaryOffer = false;
        for (int i = 0; i < data.upgradeOffers.Length; i++)
        {
            int id = data.upgradeOffers[i];
            UpgradeDefinition offerDef = id >= 0 ? UpgradeCatalog.Find(id) : null;
            if (id >= 0 && offerDef == null)
            {
                Debug.LogWarning("[MissionSave] 未知的升级选项 id=" + id + "，已拒绝读档。", this);
                return false;
            }
            if (offerDef != null && offerDef.IsLegendary)
                hasLegendaryOffer = true;
        }

        for (int i = 0; i < data.upgradeStacks.Length; i++)
        {
            if (data.upgradeStacks[i] < 0)
            {
                Debug.LogWarning("[MissionSave] 升级层数出现负数 id=" + i + "，已拒绝读档。", this);
                return false;
            }
        }

        int restoredLevel = Mathf.Max(1, data.sharedLevel);
        int restoredExperience = Mathf.Max(0, data.sharedExperience);
        int restoredSlot = data.activeWeaponSlot == 2 && data.sniperUnlocked ? 2 : 1;

        sharedLevel.Value = restoredLevel;
        sharedExperience.Value = restoredExperience;

        // 旧存档的层数数组较短：缺失的新升级按 0 层；旧版无上限的层数按当前 MaxStacks 截断。
        bool hasLegendaryStack = false;
        for (int i = 0; i < upgradeStacks.Count; i++)
        {
            int restoredStacks = i < data.upgradeStacks.Length ? data.upgradeStacks[i] : 0;
            UpgradeDefinition definition = UpgradeCatalog.Find(i);
            if (definition != null)
                restoredStacks = Mathf.Min(restoredStacks, definition.MaxStacks);
            upgradeStacks[i] = Mathf.Max(0, restoredStacks);
            if (definition != null && definition.IsLegendary && upgradeStacks[i] > 0)
                hasLegendaryStack = true;
        }
        sniperUnlocked.Value = data.sniperUnlocked;
        activeWeaponSlot.Value = restoredSlot;

        for (int i = 0; i < 3; i++)
        {
            int offerId = data.upgradeOffers[i];
            UpgradeDefinition offerDefinition = offerId >= 0 ? UpgradeCatalog.Find(offerId) : null;
            if (offerDefinition == null || GetUpgradeStacks(offerId) >= offerDefinition.MaxStacks)
                offerId = -1;
            if (i == 0) upgradeOfferA.Value = offerId;
            else if (i == 1) upgradeOfferB.Value = offerId;
            else upgradeOfferC.Value = offerId;
        }

        ResetTransientUpgradeRuntimeServer();
        battleGrowthKills = Mathf.Max(0, data.battleGrowthKills);
        battleGrowthBonusHp = Mathf.Clamp(data.battleGrowthBonusHp, 0, UpgradeCatalog.BattleGrowthMaxHp);
        reviveArmorConsumed = data.reviveArmorConsumed;
        usbNextReadyServerTime = Time.time + Mathf.Max(0f, data.usbCooldownRemaining);
        // 旧存档没有该字段：如果旧档已经拿过/正在展示传说牌，就视为保底已用过，避免读档后再额外保底一次。
        legendaryGuaranteeUsed = data.legendaryGuaranteeUsed || hasLegendaryStack || hasLegendaryOffer;

        RebuildProgressionBonuses();
        RebuildOfferCache();
        sniperCooldownRemaining = 0f;
        nextSniperShotServerTime = 0f;
        ServerSyncTemporaryBuffMask();

        personalCoins.Value = Mathf.Max(0, data.personalCoins);
        healthPotionCount.Value = Mathf.Clamp(data.healthPotionCount, 0, MaxSupplyStack);
        manaPotionCount.Value = Mathf.Clamp(data.manaPotionCount, 0, MaxSupplyStack);
        mana.Value = Mathf.Clamp(data.mana, 0f, MaxMana);

        if (health != null)
            health.ServerReviveFull();

        OnProgressionChanged?.Invoke();
        OnUpgradeOfferChanged?.Invoke(CurrentUpgradeOfferIds);
        return true;
    }
}
