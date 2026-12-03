using System.Text.RegularExpressions;
using MyEnv.Core;

namespace MyEnv.Services;

/// <summary>系统 PATH 中一条会导致“另一个版本”生效的目录条目。</summary>
/// <param name="Entry">注册表 Path 中保存的原始条目文本（可能就是用户要删除的那一条）。</param>
/// <param name="ExecutablePath">该条目实际解析到的可执行文件完整路径。</param>
public sealed record SystemPathConflict(string Entry, string ExecutablePath);

/// <summary>
/// 扫描系统级 PATH，找出其中的语言可执行文件目录。
/// Windows 中系统 PATH 永远排在用户 PATH 前面，只要系统目录里存在
/// 同名的 node.exe / java.exe，用户级的切换就不会生效，
/// 因此切换前必须先由用户手动清理这些条目。
/// </summary>
public static partial class SystemPathConflictScanner
{
    /// <summary>
    /// 返回系统 PATH 中所有包含 <paramref name="executableFileName"/>、
    /// 且解析结果不是 <paramref name="targetExecutablePath"/> 的条目。
    /// </summary>
    public static IReadOnlyList<SystemPathConflict> FindInMachinePath(
        string executableFileName,
        string targetExecutablePath)
    {
        var machinePath = SystemEnvironment.ReadMachineValue(SystemEnvironment.PathVariableName)
                          ?? string.Empty;
        var conflicts = new List<SystemPathConflict>();

        foreach (var entry in machinePath.Split(
                     ';',
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var directory = ExpandEntry(entry);
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            try
            {
                var candidate = Path.Combine(directory, executableFileName);
                if (!File.Exists(candidate))
                {
                    continue;
                }

                var fullPath = Path.GetFullPath(candidate);
                if (!AppPaths.PathsEqual(fullPath, targetExecutablePath))
                {
                    conflicts.Add(new SystemPathConflict(entry, fullPath));
                }
            }
            catch
            {
                // PATH 中可能存在包含非法字符的目录，跳过即可。
            }
        }

        return conflicts;
    }

    /// <summary>
    /// 展开条目里的 %变量%。查找顺序与 Windows 生成进程环境一致：
    /// 用户级优先于系统级（同名变量用户级胜出），最后用进程环境兜底。
    /// </summary>
    private static string ExpandEntry(string entry)
    {
        var value = entry.Trim().Trim('"');
        if (value.Length == 0)
        {
            return string.Empty;
        }

        value = VariablePattern().Replace(value, match =>
        {
            var name = match.Groups[1].Value;
            return SystemEnvironment.ReadUserValue(name)
                   ?? SystemEnvironment.ReadMachineValue(name)
                   ?? Environment.GetEnvironmentVariable(name)
                   ?? match.Value;
        });

        return value.Trim();
    }

    [GeneratedRegex("%([^%]+)%")]
    private static partial Regex VariablePattern();
}
