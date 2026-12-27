using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// 测试用的局域网房间广播器：挂到一个物体并启用后，会在局域网 UDP 端口回复房间查询。
/// 它只让“房间查询/列表”能看到一个房间；还没有开房、加入、玩家同步或任务逻辑。
/// 真正的房主流程接入后，会由房主流程创建广播，而不是靠手动挂这个测试组件。
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("DSH/测试/LAN 房间广播（测试用）")]
public sealed class LanRoomBeacon : MonoBehaviour
{
    [Header("测试房间信息")]
    [SerializeField] private bool advertiseOnEnable = true;
    [SerializeField] private string roomName = "测试小队";
    [SerializeField] private string hostName = "本机测试";
    [SerializeField] private string missionName = "C 区清理";
    [SerializeField, Range(1, 4)] private int playerCount = 1;
    [SerializeField, Range(1, 4)] private int maxPlayers = 4;
    [SerializeField] private int gamePort = 7777;
    [SerializeField] private int discoveryPort = LanRoomDirectory.DefaultDiscoveryPort;

    private UdpClient listener;
    private string roomId;

    private void Awake()
    {
        // 本次运行内保持同一个房间 ID，查询端才能按房间去重。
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

    public void BeginListening()
    {
        if (listener != null) return;

        try
        {
            listener = new UdpClient(new IPEndPoint(IPAddress.Any, discoveryPort));
            Debug.Log($"[LanRoomBeacon] 正在广播测试房间“{roomName}”，UDP 端口 {discoveryPort}。", this);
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
            socket.Close();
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

                string replyText = LanRoomDirectory.BuildAnnouncement(info);
                byte[] reply = Encoding.UTF8.GetBytes(replyText);
                await socket.SendAsync(reply, reply.Length, packet.RemoteEndPoint);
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
