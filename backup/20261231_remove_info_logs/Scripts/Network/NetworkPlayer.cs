using System.Collections;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// 联机版的玩家壳：同一个 Player 预制体，每个客户端只控制自己的 Owner。
/// 远端角色保留显示与物理碰撞，但关掉输入、受伤和动画状态机，并改成 Kinematic，
/// 位置交给 NetworkTransform 同步，避免两个客户端各跑一遍本地物理。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
[RequireComponent(typeof(NetworkTransform))]
[RequireComponent(typeof(PlayerController))]
public sealed partial class NetworkPlayer : NetworkBehaviour
{
    private const string MissionSceneName = "Mission";
    private const string LobbySceneName = "LobbyRoom";

    // 大厅地板的顶面约 y=-2.77，四个出生点排开，避免重叠。
    private static readonly float[] LobbySpawnXs = { -2.9f, -0.9f, 1.2f, 3.3f };

    private readonly NetworkVariable<bool> facingLeft = new NetworkVariable<bool>(
        false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

    // 房主的敌人 AI 只能看到“远端的影子”，不能直接读那台电脑上的 PlayerHealth。
    // Owner 把「我是否还活着」同步给房主，怪物才不会追着一个已经死掉的客机打。
    private readonly NetworkVariable<bool> aliveForTargeting = new NetworkVariable<bool>(
        true, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

    private PlayerController controller;
    private PlayerAttack attack;
    private PlayerHealth health;
    private SpriteRenderer visual;
    private Rigidbody2D body;
    private Animator animator;
    private NetworkAnimator networkAnimator;
    private bool teamTeleportRunning;
    private Coroutine dashGhostRoutine;

    private void Awake()
    {
        controller = GetComponent<PlayerController>();
        attack = GetComponent<PlayerAttack>();
        health = GetComponent<PlayerHealth>();
        visual = GetComponent<SpriteRenderer>();
        body = GetComponent<Rigidbody2D>();
        animator = GetComponent<Animator>();
        networkAnimator = GetComponent<NetworkAnimator>();

        if (networkAnimator == null)
        {
            Debug.LogError("[NetworkPlayer] Player_Network 预制体缺少 NetworkAnimator，远端看不到动作。", this);
        }
        else
        {
            networkAnimator.AuthorityMode = NetworkAnimator.AuthorityModes.Owner;
            if (networkAnimator.Animator == null)
            {
                networkAnimator.Animator = animator;
            }
        }
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        bool local = IsOwner;

        // 本地玩家：保留完整玩法；远端玩家：只让它作为可见、可碰撞的角色存在。
        if (controller != null) controller.enabled = local;
        if (attack != null) attack.enabled = local;
        if (health != null) health.enabled = local;

        if (body != null)
        {
            body.bodyType = local ? RigidbodyType2D.Dynamic : RigidbodyType2D.Kinematic;
            if (!local)
            {
                body.linearVelocity = Vector2.zero;
                body.angularVelocity = 0f;
            }
        }

        SceneManager.sceneLoaded += HandleSceneLoaded;
        facingLeft.OnValueChanged += HandleFacingChanged;
        ApplyFacing(facingLeft.Value);
        InitializeCombatProgression();
        InitializeSupplies();
        InitializeProfileStats();

        if (local)
        {
            EnterCurrentScene();
        }

        Debug.Log($"[NetworkPlayer] Spawned owner={OwnerClientId} local={local} server={IsServer} controller={controller != null && controller.enabled}");
    }

    /// <summary>
    /// 给服务器上的怪物索敌使用：Owner 读本机真实血量，其他机器读 Owner 同步来的存活状态。
    /// </summary>
    public bool IsAliveForTargeting
    {
        get
        {
            if (health == null) return true;
            // 房主的血量副本现在是服务器权威状态，直接读它；客户端仍看 Owner 同步的存活位。
            if (IsServer || IsOwner) return !health.IsDead;
            return aliveForTargeting.Value;
        }
    }

    public override void OnNetworkDespawn()
    {
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        facingLeft.OnValueChanged -= HandleFacingChanged;
        DisposeSupplies();
        DisposeCombatProgression();
        DisposeProfileStats();
        base.OnNetworkDespawn();
    }

    /// <summary>房主的敌人碰到玩家时调用，伤害由服务器结算。</summary>
    public void ApplyServerContactDamage(int amount, Vector2 from)
    {
        ServerApplyDamage(amount, from, true);
    }

    /// <summary>
    /// 服务器唯一的扣血入口：在服务器的血量副本上检查无敌帧/死亡并扣血，
    /// 对非房主玩家把权威结果广播给所有客户端。客户端自己遇到的陷阱、冲刺碰撞
    /// 也要经过 RequestDamageServerRpc 到这里，不能直接改本地血量。
    /// </summary>
    public void ServerApplyDamage(int amount, Vector2 from, bool popUp)
    {
        if (!IsServer || !IsSpawned || health == null) return;
        if (health.IsDead || health.IsInvincible) return;

        // 传说“华尔兹”：先于一切扣血判定，完全免疫这一次伤害并消耗层数。
        if (ServerTryConsumeWaltzDodge()) return;

        // 史诗“复活甲”：这次伤害本来会致死时，免死 + 回血 + 3 秒无敌，每次任务仅一次。
        if (ServerTryPreventFatalDamage(amount, out _)) return;

        if (!health.ServerApplyDamage(amount, popUp)) return;
        ServerMarkDamaged();

        HealthAppliedRpc(health.CurrentHp, popUp, health.IsDead);
    }

    /// <summary>C4 倒计时归零时由服务器调用：无视所有保命效果直接阵亡，并把结果同步给各客户端。</summary>
    public void ServerKillByC4()
    {
        if (!IsServer || !IsSpawned || health == null || health.IsDead) return;
        health.ServerKillIgnoreSaves();
        HealthAppliedRpc(0, false, true);
    }

    /// <summary>Owner 本机遇到地刺/冲刺收尾碰撞时，向服务器申请扣血。</summary>
    [Rpc(SendTo.Server)]
    public void RequestDamageServerRpc(int amount, Vector2 from, bool popUp)
    {
        if (!IsServer) return;
        ServerApplyDamage(amount, from, popUp);
    }

    [Rpc(SendTo.NotServer)]
    private void HealthAppliedRpc(int newHp, bool popUp, bool died)
    {
        if (IsServer) return;
        if (health != null)
            health.ReceiveServerHealth(newHp, popUp, died);
    }

    /// <summary>网络场景切回 LobbyRoom 后由房主调用：不管刚才是否阵亡，全队一律满血复活。</summary>
    public static void ServerReviveAllInLobby()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer)
            return;

        foreach (NetworkClient client in manager.ConnectedClientsList)
        {
            NetworkObject playerObject = client != null ? client.PlayerObject : null;
            NetworkPlayer player = playerObject != null ? playerObject.GetComponent<NetworkPlayer>() : null;
            if (player != null)
                player.ServerReviveForLobby();
        }
    }

    private void ServerReviveForLobby()
    {
        if (!IsServer || !IsSpawned || health == null)
            return;

        health.ServerReviveFull();
        RevivedRpc();
        ServerResetRunSupplies(0);
    }

    [Rpc(SendTo.NotServer)]
    private void RevivedRpc()
    {
        if (IsServer) return;
        if (health != null)
            health.ClientReceiveServerRevive();
    }

    /// <summary>
    /// 房主调用：让每个客户端只移动自己的 Owner，进入下一片区域。
    /// 用 ClientRpc（而不是直接改别人控制的 NetworkTransform）避免抢 Owner 的权威。
    /// </summary>
    public static void BroadcastTeamTeleport(
        Vector3 spawnPosition,
        Vector2 minBounds,
        Vector2 maxBounds,
        Color lightColor,
        float lightIntensity)
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer)
            return;

        foreach (NetworkClient client in manager.ConnectedClientsList)
        {
            NetworkObject playerObject = client != null ? client.PlayerObject : null;
            NetworkPlayer player = playerObject != null ? playerObject.GetComponent<NetworkPlayer>() : null;
            if (player != null)
            {
                player.TeamTeleportClientRpc(
                    spawnPosition, minBounds, maxBounds, lightColor, lightIntensity);
            }
        }
    }

    [ClientRpc]
    private void TeamTeleportClientRpc(
        Vector3 spawnPosition,
        Vector2 minBounds,
        Vector2 maxBounds,
        Color lightColor,
        float lightIntensity)
    {
        if (!IsOwner || controller == null || teamTeleportRunning)
            return;

        teamTeleportRunning = true;
        StartCoroutine(TeamTeleportRoutine(spawnPosition, minBounds, maxBounds, lightColor, lightIntensity));
    }

    private IEnumerator TeamTeleportRoutine(
        Vector3 spawnPosition,
        Vector2 minBounds,
        Vector2 maxBounds,
        Color lightColor,
        float lightIntensity)
    {
        bool wasLocked = controller.InputLocked;
        controller.InputLocked = true;

        ScreenFader fader = FindAnyObjectByType<ScreenFader>();
        if (fader != null)
            yield return fader.FadeOut();

        NetworkManager manager = NetworkManager.Singleton;
        int total = manager != null ? manager.ConnectedClientsIds.Count : 1;
        int slot = (int)(OwnerClientId % 4UL);
        float offset = total > 1 ? (slot - (total - 1) * 0.5f) * 1.1f : 0f;
        Vector3 destination = spawnPosition + new Vector3(offset, 0f, 0f);

        if (body != null)
        {
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0f;
            body.position = destination;
        }

        transform.position = destination;
        NetworkTransform networkTransform = GetComponent<NetworkTransform>();
        if (networkTransform != null)
            networkTransform.Teleport(destination, Quaternion.identity, transform.localScale);

        Light2D globalLight = FindGlobalLight();
        if (globalLight != null)
        {
            globalLight.color = lightColor;
            globalLight.intensity = lightIntensity;
        }

        CameraFollow follow = FindAnyObjectByType<CameraFollow>();
        if (follow != null)
        {
            follow.useBounds = true;
            follow.minBounds = minBounds;
            follow.maxBounds = maxBounds;
            follow.SnapToTarget();
        }

        yield return new WaitForFixedUpdate();
        float deadline = Time.unscaledTime + 2f;
        while (!controller.IsGrounded && Time.unscaledTime < deadline)
            yield return null;

        if (fader != null)
            yield return fader.FadeIn();

        controller.InputLocked = wasLocked;
        teamTeleportRunning = false;
        Debug.Log($"[NetworkPlayer] 全队区域传送 owner={OwnerClientId} 到 {destination}", this);
    }

    private static Light2D FindGlobalLight()
    {
        Light2D[] lights = FindObjectsByType<Light2D>(FindObjectsInactive.Exclude);
        foreach (Light2D light in lights)
        {
            if (light != null && light.lightType == Light2D.LightType.Global)
                return light;
        }
        return null;
    }

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (!IsSpawned || !IsOwner)
        {
            return;
        }

        if (scene.name == MissionSceneName)
        {
            // NGO 会先把 NetworkPlayer 保留下来，再加载 Mission。
            // 场景加载完以后，本地主人要重新放到任务出生点，并把相机改成跟本地玩家。
            PlaceAtMissionSpawnAndBindCamera();
            BindLocalHealthBar();
        }
        else if (scene.name == LobbySceneName)
        {
            // 撤离后，NetworkPlayer 同样由 NGO 带回大厅；主人要回到自己的大厅出生点。
            // LobbyRoom 没有 CameraFollow，TryBindCamera 会自动跳过。
            PlaceAtLobbySpawn();
            TryBindCamera();
        }
    }

    private void EnterCurrentScene()
    {
        if (SceneManager.GetActiveScene().name == MissionSceneName)
        {
            PlaceAtMissionSpawnAndBindCamera();
            BindLocalHealthBar();
            return;
        }

        // 大厅：保持原来的四个大厅出生点；LobbyRoom 没有 CameraFollow，绑定会自然跳过。
        PlaceAtLobbySpawn();
        TryBindCamera();
    }

    // PlayerController 改的是 SpriteRenderer.flipX，不是 Transform.localScale。
    // 这里把 Owner 的朝向同步给其他客户端，保证远端朝向不会一直朝右。
    private void LateUpdate()
    {
        if (!IsSpawned || !IsOwner || visual == null)
        {
            return;
        }

        if (facingLeft.Value != visual.flipX)
        {
            facingLeft.Value = visual.flipX;
        }
    }

    private void Update()
    {
        if (!IsSpawned || health == null)
            return;

        // 服务器要推进倒地的救援进度和升级回血；房主自己的 Owner 逻辑仍在下面。
        if (IsServer)
        {
            TickSuppliesServer(Time.deltaTime);
            TickProfileRegenServer(Time.deltaTime);
            TickUpgradeEffectsServer(Time.deltaTime);
        }

        TickReviveInputOwner();

        if (!IsOwner)
            return;

        bool alive = !health.IsDead;
        if (aliveForTargeting.Value != alive)
            aliveForTargeting.Value = alive;

        TickCombatProgressionOwner();
    }

    /// <summary>
    /// 冲刺残影是纯表现。Owner 只广播一次“开始冲刺”，不逐帧上传残影位置；
    /// 其他客户端用当前已经插值好的远端位置在本地生成，避免按网络延迟重放旧快照。
    /// </summary>
    public void BroadcastDashStart()
    {
        if (!IsSpawned || !IsOwner)
            return;

        DashStartRpc();
    }

    [Rpc(SendTo.NotOwner)]
    private void DashStartRpc()
    {
        if (!isActiveAndEnabled || controller == null)
            return;

        if (dashGhostRoutine != null)
            StopCoroutine(dashGhostRoutine);
        dashGhostRoutine = StartCoroutine(PlayRemoteDashAfterimage());
    }

    private IEnumerator PlayRemoteDashAfterimage()
    {
        if (controller == null)
            yield break;

        float duration = Mathf.Max(0.02f, controller.dashTime);
        int count = Mathf.Max(1, controller.dashGhostCount);
        float interval = Mathf.Max(0.01f, duration / count);

        for (int i = 0; i < count; i++)
        {
            if (controller == null)
                break;
            controller.SpawnRemoteDashGhost(transform.position, transform.rotation, transform.lossyScale,
                visual != null && visual.flipX);
            if (i < count - 1)
                yield return new WaitForSeconds(interval);
        }

        dashGhostRoutine = null;
    }

    private void HandleFacingChanged(bool previous, bool current)
    {
        ApplyFacing(current);
    }

    private void ApplyFacing(bool left)
    {
        if (visual != null)
        {
            visual.flipX = left;
        }
    }

    private void PlaceAtLobbySpawn()
    {
        int slot = (int)(OwnerClientId % (ulong)LobbySpawnXs.Length);
        Vector3 point = new Vector3(LobbySpawnXs[slot], -2.77f, transform.position.z);

        // 上一局任务从终点动画回大厅时可能还处于演出锁输入状态，回大厅必须复位。
        if (IsOwner && controller != null) controller.InputLocked = false;
        teamTeleportRunning = false;

        if (body != null)
        {
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0f;
        }

        transform.position = point;

        NetworkTransform networkTransform = GetComponent<NetworkTransform>();
        if (networkTransform != null)
        {
            networkTransform.Teleport(point, Quaternion.identity, transform.localScale);
        }
    }

    private void PlaceAtMissionSpawnAndBindCamera()
    {
        int slot = (int)(OwnerClientId % (ulong)LobbySpawnXs.Length);
        Vector3 point;
        MissionOneFlow flow = FindAnyObjectByType<MissionOneFlow>();
        Vector3 flowSpawn;
        if (flow != null && flow.TryGetPlayerSpawnPoint(slot, out flowSpawn))
        {
            point = new Vector3(flowSpawn.x, flowSpawn.y, transform.position.z);
        }
        else
        {
            float x = 68.35f + (slot - 1.5f) * 1.2f;
            point = new Vector3(x, -4.81f, transform.position.z);
        }

        if (body != null)
        {
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0f;
        }

        transform.position = point;

        NetworkTransform networkTransform = GetComponent<NetworkTransform>();
        if (networkTransform != null)
        {
            networkTransform.Teleport(point, Quaternion.identity, transform.localScale);
        }

        TryBindCamera();
        Debug.Log($"[NetworkPlayer] Mission 出生点 owner={OwnerClientId} slot={slot} point={point}", this);
    }

    /// <summary>任务流程只在结局读秒/传送/动画期间锁住本地 Owner 的操作，完成后必须解锁。</summary>
    public void SetMissionFlowInputLock(bool locked)
    {
        if (!IsOwner || controller == null) return;
        // 区域传送协程自己会锁输入，结束时恢复它进来前的状态。
        // 传送途中刚好收到 Flow 阶段变化（例如 EnteringC）时，不能提前把锁解掉。
        if (!locked && teamTeleportRunning) return;
        controller.InputLocked = locked;
    }

    private void TryBindCamera()
    {
        CameraFollow follow = FindAnyObjectByType<CameraFollow>();
        if (follow != null)
        {
            follow.SetTarget(transform, true);
            Debug.Log($"[NetworkPlayer] 相机改为跟随本地玩家 owner={OwnerClientId}", this);
        }
    }

    /// <summary>
    /// 血条默认按 Tag=Player 乱找，多人时可能绑到别人的影子；这里明确绑到本地 Owner。
    /// 场景切换后血条是新加载的，所以每次都重新找并覆盖。
    /// </summary>
    private void BindLocalHealthBar()
    {
        PlayerHealthBar bar = FindAnyObjectByType<PlayerHealthBar>();
        if (bar != null && health != null)
        {
            bar.Bind(health);
            Debug.Log($"[NetworkPlayer] 血条绑定到本地玩家 owner={OwnerClientId}", this);
        }
    }
}
