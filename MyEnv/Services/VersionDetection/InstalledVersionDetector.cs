using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>
/// 安装完成后核对目标目录实际版本的检测策略。
/// 每种组件识别版本的方式不同：Nginx / Java 执行版本命令并解析输出，MySQL 读取可执行文件的版本资源。
/// 新增组件时实现这个接口并注册到 InstalledVersionDetectorRegistry 即可。
/// </summary>
public interface IInstalledVersionDetector
{
    /// <summary>对应的组件 Id，例如 nginx、mysql、java-openjdk。</summary>
    string ComponentId { get; }

    /// <summary>在指定目录中识别版本；具体方式由实现决定。</summary>
    Task<InstalledVersionDetectionResult> DetectAsync(
        ComponentDefinition definition,
        string directory,
        CancellationToken cancellationToken);
}

/// <summary>版本识别结果。Version 为空表示没有识别出来，Detail 用于向用户说明原因。</summary>
public sealed record InstalledVersionDetectionResult(string? Version, string Detail)
{
    public bool Success => !string.IsNullOrWhiteSpace(Version);
}

/// <summary>版本识别器注册表，按组件 Id 查找；新增组件时只需要在数组里加一项。</summary>
public static class InstalledVersionDetectorRegistry
{
    private static readonly IInstalledVersionDetector[] Detectors =
    [
        new NginxVersionDetector(),
        new MySqlVersionDetector(),
        new PostgreSqlVersionDetector(),
        new RedisVersionDetector(),
        new JavaVersionDetector(ComponentCatalog.JavaOpenJdkId),
        new JavaVersionDetector(ComponentCatalog.JavaOracleId),
        new JavaVersionDetector(ComponentCatalog.JavaZuluId),
        new JavaScriptVersionDetector()
    ];

    public static IInstalledVersionDetector? Find(string? componentId) =>
        string.IsNullOrWhiteSpace(componentId)
            ? null
            : Detectors.FirstOrDefault(item =>
                string.Equals(item.ComponentId, componentId, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// 运行可执行文件并解析版本号的通用实现。
/// 子类只需要提供命令参数和正则表达式，不用重复处理进程启动、超时和输出编码。
/// </summary>
internal abstract class ProcessOutputVersionDetector : IInstalledVersionDetector
{
    public abstract string ComponentId { get; }

    protected abstract IReadOnlyList<string> Arguments { get; }

    protected abstract Regex VersionPattern { get; }

    public async Task<InstalledVersionDetectionResult> DetectAsync(
        ComponentDefinition definition,
        string directory,
        CancellationToken cancellationToken)
    {
        var executableRelativePath = definition.ExecutableRelativePath;
        if (string.IsNullOrWhiteSpace(executableRelativePath))
        {
            return new InstalledVersionDetectionResult(null, "该组件没有配置可执行文件路径。");
        }

        var executablePath = Path.Combine(directory, executableRelativePath);
        if (!File.Exists(executablePath))
        {
            return new InstalledVersionDetectionResult(null, $"目录中找不到 {executableRelativePath}。");
        }

        try
        {
            var (output, timedOut) = await RunAsync(executablePath, directory, cancellationToken);
            var match = VersionPattern.Match(output);
            if (match.Success)
            {
                return new InstalledVersionDetectionResult(
                    NormalizeVersion(match.Groups["version"].Value.Trim()),
                    output.Trim());
            }

            var reason = timedOut
                ? "运行版本命令超时，没有读到版本号。"
                : $"没有从命令输出中识别到版本号：{output.Trim()}";
            return new InstalledVersionDetectionResult(null, reason);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"识别 {definition.DisplayName} 版本失败：{executablePath}，{ex.Message}");
            return new InstalledVersionDetectionResult(null, $"运行版本命令失败：{ex.Message}");
        }
    }

    /// <summary>子类可以统一转换命令输出中的版本写法，例如把 JDK 8 的 1.8.0_xxx 转成 8.0.xxx。</summary>
    protected virtual string NormalizeVersion(string rawVersion) => rawVersion;

    private async Task<(string Output, bool TimedOut)> RunAsync(
        string executablePath,
        string workingDirectory,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            // nginx -v 和 java -version 的输出通常是 UTF-8；即使不是英文，也不影响解析版本号。
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var argument in Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        process.Start();

        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(AppConstants.VersionDetectionTimeoutMilliseconds);

        var timedOut = false;
        try
        {
            // 版本命令必须尽快结束；超时后终止进程，避免页面一直等待。
            await process.WaitForExitAsync(timeoutSource.Token);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            timedOut = true;
        }

        var output = string.Join(
            Environment.NewLine,
            new[] { await standardOutput, await standardError }
                .Where(text => !string.IsNullOrWhiteSpace(text)));
        return (output, timedOut);
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"结束版本检测进程失败：{ex.Message}");
        }
    }
}

/// <summary>Nginx：nginx -v 会把版本输出写到标准错误，例如 “nginx version: nginx/1.30.6”。</summary>
internal sealed class NginxVersionDetector : ProcessOutputVersionDetector
{
    public override string ComponentId => ComponentCatalog.NginxId;

    protected override IReadOnlyList<string> Arguments => ["-v"];

    protected override Regex VersionPattern { get; } =
        new(@"nginx/(?<version>[0-9][0-9A-Za-z.\-]*)", RegexOptions.Compiled);
}

/// <summary>
/// MySQL：直接读取 mysqld.exe 的版本资源（例如 8.4.13.0），不运行程序。
/// 不能像 Nginx 那样执行 mysqld --version：安装路径包含中文时，MySQL 在 Windows 上
/// 会丢失命令行参数，可能按默认配置尝试启动服务器，而不是输出后立即退出。
/// </summary>
internal sealed class MySqlVersionDetector : IInstalledVersionDetector
{
    public string ComponentId => ComponentCatalog.MysqlId;

    public Task<InstalledVersionDetectionResult> DetectAsync(
        ComponentDefinition definition,
        string directory,
        CancellationToken cancellationToken)
    {
        var executableRelativePath = definition.ExecutableRelativePath;
        if (string.IsNullOrWhiteSpace(executableRelativePath))
        {
            return Task.FromResult(new InstalledVersionDetectionResult(null, "该组件没有配置可执行文件路径。"));
        }

        var executablePath = Path.Combine(directory, executableRelativePath);
        if (!File.Exists(executablePath))
        {
            return Task.FromResult(
                new InstalledVersionDetectionResult(null, $"目录中找不到 {executableRelativePath}。"));
        }

        try
        {
            var info = FileVersionInfo.GetVersionInfo(executablePath);
            var normalized = VersionText.Normalize(info.FileVersion ?? info.ProductVersion);
            if (normalized is null)
            {
                return Task.FromResult(new InstalledVersionDetectionResult(
                    null,
                    "mysqld.exe 中没有版本资源，无法在不运行程序的情况下识别版本。"));
            }

            var displayVersion = FormatFileVersion(normalized);
            return Task.FromResult(new InstalledVersionDetectionResult(
                displayVersion,
                $"mysqld.exe 文件版本：{displayVersion}"));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"读取 MySQL 文件版本失败：{executablePath}，{ex.Message}");
            return Task.FromResult(
                new InstalledVersionDetectionResult(null, $"读取文件版本失败：{ex.Message}"));
        }
    }

    /// <summary>文件版本通常是四段（8.4.13.0），去掉末尾的 0 便于和安装记录对照。</summary>
    private static string FormatFileVersion(string normalized) =>
        Version.TryParse(normalized, out var version) && version.Revision == 0 && version.Build >= 0
            ? $"{version.Major}.{version.Minor}.{version.Build}"
            : normalized;
}

/// <summary>
/// PostgreSQL：postgres --version 输出例如 “postgres (PostgreSQL) 18.7”。
/// 这里只查询版本，不读取或启动 data 目录，因此不会碰用户的数据库。
/// </summary>
internal sealed class PostgreSqlVersionDetector : ProcessOutputVersionDetector
{
    public override string ComponentId => ComponentCatalog.PostgreSqlId;

    protected override IReadOnlyList<string> Arguments => ["--version"];

    protected override Regex VersionPattern { get; } =
        new(
            @"PostgreSQL\)\s*(?<version>\d+(?:\.\d+)+)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
}

/// <summary>
/// Redis：redis-server --version 输出例如 “Redis server v=7.4.11 sha=...”。
/// 这里不启动服务器，只会打印版本后退出。
/// </summary>
internal sealed class RedisVersionDetector : ProcessOutputVersionDetector
{
    public override string ComponentId => ComponentCatalog.RedisId;

    protected override IReadOnlyList<string> Arguments => ["--version"];

    protected override Regex VersionPattern { get; } =
        new(
            @"Redis server\s+v=(?<version>\d+(?:\.\d+)+)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
}

/// <summary>
/// Java：java -version 会输出 openjdk version "21.0.2"。
/// 三个 JDK 来源共用这一套解析逻辑，只是注册的组件 Id 不同。
/// JDK 8 输出 "1.8.0_441" 时统一转换为 "8.0.441"，与清单中的常见写法对应。
/// </summary>
internal sealed class JavaVersionDetector : ProcessOutputVersionDetector
{
    public JavaVersionDetector(string componentId)
    {
        ComponentId = componentId;
    }

    public override string ComponentId { get; }

    protected override IReadOnlyList<string> Arguments => ["-version"];

    protected override Regex VersionPattern { get; } =
        new(@"version\s+""(?<version>[^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    protected override string NormalizeVersion(string rawVersion)
    {
        var match = Regex.Match(rawVersion, @"^1\.8\.0(?:_(?<update>\d+))?$");
        if (!match.Success)
        {
            return rawVersion;
        }

        return match.Groups["update"].Success
            ? $"8.0.{match.Groups["update"].Value}"
            : "8.0.0";
    }
}

/// <summary>Node.js：node --version 输出例如 “v26.13.1”。</summary>
internal sealed class JavaScriptVersionDetector : ProcessOutputVersionDetector
{
    public override string ComponentId => ComponentCatalog.JavaScriptId;

    protected override IReadOnlyList<string> Arguments => ["--version"];

    protected override Regex VersionPattern { get; } =
        new(@"v(?<version>\d+(?:\.\d+){1,3})", RegexOptions.Compiled);
}
