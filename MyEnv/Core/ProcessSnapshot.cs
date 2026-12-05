using System.Diagnostics;

namespace MyEnv.Core;

/// <summary>
/// 一组进程的可执行文件路径快照。
/// 列表页每隔几秒要检查多个已安装版本是否在运行；如果每个版本都单独枚举一次系统进程，
/// 已安装版本多时会反复做全量进程扫描。这里按进程名一次性采集，多个版本共享同一份结果。
/// </summary>
public sealed class ProcessSnapshot
{
    private readonly Dictionary<string, List<string?>> _pathsByProcessName =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>采集指定进程名的所有实例；同一进程名只枚举一次。</summary>
    public static ProcessSnapshot Capture(IEnumerable<string> processNames)
    {
        var snapshot = new ProcessSnapshot();
        foreach (var processName in processNames
                     .Where(name => !string.IsNullOrWhiteSpace(name))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var paths = new List<string?>();
            foreach (var process in Process.GetProcessesByName(processName))
            {
                try
                {
                    if (!process.HasExited)
                    {
                        // 受保护进程可能读不到 MainModule，记为 null 只表示“无法确认路径”。
                        paths.Add(process.MainModule?.FileName);
                    }
                }
                catch
                {
                    paths.Add(null);
                }
                finally
                {
                    process.Dispose();
                }
            }

            snapshot._pathsByProcessName[processName] = paths;
        }

        return snapshot;
    }

    /// <summary>判断该进程名下是否有实例的可执行文件位于指定安装目录内。</summary>
    public bool IsRunningInDirectory(string processName, string directory) =>
        _pathsByProcessName.TryGetValue(processName, out var paths) &&
        paths.Any(path =>
            !string.IsNullOrWhiteSpace(path) &&
            FileSystemHelper.IsPathInside(path, directory));
}
