using System;
using System.Text;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 联机握手：协议 / 构建身份检查 + 连接审批 + 满员拦截。
/// 这是 Host 与 Dedicated Server 共用的唯一入口；客户端在 StartClient 前把同一份
/// payload 写进 NetworkConfig.ConnectionData，服务器在 ConnectionApprovalCallback 校验。
/// </summary>
public static class NetworkHandshake
{
    public const ushort ProtocolVersion = 1;
    public const string GameId = "coop-slime-demo";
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
            Debug.LogWarning("[NetworkHandshake] GameTextConfig 文案占位符格式有误：" + format);
            return format;
        }
    }

    [Serializable]
    private class Hello
    {
        public int protocol;
        public string game;
        public string version;
        public string build;
        public string hotUpdate;
    }

    public static string VersionLabel => $"{Application.version} ({Application.buildGUID})";

    public static byte[] BuildPayload()
    {
        Hello hello = new Hello
        {
            protocol = ProtocolVersion,
            game = GameId,
            version = Application.version ?? string.Empty,
            build = Application.buildGUID ?? string.Empty,
            hotUpdate = HotUpdateRuntime.ContentSignature,
        };
        return Encoding.UTF8.GetBytes(JsonUtility.ToJson(hello));
    }

    /// <summary>
    /// 在 StartHost / StartServer 之前调用：打开 ConnectionApproval 并安装唯一回调。
    /// 客户端不用安装回调，只需在 StartClient 前设置 NetworkConfig.ConnectionData。
    /// </summary>
    public static void Prepare(NetworkManager manager)
    {
        if (manager == null || manager.NetworkConfig == null)
            return;

        manager.NetworkConfig.ConnectionApproval = true;
        manager.ConnectionApprovalCallback = Approve;
    }

    private static void Approve(NetworkManager.ConnectionApprovalRequest request,
                                NetworkManager.ConnectionApprovalResponse response)
    {
        NetworkManager manager = NetworkManager.Singleton;
        GameTextConfig cfg = TextConfig;
        response.Approved = false;
        response.CreatePlayerObject = false;

        if (manager == null)
        {
            response.Reason = cfg?.handshakeServerNotReadyText ?? string.Empty;
            return;
        }

        // Host 自己不会走 PendingClients，而是 HostServerInitialize 直接回调这里。
        if (request.ClientNetworkId == NetworkManager.ServerClientId)
        {
            response.Approved = true;
            response.CreatePlayerObject = true;
            return;
        }

        int reserved = manager.ConnectedClientsIds.Count;
        foreach (var pending in manager.PendingClients.Values)
        {
            if (pending.ConnectionState == PendingClient.State.PendingApproval)
                reserved++;
        }

        if (reserved > LobbyNetworkCommands.MaxPlayers)
        {
            response.Reason = FormatText(cfg?.handshakeRoomFullFormat, LobbyNetworkCommands.MaxPlayers);
            Debug.LogWarning($"[NetworkHandshake] 拒绝 client={request.ClientNetworkId}：{response.Reason}");
            return;
        }

        Hello hello = null;
        string reject = null;
        try
        {
            string json = request.Payload == null || request.Payload.Length == 0
                ? string.Empty
                : Encoding.UTF8.GetString(request.Payload);

            if (string.IsNullOrWhiteSpace(json))
            {
                reject = cfg?.handshakeMissingPayloadText ?? string.Empty;
            }
            else
            {
                hello = JsonUtility.FromJson<Hello>(json);
                if (hello == null)
                    reject = cfg?.handshakeParseFailedText ?? string.Empty;
                else if (hello.protocol != ProtocolVersion)
                    reject = FormatText(cfg?.handshakeProtocolMismatchFormat, ProtocolVersion, hello.protocol);
                else if (!string.Equals(hello.game, GameId, StringComparison.Ordinal))
                    reject = cfg?.handshakeWrongGameText ?? string.Empty;
                else if (!string.Equals(hello.version, Application.version ?? string.Empty, StringComparison.Ordinal)
                         || !string.Equals(hello.build, Application.buildGUID ?? string.Empty, StringComparison.Ordinal))
                    reject = FormatText(cfg?.handshakeBuildMismatchFormat, VersionLabel, hello.version + " (" + hello.build + ")");
                else if (!string.Equals(hello.hotUpdate ?? string.Empty, HotUpdateRuntime.ContentSignature,
                             StringComparison.Ordinal))
                    reject = FormatText(cfg?.handshakeHotUpdateMismatchFormat,
                        HotUpdateRuntime.ContentSignature, hello.hotUpdate);
            }
        }
        catch (Exception exception)
        {
            reject = FormatText(cfg?.handshakeParseFailedDetailFormat, exception.GetType().Name);
        }

        if (reject != null)
        {
            response.Reason = reject;
            Debug.LogWarning($"[NetworkHandshake] 拒绝 client={request.ClientNetworkId}：{reject}");
            return;
        }

        response.Approved = true;
        response.CreatePlayerObject = true;
    }
}
