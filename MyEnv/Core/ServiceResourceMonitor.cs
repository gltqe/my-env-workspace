using System.Diagnostics;
using MyEnv.Models;

namespace MyEnv.Core;

/// <summary>一个已安装服务实例某一时刻的资源占用。</summary>
public sealed class ServiceResourceUsage
{
    public static ServiceResourceUsage Zero { get; } = new();

    /// <summary>CPU 占用百分比（占整机处理器总容量的百分比，0~100）。</summary>
    public double CpuPercent { get; init; }

    /// <summary>内存占用（工作集合计，字节）。</summary>
    public long MemoryBytes { get; init; }
}

/// <summary>
/// 已安装服务进程的资源占用采样器。
/// CPU 占用需要两次采样的差值，因此必须在同一个实例上按固定间隔连续调用 <see cref="Sample"/>。
/// 一个服务可能有多个同名进程（例如 Nginx 的 master / worker、PostgreSQL 的子进程），
/// 这里按“进程名 + 安装目录”归属到对应服务并求和。
/// </summary>
public sealed class ServiceResourceMonitor
{
    private sealed record ProcessSample(TimeSpan ProcessorTime, DateTime SampledAt);

    private readonly int _processorCount = Math.Max(1, Environment.ProcessorCount);
    private Dictionary<int, ProcessSample> _previousSamples = [];

    /// <summary>采样所有目标服务的 CPU / 内存占用，返回“服务安装记录 Id → 占用”。</summary>
    public IReadOnlyDictionary<string, ServiceResourceUsage> Sample(
        IReadOnlyList<(InstalledService Service, string? ProcessName)> targets)
    {
        var sampledAt = DateTime.UtcNow;
        var nextSamples = new Dictionary<int, ProcessSample>();
        var totals = new Dictionary<string, (double Cpu, long Memory)>(StringComparer.OrdinalIgnoreCase);

        // 每个服务先占位为 0，未运行或没有匹配进程时也返回有效结果。
        foreach (var (service, _) in targets)
        {
            totals[service.Id] = (0, 0);
        }

        var byProcessName = targets
            .Where(target => !string.IsNullOrWhiteSpace(target.ProcessName))
            .GroupBy(target => target.ProcessName!, StringComparer.OrdinalIgnoreCase);

        foreach (var group in byProcessName)
        {
            var groupTargets = group.ToList();
            foreach (var process in Process.GetProcessesByName(group.Key))
            {
                try
                {
                    if (process.HasExited)
                    {
                        continue;
                    }

                    var processId = process.Id;
                    var processorTime = TryGetProcessorTime(process);
                    var workingSet = TryGetWorkingSet(process);
                    var executablePath = TryGetExecutablePath(process);

                    nextSamples[processId] = new ProcessSample(processorTime, sampledAt);

                    if (string.IsNullOrWhiteSpace(executablePath))
                    {
                        continue;
                    }

                    var cpuPercent = CalculateCpuPercent(processId, processorTime, sampledAt);
                    foreach (var target in groupTargets)
                    {
                        if (!FileSystemHelper.IsPathInside(executablePath, target.Service.InstallPath))
                        {
                            continue;
                        }

                        var id = target.Service.Id;
                        var current = totals[id];
                        totals[id] = (current.Cpu + cpuPercent, current.Memory + workingSet);
                    }
                }
                catch
                {
                    // 进程可能在枚举过程中退出，跳过即可。
                }
                finally
                {
                    process.Dispose();
                }
            }
        }

        _previousSamples = nextSamples;

        return totals.ToDictionary(
            pair => pair.Key,
            pair => new ServiceResourceUsage
            {
                CpuPercent = Math.Clamp(pair.Value.Cpu, 0, 100),
                MemoryBytes = Math.Max(0, pair.Value.Memory)
            },
            StringComparer.OrdinalIgnoreCase);
    }

    private double CalculateCpuPercent(int processId, TimeSpan processorTime, DateTime sampledAt)
    {
        if (!_previousSamples.TryGetValue(processId, out var previous))
        {
            // 第一次看到该进程时没有时间差可用，CPU 记 0，下一次采样再计算。
            return 0;
        }

        var elapsedSeconds = (sampledAt - previous.SampledAt).TotalSeconds;
        if (elapsedSeconds <= 0)
        {
            return 0;
        }

        var usedSeconds = (processorTime - previous.ProcessorTime).TotalSeconds;
        var percent = usedSeconds / elapsedSeconds / _processorCount * 100.0;
        return Math.Clamp(percent, 0, 100);
    }

    private static TimeSpan TryGetProcessorTime(Process process)
    {
        try
        {
            return process.TotalProcessorTime;
        }
        catch
        {
            return TimeSpan.Zero;
        }
    }

    private static long TryGetWorkingSet(Process process)
    {
        try
        {
            return process.WorkingSet64;
        }
        catch
        {
            return 0;
        }
    }

    private static string? TryGetExecutablePath(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }
}
