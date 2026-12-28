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
    }

    /// <summary>
    /// 服务器读档：先整体校验，再写回；不发经验、不加减 Profile 金币。
    /// 等级/升级加成/武器槽/药水/法力全部恢复，并让全员满血回到检查点。
    /// </summary>
    public bool ServerApplyRunSave(MissionSaveData data)
    {
        if (!IsServer || !IsSpawned || data == null) return false;

        int expectedStackCount = upgradeStacks.Count;
        if (data.upgradeStacks == null || data.upgradeStacks.Length != expectedStackCount)
        {
            Debug.LogWarning("[MissionSave] 升级层数数量与当前版本不一致，已拒绝读档。", this);
            return false;
        }

        if (data.upgradeOffers == null || data.upgradeOffers.Length != 3)
        {
            Debug.LogWarning("[MissionSave] 升级三选一槽位数据不完整，已拒绝读档。", this);
            return false;
        }

        for (int i = 0; i < data.upgradeOffers.Length; i++)
        {
            int id = data.upgradeOffers[i];
            if (id >= 0 && UpgradeCatalog.Find(id) == null)
            {
                Debug.LogWarning("[MissionSave] 未知的升级选项 id=" + id + "，已拒绝读档。", this);
                return false;
            }
        }

        int restoredLevel = Mathf.Max(1, data.sharedLevel);
        int restoredExperience = Mathf.Max(0, data.sharedExperience);
        int restoredSlot = data.activeWeaponSlot == 2 && data.sniperUnlocked ? 2 : 1;

        sharedLevel.Value = restoredLevel;
        sharedExperience.Value = restoredExperience;
        for (int i = 0; i < upgradeStacks.Count; i++)
            upgradeStacks[i] = Mathf.Max(0, data.upgradeStacks[i]);
        sniperUnlocked.Value = data.sniperUnlocked;
        activeWeaponSlot.Value = restoredSlot;

        upgradeOfferA.Value = data.upgradeOffers[0];
        upgradeOfferB.Value = data.upgradeOffers[1];
        upgradeOfferC.Value = data.upgradeOffers[2];

        RebuildProgressionBonuses();
        RebuildOfferCache();
        sniperCooldownRemaining = 0f;
        nextSniperShotServerTime = 0f;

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
