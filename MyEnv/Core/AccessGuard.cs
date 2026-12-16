using System.ComponentModel;
using System.Security;
using Microsoft.Win32;

namespace MyEnv.Core;

/// <summary>权限探测结果分类。按实际访问能力判断，不按盘符或目录名称猜测。</summary>
public enum AccessCheckStatus
{
    /// <summary>当前身份可以完成访问。</summary>
    Allowed,

    /// <summary>访问被拒绝，通常需要管理员身份。</summary>
    ElevationRequired,

    /// <summary>路径非法、磁盘不可用、只读卷等其他错误，提权也无法解决。</summary>
    Failed
}

/// <summary>一次无副作用权限探测的结果。</summary>
public sealed record AccessCheckResult(AccessCheckStatus Status, string Detail = "")
{
    public bool IsAllowed => Status == AccessCheckStatus.Allowed;

    public bool RequiresElevation => Status == AccessCheckStatus.ElevationRequired;

    public static AccessCheckResult Allowed { get; } = new(AccessCheckStatus.Allowed);

    public static AccessCheckResult Elevation(string detail) =>
        new(AccessCheckStatus.ElevationRequired, detail);

    public static AccessCheckResult Failed(string detail) =>
        new(AccessCheckStatus.Failed, detail);
}

/// <summary>
/// 无副作用的权限探测工具。
/// 不创建目标目录、不修改现有文件：目录存在时在其中创建并删除唯一临时文件；
/// 目录不存在时在最近存在的祖先目录创建并删除唯一临时子目录。
/// </summary>
public static class AccessGuard
{
    private const string EnvironmentRegistryKeyPath = "Environment";
    private const int ErrorAccessDenied = 5;
    private const int EAccessDeniedHResult = unchecked((int)0x80070005);

    /// <summary>检查目录能否写入。目录本身不存在时只探测最近的已存在祖先，不创建目标目录。</summary>
    public static AccessCheckResult CheckDirectoryWritable(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return AccessCheckResult.Failed("目录路径为空。");
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(directory.Trim());
        }
        catch (Exception ex)
        {
            return AccessCheckResult.Failed($"目录路径无效：{ex.Message}");
        }

        try
        {
            if (File.Exists(fullPath))
            {
                return AccessCheckResult.Failed($"目标路径是文件而不是目录：{fullPath}");
            }

            if (Directory.Exists(fullPath))
            {
                return ProbeDirectory(fullPath, createFile: true);
            }

            // 目标目录尚未创建：向上找到最近存在的祖先，在其下创建临时子目录验证权限。
            // 不预先创建目标目录，因此探测失败时不会留下空目录副作用。
            var ancestor = Path.GetDirectoryName(fullPath);
            while (!string.IsNullOrWhiteSpace(ancestor) && !Directory.Exists(ancestor))
            {
                if (File.Exists(ancestor))
                {
                    return AccessCheckResult.Failed($"上级路径是文件而不是目录：{ancestor}");
                }

                var parent = Path.GetDirectoryName(ancestor);
                if (string.Equals(parent, ancestor, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                ancestor = parent;
            }

            if (string.IsNullOrWhiteSpace(ancestor) || !Directory.Exists(ancestor))
            {
                return AccessCheckResult.Failed($"找不到可用的上级目录：{fullPath}");
            }

            return ProbeDirectory(ancestor, createFile: false);
        }
        catch (Exception ex)
        {
            return ClassifyException(ex, fullPath);
        }
    }

    /// <summary>检查某个文件所在目录能否写入（用于按文件路径描述的操作）。</summary>
    public static AccessCheckResult CheckFileWritable(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return AccessCheckResult.Failed("文件路径为空。");
        }

        try
        {
            var fullPath = Path.GetFullPath(filePath.Trim());
            if (File.Exists(fullPath) &&
                (File.GetAttributes(fullPath) & FileAttributes.ReadOnly) != 0)
            {
                return AccessCheckResult.Failed($"文件是只读的：{fullPath}");
            }

            var directory = Path.GetDirectoryName(fullPath);
            return CheckDirectoryWritable(directory);
        }
        catch (Exception ex)
        {
            return ClassifyException(ex, filePath);
        }
    }

    /// <summary>
    /// 检查当前用户的 HKCU\Environment 能否以可写方式打开。
    /// 只打开后立即关闭，不写入任何键值。
    /// </summary>
    public static AccessCheckResult CheckUserEnvironmentWritable()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(EnvironmentRegistryKeyPath, writable: true);
            return key is null
                ? AccessCheckResult.Elevation("无法以可写方式打开当前用户环境变量注册表项。")
                : AccessCheckResult.Allowed;
        }
        catch (Exception ex)
        {
            return ClassifyException(ex, $"HKCU\\{EnvironmentRegistryKeyPath}");
        }
    }

    /// <summary>组合多个探测结果：访问拒绝优先于其他错误，任何失败都不会被忽略。</summary>
    public static AccessCheckResult Combine(params AccessCheckResult[] results)
    {
        var elevation = results.FirstOrDefault(result => result.RequiresElevation);
        if (elevation is not null)
        {
            return elevation;
        }

        var failed = results.FirstOrDefault(result => !result.IsAllowed);
        return failed ?? AccessCheckResult.Allowed;
    }

    private static AccessCheckResult ProbeDirectory(string directory, bool createFile)
    {
        var token = Guid.NewGuid().ToString("N");
        if (createFile)
        {
            var probePath = Path.Combine(directory, $".myenv-access-{token}.tmp");
            try
            {
                using (File.Create(probePath))
                {
                    // 只验证能否创建文件，句柄在离开 using 时立即释放。
                }

                return AccessCheckResult.Allowed;
            }
            finally
            {
                try
                {
                    if (File.Exists(probePath))
                    {
                        File.Delete(probePath);
                    }
                }
                catch
                {
                    // 清理探测文件失败不影响权限判断。
                }
            }
        }

        var probeDirectory = Path.Combine(directory, $".myenv-access-{token}");
        try
        {
            Directory.CreateDirectory(probeDirectory);
            return AccessCheckResult.Allowed;
        }
        finally
        {
            try
            {
                if (Directory.Exists(probeDirectory))
                {
                    Directory.Delete(probeDirectory);
                }
            }
            catch
            {
                // 清理探测目录失败不影响权限判断。
            }
        }
    }

    private static AccessCheckResult ClassifyException(Exception ex, string target)
    {
        var detail = $"{target}：{ex.Message}";
        return IsAccessDenied(ex)
            ? AccessCheckResult.Elevation(detail)
            : AccessCheckResult.Failed(detail);
    }

    private static bool IsAccessDenied(Exception ex) => ex switch
    {
        UnauthorizedAccessException => true,
        SecurityException => true,
        Win32Exception win32 when win32.NativeErrorCode == ErrorAccessDenied => true,
        IOException io when io.HResult == EAccessDeniedHResult => true,
        _ => ex.HResult == EAccessDeniedHResult
    };
}
