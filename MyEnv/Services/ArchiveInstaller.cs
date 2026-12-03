using System.Formats.Tar;
using System.IO.Compression;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>
/// 把安装包解压到最终目录，支持 ZIP 与 tar.gz 两种格式。
/// 很多官方压缩包自带一层版本目录（例如 nginx-1.30.6），这里会自动去掉这一层，
/// 保证安装目录下直接就是 nginx.exe / bin 等文件。
/// </summary>
public static class ArchiveInstaller
{
    public static async Task ExtractAsync(
        string archivePath,
        string targetDirectory,
        string expectedExecutableRelativePath,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(archivePath))
        {
            throw new FileNotFoundException("安装包不存在，请重新下载。", archivePath);
        }

        if (Directory.Exists(targetDirectory))
        {
            throw new InvalidOperationException("目标安装目录已存在，请先清理后再安装。");
        }

        var parentDirectory = Path.GetDirectoryName(targetDirectory)
            ?? throw new InvalidOperationException("无法确定安装目录的父目录。");
        Directory.CreateDirectory(parentDirectory);

        var stagingDirectory = Path.Combine(parentDirectory, $".install-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDirectory);

        try
        {
            await Task.Run(() =>
            {
                // 解压到临时目录，成功校验后再移动到正式目录，避免留下半成品。
                ExtractArchive(archivePath, stagingDirectory);
            }, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            var rootEntries = Directory.GetFileSystemEntries(stagingDirectory);
            if (rootEntries.Length == 0)
            {
                throw new InvalidDataException("安装包为空。");
            }

            // 只有一个顶层文件夹时，把它作为真正的安装根目录。
            var sourceRoot = rootEntries.Length == 1 && Directory.Exists(rootEntries[0])
                ? rootEntries[0]
                : stagingDirectory;

            var expectedExecutable = Path.Combine(sourceRoot, expectedExecutableRelativePath);
            if (!File.Exists(expectedExecutable))
            {
                throw new InvalidDataException(
                    $"安装包结构不正确，未找到 {expectedExecutableRelativePath}。请确认下载源提供的是官方压缩包（ZIP / tar.gz）。");
            }

            if (Directory.Exists(targetDirectory))
            {
                throw new InvalidOperationException("目标安装目录已存在，请先清理后再安装。");
            }

            if (Directory.Exists(sourceRoot) &&
                !string.Equals(
                    Path.GetFullPath(sourceRoot),
                    Path.GetFullPath(stagingDirectory),
                    StringComparison.OrdinalIgnoreCase))
            {
                Directory.Move(sourceRoot, targetDirectory);
            }
            else
            {
                Directory.CreateDirectory(targetDirectory);
                foreach (var entry in Directory.GetFileSystemEntries(stagingDirectory))
                {
                    var destination = Path.Combine(targetDirectory, Path.GetFileName(entry));
                    if (Directory.Exists(entry))
                    {
                        Directory.Move(entry, destination);
                    }
                    else
                    {
                        File.Move(entry, destination);
                    }
                }
            }
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException($"安装包格式无效：{ex.Message}", ex);
        }
        finally
        {
            FileSystemHelper.TryDeleteDirectory(stagingDirectory);
        }
    }

    /// <summary>
    /// 按扩展名选择解压方式：ZIP 直接解包；.tar.gz / .tgz 先做 gzip 解压，
    /// 再用 .NET 内置的 tar 支持解包（System.Formats.Tar，无需外部工具）。
    /// 目前只有 Java 9.0.4 的官方 Windows 包是 tar.gz。
    /// </summary>
    private static void ExtractArchive(string archivePath, string destinationDirectory)
    {
        var isTarGz =
            archivePath.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) ||
            archivePath.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase);

        if (isTarGz)
        {
            using var fileStream = File.OpenRead(archivePath);
            using var gzipStream = new GZipStream(fileStream, CompressionMode.Decompress);
            TarFile.ExtractToDirectory(gzipStream, destinationDirectory, overwriteFiles: true);
            return;
        }

        ZipFile.ExtractToDirectory(archivePath, destinationDirectory, overwriteFiles: true);
    }

    /// <summary>
    /// 从本地目录导入安装文件。用户选择的是已经解压好的组件根目录，
    /// 这里先复制到临时目录，校验可执行文件后再整体移动到安装目录，
    /// 失败时不会留下半成品，也不会修改用户的原始目录。
    /// </summary>
    public static async Task ImportDirectoryAsync(
        string sourceDirectory,
        string targetDirectory,
        string expectedExecutableRelativePath,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(sourceDirectory))
        {
            throw new DirectoryNotFoundException($"本地目录不存在：{sourceDirectory}");
        }

        if (Directory.Exists(targetDirectory))
        {
            throw new InvalidOperationException("目标安装目录已存在，请先清理后再安装。");
        }

        var sourceRoot = Path.GetFullPath(sourceDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var targetRoot = Path.GetFullPath(targetDirectory);

        if (string.Equals(sourceRoot, targetRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("不能把安装目录本身作为导入来源。");
        }

        // 如果安装目录位于所选目录内部，复制时会不断把新文件再算进去，必须提前拒绝。
        if (FileSystemHelper.IsPathInside(targetRoot, sourceRoot))
        {
            throw new InvalidOperationException("安装目录不能位于所选导入目录的内部，请选择其他目录。");
        }

        if (!File.Exists(Path.Combine(sourceRoot, expectedExecutableRelativePath)))
        {
            throw new InvalidDataException(
                $"所选目录中未找到 {expectedExecutableRelativePath}，请选择正确的组件根目录。");
        }

        var parentDirectory = Path.GetDirectoryName(targetRoot)
            ?? throw new InvalidOperationException("无法确定安装目录的父目录。");
        Directory.CreateDirectory(parentDirectory);

        var stagingDirectory = Path.Combine(parentDirectory, $".install-{Guid.NewGuid():N}");

        try
        {
            await Task.Run(
                () => CopyDirectory(sourceRoot, stagingDirectory, cancellationToken),
                cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            if (Directory.Exists(targetDirectory))
            {
                throw new InvalidOperationException("目标安装目录已存在，请先清理后再安装。");
            }

            Directory.Move(stagingDirectory, targetDirectory);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException($"目录结构无效：{ex.Message}", ex);
        }
        finally
        {
            FileSystemHelper.TryDeleteDirectory(stagingDirectory);
        }
    }

    /// <summary>递归复制目录内容，保留子目录结构。遇到取消时立即停止。</summary>
    private static void CopyDirectory(string source, string destination, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(destination);

        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            File.Copy(file, Path.Combine(destination, Path.GetRelativePath(source, file)));
        }
    }

    /// <summary>删除缓存中的安装包，用于解压失败后强制重新下载。</summary>
    public static void DeleteCachedArchive(string archivePath)
    {
        FileSystemHelper.TryDeleteFile(archivePath);
        FileSystemHelper.TryDeleteFile(archivePath + ".part");
        FileSystemHelper.TryDeleteFile(archivePath + ".part.json");
        FileSystemHelper.TryDeleteFile(archivePath + ".part.json.tmp");
    }
}
