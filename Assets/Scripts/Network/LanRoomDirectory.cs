using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// 房间列表中的一条房间信息。字段保持简单，便于跟 JsonUtility 配合。
/// 目前由局域网房间广播使用；以后接入在线房间服务时，仍可先把服务结果填成这个模型。
/// </summary>
[Serializable]
public sealed class LanRoomInfo
{
    public string roomId;
    public string roomName;
    public string hostName;
    public string missionName;
    public int playerCount = 1;
    public int maxPlayers = 4;
    public int gamePort = 7777;

    // 由收到回复的一方填写，不属于广播里的内容。
    [NonSerialized] public string address;
}

public readonly struct LanRoomQueryResult
{
    public readonly bool Succeeded;
    public readonly IReadOnlyList<LanRoomInfo> Rooms;
    public readonly string Error;

    private LanRoomQueryResult(bool succeeded, IReadOnlyList<LanRoomInfo> rooms, string error)
    {
        Succeeded = succeeded;
        Rooms = rooms;
        Error = error;
    }

    public static LanRoomQueryResult Success(IReadOnlyList<LanRoomInfo> rooms)
    {
        return new LanRoomQueryResult(true, rooms, null);
    }

    public static LanRoomQueryResult Failure(string error)
    {
        return new LanRoomQueryResult(false, Array.Empty<LanRoomInfo>(), error ?? LanRoomDirectory.UnknownErrorText);
    }
}

/// <summary>
/// 局域网房间发现（查询端）。
/// 发一次 UDP 查询，等房间广播组件回复；同一个房间只保留一条。
/// 这一步只负责“列表”，不负责加入房间和玩家同步。
/// </summary>
public static class LanRoomDirectory
{
    public const int DefaultDiscoveryPort = 47777;
    public const string QueryText = "DSH_ROOM_QUERY_V1";
    public const string AnnouncementPrefix = "DSH_ROOM_V1|";
    private const string DefaultTextConfigResourcePath = "Config/GameTextConfig";

    private static GameTextConfig TextConfig
    {
        get
        {
            GameTextConfig config = Resources.Load<GameTextConfig>(DefaultTextConfigResourcePath);
            return HotUpdateRuntime.ResolveTextConfig(config);
        }
    }

    internal static string UnknownErrorText => TextConfig?.lanErrorUnknown ?? string.Empty;

    public static async Task<LanRoomQueryResult> QueryAsync(
        int discoveryPort = DefaultDiscoveryPort,
        int timeoutMilliseconds = 1200,
        CancellationToken cancellationToken = default)
    {
        if (discoveryPort < 1 || discoveryPort > 65535)
            return LanRoomQueryResult.Failure(TextConfig?.lanErrorInvalidDiscoveryPort);
        if (timeoutMilliseconds < 100)
            timeoutMilliseconds = 100;

        var found = new Dictionary<string, LanRoomInfo>(StringComparer.Ordinal);
        UdpClient udp = null;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            udp = new UdpClient(0);
            udp.EnableBroadcast = true;

            byte[] request = Encoding.UTF8.GetBytes(QueryText);
            int sent = 0;
            string firstSendError = null;
            var targets = new List<IPEndPoint>
            {
                new IPEndPoint(IPAddress.Loopback, discoveryPort),
                new IPEndPoint(IPAddress.Broadcast, discoveryPort)
            };
            // 多网卡电脑只发 255.255.255.255 时可能走错网卡，补上每块网卡的定向广播地址。
            foreach (IPAddress subnetBroadcast in LanNetworkUtility.GetSubnetBroadcastAddresses())
            {
                if (subnetBroadcast == null || IPAddress.Broadcast.Equals(subnetBroadcast)) continue;
                var endpoint = new IPEndPoint(subnetBroadcast, discoveryPort);
                if (!targets.Contains(endpoint)) targets.Add(endpoint);
            }

            foreach (IPEndPoint target in targets)
            {
                try
                {
                    udp.Send(request, request.Length, target);
                    sent++;
                }
                catch (SocketException ex)
                {
                    if (firstSendError == null) firstSendError = ex.Message;
                }
            }

            if (sent == 0)
                return LanRoomQueryResult.Failure(firstSendError ?? TextConfig?.lanErrorSendQueryFailed);

            DateTime deadlineUtc = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int remaining = (int)(deadlineUtc - DateTime.UtcNow).TotalMilliseconds;
                if (remaining <= 0) break;

                Task<UdpReceiveResult> receiveTask = udp.ReceiveAsync();
                Task completed = await Task.WhenAny(receiveTask, Task.Delay(remaining, cancellationToken));
                if (completed != receiveTask)
                {
                    // 超时或用户切走：这个 receiveTask 不再有人等，预先观察它的异常。
                    _ = receiveTask.ContinueWith(
                        t => { _ = t.Exception; },
                        TaskContinuationOptions.OnlyOnFaulted);

                    cancellationToken.ThrowIfCancellationRequested();
                    break;
                }

                UdpReceiveResult packet;
                try
                {
                    packet = await receiveTask;
                }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionReset)
                {
                    // Windows delivers ICMP "port unreachable" as WSAECONNRESET on UDP.
                    // Sending to 127.0.0.1 with no room listening is a normal empty result,
                    // not a failed query.
                    continue;
                }

                string message = Encoding.UTF8.GetString(packet.Buffer);
                if (!TryParseAnnouncement(message, out LanRoomInfo info)) continue;

                info.address = packet.RemoteEndPoint.Address.ToString();
                found[info.roomId] = info;
            }

            var rooms = new List<LanRoomInfo>(found.Values);
            rooms.Sort((a, b) => string.CompareOrdinal(a.roomName, b.roomName));
            return LanRoomQueryResult.Success(rooms);
        }
        catch (OperationCanceledException)
        {
            return LanRoomQueryResult.Failure(TextConfig?.lanErrorCancelled);
        }
        catch (Exception ex)
        {
            return LanRoomQueryResult.Failure(ex.Message);
        }
        finally
        {
            if (udp != null) udp.Close();
        }
    }

    public static string BuildAnnouncement(LanRoomInfo info)
    {
        return AnnouncementPrefix + JsonUtility.ToJson(info);
    }

    public static bool TryParseAnnouncement(string message, out LanRoomInfo info)
    {
        info = null;
        if (string.IsNullOrEmpty(message) ||
            !message.StartsWith(AnnouncementPrefix, StringComparison.Ordinal))
            return false;

        string json = message.Substring(AnnouncementPrefix.Length);
        try
        {
            LanRoomInfo parsed = JsonUtility.FromJson<LanRoomInfo>(json);
            if (parsed == null || string.IsNullOrWhiteSpace(parsed.roomId))
                return false;

            parsed.roomId = parsed.roomId.Trim();
            GameTextConfig cfg = TextConfig;
            parsed.roomName = string.IsNullOrWhiteSpace(parsed.roomName)
                ? (cfg?.lanDefaultRoomName ?? string.Empty)
                : parsed.roomName.Trim();
            parsed.hostName = string.IsNullOrWhiteSpace(parsed.hostName)
                ? (cfg?.lanDefaultHostName ?? string.Empty)
                : parsed.hostName.Trim();
            parsed.missionName = string.IsNullOrWhiteSpace(parsed.missionName)
                ? (cfg?.lanDefaultMissionName ?? string.Empty)
                : parsed.missionName.Trim();

            if (parsed.maxPlayers < 1) parsed.maxPlayers = 4;
            if (parsed.playerCount < 0) parsed.playerCount = 0;
            if (parsed.playerCount > parsed.maxPlayers) parsed.playerCount = parsed.maxPlayers;
            if (parsed.gamePort < 1 || parsed.gamePort > 65535) parsed.gamePort = 7777;

            info = parsed;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
