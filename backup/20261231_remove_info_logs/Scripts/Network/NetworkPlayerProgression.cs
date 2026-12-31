using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 服务器权威进度：全队共享经验/等级、玩家各自三选一升级、1/2 武器槽与狙击枪。
/// 升级定义与结算公式在 UpgradeCatalog，实际战斗效果在 NetworkPlayerUpgrades 这个 partial 里；
/// 这里只负责升级发放/选择、数值写回和狙击开火流程。
/// </summary>
public sealed partial class NetworkPlayer
{
    [Header("升级调参（改 Player_Network 预制体；不要只改单个运行时实例）")]
    [SerializeField] private ProgressionTuning progressionTuning = new ProgressionTuning();

    [Header("巴雷特世界表现（引用 Player_Network 预制体里预先摆好的子对象）")]
    [SerializeField] private BarrettWeaponVisual barrettVisual;

    private ProgressionTuning Tuning
    {
        get
        {
            if (progressionTuning == null) progressionTuning = new ProgressionTuning();
            return progressionTuning;
        }
    }

    private readonly NetworkVariable<int> sharedLevel = new NetworkVariable<int>(
        1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    private readonly NetworkVariable<int> sharedExperience = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    private readonly NetworkVariable<int> maxHealthBonus = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    private readonly NetworkVariable<int> moveSpeedPercentBonus = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    private readonly NetworkVariable<bool> sniperUnlocked = new NetworkVariable<bool>(
        false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    private readonly NetworkVariable<int> activeWeaponSlot = new NetworkVariable<int>(
        1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    // 三个独立槽位，避免自定义结构体序列化坑。 -1 = 没有待选牌。
    private readonly NetworkVariable<int> upgradeOfferA = new NetworkVariable<int>(
        -1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<int> upgradeOfferB = new NetworkVariable<int>(
        -1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<int> upgradeOfferC = new NetworkVariable<int>(
        -1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    // 固定长度：下标就是 UpgradeDefinition.Id，值是该玩家拿到这个选项的层数。
    private readonly NetworkList<int> upgradeStacks = new NetworkList<int>(
        UpgradeRoller.EmptyStacks(),
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    private bool combatProgressionInitialized;
    private float cachedBaseMoveSpeed = -1f;
    private float sniperCooldownRemaining;
    private float nextSniperShotServerTime;
    private int cachedSniperObstacleMask;
    private bool sniperObstacleMaskReady;
    private System.Random upgradeRandom;
    private int[] currentOfferIds = Array.Empty<int>();

    private readonly List<Vector2> volleyTracerEnds = new List<Vector2>(4);
    private readonly List<Vector2> volleyImpactPoints = new List<Vector2>(8);

    public event Action OnProgressionChanged;
    public event Action<int[]> OnUpgradeOfferChanged;

    public int SharedLevel => sharedLevel.Value;
    public int SharedExperienceInLevel => sharedExperience.Value;
    public int SharedExperienceToNextLevel => ExperienceRequiredForLevel(SharedLevel);
    public int ActiveWeaponSlot => activeWeaponSlot.Value;
    public bool SniperUnlocked => sniperUnlocked.Value;
    public bool IsSniperModeActive => activeWeaponSlot.Value == 2 && sniperUnlocked.Value;

    /// <summary>近战平砍加成的固定伤害部分（不含百分比、暴击和临时印记），供非联机回退路径和 UI 使用。</summary>
    public int MeleeDamageBonus => SumUpgradePrimaryInt(UpgradeEffect.FlatDamage);

    /// <summary>当前狙击单发非暴击伤害预估；服务器开火时按同一套公式逐发结算。</summary>
    public int SniperDamage => ComputeSniperDamage(1f, false);

    /// <summary>基础穿透 + 穿透弹加成：1 表示只命中第一个敌人，2 表示可多穿 1 个。</summary>
    public int SniperPierceCount => Mathf.Max(1, Mathf.Max(1, Tuning.baseSniperPierce) +
                                                SumUpgradePrimaryInt(UpgradeEffect.SniperPierce));

    /// <summary>当前狙击冷却（含 2 秒临时 Buff 镜像）。客户端本地冷却和服务器校验使用同一公式。</summary>
    public float SniperCooldownSeconds => ComputeCurrentSniperCooldownSeconds();

    /// <summary>不含临时 Buff 的狙击基础冷却。</summary>
    public float BaseSniperCooldownSeconds => ComputeBaseSniperCooldownSeconds();

    public float SniperRangeWorldUnits => Tuning.EffectiveSniperRange;

    public int[] CurrentUpgradeOfferIds => (int[])currentOfferIds.Clone();
    public bool HasPendingUpgradeOffer => currentOfferIds.Length > 0;

    public int ExperienceRequiredForLevel(int level)
    {
        return Tuning.ExperienceRequiredForLevel(level);
    }

    public int GetUpgradeStacks(int upgradeId)
    {
        return upgradeId >= 0 && upgradeId < upgradeStacks.Count ? upgradeStacks[upgradeId] : 0;
    }

    private void InitializeCombatProgression()
    {
        if (combatProgressionInitialized) return;
        combatProgressionInitialized = true;

        sharedLevel.OnValueChanged += HandleSharedLevelChanged;
        sharedExperience.OnValueChanged += HandleSharedExperienceChanged;
        maxHealthBonus.OnValueChanged += HandleMaxHealthBonusChanged;
        moveSpeedPercentBonus.OnValueChanged += HandleMoveSpeedBonusChanged;
        sniperUnlocked.OnValueChanged += HandleSniperUnlockedChanged;
        activeWeaponSlot.OnValueChanged += HandleActiveWeaponSlotChanged;
        upgradeOfferA.OnValueChanged += HandleUpgradeOfferChanged;
        upgradeOfferB.OnValueChanged += HandleUpgradeOfferChanged;
        upgradeOfferC.OnValueChanged += HandleUpgradeOfferChanged;
        upgradeStacks.OnListChanged += HandleUpgradeStacksChanged;

        if (controller != null)
            cachedBaseMoveSpeed = Mathf.Max(0.01f, controller.maxSpeed);
        RebuildOfferCache();
        ApplyDerivedProgressionStats();
    }

    private void DisposeCombatProgression()
    {
        if (!combatProgressionInitialized) return;
        combatProgressionInitialized = false;

        sharedLevel.OnValueChanged -= HandleSharedLevelChanged;
        sharedExperience.OnValueChanged -= HandleSharedExperienceChanged;
        maxHealthBonus.OnValueChanged -= HandleMaxHealthBonusChanged;
        moveSpeedPercentBonus.OnValueChanged -= HandleMoveSpeedBonusChanged;
        sniperUnlocked.OnValueChanged -= HandleSniperUnlockedChanged;
        activeWeaponSlot.OnValueChanged -= HandleActiveWeaponSlotChanged;
        upgradeOfferA.OnValueChanged -= HandleUpgradeOfferChanged;
        upgradeOfferB.OnValueChanged -= HandleUpgradeOfferChanged;
        upgradeOfferC.OnValueChanged -= HandleUpgradeOfferChanged;
        upgradeStacks.OnListChanged -= HandleUpgradeStacksChanged;

        currentOfferIds = Array.Empty<int>();
    }

    private void HandleSharedLevelChanged(int previous, int current)
    {
        ApplyDerivedProgressionStats();
        OnProgressionChanged?.Invoke();
    }

    private void HandleSharedExperienceChanged(int previous, int current)
    {
        // 服务器每击杀一只怪就加共享经验；只有本机玩家自己的进度副本播一次，
        // 不能让场景里其他玩家的 NetworkPlayer 副本重复播放。
        if (IsOwner && IsSpawned && current > previous)
        {
            SfxId pickupId = UnityEngine.Random.value < 0.5f
                ? SfxId.ExperiencePickup1
                : SfxId.ExperiencePickup2;
            GameAudio.PlaySfx(pickupId, 0.34f, UnityEngine.Random.Range(0.98f, 1.04f));
        }

        OnProgressionChanged?.Invoke();
    }

    private void HandleMaxHealthBonusChanged(int previous, int current)
    {
        if (health != null)
            health.ApplyMaxHealthBonus(current + profileMaxHealthBonus.Value);
        OnProgressionChanged?.Invoke();
    }

    private void HandleMoveSpeedBonusChanged(int previous, int current)
    {
        ApplyMoveSpeedBonus();
        OnProgressionChanged?.Invoke();
    }

    private void HandleSniperUnlockedChanged(bool previous, bool current)
    {
        ApplyWeaponSlot(activeWeaponSlot.Value);
        OnProgressionChanged?.Invoke();
    }

    private void HandleActiveWeaponSlotChanged(int previous, int current)
    {
        ApplyWeaponSlot(current);
        OnProgressionChanged?.Invoke();
    }

    private void HandleUpgradeOfferChanged(int previous, int current)
    {
        RebuildOfferCache();
        OnUpgradeOfferChanged?.Invoke(CurrentUpgradeOfferIds);
    }

    private void HandleUpgradeStacksChanged(NetworkListEvent<int> changeEvent)
    {
        if (controller != null)
        {
            if (cachedBaseMoveSpeed <= 0f)
                cachedBaseMoveSpeed = Mathf.Max(0.01f, controller.maxSpeed);
            ApplyMoveSpeedBonus();
        }

        // 客户端可能先收到层数再收到两个聚合加成变量；这里幂等重算一次，避免最大生命短暂不同步。
        if (health != null)
            health.ApplyMaxHealthBonus(maxHealthBonus.Value + profileMaxHealthBonus.Value);

        ApplyWeaponSlot(activeWeaponSlot.Value);
        OnProgressionChanged?.Invoke();
    }

    private void ApplyDerivedProgressionStats()
    {
        ApplyMoveSpeedBonus();
        if (health != null)
            health.ApplyMaxHealthBonus(maxHealthBonus.Value + profileMaxHealthBonus.Value);
        ApplyWeaponSlot(activeWeaponSlot.Value);
    }

    private void ApplyMoveSpeedBonus()
    {
        if (controller == null) return;
        if (cachedBaseMoveSpeed <= 0f)
            cachedBaseMoveSpeed = Mathf.Max(0.01f, controller.maxSpeed);

        float factor = 1f + Mathf.Max(0, moveSpeedPercentBonus.Value + profileMoveSpeedPercentBonus.Value) / 100f;
        controller.maxSpeed = cachedBaseMoveSpeed * factor;
    }

    private void ApplyWeaponSlot(int slot)
    {
        bool sniperActive = slot == 2 && sniperUnlocked.Value;
        if (barrettVisual != null)
        {
            // 枪身是 Player_Network 预制体里的真实子对象（BarrettRig/Gun），这里只按装备状态显隐。
            barrettVisual.SetEquipped(sniperActive);
            if (!IsOwner || !sniperActive)
                barrettVisual.HideAimLaser();
        }

        if (attack == null) return;
        if (!IsOwner)
        {
            attack.enabled = false;
            return;
        }

        attack.enabled = !sniperActive;
    }

    private int CountPickedUpgrades()
    {
        int total = 0;
        for (int i = 0; i < upgradeStacks.Count; i++)
            total += Mathf.Max(0, upgradeStacks[i]);
        return total;
    }

    private int GetUnpickedLevelUps()
    {
        return Mathf.Max(0, sharedLevel.Value - 1 - CountPickedUpgrades());
    }

    private void RebuildOfferCache()
    {
        List<int> ids = new List<int>(3);
        if (upgradeOfferA.Value >= 0) ids.Add(upgradeOfferA.Value);
        if (upgradeOfferB.Value >= 0) ids.Add(upgradeOfferB.Value);
        if (upgradeOfferC.Value >= 0) ids.Add(upgradeOfferC.Value);
        currentOfferIds = ids.ToArray();
    }

    private bool ServerHasActiveOffer()
    {
        return upgradeOfferA.Value >= 0 || upgradeOfferB.Value >= 0 || upgradeOfferC.Value >= 0;
    }

    private void ClearUpgradeOffer()
    {
        if (!IsServer) return;
        upgradeOfferA.Value = -1;
        upgradeOfferB.Value = -1;
        upgradeOfferC.Value = -1;
    }

    /// <summary>把升级层数换算成同步给 PlayerHealth/PlayerController 的聚合加成（只在服务器调用）。</summary>
    private void RebuildProgressionBonuses()
    {
        if (!IsServer) return;
        int vitalityHp = SumUpgradePrimaryInt(UpgradeEffect.Vitality);
        maxHealthBonus.Value = Mathf.Max(0, vitalityHp + battleGrowthBonusHp);
        moveSpeedPercentBonus.Value = Mathf.Max(0, Mathf.RoundToInt(SumUpgradePrimary(UpgradeEffect.MoveSpeed)));
        ApplyDerivedProgressionStats();
    }

    /// <summary>服务器：每次进入 Mission 调一次，清空全队这一局的等级、经验、升级与武器槽。</summary>
    public static void ServerResetAllRunProgression()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer) return;

        foreach (NetworkClient client in manager.ConnectedClientsList)
        {
            NetworkObject playerObject = client != null ? client.PlayerObject : null;
            NetworkPlayer player = playerObject != null ? playerObject.GetComponent<NetworkPlayer>() : null;
            if (player != null)
                player.ServerResetRunProgression();
        }
    }

    private void ServerResetRunProgression()
    {
        if (!IsServer || !IsSpawned) return;

        for (int i = 0; i < upgradeStacks.Count; i++)
            upgradeStacks[i] = 0;

        sharedLevel.Value = 1;
        sharedExperience.Value = 0;
        sniperUnlocked.Value = false;
        activeWeaponSlot.Value = 1;
        ClearUpgradeOffer();
        sniperCooldownRemaining = 0f; // Owner 的本地冷却会在换场景时自然结束；这里给小兜底
        nextSniperShotServerTime = 0f;

        ResetUpgradeRuntimeStateServer();
        RebuildProgressionBonuses();
        ServerResetRunSupplies(StartingHealthPotionCount);
        OnProgressionChanged?.Invoke();
    }

    /// <summary>服务器：给每个已生成 NetworkPlayer 的客户端加同一份共享经验。</summary>
    public static void ServerAwardSharedExperience(int amount)
    {
        if (amount <= 0) return;
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer) return;

        foreach (NetworkClient client in manager.ConnectedClientsList)
        {
            NetworkObject playerObject = client != null ? client.PlayerObject : null;
            NetworkPlayer player = playerObject != null ? playerObject.GetComponent<NetworkPlayer>() : null;
            if (player != null)
                player.ServerAddSharedExperience(amount);
        }
    }

    private void ServerAddSharedExperience(int amount)
    {
        if (!IsServer || !IsSpawned || amount <= 0) return;

        int remaining = amount;
        int guard = 0;
        while (remaining > 0 && guard++ < 100)
        {
            int required = ExperienceRequiredForLevel(sharedLevel.Value);
            int current = Mathf.Clamp(sharedExperience.Value, 0, required - 1);
            int needed = required - current;

            if (remaining < needed)
            {
                sharedExperience.Value = current + remaining;
                remaining = 0;
                break;
            }

            remaining -= needed;
            sharedExperience.Value = 0;
            sharedLevel.Value = sharedLevel.Value + 1;
        }

        Debug.Log($"[Progression] player {OwnerClientId} +{amount} XP -> Lv.{sharedLevel.Value} ({sharedExperience.Value}/{ExperienceRequiredForLevel(sharedLevel.Value)}).", this);
        ServerGrantUpgradeChoicesIfNeeded();
    }

    private void ServerGrantUpgradeChoicesIfNeeded()
    {
        if (!IsServer || !IsSpawned) return;
        if (ServerHasActiveOffer()) return;
        if (GetUnpickedLevelUps() <= 0) return;

        if (upgradeRandom == null)
            upgradeRandom = new System.Random();

        bool useLegendaryGuarantee =
            sharedLevel.Value >= UpgradeCatalog.LegendaryGuaranteeLevel && !legendaryGuaranteeUsed;
        int[] picks = UpgradeRoller.Roll(
            SnapshotUpgradeStacks(),
            sniperUnlocked.Value,
            CountPickedUpgrades(),
            3,
            upgradeRandom,
            Tuning.EffectiveGuaranteedSniperLevelUps,
            sharedLevel.Value,
            useLegendaryGuarantee,
            profileCritChancePercent.Value);

        if (useLegendaryGuarantee && OfferContainsLegendary(picks))
            legendaryGuaranteeUsed = true;

        upgradeOfferA.Value = picks.Length > 0 ? picks[0] : -1;
        upgradeOfferB.Value = picks.Length > 1 ? picks[1] : -1;
        upgradeOfferC.Value = picks.Length > 2 ? picks[2] : -1;
        Debug.Log($"[Progression] player {OwnerClientId} offer [{string.Join(", ", picks)}] at Lv.{sharedLevel.Value} (legendaryGuarantee={useLegendaryGuarantee}).", this);
    }

    private static bool OfferContainsLegendary(int[] picks)
    {
        if (picks == null) return false;
        for (int i = 0; i < picks.Length; i++)
        {
            UpgradeDefinition definition = UpgradeCatalog.Find(picks[i]);
            if (definition != null && definition.IsLegendary) return true;
        }
        return false;
    }

    private int[] SnapshotUpgradeStacks()
    {
        int[] snapshot = UpgradeRoller.EmptyStacks();
        for (int i = 0; i < snapshot.Length && i < upgradeStacks.Count; i++)
            snapshot[i] = upgradeStacks[i];
        return snapshot;
    }

    /// <summary>Owner 的 UI 在玩家点选三选一时调用。客户端会发 ServerRpc，房主直接走服务器分支。</summary>
    public void RequestUpgradeChoice(int optionId)
    {
        if (!IsSpawned || !IsOwner) return;
        if (IsServer)
            ServerAcceptUpgradeChoice(optionId, OwnerClientId);
        else
            RequestUpgradeChoiceServerRpc(optionId);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestUpgradeChoiceServerRpc(int optionId, RpcParams rpcParams = default)
    {
        ServerAcceptUpgradeChoice(optionId, rpcParams.Receive.SenderClientId);
    }

    private void ServerAcceptUpgradeChoice(int optionId, ulong senderClientId)
    {
        if (!IsServer || !IsSpawned || senderClientId != OwnerClientId) return;
        if (!ServerHasActiveOffer() || GetUnpickedLevelUps() <= 0) return;
        if (optionId < 0 || Array.IndexOf(currentOfferIds, optionId) < 0) return;

        UpgradeDefinition definition = UpgradeCatalog.Find(optionId);
        if (definition == null) return;
        if (GetUpgradeStacks(optionId) >= definition.MaxStacks) return;

        if (definition.IsSniperUnlock)
            sniperUnlocked.Value = true;
        if (definition.Id == UpgradeCatalog.IdReviveArmor)
            reviveArmorConsumed = false;

        upgradeStacks[optionId] = GetUpgradeStacks(optionId) + 1;
        ClearUpgradeOffer();
        RebuildProgressionBonuses();
        Debug.Log($"[Progression] player {OwnerClientId} chose {definition.Name} (id {optionId}) x{GetUpgradeStacks(optionId)}.", this);

        // 每次升级选择都给 2 秒无敌；服务器无敌窗拦伤害，Owner 本地收到 RPC 后同步闪烁表现。
        if (health != null)
        {
            health.GrantTemporaryInvincibility(Tuning.EffectiveUpgradeInvincibilitySeconds);
            if (!IsOwner)
                GrantUpgradeInvincibilityRpc();
        }

        OnProgressionChanged?.Invoke();
        ServerGrantUpgradeChoicesIfNeeded();
    }

    [Rpc(SendTo.Owner)]
    private void GrantUpgradeInvincibilityRpc()
    {
        if (health != null)
            health.GrantTemporaryInvincibility(Tuning.EffectiveUpgradeInvincibilitySeconds);
    }

    /// <summary>每帧只由本地 Owner 调；选枪/开狙击都在这里读取输入。</summary>
    private void TickCombatProgressionOwner()
    {
        if (!IsSpawned || !IsOwner || health == null || controller == null)
        {
            if (barrettVisual != null) barrettVisual.HideAimLaser();
            return;
        }

        if (sniperCooldownRemaining > 0f)
            sniperCooldownRemaining -= Time.deltaTime;

        if (health.IsDead || controller.InputLocked)
        {
            if (barrettVisual != null) barrettVisual.HideAimLaser();
            return;
        }
        if (BagPanelController.IsOpen || SettingsPanelController.IsAnyOpen || SettingsPanelController.WasClosedThisFrame)
        {
            if (barrettVisual != null) barrettVisual.HideAimLaser();
            return;
        }

        InputAction weapon1 = GameInput.Weapon1;
        InputAction weapon2 = GameInput.Weapon2;
        if (weapon1 != null && weapon1.WasPressedThisFrame())
            RequestWeaponSlot(1);
        if (weapon2 != null && weapon2.WasPressedThisFrame())
            RequestWeaponSlot(2);

        if (activeWeaponSlot.Value != 2 || !sniperUnlocked.Value)
        {
            if (barrettVisual != null) barrettVisual.HideAimLaser();
            return;
        }

        // 只在真正装备巴雷特时显示辅助激光；地图/交互对话盖住画面时也收起。
        if (barrettVisual != null)
        {
            if (!MissionMapUI.IsOpen && !InteractionManager.IsAnyDialogOpen)
            {
                Vector2 aimPoint = GetAimPointWorld();
                barrettVisual.UpdateAimLaser(aimPoint, ResolveSniperHitMask(), SniperRangeWorldUnits);
            }
            else
            {
                barrettVisual.HideAimLaser();
            }
        }

        InputAction attackAction = GameInput.Attack;
        if (!SupplyHud.IsShopOpen && attackAction != null && attackAction.WasPressedThisFrame()
            && sniperCooldownRemaining <= 0f)
            TryFireSniper();
    }

    private LayerMask ResolveSniperHitMask()
    {
        // 近战 hitLayers 只勾了敌人层；狙击还要被实体地形挡住，所以额外并上 Ground/Wall。
        // Platform 层（所有单向浮空平台/移动平台）故意不并入：子弹和辅助激光都能穿过平台。
        // LayerMask.GetMask 不能在 MonoBehaviour 构造/静态初始化阶段调用，这里首次使用时缓存。
        if (!sniperObstacleMaskReady)
        {
            cachedSniperObstacleMask = LayerMask.GetMask("Ground", "Wall");
            sniperObstacleMaskReady = true;
        }
        int baseMask = attack != null ? attack.hitLayers.value : ~0;
        return new LayerMask { value = baseMask | cachedSniperObstacleMask };
    }

    private void RequestWeaponSlot(int slot)
    {
        if (!IsSpawned || !IsOwner) return;
        if (slot != 1 && slot != 2) return;

        if (IsServer)
            ServerTrySwitchWeapon(slot, OwnerClientId);
        else
            RequestSwitchWeaponServerRpc(slot);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestSwitchWeaponServerRpc(int slot, RpcParams rpcParams = default)
    {
        ServerTrySwitchWeapon(slot, rpcParams.Receive.SenderClientId);
    }

    private void ServerTrySwitchWeapon(int slot, ulong senderClientId)
    {
        if (!IsServer || !IsSpawned || senderClientId != OwnerClientId) return;
        if (slot != 1 && slot != 2) return;
        if (health != null && health.IsDead) return;
        if (slot == 2 && !sniperUnlocked.Value) return;
        if (activeWeaponSlot.Value == slot) return;
        activeWeaponSlot.Value = slot;
        Debug.Log($"[Progression] player {OwnerClientId} weapon slot -> {slot}.", this);
    }

    private Vector2 GetAimPointWorld()
    {
        Camera cam = Camera.main;
        if (cam == null || Mouse.current == null)
        {
            Vector2 fallback = visual != null && visual.flipX ? Vector2.left : Vector2.right;
            return (Vector2)transform.position + fallback * SniperRangeWorldUnits;
        }

        Vector2 screen = Mouse.current.position.ReadValue();
        Ray ray = cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0f));
        Plane plane = new Plane(Vector3.forward, new Vector3(0f, 0f, transform.position.z));
        if (plane.Raycast(ray, out float distance))
            return ray.GetPoint(distance);
        return (Vector2)transform.position + Vector2.right * SniperRangeWorldUnits;
    }

    private void TryFireSniper()
    {
        if (!IsSpawned || !IsOwner || health == null || health.IsDead) return;
        if (sniperCooldownRemaining > 0f) return;

        Vector2 aimPoint = GetAimPointWorld();
        if (float.IsNaN(aimPoint.x) || float.IsNaN(aimPoint.y)) return;

        // 本地冷却必须在服务器消耗“闪避射击”Buff 之前算好，否则房主会把自己算慢。
        float predictedCooldown = SniperCooldownSeconds;

        if (IsServer)
            ServerTryFireSniper(aimPoint, OwnerClientId);
        else
            FireSniperServerRpc(aimPoint);

        // 冷却提示先按本地按键走；服务器还会再检查一次，避免客户端改本地时间作弊。
        sniperCooldownRemaining = predictedCooldown;
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void FireSniperServerRpc(Vector2 aimPoint, RpcParams rpcParams = default)
    {
        ServerTryFireSniper(aimPoint, rpcParams.Receive.SenderClientId);
    }

    private void ServerTryFireSniper(Vector2 aimPoint, ulong senderClientId)
    {
        if (!IsServer || !IsSpawned || senderClientId != OwnerClientId) return;
        if (health == null || health.IsDead || !sniperUnlocked.Value || activeWeaponSlot.Value != 2) return;
        if (Time.time < nextSniperShotServerTime) return;

        Vector2 origin = barrettVisual != null
            ? barrettVisual.ResolveMuzzleWorld(aimPoint)
            : (Vector2)transform.position + new Vector2(aimPoint.x >= transform.position.x ? 0.78f : -0.78f, 0.36f);
        Vector2 direction = aimPoint - origin;
        if (direction.sqrMagnitude < 0.0001f) return;
        direction.Normalize();

        // 冷却在消耗“闪避射击”之前算：这一发享受加速，然后 Buff 被消耗。
        float cooldown = ComputeCurrentSniperCooldownSeconds();
        if (IsUpgradeBuffActive(UpgradeBuffFlags.DodgeShot, dodgeShotBuffUntil))
            dodgeShotBuffUntil = 0f;
        nextSniperShotServerTime = Time.time + cooldown;

        float range = SniperRangeWorldUnits;
        bool usbActive = TryResolveUsbTarget(origin, aimPoint, range, out Vector2 usbTargetCenter, out Vector2 usbDirection);
        if (usbActive)
        {
            direction = usbDirection;
            aimPoint = usbTargetCenter;
            usbNextReadyServerTime = Time.time + UsbCooldownSeconds;
        }

        LayerMask mask = ResolveSniperHitMask();
        int bulletCount = 1 + ExtraSniperBulletCount;
        float extraBulletFactor = ExtraSniperBulletDamageFactor;
        int totalHits = 0;
        volleyTracerEnds.Clear();
        volleyImpactPoints.Clear();

        for (int bulletIndex = 0; bulletIndex < bulletCount; bulletIndex++)
        {
            float bulletFactor = bulletIndex == 0 ? 1f : extraBulletFactor;
            RaycastHit2D[] hits = Physics2D.RaycastAll(origin, direction, range, mask);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            HashSet<NetworkEnemy> processed = new HashSet<NetworkEnemy>();
            int hitCount = 0;
            Vector2 bulletEnd = origin + direction * range;

            foreach (RaycastHit2D hit in hits)
            {
                Collider2D col = hit.collider;
                if (col == null || col.transform.IsChildOf(transform)) continue;
                if (col.isTrigger) continue;

                NetworkEnemy target = col.GetComponentInParent<NetworkEnemy>();
                if (target == null)
                {
                    // 普通狙击会被墙、地面、门挡住；U 盘强化弹无视地形，只找敌人。
                    if (usbActive) continue;
                    bulletEnd = hit.point;
                    break;
                }

                // 已经死亡的敌人不再挡子弹，也不会再吃伤害。
                if (target.IsDead) continue;
                if (!processed.Add(target)) continue;

                bool critical = ServerRollCritical();
                int damage = ComputeSniperDamage(bulletFactor, critical);
                bool applied = target.ApplyAuthoritativeDamage(
                    damage, origin, direction * 3f, senderClientId, critical, DamageSource.Sniper);

                bulletEnd = hit.point;
                if (applied)
                    volleyImpactPoints.Add(hit.point);
                hitCount++;
                totalHits++;
                if (hitCount >= SniperPierceCount) break;
            }

            volleyTracerEnds.Add(bulletEnd);
        }

        SniperVolleyFeedbackRpc(origin, volleyTracerEnds.ToArray(), volleyImpactPoints.ToArray());
        ServerSyncTemporaryBuffMask();
        Debug.Log($"[Progression] player {OwnerClientId} sniper volley bullets={bulletCount} targets={totalHits} usb={usbActive} cooldown={cooldown:0.00}s.", this);
    }

    [Rpc(SendTo.Everyone)]
    private void SniperVolleyFeedbackRpc(Vector2 origin, Vector2[] tracerEnds, Vector2[] impactPoints)
    {
        if (tracerEnds != null && barrettVisual != null)
        {
            for (int i = 0; i < tracerEnds.Length; i++)
                barrettVisual.PlayShot(origin, tracerEnds[i]);
        }

        SfxId shotId = UnityEngine.Random.value < 0.5f ? SfxId.SniperShot : SfxId.SniperShot2;
        GameAudio.PlaySfx(shotId, 0.66f, UnityEngine.Random.Range(0.97f, 1.03f));
        if (impactPoints != null && CombatFxPool.Instance != null)
        {
            for (int i = 0; i < impactPoints.Length; i++)
                CombatFxPool.Instance.PlayHit(impactPoints[i]);
        }
        if (IsOwner)
            CombatFeedback.NotifySniperShot();
    }
}
