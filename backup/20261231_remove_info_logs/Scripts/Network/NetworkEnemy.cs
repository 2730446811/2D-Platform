using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

/// <summary>服务器记录最后一击来自哪类武器；升级击杀触发只认这里，不信任客户端口头传值。</summary>
public enum DamageSource
{
    Other,
    Melee,
    Sniper,
}

/// <summary>
/// 联机敌人外壳：房主运行 EnemySlime/EnemyBat 的 AI、受击与死亡；
/// 客户端关掉本地 Enemy 逻辑，只接收 NetworkTransform、NetworkAnimator 和朝向。
/// 客户端的攻击通过 ServerRpc 请求房主结算，避免两端各扣一遍血。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
[RequireComponent(typeof(NetworkTransform))]
public sealed class NetworkEnemy : NetworkBehaviour
{
    [Header("调试 Debug")]
    [Tooltip("在 Console 打印客户端接管敌人的诊断日志；排查联机敌人不同步时再打开")]
    [SerializeField] private bool debugLog;

    private Enemy enemy;
    private SpriteRenderer visual;
    private Rigidbody2D body;

    // 最后一刀（最后一次造成伤害）来自哪个客户端，用来把掉落只发给击杀者。
    // MaxValue 表示还没人打过它；Co-op 里不做防作弊校验，房主信任客户端请求的伤害。
    private ulong lastAttackerClientId = ulong.MaxValue;
    private bool lastDamageCritical;
    private DamageSource lastDamageSource = DamageSource.Other;
    private bool deathFeedbackDelivered;
    private float remoteFlashUntil;
    private bool warnedClientEnemyEnabled;

    // 敌人没有 NetworkTransform 会同步 SpriteRenderer.flipX，所以朝向单独同步。
    private readonly NetworkVariable<bool> facingLeft = new NetworkVariable<bool>(
        false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    // 怪物实际最大生命可能由场景根对象 MonsterSettings 覆盖，和预制体默认值不同；
    // 同步给客户端，保证受击反馈与飘字上限一致。客户端不跑 AI，其他数值不需要同步。
    private readonly NetworkVariable<int> maxHpSync = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    private void Awake()
    {
        enemy = GetComponent<Enemy>();
        visual = GetComponent<SpriteRenderer>();
        body = GetComponent<Rigidbody2D>();
    }

    /// <summary>服务器/客户端都可读的死亡状态，供狙击枪等命中筛选使用。</summary>
    public bool IsDead => enemy != null && enemy.IsDead;

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        if (enemy != null)
        {
            enemy.Died -= HandleEnemyDied;
            enemy.Died += HandleEnemyDied;
        }

        facingLeft.OnValueChanged += HandleFacingChanged;
        maxHpSync.OnValueChanged += HandleMaxHpChanged;

        if (IsServer)
        {
            // 房主照常跑完整 AI 和接触判定；Enemy 碰到玩家后通过 NetworkPlayer
            // 把这次命中发给被撞的 Owner 本机结算（见 Enemy.TryContactDamage）。
            deathFeedbackDelivered = false;
            lastDamageCritical = false;
            lastDamageSource = DamageSource.Other;
            lastAttackerClientId = ulong.MaxValue;
            facingLeft.Value = visual != null && visual.flipX;
            int serverMaxHp = enemy != null ? Mathf.Max(1, enemy.MaxHp) : 1;
            if (maxHpSync.Value != serverMaxHp)
                maxHpSync.Value = serverMaxHp;
            return;
        }

        if (enemy != null && maxHpSync.Value > 0)
            enemy.ApplySyncedMaxHp(maxHpSync.Value, true);

        // 客户端保留渲染、碰撞体和 NetworkAnimator，但不再运行 Enemy/EnemySlime。
        enemy.enabled = false;
        if (body != null)
        {
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0f;
            body.bodyType = RigidbodyType2D.Kinematic;
        }

        ApplyFacing(facingLeft.Value);
        if (debugLog)
            Debug.Log($"[NetworkEnemy] 客户端已接管 {name}：Enemy.enabled={enemy.enabled}, BodyType={body?.bodyType}", this);
    }

    public override void OnNetworkDespawn()
    {
        if (enemy != null)
            enemy.Died -= HandleEnemyDied;
        facingLeft.OnValueChanged -= HandleFacingChanged;
        maxHpSync.OnValueChanged -= HandleMaxHpChanged;
        remoteFlashUntil = 0f;
        base.OnNetworkDespawn();

        // NGO 不会自动销毁 in-scene 摆放的 NetworkObject（这是 NGO 明确文档化的行为）。
        // 房主销毁 NetworkObject 后客户端只收 Despawn，因此由这里删除本地残留；
        // 否则客户端会留下最后姿态的尸体、碰撞体，甚至继续能挡玩家/造成伤害。
        if (!IsServer)
            Destroy(gameObject);
    }

    private void Update()
    {
        // 单机流程里的 Mission 使用场景基线敌人，它们没有被 NetworkObject 接管；
        // 此时 IsServer 同样是 false，不能把“未联网”当成“联机客户端”去禁掉 Enemy。
        if (!IsSpawned) return;

        if (!IsServer && enemy != null)
        {
            // 兜底：如果某个客户端路径重新启用了 Enemy，远端会本地跑 AI，
            // 与 NetworkTransform 打架，表现为两机敌人位置对不上/死后还活着。
            if (enemy.enabled)
            {
                enemy.enabled = false;
                if (!warnedClientEnemyEnabled)
                {
                    warnedClientEnemyEnabled = true;
                    Debug.LogWarning($"[NetworkEnemy] 客户端 {name} 的 Enemy 被重新启用了，已强制关闭。", this);
                }
            }

            // 已经死亡的客户端尸体在淡出，闪色收尾不能再把 alpha 拉回 1。
            if (enemy.IsDead)
                remoteFlashUntil = 0f;
        }

        // 客户端 Enemy.Update 被停用，受击闪色的褪色计时在这里收尾。
        if (!IsServer && remoteFlashUntil > 0f && Time.time >= remoteFlashUntil && enemy != null && !enemy.IsDead)
        {
            enemy.ClearRemoteHitFlash();
            remoteFlashUntil = 0f;
        }
    }

    private void LateUpdate()
    {
        if (!IsSpawned || !IsServer || visual == null)
            return;

        if (facingLeft.Value != visual.flipX)
            facingLeft.Value = visual.flipX;
    }

    private void HandleFacingChanged(bool previous, bool current)
    {
        ApplyFacing(current);
    }

    private void HandleMaxHpChanged(int previous, int current)
    {
        if (IsServer || enemy == null || current <= 0) return;
        // 初始值若晚于 OnNetworkSpawn 才到（0 -> N），需要补满一次；运行中改上限只夹紧当前血量。
        enemy.ApplySyncedMaxHp(current, previous <= 0);
    }

    private void ApplyFacing(bool left)
    {
        if (visual != null)
            visual.flipX = left;
    }

    /// <summary>
    /// 房主唯一的伤害入口。房主自己攻击时直接调用；客户端近战/狙击先经 NetworkPlayer 的服务器 RPC，
    /// 由服务器自己计算伤害、暴击和升级加成后再调用这里。返回 true 表示这次伤害确实结算到了活着的敌人。
    /// </summary>
    public bool ApplyAuthoritativeDamage(int amount, Vector2 from, Vector2 knockImpulse, ulong attackerClientId,
        bool criticalHit = false, DamageSource source = DamageSource.Other)
    {
        if (!IsServer || !IsSpawned || enemy == null || enemy.IsDead)
            return false;

        int safeAmount = Mathf.Max(1, amount);
        lastAttackerClientId = attackerClientId;
        lastDamageCritical = criticalHit;
        lastDamageSource = source;
        enemy.TakeDamage(safeAmount, from);

        if (!enemy.IsDead && body != null && body.bodyType == RigidbodyType2D.Dynamic &&
            knockImpulse.sqrMagnitude > 0.0001f)
        {
            body.AddForce(knockImpulse, ForceMode2D.Impulse);
        }

        // 广播给所有客户端（除了房主自己）：补受击闪色、血效、血量变化事件。
        PlayHitFeedbackRpc(enemy.CurrentHp, from, enemy.IsDead);
        return true;
    }

    [Rpc(SendTo.NotServer)]
    private void PlayHitFeedbackRpc(int remainingHp, Vector2 from, bool killed)
    {
        if (enemy == null) return;

        enemy.ApplyRemoteHitFeedback(remainingHp, from, killed);
        remoteFlashUntil = killed ? 0f : Time.time + Mathf.Max(0f, enemy.flashTime);
    }

    // ─────────────────────────── 击杀图标 / 连杀音效 ───────────────────────────
    private void HandleEnemyDied(Enemy who)
    {
        if (!IsServer || !IsSpawned || deathFeedbackDelivered)
            return;
        deathFeedbackDelivered = true;

        if (lastAttackerClientId == ulong.MaxValue)
            return;

        // 先结算击杀者的升级触发（回血、越战越勇、跨武器 Buff、华尔兹），再播击杀表现。
        // 爆头/暴击图标只认真实暴击；高度爆头但没暴击的击杀不再触发特殊图标和音效。
        NotifyAttackerKillServer(lastAttackerClientId, lastDamageSource, lastDamageCritical);
        DeliverKillFeedback(lastAttackerClientId, lastDamageCritical);
    }

    private static void NotifyAttackerKillServer(ulong attackerClientId, DamageSource source, bool criticalHit)
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer)
            return;

        NetworkObject playerObject = null;
        if (manager.ConnectedClients.TryGetValue(attackerClientId, out NetworkClient client) && client != null)
            playerObject = client.PlayerObject;
        if (playerObject == null && manager.LocalClient != null && manager.LocalClient.ClientId == attackerClientId)
            playerObject = manager.LocalClient.PlayerObject;

        NetworkPlayer player = playerObject != null ? playerObject.GetComponent<NetworkPlayer>() : null;
        if (player != null)
            player.ServerHandleEnemyKilled(source, criticalHit);
    }

    private void DeliverKillFeedback(ulong attackerClientId, bool criticalHit)
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null)
            return;

        if (attackerClientId == manager.LocalClientId)
        {
            KillFeedPopup.NotifyLocalKill(criticalHit);
            return;
        }

        if (manager.IsServer && manager.ConnectedClients.ContainsKey(attackerClientId))
            KillFeedbackRpc(criticalHit, RpcTarget.Single(attackerClientId, RpcTargetUse.Temp));
    }

    [Rpc(SendTo.SpecifiedInParams)]
    private void KillFeedbackRpc(bool criticalHit, RpcParams rpcParams = default)
    {
        KillFeedPopup.NotifyLocalKill(criticalHit);
    }

    /// <summary>
    /// 房主的 EnemyLoot 已经算好了这次掉几枚、出生点、初速；这里只决定发给谁。
    /// 只让击杀者客户端看到并拾取，房主自己击杀时就在房主本地生成。
    /// </summary>
    public void DeliverLootToAttacker(Vector2[] positions, Vector2[] velocities)
    {
        if (!IsServer || !IsSpawned || positions == null || velocities == null ||
            positions.Length == 0 || positions.Length != velocities.Length)
            return;

        EnemyLoot loot = GetComponent<EnemyLoot>();
        NetworkManager manager = NetworkManager.Singleton;
        ulong target = lastAttackerClientId;
        if (target == ulong.MaxValue) return;   // 地刺等环境击杀：不记给玩家，也不掉金币

        bool connected = false;
        if (manager != null && manager.IsListening && target != ulong.MaxValue)
        {
            for (int i = 0; i < manager.ConnectedClientsIds.Count; i++)
            {
                if (manager.ConnectedClientsIds[i] == target)
                {
                    connected = true;
                    break;
                }
            }
        }

        if (!connected)
        {
            Debug.LogWarning("[NetworkEnemy] 找不到击杀者客户端，本次金币不掉给任何人。", this);
            return;
        }

        if (target == NetworkManager.ServerClientId)
        {
            if (loot != null) loot.SpawnCoinsAt(positions, velocities);
            return;
        }

        SpawnLootForTargetRpc(positions, velocities, RpcTarget.Single(target, RpcTargetUse.Temp));
    }

    [Rpc(SendTo.SpecifiedInParams)]
    private void SpawnLootForTargetRpc(Vector2[] positions, Vector2[] velocities, RpcParams rpcParams = default)
    {
        EnemyLoot loot = GetComponent<EnemyLoot>();
        if (loot != null) loot.SpawnCoinsAt(positions, velocities);
    }

    /// <summary>
    /// 由服务器发起一次全客户端都能听到的敌人音效。未生成的敌人（离线模式）直接本地播放。
    /// 服务器先本地播放，再用 RPC 通知非服务器客户端，避免 Host 自己听不到或听到两遍。
    /// </summary>
    public void PlaySfxEverywhere(SfxId sfx, float volume = 1f, float pitch = 1f)
    {
        if (!IsSpawned)
        {
            GameAudio.PlaySfx(sfx, volume, pitch);
            return;
        }
        if (!IsServer) return;

        GameAudio.PlaySfx(sfx, volume, pitch);
        PlaySfxEverywhereRpc((int)sfx, volume, pitch);
    }

    [Rpc(SendTo.NotServer)]
    private void PlaySfxEverywhereRpc(int sfxId, float volume, float pitch)
    {
        GameAudio.PlaySfx((SfxId)sfxId, volume, pitch);
    }
}
