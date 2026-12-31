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
        response.Approved = false;
        response.CreatePlayerObject = false;

        if (manager == null)
        {
            response.Reason = "服务器尚未就绪。";
            return;
        }

        // Host 自己不会走 PendingClients，而是 HostServerInitialize 直接回调这里。
        if (request.ClientNetworkId == NetworkManager.ServerClientId)
        {
            response.Approved = true;
            response.CreatePlayerObject = true;
            Debug.Log($"[NetworkHandshake] 本机 Host 已通过；version={VersionLabel}");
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
            response.Reason = $"房间已满（最多 {LobbyNetworkCommands.MaxPlayers} 人）。";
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
                reject = "缺少联机握手数据。";
            }
            else
            {
                hello = JsonUtility.FromJson<Hello>(json);
                if (hello == null)
                    reject = "握手数据无法解析。";
                else if (hello.protocol != ProtocolVersion)
                    reject = $"协议版本不一致（服务器 {ProtocolVersion}，客户端 {hello.protocol}）。";
                else if (!string.Equals(hello.game, GameId, StringComparison.Ordinal))
                    reject = "不是同一个游戏的客户端。";
                else if (!string.Equals(hello.version, Application.version ?? string.Empty, StringComparison.Ordinal)
                         || !string.Equals(hello.build, Application.buildGUID ?? string.Empty, StringComparison.Ordinal))
                    reject = $"构建版本不一致（服务器 {VersionLabel}，客户端 {hello.version} ({hello.build})）。";
                else if (!string.Equals(hello.hotUpdate ?? string.Empty, HotUpdateRuntime.ContentSignature,
                             StringComparison.Ordinal))
                    reject = $"热更新配置版本不一致（服务器 {HotUpdateRuntime.ContentSignature}，客户端 {hello.hotUpdate}），请同步 HotUpdate 内容后重试。";
            }
        }
        catch (Exception exception)
        {
            reject = "握手数据无法解析：" + exception.GetType().Name;
        }

        if (reject != null)
        {
            response.Reason = reject;
            Debug.LogWarning($"[NetworkHandshake] 拒绝 client={request.ClientNetworkId}：{reject}");
            return;
        }

        response.Approved = true;
        response.CreatePlayerObject = true;
        Debug.Log($"[NetworkHandshake] 接受 client={request.ClientNetworkId} {VersionLabel}；当前 {manager.ConnectedClientsIds.Count}/{LobbyNetworkCommands.MaxPlayers}");
    }
}
