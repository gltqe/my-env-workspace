using System.Security.Cryptography;
using System.Text;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>下载缓存路径的计算。不同下载源使用不同缓存文件，避免续传错文件。</summary>
public static class DownloadCache
{
    public static string GetArchivePath(
        string cacheRoot,
        ComponentDefinition definition,
        SupportedVersion version,
        string sourceUrl)
    {
        var directory = Path.Combine(cacheRoot, definition.Id);
        Directory.CreateDirectory(directory);

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sourceUrl)))
            .ToLowerInvariant()[..10];
        var extension = Path.GetExtension(version.FileName);
        if (string.IsNullOrWhiteSpace(extension))
        {
            extension = ".zip";
        }
        else if (version.FileName.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase))
        {
            // Path.GetExtension 只截到 .gz，这里保留完整扩展名，解压时才能识别为 tar.gz。
            extension = ".tar.gz";
        }

        return Path.Combine(directory, $"{version.Version}_{hash}{extension}");
    }
}
