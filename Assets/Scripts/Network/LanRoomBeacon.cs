using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// 局域网房间广播器：在 UDP 发现端口回复房间查询，让同一局域网的其他电脑能在大厅“多人”页搜到房间。
/// 正常由 LobbyNetworkCommands 在房主启动后调用 BeginAdvertising 开启、停房/离开大厅时关闭；
/// advertiseOnEnable 只留给调试时手动挂组件使用，默认关闭，避免主菜单或单机大厅被当成一个房间广播出去。
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("DSH/联机/LAN 房间广播")]
public sealed class LanRoomBeacon : MonoBehaviour
{
    [Header("调试开关（正常由房主流程控制，保持关闭）")]
    [SerializeField] private bool advertiseOnEnable = false;
    [SerializeField] private string roomName = "测试小队";
    [SerializeField] private string hostName = "本机测试";
    [SerializeField] private string missionName = "肃清营地";
    [SerializeField, Range(1, 4)] private int playerCount = 1;
    [SerializeField, Range(1, 4)] private int maxPlayers = 4;
    [SerializeField] private int gamePort = LobbyNetworkCommands.DefaultPort;
    [SerializeField] private int discoveryPort = LanRoomDirectory.DefaultDiscoveryPort;

    private UdpClient listener;
    private string roomId;
    private const string DefaultTextConfigResourcePath = "Config/GameTextConfig";

    private static GameTextConfig TextConfig
    {
        get
        {
            GameTextConfig config = Resources.Load<GameTextConfig>(DefaultTextConfigResourcePath);
            return HotUpdateRuntime.ResolveTextConfig(config);
        }
    }

    public bool IsAdvertising => listener != null;
    public string RoomId => roomId;

    private void Awake()
    {
        // 本次运行内保持同一个房间 ID，查询端才能按房间去重；正式开房时会重新生成。
        roomId = Guid.NewGuid().ToString("N");
    }

    private void OnEnable()
    {
        if (advertiseOnEnable)
            BeginListening();
    }

    private void OnDisable()
    {
        StopListening();
    }

    /// <summary>由房主流程调用：写入真实房间信息并开始回复局域网查询。</summary>
    public bool BeginAdvertising(string newRoomName, string newHostName, string newMissionName,
        int currentPlayers, int limitPlayers, int newGamePort, int newDiscoveryPort)
    {
        if (newDiscoveryPort < 1 || newDiscoveryPort > 65535 || newGamePort < 1 || newGamePort > 65535)
        {
            Debug.LogWarning($"[LanRoomBeacon] 端口无效：游戏端口 {newGamePort}，发现端口 {newDiscoveryPort}。", this);
            return false;
        }

        StopListening();

        GameTextConfig cfg = TextConfig;
        roomName = string.IsNullOrWhiteSpace(newRoomName)
            ? (cfg?.lanDefaultRoomName ?? string.Empty)
            : newRoomName.Trim();
        hostName = string.IsNullOrWhiteSpace(newHostName)
            ? (cfg?.lanDefaultHostName ?? string.Empty)
            : newHostName.Trim();
        missionName = string.IsNullOrWhiteSpace(newMissionName)
            ? (cfg?.lanDefaultMissionName ?? string.Empty)
            : newMissionName.Trim();
        maxPlayers = Mathf.Clamp(limitPlayers, 1, 4);
        playerCount = Mathf.Clamp(currentPlayers, 1, maxPlayers);
        gamePort = newGamePort;
        discoveryPort = newDiscoveryPort;
        roomId = Guid.NewGuid().ToString("N");

        BeginListening();
        return listener != null;
    }

    /// <summary>房间人数变化时更新广播内容，不需要重启 UDP 监听。</summary>
    public void SetOccupancy(int currentPlayers, int limitPlayers)
    {
        maxPlayers = Mathf.Clamp(limitPlayers, 1, 4);
        playerCount = Mathf.Clamp(currentPlayers, 1, maxPlayers);
    }

    /// <summary>停止广播；重复调用安全。</summary>
    public void StopAdvertising()
    {
        StopListening();
    }

    public void BeginListening()
    {
        if (listener != null) return;
        if (string.IsNullOrEmpty(roomId)) roomId = Guid.NewGuid().ToString("N");

        try
        {
            listener = new UdpClient(new IPEndPoint(IPAddress.Any, discoveryPort));
            _ = ListenAsync(listener);
        }
        catch (SocketException ex)
        {
            Debug.LogWarning($"[LanRoomBeacon] 无法监听房间查询端口 {discoveryPort}：{ex.Message}", this);
            listener = null;
        }
    }

    public void StopListening()
    {
        UdpClient socket = listener;
        listener = null;
        if (socket != null)
        {
            try { socket.Close(); }
            catch (Exception) { }
        }
    }

    private async Task ListenAsync(UdpClient socket)
    {
        try
        {
            while (true)
            {
                UdpReceiveResult packet = await socket.ReceiveAsync();
                string message = Encoding.UTF8.GetString(packet.Buffer);
                if (!string.Equals(message, LanRoomDirectory.QueryText, StringComparison.Ordinal))
                    continue;

                var info = new LanRoomInfo
                {
                    roomId = roomId,
                    roomName = roomName,
                    hostName = hostName,
                    missionName = missionName,
                    playerCount = Mathf.Clamp(playerCount, 0, Mathf.Max(1, maxPlayers)),
                    maxPlayers = Mathf.Clamp(maxPlayers, 1, 4),
                    gamePort = gamePort
                };

                byte[] reply = Encoding.UTF8.GetBytes(LanRoomDirectory.BuildAnnouncement(info));
                try
                {
                    await socket.SendAsync(reply, reply.Length, packet.RemoteEndPoint);
                }
                catch (ObjectDisposedException)
                {
                    throw;
                }
                catch (SocketException ex)
                {
                    // 单个查询端不可达（例如刚关掉的查询程序）不应让整个广播线程退出。
                    Debug.LogWarning($"[LanRoomBeacon] 回复房间查询失败（{packet.RemoteEndPoint}）：{ex.Message}", this);
                }
            }
        }
        catch (ObjectDisposedException)
        {
            // StopListening 关闭了 socket，属于正常退出。
        }
        catch (SocketException ex)
        {
            if (ReferenceEquals(listener, socket))
                Debug.LogWarning($"[LanRoomBeacon] 房间广播已停止：{ex.Message}", this);
        }
    }
}
