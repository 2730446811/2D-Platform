using System;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// 轻量网络可达性预检：对配置的服务器做一次 TCP 连接并立即关闭。
/// 它只回答“当前网络能不能到达一个外部服务器”，不代表房间服务已经接入。
/// 后面接入正式的房间服务时，可以把这里的目标换成服务的健康检查地址。
/// </summary>
public static class NetworkReachabilityProbe
{
    public readonly struct Result
    {
        public readonly bool Connected;
        public readonly string Detail;

        public Result(bool connected, string detail)
        {
            Connected = connected;
            Detail = detail;
        }
    }

    public static async Task<Result> CheckAsync(
        string host,
        int port,
        int timeoutMilliseconds,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(host))
            return new Result(false, "探测地址为空。");
        if (port < 1 || port > 65535)
            return new Result(false, "探测端口无效。");
        if (timeoutMilliseconds < 100)
            timeoutMilliseconds = 100;

        try
        {
            using (var client = new TcpClient())
            {
                Task connectTask = client.ConnectAsync(host, port);
                Task timeoutTask = Task.Delay(timeoutMilliseconds, cancellationToken);
                Task completed = await Task.WhenAny(connectTask, timeoutTask);

                if (completed != connectTask)
                {
                    // 避免 TCP 连接在超时后被释放时留下未观察的异常。
                    _ = connectTask.ContinueWith(
                        t => { _ = t.Exception; },
                        TaskContinuationOptions.OnlyOnFaulted);

                    cancellationToken.ThrowIfCancellationRequested();
                    return new Result(false, $"连接超时（{timeoutMilliseconds} ms）。");
                }

                await connectTask;
                return new Result(true, "网络连接正常。");
            }
        }
        catch (OperationCanceledException)
        {
            return new Result(false, "已取消。");
        }
        catch (Exception ex) when (ex is SocketException ||
                                   ex is ArgumentException ||
                                   ex is InvalidOperationException)
        {
            return new Result(false, $"连接失败：{ex.Message}");
        }
    }
}
