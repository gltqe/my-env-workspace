namespace MyEnv.Models;

/// <summary>
/// 一次安装所使用的完整软件包描述，包含组件、版本、展示名与冻结后的最终下载地址。
/// 创建任务时解析并冻结 URL，后续下载、暂停继续、失败重试和缓存清理都使用这里的值，
/// 不再重新读取清单或代理设置。
/// </summary>
public sealed record InstallPackage(
    string ComponentId,
    string Version,
    string FileName,
    string NpmVersion,
    string OriginalUrl,
    string ResolvedUrl,
    string DisplayName)
{
    /// <summary>在用户点击安装时调用，一次性把清单中的原始地址解析为最终请求地址。</summary>
    public static InstallPackage Create(
        ComponentDefinition definition,
        SupportedVersion version,
        AppSettings settings)
    {
        var resolved = DownloadUrlResolver.Resolve(version.DownloadUrl, settings);
        return new InstallPackage(
            definition.Id,
            version.Version,
            version.FileName,
            version.NpmVersion ?? string.Empty,
            resolved.OriginalUrl,
            resolved.RequestUrl,
            resolved.DisplayName);
    }

    /// <summary>还原成版本条目，供下载缓存路径、解压和版本核对等只关心包信息的地方使用。</summary>
    public SupportedVersion ToSupportedVersion() =>
        new()
        {
            Version = Version,
            DownloadUrl = OriginalUrl,
            FileName = FileName,
            NpmVersion = NpmVersion
        };
}
