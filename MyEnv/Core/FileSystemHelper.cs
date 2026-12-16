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

}
