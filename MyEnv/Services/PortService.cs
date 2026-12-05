using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>端口检测：判断空闲、寻找可用端口、查出占用端口的进程。</summary>
public sealed class PortService
{
    public bool IsPortAvailable(int port)
    {
        if (port is < 1 or > 65535)
        {
            return false;
        }

        // Windows 允许通配地址（0.0.0.0）与已监听的 127.0.0.1 同时绑定，
        // 单靠 Bind 会漏判，所以先查系统监听表，任何地址上的监听都算占用。
        try
        {
            if (IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpListeners()
                .Any(endpoint => endpoint.Port == port))
            {
                return false;
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"查询系统监听端口失败：{ex.Message}");
        }

        // 再分别尝试 IPv4 和 IPv6 绑定，覆盖监听表更新前的竞态。
        if (!CanBind(AddressFamily.InterNetwork, IPAddress.Any, port))
        {
            return false;
        }

        if (Socket.OSSupportsIPv6 && !CanBind(AddressFamily.InterNetworkV6, IPAddress.IPv6Any, port))
        {
            return false;
        }

        return true;
    }

    public Task<int?> FindFreePortAsync(
        int startPort,
        CancellationToken cancellationToken = default) =>
        FindFreePortAsync(startPort, [], cancellationToken);

    /// <summary>
    /// 从起始端口向后寻找一个既没有被系统占用、也没有被已安装服务占用的端口。
    /// 已安装但未启动的服务不会占用系统端口，所以必须额外排除它们的端口号。
    /// 每次探测都要查询系统监听表并尝试绑定套接字，耗时可达数十毫秒，
    /// 放到线程池执行，避免连续探测时卡住界面。
    /// </summary>
    public Task<int?> FindFreePortAsync(
        int startPort,
        IReadOnlyCollection<int> excludedPorts,
        CancellationToken cancellationToken = default) =>
        Task.Run<int?>(() =>
        {
            var port = Math.Clamp(startPort, 1, 65535);

            for (var attempt = 0; attempt < AppConstants.PortCheckAttempts && port <= 65535; attempt++, port++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!excludedPorts.Contains(port) && IsPortAvailable(port))
                {
                    return port;
                }
            }

            return null;
        }, cancellationToken);

    public async Task<IReadOnlyList<PortOwnerInfo>> GetPortOwnersAsync(int port)
    {
        var owners = new Dictionary<int, PortOwnerInfo>();
        string output;

        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "netstat.exe",
                    Arguments = "-ano",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };

            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync();

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // 忽略强制结束失败，下面直接返回已收集到的结果。
                }
            }

            output = await outputTask;
        }
        catch (Exception ex)
        {
            Core.AppLog.Warn($"查询端口占用失败：{ex.Message}");
            return [];
        }

        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 5)
            {
                continue;
            }

            // 只关注监听状态，TIME_WAIT 等状态不属于占用者。
            if (!string.Equals(parts[3], "LISTENING", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!EndpointUsesPort(parts[1], port) || !int.TryParse(parts[^1], out var processId))
            {
                continue;
            }

            owners[processId] = CreateOwnerInfo(processId);
        }

        return owners.Values.ToList();
    }

    public static string DescribeOwners(IReadOnlyList<PortOwnerInfo> owners)
    {
        if (owners.Count == 0)
        {
            return "未能识别占用进程，可能由系统或其他权限更高的程序占用。";
        }

        return string.Join(
            Environment.NewLine,
            owners.Select(owner =>
            {
                var path = string.IsNullOrWhiteSpace(owner.ExecutablePath)
                    ? string.Empty
                    : $"（{owner.ExecutablePath}）";
                return $"{owner.ProcessName}，PID {owner.ProcessId}{path}";
            }));
    }

    private static bool CanBind(AddressFamily family, IPAddress address, int port)
    {
        try
        {
            using var socket = new Socket(family, SocketType.Stream, ProtocolType.Tcp);
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, false);
            socket.Bind(new IPEndPoint(address, port));
            socket.Listen(backlog: 1);
            return true;
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            return false;
        }
        catch (SocketException ex) when (
            ex.SocketErrorCode is SocketError.AddressFamilyNotSupported or SocketError.ProtocolNotSupported)
        {
            // 系统未启用 IPv6 时，不把它当作端口被占用。
            return true;
        }
        catch (Exception ex)
        {
            Core.AppLog.Warn($"检测端口 {port} 失败：{ex.Message}");
            return false;
        }
    }

    private static bool EndpointUsesPort(string endpoint, int port)
    {
        var separatorIndex = endpoint.LastIndexOf(':');
        return separatorIndex >= 0 &&
               int.TryParse(endpoint[(separatorIndex + 1)..], out var parsedPort) &&
               parsedPort == port;
    }

    private static PortOwnerInfo CreateOwnerInfo(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            string? executablePath = null;
            try
            {
                executablePath = process.MainModule?.FileName;
            }
            catch
            {
                // 部分系统进程没有权限读取路径，只显示名称即可。
            }

            return new PortOwnerInfo(processId, process.ProcessName, executablePath);
        }
        catch
        {
            return new PortOwnerInfo(processId, "未知进程", null);
        }
    }
}
