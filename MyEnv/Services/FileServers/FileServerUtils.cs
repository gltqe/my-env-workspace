using System.Net;
using System.Net.Sockets;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services.FileServers;

/// <summary>
/// 文件服务器（FTP / WebDAV）公共工具：
/// 用户名校验、用户根目录规范化、服务器根目录规范化与端口占用检测。
/// 这些规则同时被服务端启动逻辑和配置界面使用，集中放在这里避免两处不一致。
/// </summary>
public static class FileServerUtils
{
    /// <summary>是否为受保护的内置管理员账号（默认 admin，禁止删除）。</summary>
    public static bool IsProtectedAdmin(string? username) =>
        !string.IsNullOrWhiteSpace(username) &&
        username.Trim().Equals(FileServerDefaults.DefaultUsername, StringComparison.OrdinalIgnoreCase);

    /// <summary>校验用户名：非空且不含空白 / 路径非法字符。</summary>
    public static bool IsValidUsername(string? username, out string error)
    {
        error = string.Empty;
        var text = username?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            error = "用户名不能为空。";
            return false;
        }

        var invalid = Path.GetInvalidFileNameChars();
        if (text.Any(char.IsWhiteSpace) || text.IndexOfAny(invalid) >= 0)
        {
            error = "用户名不能包含空白字符或路径非法字符。";
            return false;
        }

        return true;
    }

    /// <summary>
    /// 规范化用户根目录（相对服务器根目录）：
    /// 空 / "/" / "\" 均视为根目录 "/"；统一为正斜杠前缀形式（如 "/public"）；
    /// 不允许 "."、".."、非法文件名字符。
    /// </summary>
    public static bool TryNormalizeUserRootDirectory(string? raw, out string normalized)
    {
        normalized = FileServerDefaults.DefaultUserRootDirectory;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        var text = raw.Trim().Replace('\\', '/');
        if (text is "/" or "")
        {
            return true;
        }

        var invalidChars = Path.GetInvalidFileNameChars();
        var segments = new List<string>();
        foreach (var segment in text.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment is "." or "..")
            {
                return false;
            }

            if (segment.IndexOfAny(invalidChars) >= 0)
            {
                return false;
            }

            if (segment.EndsWith('.') || segment.EndsWith(' '))
            {
                return false;
            }

            segments.Add(segment);
        }

        normalized = segments.Count == 0 ? "/" : "/" + string.Join("/", segments);
        return true;
    }

    /// <summary>
    /// 把用户根目录解析为实际绝对路径，并保证结果位于服务器根目录内。
    /// 传入的 relativeRoot 应为 TryNormalizeUserRootDirectory 的返回值。
    /// </summary>
    public static string ResolveUserRootDirectory(string serverRoot, string? relativeRoot)
    {
        var baseFull = Path.GetFullPath(serverRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!TryNormalizeUserRootDirectory(relativeRoot, out var normalized) || normalized == "/")
        {
            return baseFull;
        }

        var combined = Path.GetFullPath(Path.Combine(
            baseFull,
            normalized.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
        if (!combined.Equals(baseFull, StringComparison.OrdinalIgnoreCase) &&
            !combined.StartsWith(baseFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("用户根目录不允许超出服务器根目录。");
        }

        return combined;
    }

    /// <summary>校验新根目录路径并返回规范化绝对路径；目录不存在时自动创建。</summary>
    public static bool TryNormalizeRootDirectory(string? raw, out string normalized, out string error)
    {
        normalized = string.Empty;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "根目录路径不能为空。";
            return false;
        }

        try
        {
            var text = raw.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(text))
            {
                error = "根目录必须是绝对路径。";
                return false;
            }

            normalized = Path.GetFullPath(text)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            Directory.CreateDirectory(normalized);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>端口是否在合法范围内。</summary>
    public static bool IsValidPort(int port) =>
        port >= FileServerDefaults.MinPort && port <= FileServerDefaults.MaxPort;

    /// <summary>校验 FTP 监听地址：必须是合法的 IP 地址。</summary>
    public static bool IsValidIpBindAddress(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) && IPAddress.TryParse(raw.Trim(), out _);

    /// <summary>校验 WebDAV 监听地址：允许 localhost 或 IPv4 地址。</summary>
    public static bool IsValidWebDavBindAddress(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var text = raw.Trim();
        if (text.Equals(FileServerDefaults.BindLocalhostName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IPAddress.TryParse(text, out var address) &&
               address.AddressFamily == AddressFamily.InterNetwork;
    }

    /// <summary>检测本机端口是否已被占用（尝试连接 127.0.0.1）。</summary>
    public static bool IsPortOpen(int port)
    {
        try
        {
            using var client = new TcpClient();
            var task = client.ConnectAsync("127.0.0.1", port);
            if (!task.Wait(300))
            {
                return false;
            }

            return client.Connected;
        }
        catch
        {
            return false;
        }
    }
}
