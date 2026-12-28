using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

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
    private Enemy enemy;
    private SpriteRenderer visual;
    private Rigidbody2D body;

    // 最后一刀（最后一次造成伤害）来自哪个客户端，用来把掉落只发给击杀者。
    // MaxValue 表示还没人打过它；Co-op 里不做防作弊校验，房主信任客户端请求的伤害。
    private ulong lastAttackerClientId = ulong.MaxValue;
    private float remoteFlashUntil;
    private bool warnedClientEnemyEnabled;

    // 敌人没有 NetworkTransform 会同步 SpriteRenderer.flipX，所以朝向单独同步。
    private readonly NetworkVariable<bool> facingLeft = new NetworkVariable<bool>(
        false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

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

        facingLeft.OnValueChanged += HandleFacingChanged;

        if (IsServer)
        {
            // 房主照常跑完整 AI 和接触判定；Enemy 碰到玩家后通过 NetworkPlayer
            // 把这次命中发给被撞的 Owner 本机结算（见 Enemy.TryContactDamage）。
            facingLeft.Value = visual != null && visual.flipX;
            return;
        }

        // 客户端保留渲染、碰撞体和 NetworkAnimator，但不再运行 Enemy/EnemySlime。
        enemy.enabled = false;
        if (body != null)
        {
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0f;
            body.bodyType = RigidbodyType2D.Kinematic;
        }

        ApplyFacing(facingLeft.Value);
        Debug.Log($"[NetworkEnemy] 客户端已接管 {name}：Enemy.enabled={enemy.enabled}, BodyType={body?.bodyType}", this);
    }

    public override void OnNetworkDespawn()
    {
        facingLeft.OnValueChanged -= HandleFacingChanged;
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

    private void ApplyFacing(bool left)
    {
        if (visual != null)
            visual.flipX = left;
    }

    /// <summary>
    /// 客户端的玩家攻击调用这里。伤害、硬直、击退都由房主在权威敌人身上执行，
    /// 死亡也由房主原生 Enemy.Die/EnemyLoot 流程触发，NetworkObject 销毁会同步到所有客户端。
    /// 用 RpcParams 取真实发送者，掉落只发给挥出最后一刀的客户端。
    /// </summary>
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void RequestDamageRpc(int amount, Vector2 from, Vector2 knockImpulse, RpcParams rpcParams = default)
    {
        if (!IsServer || !IsSpawned)
            return;

        // 升级后的近战伤害仍然不大，但客户端请求不该能一次填一个任意大数。
        // 这里是 P1 的基础防误用/防作弊夹紧；真正的武器伤害上限仍由服务器自己的数据决定。
        if (amount <= 0) return;
        int safeAmount = Mathf.Min(amount, 99);
        ApplyAuthoritativeDamage(safeAmount, from, knockImpulse, rpcParams.Receive.SenderClientId);
    }

    /// <summary>
    /// 房主唯一的伤害入口。房主自己攻击时直接调用（传 LocalClientId），客户端经 RequestDamageRpc 进来。
    /// </summary>
    public void ApplyAuthoritativeDamage(int amount, Vector2 from, Vector2 knockImpulse, ulong attackerClientId)
    {
        if (!IsServer || !IsSpawned || enemy == null || enemy.IsDead)
            return;

        lastAttackerClientId = attackerClientId;
        enemy.TakeDamage(amount, from);

        if (!enemy.IsDead && body != null && body.bodyType == RigidbodyType2D.Dynamic &&
            knockImpulse.sqrMagnitude > 0.0001f)
        {
            body.AddForce(knockImpulse, ForceMode2D.Impulse);
        }

        // 广播给所有客户端（除了房主自己）：补受击闪色、血效、血量变化事件。
        PlayHitFeedbackRpc(enemy.CurrentHp, from, enemy.IsDead);
    }

    [Rpc(SendTo.NotServer)]
    private void PlayHitFeedbackRpc(int remainingHp, Vector2 from, bool killed)
    {
        if (enemy == null) return;

        enemy.ApplyRemoteHitFeedback(remainingHp, from, killed);
        remoteFlashUntil = killed ? 0f : Time.time + Mathf.Max(0f, enemy.flashTime);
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
