using System.Diagnostics;
using MyEnv.Models;

namespace MyEnv.Core;

/// <summary>文件系统相关的通用操作。</summary>
public static class FileSystemHelper
{
    public static void OpenInExplorer(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (Directory.Exists(path))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{path}\"",
                UseShellExecute = true
            });
            return;
        }

        if (File.Exists(path))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{path}\"",
                UseShellExecute = true
            });
        }
    }

    public static void OpenUrl(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri.AbsoluteUri,
                UseShellExecute = true
            });
        }
    }

    /// <summary>
    /// 删除目录，最多重试几次。服务刚停止时 nginx 可能还短暂占用文件句柄。
    /// </summary>
    public static async Task<OperationResult> DeleteDirectoryAsync(string path, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return OperationResult.Ok();
        }

        Exception? lastError = null;

        for (var attempt = 0; attempt < 5; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                await Task.Run(() => Directory.Delete(path, recursive: true), cancellationToken);
                return OperationResult.Ok();
            }
            catch (Exception ex)
            {
                lastError = ex;
                await Task.Delay(400, cancellationToken);
            }
        }

        AppLog.Error($"删除目录失败：{path}", lastError);
        return OperationResult.Fail(lastError?.Message ?? "未知错误");
    }

    public static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"清理临时目录失败：{path}，{ex.Message}");
        }
    }

    public static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"清理临时文件失败：{path}，{ex.Message}");
        }
    }

    /// <summary>确保某个路径位于指定根目录内，防止压缩包路径穿越。</summary>
    public static bool IsPathInside(string candidatePath, string rootPath)
    {
        var root = Path.GetFullPath(rootPath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(candidatePath);

        return candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 读取目录联接（Junction）指向的目标路径。普通目录或读取失败时返回 null。
    /// 即使目标目录已被删除，这个信息仍然可读，便于清理悬空的联接。
    /// </summary>
    public static string? GetJunctionTarget(string path)
    {
        try
        {
            return new DirectoryInfo(path).LinkTarget;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 删除目录联接本身。只对 ReparsePoint 生效，绝不会递归删除联接指向的真实目录。
    /// </summary>
    public static void TryDeleteJunction(string linkPath)
    {
        try
        {
            if (GetJunctionTarget(linkPath) is null)
            {
                return;
            }

            // 对 Junction 使用非递归删除，只会移除链接本身。
            Directory.Delete(linkPath, recursive: false);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"清理目录联接失败：{linkPath}，{ex.Message}");
        }
    }
}
