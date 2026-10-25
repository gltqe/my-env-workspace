using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>
/// 本地导入时的版本识别策略。
/// 每种组件识别版本的方式不同：Nginx 读取 nginx -v 的输出，Java 读取 java -version 的输出。
/// 以后新增 MySQL / Redis 时，实现这个接口并注册到 LocalVersionDetectorRegistry 即可。
/// </summary>
public interface ILocalVersionDetector
{
    /// <summary>对应的组件 Id，例如 nginx、java。</summary>
    string ComponentId { get; }

    /// <summary>在指定目录中运行组件自带的命令，返回识别到的版本。</summary>
    Task<LocalVersionDetectionResult> DetectAsync(
        ComponentDefinition definition,
        string directory,
        CancellationToken cancellationToken);
}

/// <summary>版本识别结果。Version 为空表示没有识别出来，Detail 用于向用户说明原因。</summary>
public sealed record LocalVersionDetectionResult(string? Version, string Detail)
{
    public bool Success => !string.IsNullOrWhiteSpace(Version);
}

/// <summary>版本识别器注册表，按组件 Id 查找；新增组件时只需要在数组里加一项。</summary>
public static class LocalVersionDetectorRegistry
{
    private static readonly ILocalVersionDetector[] Detectors =
    [
        new NginxLocalVersionDetector(),
        new JavaLocalVersionDetector()
    ];

    public static ILocalVersionDetector? Find(string? componentId) =>
        string.IsNullOrWhiteSpace(componentId)
            ? null
            : Detectors.FirstOrDefault(item =>
                string.Equals(item.ComponentId, componentId, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// 运行可执行文件并解析版本号的通用实现。
/// 子类只需要提供命令参数和正则表达式，不用重复处理进程启动、超时和输出编码。
/// </summary>
internal abstract class ProcessOutputVersionDetector : ILocalVersionDetector
{
    public abstract string ComponentId { get; }

    protected abstract IReadOnlyList<string> Arguments { get; }

    protected abstract Regex VersionPattern { get; }

    public async Task<LocalVersionDetectionResult> DetectAsync(
        ComponentDefinition definition,
        string directory,
        CancellationToken cancellationToken)
    {
        var executableRelativePath = definition.ExecutableRelativePath;
        if (string.IsNullOrWhiteSpace(executableRelativePath))
        {
            return new LocalVersionDetectionResult(null, "该组件没有配置可执行文件路径。");
        }

        var executablePath = Path.Combine(directory, executableRelativePath);
        if (!File.Exists(executablePath))
        {
            return new LocalVersionDetectionResult(null, $"目录中找不到 {executableRelativePath}。");
        }

        try
        {
            var (output, timedOut) = await RunAsync(executablePath, directory, cancellationToken);
            var match = VersionPattern.Match(output);
            if (match.Success)
            {
                return new LocalVersionDetectionResult(
                    match.Groups["version"].Value.Trim(),
                    output.Trim());
            }

            var reason = timedOut
                ? "运行版本命令超时，没有读到版本号。"
                : $"没有从命令输出中识别到版本号：{output.Trim()}";
            return new LocalVersionDetectionResult(null, reason);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"识别 {definition.DisplayName} 版本失败：{executablePath}，{ex.Message}");
            return new LocalVersionDetectionResult(null, $"运行版本命令失败：{ex.Message}");
        }
    }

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
internal sealed class NginxLocalVersionDetector : ProcessOutputVersionDetector
{
    public override string ComponentId => ComponentCatalog.NginxId;

    protected override IReadOnlyList<string> Arguments => ["-v"];

    protected override Regex VersionPattern { get; } =
        new(@"nginx/(?<version>[0-9][0-9A-Za-z.\-]*)", RegexOptions.Compiled);
}

/// <summary>Java：java -version 会输出 openjdk version "21.0.2"。</summary>
internal sealed class JavaLocalVersionDetector : ProcessOutputVersionDetector
{
    public override string ComponentId => ComponentCatalog.JavaId;

    protected override IReadOnlyList<string> Arguments => ["-version"];

    protected override Regex VersionPattern { get; } =
        new(@"version\s+""(?<version>[^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);
}
