using System;
using System.Collections.Generic;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 联机大厅的开关层。它只负责把当前单机大厅交给 NetworkManager：
/// - Host：本地开服，NetworkManager 用 PlayerPrefab 生成 Host 玩家；
/// - Client：连接并等服务器生成自己的玩家；
/// - 无论单人还是联机，普通大厅里的 Player 仍是单机基线，不去改它。
/// 正式 UI/房间查询会在下一步接入这里，本脚本不自己画界面。
/// </summary>
[DisallowMultipleComponent]
public sealed class LobbyNetworkCommands : MonoBehaviour
{
    public const ushort DefaultPort = 7777;
    public const int MaxPlayers = 4;

    public static LobbyNetworkCommands Instance { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
    }

    [SerializeField] private string lastMessage = "";
    [Header("局域网房间发现")]
    [Tooltip("挂在同一个 NetworkBootstrap 上的广播组件；房主开房成功后由本脚本开启，停房/离开大厅时关闭。")]
    [SerializeField] private LanRoomBeacon roomBeacon;

    private const string DefaultTextConfigResourcePath = "Config/GameTextConfig";

    private static GameTextConfig TextConfig
    {
        get
        {
            GameTextConfig config = Resources.Load<GameTextConfig>(DefaultTextConfigResourcePath);
            return HotUpdateRuntime.ResolveTextConfig(config);
        }
    }

    private static string FormatText(string format, params object[] args)
    {
        if (string.IsNullOrEmpty(format)) return string.Empty;
        try
        {
            return string.Format(format, args);
        }
        catch (FormatException)
        {
            Debug.LogWarning("[LobbyNetworkCommands] GameTextConfig 文案占位符格式有误：" + format);
            return format;
        }
    }

    private readonly List<GameObject> offlinePlayers = new List<GameObject>();
    private NetworkManager manager;
    private UnityTransport transport;

    public string LastMessage => lastMessage;
    public bool IsListening => manager != null && manager.IsListening;
    public int ConnectedClientCount => manager != null ? manager.ConnectedClientsIds.Count : 0;

    private void Awake()
    {
        // 主菜单和大厅场景各摆了一份 NetworkBootstrap：从主菜单进入大厅时，
        // 主菜单那份已经被 NGO 设为常驻并占住 NetworkManager.Singleton，
        // 大厅里这份如果不处理就会变成第二个 NetworkManager，导致 Singleton 指向没监听的旧实例。
        // 这里只保留先创建的常驻实例，后加载的副本整份销毁。
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        manager = GetComponent<NetworkManager>();
        transport = GetComponent<UnityTransport>();
        if (roomBeacon == null) roomBeacon = GetComponent<LanRoomBeacon>();
        if (manager != null)
        {
            manager.OnClientDisconnectCallback += HandleClientDisconnect;
            manager.OnClientConnectedCallback += HandleClientConnectedForBeacon;
            manager.OnServerStopped += HandleServerStopped;
            manager.OnClientStopped += HandleClientStopped;
        }
        SceneManager.sceneLoaded += HandleSceneLoaded;
        Enemy.AnyEnemyDied += HandleAnyEnemyDied;
    }

    private void OnDestroy()
    {
        StopAdvertising();
        if (manager != null)
        {
            manager.OnClientDisconnectCallback -= HandleClientDisconnect;
            manager.OnClientConnectedCallback -= HandleClientConnectedForBeacon;
            manager.OnServerStopped -= HandleServerStopped;
            manager.OnClientStopped -= HandleClientStopped;
        }
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        Enemy.AnyEnemyDied -= HandleAnyEnemyDied;
        if (Instance == this)
        {
            Instance = null;
        }
    }

    // 房主关闭房间后，客户端自己并不调用 Shutdown，而是收到这个回调后自动回主菜单。
    private void HandleClientDisconnect(ulong clientId)
    {
        if (manager == null) return;

        if (manager.IsServer)
        {
            // 有玩家离开/掉线，房主更新房间列表里的人数。
            UpdateBeaconOccupancy();
            return;
        }

        if (SessionMenuController.IsReturningToMainMenu) return;

        Debug.LogWarning($"[LobbyNetworkCommands] 与主机断开连接（reason={manager.DisconnectReason}），自动返回主菜单。", this);
        if (SessionMenuController.Instance != null)
            SessionMenuController.Instance.ReturnToMainMenuAfterDisconnect();
    }

    private void HandleClientConnectedForBeacon(ulong clientId)
    {
        if (manager != null && manager.IsServer)
            UpdateBeaconOccupancy();
    }

    private void HandleServerStopped(bool wasHost)
    {
        // 停房无论从哪里触发（会话菜单、返回主菜单、掉线清理），都立刻撤掉局域网广播。
        StopAdvertising();
    }

    private void HandleClientStopped(bool wasConnected)
    {
        StopAdvertising();
    }

    // 进入 Mission 后，场景里还带着给单人流程准备的原 Player。
    // 联机时真正的玩家是 NetworkManager 生成的 NetworkPlayer，应该把原 Player 隐藏；
    // 单机时不监听网络状态，什么都不做，保留原来的单人流程。
    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // 成功撤离回到大厅时任务阶段是“已完成”；大厅需要回到“未接受”，玩家才能再次接任务开下一局。
        if (scene.name == "LobbyRoom" && (manager == null || !manager.IsListening || manager.IsServer))
            ResetCompletedQuestForNewCycle();

        // 只有“人在大厅且正在当房主”才广播房间；进入 Mission 或未开房时不广播。
        if (scene.name == "LobbyRoom" && manager != null && manager.IsListening && manager.IsServer)
            StartAdvertisingAsHost();
        else if (scene.name != "LobbyRoom")
            StopAdvertising();

        if (manager != null && manager.IsListening)
        {
            DisableOfflinePlayers();

            // 每次进入 Mission 都是新的一局：全队等级、经验、升级和武器槽清零。
            // 只由房主改服务器权威数据，再由 NetworkVariable/NetworkList 同步给客户端。
            if (manager.IsServer && scene.name == "Mission")
                NetworkPlayer.ServerResetAllRunProgression();

            // 撤离成功或任务失败都会由 NetworkSceneManager 把全队带回大厅。
            // 房主在切换完成后统一把服务器血量回满，并让各 Owner 复位死亡/输入状态。
            if (manager.IsServer && scene.name == "LobbyRoom")
                NetworkPlayer.ServerReviveAllInLobby();
        }
    }

    private void ResetCompletedQuestForNewCycle()
    {
        QuestSession session = QuestSession.Instance;
        if (session == null || !session.IsAuthority) return;
        if (session.State.Phase != QuestPhase.Completed) return;

        session.ServerReset();
    }

    /// <summary>
    /// 敌人死亡事件在房主（真实 Enemy.Die）和客户端（仅受击反馈）都会触发。
    /// 共享经验只由房主结算一次，然后给每个已生成 NetworkPlayer 的玩家加同样的经验。
    /// </summary>
    private void HandleAnyEnemyDied(Enemy enemy)
    {
        if (manager == null || !manager.IsServer || enemy == null) return;
        if (SceneManager.GetActiveScene().name != "Mission") return;

        int reward = Mathf.Max(0, enemy.experienceReward);
        if (reward > 0)
            NetworkPlayer.ServerAwardSharedExperience(reward);
    }

    /// <summary>本地开房。listenAddress 用 0.0.0.0 可接受局域网连接，同机测试用 127.0.0.1。</summary>
    public bool StartHostLobby(string listenAddress = "0.0.0.0")
    {
        if (!CanStart())
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(listenAddress))
        {
            listenAddress = "0.0.0.0";
        }

        DisableOfflinePlayers();
        NetworkHandshake.Prepare(manager);
        manager.NetworkConfig.ConnectionData = NetworkHandshake.BuildPayload();
        transport.SetConnectionData("127.0.0.1", DefaultPort, listenAddress.Trim());
        GameTextConfig cfg = TextConfig;
        lastMessage = FormatText(cfg?.lanHostListeningFormat, listenAddress.Trim(), DefaultPort);

        bool started = manager.StartHost();
        if (!started)
        {
            RestoreOfflinePlayers();
            lastMessage = cfg?.lanHostFailedText ?? string.Empty;
            Debug.LogError("[LobbyNetworkCommands] NetworkManager.StartHost() 返回 false。", this);
            return false;
        }

        if (SceneManager.GetActiveScene().name == "LobbyRoom")
            StartAdvertisingAsHost();
        return true;
    }

    /// <summary>
    /// 单人模式下从大厅出发时调用：自动启动本地 Host（不需要玩家先去邀请台点“创建房间”），
    /// 并保留大厅里已经接受的任务状态，随后由出发门通过 NetworkSceneManager 载入 Mission。
    /// </summary>
    public bool StartSoloHostForMission()
    {
        QuestSession session = QuestSession.Instance;
        session?.PrepareAuthorityStateForSoloHost();

        bool started = StartHostLobby("0.0.0.0");
        if (!started)
        {
            session?.CancelPreparedSoloHost();
        }

        return started;
    }

    /// <summary>连接 Host 的大厅。此时还不能移动，等服务器生成 NetworkPlayer 后才接管输入。</summary>
    public bool StartClientLobby(string address)
    {
        if (!CanStart())
        {
            return false;
        }

        address = string.IsNullOrWhiteSpace(address) ? "127.0.0.1" : address.Trim();
        DisableOfflinePlayers();
        NetworkHandshake.Prepare(manager);
        manager.NetworkConfig.ConnectionData = NetworkHandshake.BuildPayload();
        transport.SetConnectionData(address, DefaultPort);
        GameTextConfig cfg = TextConfig;
        lastMessage = FormatText(cfg?.lanJoinConnectingFormat, address, DefaultPort);

        bool started = manager.StartClient();
        if (!started)
        {
            RestoreOfflinePlayers();
            lastMessage = cfg?.lanJoinFailedText ?? string.Empty;
            Debug.LogError("[LobbyNetworkCommands] NetworkManager.StartClient() 返回 false。", this);
            return false;
        }

        return true;
    }

    public void Shutdown()
    {
        StopAdvertising();
        if (manager != null && manager.IsListening)
        {
            manager.Shutdown();
        }
    }

    /// <summary>房主在大厅开始广播真实房间信息（房主名、任务名、当前人数、端口）。</summary>
    private void StartAdvertisingAsHost()
    {
        if (roomBeacon == null || manager == null || !manager.IsListening || !manager.IsServer) return;
        if (SceneManager.GetActiveScene().name != "LobbyRoom") return;

        string hostName = Environment.MachineName;
        GameTextConfig cfg = TextConfig;
        string roomName = FormatText(cfg?.lanRoomNameFormat, hostName);
        int currentPlayers = Mathf.Max(1, manager.ConnectedClientsIds.Count);
        roomBeacon.BeginAdvertising(
            roomName,
            hostName,
            ResolveMissionName(),
            currentPlayers,
            MaxPlayers,
            DefaultPort,
            LanRoomDirectory.DefaultDiscoveryPort);
    }

    private void UpdateBeaconOccupancy()
    {
        if (roomBeacon == null || manager == null || !manager.IsServer || !manager.IsListening) return;
        if (SceneManager.GetActiveScene().name != "LobbyRoom") return;

        if (!roomBeacon.IsAdvertising)
        {
            StartAdvertisingAsHost();
            return;
        }

        roomBeacon.SetOccupancy(Mathf.Max(1, manager.ConnectedClientsIds.Count), MaxPlayers);
    }

    private void StopAdvertising()
    {
        if (roomBeacon != null)
            roomBeacon.StopAdvertising();
    }

    private static string ResolveMissionName()
    {
        QuestState state = QuestSession.Instance != null ? QuestSession.Instance.State : null;
        QuestDefinition definition = state != null && state.QuestId != QuestId.None
            ? QuestCatalog.Get(state.QuestId)
            : null;
        if (definition == null)
            definition = QuestCatalog.Get(QuestCatalog.DefaultQuest);
        return !string.IsNullOrEmpty(definition?.Title)
            ? definition.Title
            : (TextConfig?.lanDefaultMissionName ?? string.Empty);
    }

    private bool CanStart()
    {
        GameTextConfig cfg = TextConfig;
        if (manager == null || transport == null)
        {
            lastMessage = cfg?.lanMissingNetworkComponentsText ?? string.Empty;
            Debug.LogError("[LobbyNetworkCommands] " + lastMessage, this);
            return false;
        }

        if (manager.IsListening || manager.IsServer || manager.IsClient)
        {
            lastMessage = cfg?.lanAlreadyInProgressText ?? string.Empty;
            return false;
        }

        return true;
    }

    // 单机基线里的 Player 没有 NetworkObject：开始联机前隐藏它，
    // 真正的玩家由 NetworkManager 的 PlayerPrefab 生成。若启动失败则还原，保证单人不受影响。
    private void DisableOfflinePlayers()
    {
        offlinePlayers.Clear();

        foreach (PlayerController player in FindObjectsByType<PlayerController>(FindObjectsInactive.Include))
        {
            if (player.GetComponent<NetworkObject>() != null)
            {
                continue;
            }

            if (player.gameObject.activeSelf)
            {
                offlinePlayers.Add(player.gameObject);
                player.gameObject.SetActive(false);
            }
        }

    }

    private void RestoreOfflinePlayers()
    {
        foreach (GameObject player in offlinePlayers)
        {
            if (player != null)
            {
                player.SetActive(true);
            }
        }

        offlinePlayers.Clear();
    }
}
