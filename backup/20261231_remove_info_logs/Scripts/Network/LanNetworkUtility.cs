using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

/// <summary>
/// 局域网联机用的本机网络信息工具：只做地址查询、格式化与输入整理，不保存任何状态。
/// 房间广播、房间查询和加入面板都从这里拿本机 IPv4 与广播地址，避免各自写一套。
/// </summary>
public static class LanNetworkUtility
{
    /// <summary>
    /// 枚举本机正在使用、非回环、非自动分配(169.254.x.x)的 IPv4 地址。
    /// 以太网/无线网卡排在前面，虚拟网卡排在后面；没有可用网卡时返回空列表。
    /// </summary>
    public static List<string> GetLocalIPv4Addresses()
    {
        var preferred = new List<string>();
        var fallback = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        try
        {
            NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
            for (int i = 0; i < interfaces.Length; i++)
            {
                NetworkInterface ni = interfaces[i];
                if (ni == null || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                if (ni.OperationalStatus != OperationalStatus.Up) continue;

                IPInterfaceProperties properties = ni.GetIPProperties();
                if (properties == null) continue;

                foreach (UnicastIPAddressInformation unicast in properties.UnicastAddresses)
                {
                    if (unicast == null || unicast.Address == null) continue;
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (IPAddress.IsLoopback(unicast.Address)) continue;

                    string text = unicast.Address.ToString();
                    if (text.StartsWith("169.254.", StringComparison.Ordinal)) continue;
                    if (!seen.Add(text)) continue;

                    bool physical = ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                                    ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                    if (physical) preferred.Add(text);
                    else fallback.Add(text);
                }
            }
        }
        catch (Exception)
        {
            // 某些平台读取网卡信息可能抛异常；返回空列表，由调用方回退到 127.0.0.1。
        }

        preferred.AddRange(fallback);
        return preferred;
    }

    /// <summary>给界面显示用的本机局域网 IP：优先第一块可用网卡，没有时返回 127.0.0.1。</summary>
    public static string GetPreferredLocalIPv4()
    {
        List<string> addresses = GetLocalIPv4Addresses();
        return addresses.Count > 0 ? addresses[0] : "127.0.0.1";
    }

    /// <summary>给界面显示用的多网卡地址文本；超过 2 个时只保留前 2 个，避免撑爆提示区。</summary>
    public static string FormatLocalIPv4List()
    {
        List<string> addresses = GetLocalIPv4Addresses();
        if (addresses.Count == 0) return "127.0.0.1";

        int count = Math.Min(addresses.Count, 2);
        return string.Join(" 或 ", addresses.GetRange(0, count));
    }

    /// <summary>
    /// 各网卡对应的定向广播地址（例如 192.168.1.255）。
    /// 只发 255.255.255.255 时，多网卡/虚拟网卡机器可能从错误网卡发出去；补上定向广播更稳。
    /// </summary>
    public static List<IPAddress> GetSubnetBroadcastAddresses()
    {
        var result = new List<IPAddress>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        try
        {
            NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
            for (int i = 0; i < interfaces.Length; i++)
            {
                NetworkInterface ni = interfaces[i];
                if (ni == null || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                if (ni.OperationalStatus != OperationalStatus.Up) continue;

                IPInterfaceProperties properties = ni.GetIPProperties();
                if (properties == null) continue;

                foreach (UnicastIPAddressInformation unicast in properties.UnicastAddresses)
                {
                    if (unicast == null || unicast.Address == null) continue;
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (IPAddress.IsLoopback(unicast.Address)) continue;

                    var mask = unicast.IPv4Mask;
                    if (mask == null) continue;

                    byte[] addressBytes = unicast.Address.GetAddressBytes();
                    byte[] maskBytes = mask.GetAddressBytes();
                    if (addressBytes.Length != 4 || maskBytes.Length != 4) continue;

                    byte[] broadcastBytes = new byte[4];
                    bool usable = false;
                    for (int b = 0; b < 4; b++)
                    {
                        broadcastBytes[b] = (byte)(addressBytes[b] | (byte)~maskBytes[b]);
                        if (maskBytes[b] != 255) usable = true;
                    }
                    if (!usable) continue;

                    var broadcast = new IPAddress(broadcastBytes);
                    if (seen.Add(broadcast.ToString())) result.Add(broadcast);
                }
            }
        }
        catch (Exception)
        {
            // 枚举失败时调用方仍有 255.255.255.255 兜底。
        }

        return result;
    }

    /// <summary>
    /// 把玩家在输入框里填的地址整理成 IPv4 文本：
    /// 去掉首尾空格、协议前缀、路径，以及可选的 ":端口" 后缀；只接受点分 IPv4。
    /// </summary>
    public static bool TryNormalizeIPv4(string input, out string normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(input)) return false;

        string text = input.Trim();
        if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            text = text.Substring(7);
        else if (text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            text = text.Substring(8);

        int slash = text.IndexOf('/');
        if (slash >= 0) text = text.Substring(0, slash);

        // 允许房主复制成 "192.168.1.20:7777" 粘贴进来，去掉端口只保留 IP。
        int colon = text.IndexOf(':');
        if (colon > 0)
        {
            string portPart = text.Substring(colon + 1);
            int parsedPort;
            if (int.TryParse(portPart, out parsedPort))
                text = text.Substring(0, colon);
        }

        text = text.Trim();
        IPAddress address;
        if (!IPAddress.TryParse(text, out address)) return false;
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;

        normalized = address.ToString();
        return true;
    }
}
