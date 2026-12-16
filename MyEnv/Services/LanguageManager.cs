using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Modules;

namespace MyEnv.Services;

/// <summary>
/// 语言环境的统一入口：安装、切换环境、卸载。
/// 通用文件流程在这里，具体语言的切换 / 环境变量操作由 ILanguageModule 实现。
/// </summary>
public sealed class LanguageManager
{
    private readonly AppRepository _repository;
    private readonly DownloadService _downloadService;
    private readonly LanguageModuleRegistry _modules;

    public LanguageManager(
        AppRepository repository,
        DownloadService downloadService,
        LanguageModuleRegistry modules)
    {
        _repository = repository;
        _downloadService = downloadService;
        _modules = modules;
    }

    public bool IsActive(InstalledLanguage language) =>
        _modules.Find(language)?.IsActive(language) ?? false;

    public Task<OperationResult> ActivateAsync(
        InstalledLanguage language,
        CancellationToken cancellationToken = default) =>
        _modules.Find(language)?.ActivateAsync(language, cancellationToken)
        ?? Task.FromResult(OperationResult.Fail("该语言暂未支持切换环境。"));

    /// <summary>
    /// 安装一个语言版本。流程：按任务冻结的地址下载安装包 → 解压 → 核对版本 → 记录安装信息。
    /// 安装完成后不会自动切换环境，由界面询问用户是否立即切换。
    /// </summary>
    public async Task<OperationResult> InstallAsync(
        ComponentDefinition definition,
        InstallPackage package,
        IProgress<InstallProgressInfo>? progress,
        CancellationToken cancellationToken)
    {
        var version = package.ToSupportedVersion();
        if (definition.Kind != ComponentKind.Language)
        {
            return OperationResult.Fail("该组件不是语言环境，无法安装到语言目录。");
        }

        if (!definition.IsAvailable)
        {
            return OperationResult.Fail($"{definition.DisplayName} 暂未支持安装。");
        }

        if (_modules.Find(definition.Id) is null)
        {
            return OperationResult.Fail(
                $"当前版本仅支持安装 {_modules.SupportedDisplayNames}，" +
                $"{definition.DisplayName} 将在后续版本提供。");
        }

        if (_repository.IsVersionInstalled(definition.Id, version.Version))
        {
            return OperationResult.Fail($"{definition.DisplayName} {version.Version} 已经安装。");
        }

        var executableRelativePath = definition.ExecutableRelativePath
            ?? throw new InvalidOperationException("组件缺少可执行文件配置。");

        var targetDirectory = _repository.GetLanguageInstallPath(definition, version);

        if (Directory.Exists(targetDirectory))
        {
            return OperationResult.Fail(
                $"安装目录已存在，可能是上次安装残留：{targetDirectory}。请先手动清理该目录后重试。");
        }

        var targetCreated = false;

        try
        {
            var archivePath = DownloadCache.GetArchivePath(
                _repository.CacheDirectory, definition, version, package.ResolvedUrl);

            progress?.Report(new InstallProgressInfo(
                InstallPhase.Preparing,
                $"正在准备下载 {definition.DisplayName} {version.Version}…"));

            var downloadProgress = new Progress<DownloadProgressInfo>(info =>
                progress?.Report(new InstallProgressInfo(
                    InstallPhase.Downloading,
                    $"正在下载 {version.FileName}…",
                    info.ReceivedBytes,
                    info.TotalBytes,
                    info.BytesPerSecond)));

            await _downloadService.DownloadAsync(
                package.ResolvedUrl,
                archivePath,
                downloadProgress,
                cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            progress?.Report(new InstallProgressInfo(InstallPhase.Extracting, "正在解压安装包…"));
            await ArchiveInstaller.ExtractAsync(
                archivePath,
                targetDirectory,
                executableRelativePath,
                cancellationToken).ConfigureAwait(false);
            targetCreated = true;

            // 核对目标目录中的实际版本，防止下载缓存串包。
            var (versionError, actualVersion) = await VerifyInstalledVersionAsync(
                definition,
                targetDirectory,
                version.Version,
                progress,
                cancellationToken).ConfigureAwait(false);
            if (versionError is not null)
            {
                throw new InvalidOperationException(versionError);
            }

            var item = new InstalledLanguage
            {
                LanguageId = definition.Id,
                Version = version.Version,
                InstallPath = targetDirectory,
                InstalledAt = DateTimeOffset.Now,
                SourceName = package.DisplayName
            };
            _repository.AddInstalledLanguage(item);

            const string modeText = "安装完成";
            var versionForMessage = string.IsNullOrWhiteSpace(actualVersion)
                ? version.Version
                : actualVersion;
            progress?.Report(new InstallProgressInfo(
                InstallPhase.Completed,
                $"{definition.DisplayName} {versionForMessage} {modeText}。"));
            return OperationResult.Ok($"{definition.DisplayName} {versionForMessage} {modeText}。");
        }
        catch (OperationCanceledException)
        {
            if (targetCreated && !_repository.IsVersionInstalled(definition.Id, version.Version))
            {
                await FileSystemHelper.DeleteDirectoryAsync(targetDirectory, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            progress?.Report(new InstallProgressInfo(InstallPhase.Paused, "已暂停，下次安装会继续下载。"));
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Error($"安装语言环境失败：{definition.DisplayName} {version.Version}", ex);

            if (targetCreated && !_repository.IsVersionInstalled(definition.Id, version.Version))
            {
                await FileSystemHelper.DeleteDirectoryAsync(targetDirectory, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            progress?.Report(new InstallProgressInfo(InstallPhase.Failed, ex.Message));
            return OperationResult.Fail($"安装失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 卸载语言环境。如果它是当前生效版本，会先清理环境变量再删除文件。
    /// </summary>
    public async Task<OperationResult> UninstallAsync(
        InstalledLanguage language,
        CancellationToken cancellationToken = default)
    {
        var module = _modules.Find(language);
        if (module is null)
        {
            return OperationResult.Fail("该语言暂未支持卸载。");
        }

        if (string.IsNullOrWhiteSpace(language.InstallPath))
        {
            return OperationResult.Fail("安装目录为空，为了安全已取消卸载。");
        }

        var displayName = ComponentCatalog.Find(language.LanguageId)?.DisplayName
                          ?? language.LanguageId;

        // 先清理环境变量，避免 PATH 指向一个即将被删除的目录。
        var environmentWarning = await module
            .RemoveFromEnvironmentAsync(language, cancellationToken)
            .ConfigureAwait(false);

        if (!FileSystemHelper.IsPathInside(language.InstallPath, _repository.LanguagesInstallRoot))
        {
            return OperationResult.Fail(
                $"安装目录不在语言安装根目录内，为了安全已取消卸载：{language.InstallPath}");
        }

        var deleteResult = await FileSystemHelper.DeleteDirectoryAsync(language.InstallPath, cancellationToken);
        if (!deleteResult.Success || Directory.Exists(language.InstallPath))
        {
            return OperationResult.Fail(
                $"删除安装目录失败：{deleteResult.Message}。请确认没有程序占用该目录后重试。");
        }

        _repository.RemoveInstalledLanguage(language);
        CleanupVersionCache(language.LanguageId, language.Version);
        var uninstallMessage = $"已卸载 {displayName} {language.Version}。";
        return environmentWarning is null
            ? OperationResult.Ok(uninstallMessage)
            : OperationResult.Warning($"{uninstallMessage} {environmentWarning}");
    }

    /// <summary>
    /// 删除卸载版本留下的下载缓存。缓存删除失败不影响卸载结果，只记录日志。
    /// </summary>
    private void CleanupVersionCache(string languageId, string version)
    {
        try
        {
            ArchiveCacheMaintenance.DeleteVersionCache(_repository.CacheDirectory, languageId, version);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"清理 {languageId} {version} 的下载缓存失败：{ex.Message}");
        }
    }

    /// <summary>核对目标目录里的实际版本；检测失败不阻塞安装，检测到不一致则取消。</summary>
    private static async Task<(string? Error, string? ActualVersion)> VerifyInstalledVersionAsync(
        ComponentDefinition definition,
        string directory,
        string expectedVersion,
        IProgress<InstallProgressInfo>? progress,
        CancellationToken cancellationToken)
    {
        var detector = InstalledVersionDetectorRegistry.Find(definition.Id);
        if (detector is null)
        {
            return (null, null);
        }

        progress?.Report(new InstallProgressInfo(
            InstallPhase.Finalizing,
            $"正在核对 {definition.DisplayName} 程序文件版本…"));

        var result = await detector.DetectAsync(definition, directory, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success)
        {
            AppLog.Warn(
                $"无法核对 {definition.DisplayName} 实际版本：{result.Detail}；目录：{directory}");
            return (null, null);
        }

        if (!VersionText.Matches(result.Version, expectedVersion))
        {
            return (
                $"{definition.DisplayName} 实际文件版本为 {result.Version}，"
                + $"与要安装的 {expectedVersion} 不一致，已取消安装。"
                + Environment.NewLine
                + "请清理下载缓存后重试。",
                result.Version);
        }

        progress?.Report(new InstallProgressInfo(
            InstallPhase.Finalizing,
            $"已核对实际版本 {result.Version}。"));
        return (null, result.Version);
    }
}
