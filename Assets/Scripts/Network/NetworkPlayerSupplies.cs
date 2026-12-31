using System;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// P2：个人金币、两种药水、法力池与倒地救援。
/// 数值全部由服务器维护；客户端只发“请求”，最终以 NetworkVariable 同步结果为准。
/// </summary>
public sealed partial class NetworkPlayer
{
    private const int SupplyHealthPotion = 1;
    private const int SupplyManaPotion = 2;
    private const string DefaultTextConfigResourcePath = "Config/GameTextConfig";

    private static GameTextConfig SupplyTextConfig
    {
        get
        {
            GameTextConfig config = Resources.Load<GameTextConfig>(DefaultTextConfigResourcePath);
            return HotUpdateRuntime.ResolveTextConfig(config);
        }
    }

    private static string SupplyFormat(string format, params object[] args)
    {
        if (string.IsNullOrEmpty(format)) return string.Empty;
        try
        {
            return string.Format(format, args);
        }
        catch (FormatException)
        {
            Debug.LogWarning("[NetworkPlayerSupplies] GameTextConfig 文案占位符格式有误：" + format);
            return format;
        }
    }

    private readonly NetworkVariable<int> personalCoins = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<int> healthPotionCount = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<int> manaPotionCount = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<float> mana = new NetworkVariable<float>(
        0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<float> reviveProgress = new NetworkVariable<float>(
        0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<int> reviveRescuerClientId = new NetworkVariable<int>(
        -1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    private SupplyHud supplyHud;
    private PotionHealVisual potionHealVisual;
    private bool suppliesInitialized;
    private ulong activeReviveTargetClientId = ulong.MaxValue;
    private float activeReviveElapsed;
    private ulong localReviveCandidateClientId = ulong.MaxValue;
    private ulong localReviveRequestClientId = ulong.MaxValue;

    public int PersonalCoins => personalCoins.Value;
    public int HealthPotionCount => healthPotionCount.Value;
    public int ManaPotionCount => manaPotionCount.Value;
    public float Mana => mana.Value;
    public float MaxMana => Mathf.Max(1f, Tuning.maxMana + profileMaxManaBonus.Value);
    public float ReviveProgress => reviveProgress.Value;
    public int ReviveRescuerClientId => reviveRescuerClientId.Value;
    public float ReviveRequiredSeconds => Mathf.Max(0.2f, Tuning.reviveHoldSeconds);
    public float ReviveRange => Mathf.Max(0.1f, Tuning.reviveRange);
    public int HealthPotionPrice => Mathf.Max(0, Tuning.healthPotionPrice);
    public int ManaPotionPrice => Mathf.Max(0, Tuning.manaPotionPrice);
    /// <summary>一瓶生命药水恢复最大生命的比例（默认 0.5 = 50%）。</summary>
    public float HealthPotionHealFraction => Mathf.Clamp(Tuning.healthPotionHealFraction, 0.05f, 1f);
    /// <summary>当前最大生命下，一瓶生命药水实际恢复的生命点数。</summary>
    public int HealthPotionHealAmount =>
        health != null ? Mathf.Max(1, Mathf.CeilToInt(health.MaxHp * HealthPotionHealFraction)) : 0;
    /// <summary>每次开始任务时发放的生命药水数量。</summary>
    public int StartingHealthPotionCount => Mathf.Clamp(Tuning.startingHealthPotionCount, 0, MaxSupplyStack);
    public float ManaPotionRestore => Mathf.Max(1f, Tuning.manaPotionRestore);
    public int MaxSupplyStack => Mathf.Max(1, Tuning.maxSupplyStack);
    public bool IsDowned => health != null && health.IsDead;
    public int CurrentHealth => health != null ? health.CurrentHp : 0;
    public int MaxHealth => health != null ? health.MaxHp : 0;
    public ulong LocalReviveCandidateClientId => localReviveCandidateClientId;
    public bool IsRevivingSomeone => localReviveRequestClientId != ulong.MaxValue;

    private void InitializeSupplies()
    {
        if (suppliesInitialized) return;
        suppliesInitialized = true;

        potionHealVisual = GetComponent<PotionHealVisual>();
        if (IsOwner)
        {
            supplyHud = ResolveSupplyHud();
            if (supplyHud != null) supplyHud.Bind(this);
        }

        if (IsServer)
            ServerEnsureSupplyDefaults();
    }

    private void DisposeSupplies()
    {
        if (!suppliesInitialized) return;
        suppliesInitialized = false;
        if (supplyHud != null)
        {
            supplyHud.Unbind(this);
            supplyHud = null;
        }
    }

    /// <summary>
    /// 补给 HUD 现在是 Mission / LobbyRoom 场景里的真实 UGUI 对象；切场景后取当前场景的那一份。
    /// </summary>
    private static SupplyHud ResolveSupplyHud()
    {
        if (SupplyHud.Instance != null) return SupplyHud.Instance;
        return FindAnyObjectByType<SupplyHud>(FindObjectsInactive.Include);
    }

    private void ServerEnsureSupplyDefaults()
    {
        if (!IsServer || !IsSpawned) return;
        if (mana.Value <= 0f)
            mana.Value = MaxMana;
        if (reviveRescuerClientId.Value < 0)
            reviveProgress.Value = 0f;
    }

    private void ServerResetRunSupplies(int startingHealthPotions)
    {
        if (!IsServer || !IsSpawned) return;
        ServerStopRevive();
        personalCoins.Value = 0;
        healthPotionCount.Value = Mathf.Clamp(startingHealthPotions, 0, MaxSupplyStack);
        manaPotionCount.Value = 0;
        mana.Value = MaxMana;
        reviveProgress.Value = 0f;
        reviveRescuerClientId.Value = -1;
    }

    private void NotifySupplyOwner(string message)
    {
        if (IsServer)
        {
            if (IsOwner)
            {
                SupplyHud hud = ResolveSupplyHud();
                if (hud != null) hud.ShowNotice(message);
            }
            else
            {
                SupplyNoticeRpc(message);
            }
        }
    }

    [Rpc(SendTo.Owner)]
    private void SupplyNoticeRpc(string message)
    {
        SupplyHud hud = ResolveSupplyHud();
        if (hud != null) hud.ShowNotice(message);
    }

    // ─────────────────────────── 金币：客户端请求入账 ───────────────────────────
    public void RequestAddCoins(int amount)
    {
        if (!IsSpawned || !IsOwner || amount <= 0) return;
        int safeAmount = Mathf.Clamp(amount, 1, 999);
        if (IsServer)
            ServerAddCoins(safeAmount, OwnerClientId);
        else
            RequestAddCoinsServerRpc(safeAmount);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestAddCoinsServerRpc(int amount, RpcParams rpcParams = default)
    {
        ServerAddCoins(amount, rpcParams.Receive.SenderClientId);
    }

    private void ServerAddCoins(int amount, ulong senderClientId)
    {
        if (!IsServer || !IsSpawned || senderClientId != OwnerClientId) return;
        int safeAmount = Mathf.Clamp(amount, 1, 999);
        personalCoins.Value += safeAmount;
    }

    // ─────────────────────────── 商店 / 药水 ───────────────────────────
    public void RequestBuySupply(int supplyType)
    {
        if (!IsSpawned || !IsOwner) return;
        if (IsServer)
            ServerTryBuySupply(supplyType, OwnerClientId);
        else
            RequestBuySupplyServerRpc(supplyType);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestBuySupplyServerRpc(int supplyType, RpcParams rpcParams = default)
    {
        ServerTryBuySupply(supplyType, rpcParams.Receive.SenderClientId);
    }

    private void ServerTryBuySupply(int supplyType, ulong senderClientId)
    {
        if (!IsServer || !IsSpawned || senderClientId != OwnerClientId) return;
        GameTextConfig cfg = SupplyTextConfig;
        if (health == null || health.IsDead)
        {
            NotifySupplyOwner(cfg?.supplyShopDownedNotice ?? string.Empty);
            return;
        }

        int price;
        int currentCount;
        string itemName;
        if (supplyType == SupplyHealthPotion)
        {
            price = HealthPotionPrice;
            currentCount = healthPotionCount.Value;
            itemName = cfg?.supplyItemHealthName ?? string.Empty;
        }
        else if (supplyType == SupplyManaPotion)
        {
            price = ManaPotionPrice;
            currentCount = manaPotionCount.Value;
            itemName = cfg?.supplyItemManaName ?? string.Empty;
        }
        else
        {
            return;
        }

        if (currentCount >= MaxSupplyStack)
        {
            NotifySupplyOwner(SupplyFormat(cfg?.supplyBackpackFullFormat, itemName));
            return;
        }
        if (personalCoins.Value < price)
        {
            NotifySupplyOwner(SupplyFormat(cfg?.supplyNotEnoughGoldNoticeFormat, itemName));
            return;
        }

        personalCoins.Value -= price;
        if (supplyType == SupplyHealthPotion) healthPotionCount.Value++;
        else manaPotionCount.Value++;
        NotifySupplyOwner(SupplyFormat(cfg?.supplyBuySuccessFormat, itemName, price));
    }

    public void RequestUsePotion(int supplyType)
    {
        if (!IsSpawned || !IsOwner) return;
        if (IsServer)
            ServerTryUsePotion(supplyType, OwnerClientId);
        else
            RequestUsePotionServerRpc(supplyType);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestUsePotionServerRpc(int supplyType, RpcParams rpcParams = default)
    {
        ServerTryUsePotion(supplyType, rpcParams.Receive.SenderClientId);
    }

    private void ServerTryUsePotion(int supplyType, ulong senderClientId)
    {
        if (!IsServer || !IsSpawned || senderClientId != OwnerClientId) return;
        GameTextConfig cfg = SupplyTextConfig;
        if (health == null || health.IsDead)
        {
            NotifySupplyOwner(cfg?.supplyUsePotionDownedNotice ?? string.Empty);
            return;
        }

        if (supplyType == SupplyHealthPotion)
        {
            if (healthPotionCount.Value <= 0)
            {
                NotifySupplyOwner(SupplyFormat(cfg?.supplyNoPotionFormat, cfg?.supplyItemHealthName));
                return;
            }
            if (health.CurrentHp >= health.MaxHp)
            {
                NotifySupplyOwner(cfg?.supplyHealthFullNotice ?? string.Empty);
                return;
            }
            int beforeHp = health.CurrentHp;
            int healAmount = Mathf.Max(1, Mathf.CeilToInt(health.MaxHp * HealthPotionHealFraction));
            int healedHp = health.ServerHealBySupply(healAmount);
            SupplyHealedRpc(healedHp);
            // 房主/单机主机本身就是服务器，不会收到 SendTo.NotServer 的 RPC，这里补播一次治疗特效。
            if (IsOwner && potionHealVisual != null)
                potionHealVisual.Play();
            healthPotionCount.Value--;
            NotifySupplyOwner(SupplyFormat(cfg?.supplyHealthUsedFormat, Mathf.Max(0, healedHp - beforeHp)));
        }
        else if (supplyType == SupplyManaPotion)
        {
            if (manaPotionCount.Value <= 0)
            {
                NotifySupplyOwner(SupplyFormat(cfg?.supplyNoPotionFormat, cfg?.supplyItemManaName));
                return;
            }
            if (mana.Value >= MaxMana - 0.01f)
            {
                NotifySupplyOwner(cfg?.supplyManaFullNotice ?? string.Empty);
                return;
            }
            mana.Value = Mathf.Min(MaxMana, mana.Value + ManaPotionRestore);
            manaPotionCount.Value--;
            NotifySupplyOwner(cfg?.supplyManaUsedNotice ?? string.Empty);
        }
    }

    [Rpc(SendTo.NotServer)]
    private void SupplyHealedRpc(int newHp)
    {
        if (health != null)
            health.ClientReceiveSupplyHeal(newHp);
        if (potionHealVisual != null)
            potionHealVisual.Play();
    }

    /// <summary>背包右键“丢弃”：只允许 Owner 发请求，由服务器扣掉 1 瓶并通知本人。</summary>
    public void RequestDiscardSupply(int supplyType)
    {
        if (!IsSpawned || !IsOwner) return;
        if (IsServer)
            ServerTryDiscardSupply(supplyType, OwnerClientId);
        else
            RequestDiscardSupplyServerRpc(supplyType);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestDiscardSupplyServerRpc(int supplyType, RpcParams rpcParams = default)
    {
        ServerTryDiscardSupply(supplyType, rpcParams.Receive.SenderClientId);
    }

    private void ServerTryDiscardSupply(int supplyType, ulong senderClientId)
    {
        if (!IsServer || !IsSpawned || senderClientId != OwnerClientId) return;
        GameTextConfig cfg = SupplyTextConfig;
        if (health == null || health.IsDead)
        {
            NotifySupplyOwner(cfg?.supplyDiscardDownedNotice ?? string.Empty);
            return;
        }

        if (supplyType == SupplyHealthPotion)
        {
            if (healthPotionCount.Value <= 0) return;
            healthPotionCount.Value--;
            NotifySupplyOwner(SupplyFormat(cfg?.supplyDiscardFormat, cfg?.supplyItemHealthName));
        }
        else if (supplyType == SupplyManaPotion)
        {
            if (manaPotionCount.Value <= 0) return;
            manaPotionCount.Value--;
            NotifySupplyOwner(SupplyFormat(cfg?.supplyDiscardFormat, cfg?.supplyItemManaName));
        }
    }

    // ─────────────────────────── 倒地救援 ───────────────────────────
    private void TickReviveInputOwner()
    {
        if (!IsOwner || !IsSpawned || health == null || controller == null) return;
        if (SessionMenuController.Instance != null && SessionMenuController.Instance.IsOpen)
        {
            if (localReviveRequestClientId != ulong.MaxValue)
            {
                RequestCancelRevive();
                localReviveRequestClientId = ulong.MaxValue;
            }
            localReviveCandidateClientId = ulong.MaxValue;
            return;
        }

        ulong candidate = ulong.MaxValue;
        if (!health.IsDead && !controller.InputLocked)
            candidate = FindNearestDownedAlly();
        localReviveCandidateClientId = candidate;

        bool held = GameInput.Interact.IsPressed();
        if (!held || candidate == ulong.MaxValue)
        {
            if (localReviveRequestClientId != ulong.MaxValue)
            {
                RequestCancelRevive();
                localReviveRequestClientId = ulong.MaxValue;
            }
            return;
        }

        if (localReviveRequestClientId != candidate)
        {
            if (localReviveRequestClientId != ulong.MaxValue)
                RequestCancelRevive();
            localReviveRequestClientId = candidate;
        }

        // 按住期间允许重发；服务器对“同一个施救者 + 同一个目标”是幂等的，
        // 这样中途被服务器取消（走远/换人）后只要还按着 F 就能重新开始。
        RequestBeginRevive(candidate);
    }

    private ulong FindNearestDownedAlly()
    {
        NetworkPlayer[] players = FindObjectsByType<NetworkPlayer>(FindObjectsInactive.Exclude);
        NetworkPlayer best = null;
        float bestDistanceSqr = ReviveRange * ReviveRange;

        foreach (NetworkPlayer other in players)
        {
            if (other == null || other == this || !other.IsSpawned) continue;
            if (other.IsAliveForTargeting) continue;
            float distanceSqr = ((Vector2)other.transform.position - (Vector2)transform.position).sqrMagnitude;
            if (distanceSqr > bestDistanceSqr) continue;
            bestDistanceSqr = distanceSqr;
            best = other;
        }
        return best != null ? best.OwnerClientId : ulong.MaxValue;
    }

    private void RequestBeginRevive(ulong targetClientId)
    {
        if (!IsSpawned || !IsOwner || health == null || health.IsDead) return;
        if (IsServer)
            ServerTryBeginRevive(targetClientId, OwnerClientId);
        else
            RequestBeginReviveServerRpc(targetClientId);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestBeginReviveServerRpc(ulong targetClientId, RpcParams rpcParams = default)
    {
        ServerTryBeginRevive(targetClientId, rpcParams.Receive.SenderClientId);
    }

    private void ServerTryBeginRevive(ulong targetClientId, ulong senderClientId)
    {
        if (!IsServer || !IsSpawned || senderClientId != OwnerClientId) return;
        if (health == null || health.IsDead) return;

        NetworkPlayer target = FindPlayerByClientId(targetClientId);
        if (target == null || target == this || !target.IsSpawned || target.health == null || target.IsAliveForTargeting)
            return;
        if (Vector2.Distance(transform.position, target.transform.position) > ReviveRange)
            return;
        if (activeReviveTargetClientId == targetClientId
            && target.reviveRescuerClientId.Value == (int)OwnerClientId)
            return;
        if (target.reviveRescuerClientId.Value >= 0 && target.reviveRescuerClientId.Value != (int)OwnerClientId)
            return;

        if (activeReviveTargetClientId != ulong.MaxValue && activeReviveTargetClientId != targetClientId)
            ServerStopRevive();

        activeReviveTargetClientId = targetClientId;
        activeReviveElapsed = 0f;
        target.reviveRescuerClientId.Value = (int)OwnerClientId;
        target.reviveProgress.Value = 0f;
    }

    public void RequestCancelRevive()
    {
        if (!IsSpawned || !IsOwner) return;
        if (IsServer)
            ServerStopRevive();
        else
            RequestCancelReviveServerRpc();
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestCancelReviveServerRpc()
    {
        ServerStopRevive();
    }

    private void ServerStopRevive()
    {
        if (!IsServer) return;
        if (activeReviveTargetClientId != ulong.MaxValue)
        {
            NetworkPlayer target = FindPlayerByClientId(activeReviveTargetClientId);
            if (target != null && target.reviveRescuerClientId.Value == (int)OwnerClientId)
            {
                target.reviveRescuerClientId.Value = -1;
                target.reviveProgress.Value = 0f;
            }
        }
        activeReviveTargetClientId = ulong.MaxValue;
        activeReviveElapsed = 0f;
    }

    private void TickSuppliesServer(float deltaTime)
    {
        if (!IsServer || !IsSpawned || activeReviveTargetClientId == ulong.MaxValue) return;
        NetworkPlayer target = FindPlayerByClientId(activeReviveTargetClientId);

        if (target == null || !target.IsSpawned || target.health == null || target.IsAliveForTargeting
            || health == null || health.IsDead
            || target.reviveRescuerClientId.Value != (int)OwnerClientId
            || Vector2.Distance(transform.position, target.transform.position) > ReviveRange)
        {
            ServerStopRevive();
            return;
        }

        activeReviveElapsed += Mathf.Max(0f, deltaTime);
        target.reviveProgress.Value = Mathf.Min(ReviveRequiredSeconds, activeReviveElapsed);
        if (activeReviveElapsed < ReviveRequiredSeconds) return;

        int reviveHp = Mathf.Clamp(
            Mathf.CeilToInt(target.health.MaxHp * Mathf.Clamp(Tuning.reviveHealthFraction, 0.05f, 1f)),
            1, target.health.MaxHp);
        target.health.ServerReviveWithHealth(reviveHp, Tuning.reviveInvincibilitySeconds);
        target.ReviveRescuedRpc(reviveHp, Tuning.reviveInvincibilitySeconds);
        GameTextConfig cfg = SupplyTextConfig;
        target.NotifySupplyOwner(cfg?.supplyRevivedByTeammateNotice ?? string.Empty);
        NotifySupplyOwner(cfg?.supplyReviveSuccessNotice ?? string.Empty);

        target.reviveProgress.Value = 0f;
        target.reviveRescuerClientId.Value = -1;
        activeReviveTargetClientId = ulong.MaxValue;
        activeReviveElapsed = 0f;
    }

    [Rpc(SendTo.NotServer)]
    private void ReviveRescuedRpc(int newHp, float invincibilitySeconds)
    {
        if (health != null)
            health.ClientReceiveRescuedRevive(newHp, invincibilitySeconds);
    }

    private static NetworkPlayer FindPlayerByClientId(ulong clientId)
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer) return null;
        if (manager.ConnectedClients.TryGetValue(clientId, out NetworkClient client))
        {
            NetworkObject playerObject = client != null ? client.PlayerObject : null;
            return playerObject != null ? playerObject.GetComponent<NetworkPlayer>() : null;
        }
        return null;
    }
}
