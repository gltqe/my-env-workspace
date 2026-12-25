using MyEnv.Models;

namespace MyEnv.Core;

/// <summary>
/// 所有持久化数据的入口：设置、已安装项、运行时状态都在这里统一读写。
/// 页面和业务服务共享同一个 AppRepository 实例，数据变更后通过事件刷新界面。
/// 数据根目录可整体切换，五个子目录始终由它派生。
/// </summary>
public sealed class AppRepository
{
    public string DataRoot { get; private set; } = string.Empty;

    public string ConfigDirectory => AppPaths.GetConfigDirectory(DataRoot);

    public string CacheDirectory => AppPaths.GetCacheDirectory(DataRoot);

    public string LogDirectory => AppPaths.GetLogDirectory(DataRoot);

    public string ServicesInstallRoot => AppPaths.GetServicesRoot(DataRoot);

    public string LanguagesInstallRoot => AppPaths.GetLanguagesRoot(DataRoot);

    /// <summary>进程内文件服务器（FTP / WebDAV）的默认根目录父位置。</summary>
    public string FileServersRoot => AppPaths.GetFileServersRoot(DataRoot);

    public AppSettings Settings { get; private set; } = new();

    public List<InstalledService> InstalledServices { get; } = [];

    public List<InstalledLanguage> InstalledLanguages { get; } = [];

    // 允许同时安装多个版本时，安装任务的续体可能在线程池写记录，
    // 而界面定时器同时在读。所有增删改和快照读取都通过这两个锁串行化。
    private readonly object _servicesGate = new();

    private readonly object _languagesGate = new();

    public RuntimeState RuntimeState { get; private set; } = new();

    public event EventHandler? SettingsChanged;

    public event EventHandler? InstalledServicesChanged;

    public event EventHandler? InstalledLanguagesChanged;

    public void Initialize()
    {
        DataRoot = ResolveDataRoot();
        Directory.CreateDirectory(DataRoot);
        Directory.CreateDirectory(ConfigDirectory);

        // 先指向实际数据目录，保证后面读取损坏 JSON 时的错误日志也写到当前数据根目录，
        // 而不是在默认 MyEnvHome 下提前创建 logs，导致以后切回默认目录时目标非空。
        AppLog.LogDirectory = LogDirectory;

        Settings = JsonFile.Load<AppSettings>(SettingsFilePath) ?? new AppSettings();
        var menuCatalogMigrated = NormalizeSettings();
        if (menuCatalogMigrated)
        {
            // 新组件加入菜单的迁移结果立即落盘，避免每次启动重复追加或丢失用户此前的开关。
            try
            {
                JsonFile.Save(SettingsFilePath, Settings);
            }
            catch (Exception ex)
            {
                AppLog.Warn($"保存菜单迁移结果失败：{ex.Message}");
            }
        }

        ApplyRuntimeDirectories();

        // 旧版本没有 DataSchemaVersion 字段（默认为 0），在加载安装记录前执行一次安全清理。
        // 清理失败时保留原版本号，下次启动继续重试；全程幂等。
        if (Settings.DataSchemaVersion < AppConstants.CurrentDataSchemaVersion)
        {
            var previousVersion = Settings.DataSchemaVersion;
            if (LegacyDataCleaner.TryClean(ConfigDirectory, LanguagesInstallRoot))
            {
                Settings.DataSchemaVersion = AppConstants.CurrentDataSchemaVersion;
                try
                {
                    JsonFile.Save(SettingsFilePath, Settings);
                }
                catch (Exception ex)
                {
                    Settings.DataSchemaVersion = previousVersion;
                    AppLog.Error("写入数据格式版本失败，将在下次启动重试旧数据清理", ex);
                }
            }
        }

        InstalledServices.Clear();
        InstalledServices.AddRange(
            JsonFile.Load<List<InstalledService>>(InstalledServicesFilePath) ?? []);

        InstalledLanguages.Clear();
        InstalledLanguages.AddRange(
            JsonFile.Load<List<InstalledLanguage>>(InstalledLanguagesFilePath) ?? []);

        RuntimeState = JsonFile.Load<RuntimeState>(RuntimeStateFilePath) ?? new RuntimeState();

        AppLog.Info($"数据根目录：{DataRoot}");
        AppLog.Info($"配置目录：{ConfigDirectory}");
        AppLog.Info($"缓存目录：{CacheDirectory}");
        AppLog.Info($"日志目录：{LogDirectory}");
    }

    public string SettingsFilePath => Path.Combine(ConfigDirectory, AppConstants.SettingsFileName);

    public string InstalledServicesFilePath =>
        Path.Combine(ConfigDirectory, AppConstants.InstalledServicesFileName);

    public string InstalledLanguagesFilePath =>
        Path.Combine(ConfigDirectory, AppConstants.InstalledLanguagesFileName);

    public string RuntimeStateFilePath =>
        Path.Combine(ConfigDirectory, AppConstants.RuntimeStateFileName);

    public OperationResult SaveSettings()
    {
        try
        {
            NormalizeSettings();
            ApplyRuntimeDirectories();
            JsonFile.Save(SettingsFilePath, Settings);
            SettingsChanged?.Invoke(this, EventArgs.Empty);
            return OperationResult.Ok();
        }
        catch (Exception ex)
        {
            AppLog.Error("保存设置失败", ex);
            return OperationResult.Fail($"保存设置失败：{ex.Message}");
        }
    }

    public void SaveRuntimeState()
    {
        try
        {
            JsonFile.Save(RuntimeStateFilePath, RuntimeState);
        }
        catch (Exception ex)
        {
            AppLog.Error("保存运行时状态失败", ex);
        }
    }

    public void AddInstalledService(InstalledService item)
    {
        lock (_servicesGate)
        {
            InstalledServices.RemoveAll(existing =>
                string.Equals(existing.ServiceId, item.ServiceId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(existing.Version, item.Version, StringComparison.OrdinalIgnoreCase));
            InstalledServices.Add(item);
            SaveInstalledServices();
        }

        InstalledServicesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateInstalledService(InstalledService item)
    {
        lock (_servicesGate)
        {
            SaveInstalledServices();
        }

        InstalledServicesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RemoveInstalledService(InstalledService item)
    {
        lock (_servicesGate)
        {
            InstalledServices.Remove(item);
            SaveInstalledServices();
        }

        InstalledServicesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void AddInstalledLanguage(InstalledLanguage item)
    {
        lock (_languagesGate)
        {
            InstalledLanguages.RemoveAll(existing =>
                string.Equals(existing.LanguageId, item.LanguageId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(existing.Version, item.Version, StringComparison.OrdinalIgnoreCase));
            InstalledLanguages.Add(item);
            SaveInstalledLanguages();
        }

        InstalledLanguagesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RemoveInstalledLanguage(InstalledLanguage item)
    {
        lock (_languagesGate)
        {
            InstalledLanguages.Remove(item);
            SaveInstalledLanguages();
        }

        InstalledLanguagesChanged?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<InstalledService> GetInstalledServices(string serviceId) =>
        GetAllInstalledServices()
            .Where(item => string.Equals(item.ServiceId, serviceId, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(item => item.InstalledAt)
            .ToList();

    public IReadOnlyList<InstalledLanguage> GetInstalledLanguages(string languageId) =>
        GetAllInstalledLanguages()
            .Where(item => string.Equals(item.LanguageId, languageId, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(item => item.InstalledAt)
            .ToList();

    /// <summary>读取完整的服务安装记录快照。安装任务在后台写记录时不会影响界面枚举。</summary>
    public IReadOnlyList<InstalledService> GetAllInstalledServices()
    {
        lock (_servicesGate)
        {
            return InstalledServices.ToList();
        }
    }

    /// <summary>读取完整的语言环境安装记录快照。</summary>
    public IReadOnlyList<InstalledLanguage> GetAllInstalledLanguages()
    {
        lock (_languagesGate)
        {
            return InstalledLanguages.ToList();
        }
    }

    public bool IsVersionInstalled(string componentId, string version)
    {
        if (!ComponentSupportsId(componentId))
        {
            return false;
        }

        lock (_servicesGate)
        {
            if (InstalledServices.Any(service =>
                    string.Equals(service.ServiceId, componentId, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(service.Version, version, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        lock (_languagesGate)
        {
            return InstalledLanguages.Any(language =>
                string.Equals(language.LanguageId, componentId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(language.Version, version, StringComparison.OrdinalIgnoreCase));
        }
    }

    public string GetServiceInstallPath(ComponentDefinition definition, SupportedVersion version) =>
        Path.Combine(ServicesInstallRoot, definition.Id, version.Version);

    public string GetLanguageInstallPath(ComponentDefinition definition, SupportedVersion version) =>
        Path.Combine(LanguagesInstallRoot, definition.Id, version.Version);

    /// <summary>
    /// 切换数据根目录。会把整棵数据目录移动到新位置，并同步改写安装记录中的绝对路径。
    /// 目标目录必须为空；调用方需要先确认没有正在运行的服务。
    /// </summary>
    public async Task<OperationResult> ChangeDataRootAsync(
        string newDirectory,
        CancellationToken cancellationToken = default)
    {
        string target;
        try
        {
            target = AppPaths.NormalizeDirectory(newDirectory);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"数据根目录无效：{ex.Message}");
        }

        if (string.IsNullOrWhiteSpace(target))
        {
            return OperationResult.Fail("数据根目录不能为空。");
        }

        if (AppPaths.PathsEqual(target, DataRoot))
        {
            return OperationResult.Ok("数据根目录未发生变化。");
        }

        var oldRoot = DataRoot;

        try
        {
            if (FileSystemHelper.IsPathInside(target, oldRoot) ||
                FileSystemHelper.IsPathInside(oldRoot, target))
            {
                return OperationResult.Fail(
                    "新的数据根目录不能位于当前数据目录内部，也不能是当前数据目录的上级目录。");
            }

            var targetIsDefaultRoot = AppPaths.PathsEqual(target, AppPaths.DefaultHomeDirectory);

            // 自定义数据目录的位置记录在 exe 同级的 data-root.json。
            // 如果 exe 所在目录不可写（例如放在 Program Files），迁移后指针会丢失，
            // 下次启动就会误以为数据仍在默认目录，所以必须在搬动数据前就拦下来。
            var pointerAccess = AccessGuard.CheckDirectoryWritable(AppPaths.AppDirectory);
            if (!targetIsDefaultRoot && !pointerAccess.IsAllowed)
            {
                return OperationResult.Fail(
                    "程序所在目录不可写，无法记录新的数据位置，迁移已取消。"
                    + "请先把 MyEnv.exe 移到当前用户可写的目录后再试。"
                    + Environment.NewLine
                    + pointerAccess.Detail);
            }

            // 切回默认目录时，目标可能是上次遗留的空目录；只要里面有文件就不能直接切回。
            if (Directory.Exists(target) &&
                Directory.EnumerateFileSystemEntries(target).Any())
            {
                return OperationResult.Fail(
                    $"默认数据目录中还有其他文件，无法直接切回：{target}。请先手动清理该目录。");
            }

            SaveAllConfigFiles();

            await DataRootMigrator.MoveAsync(oldRoot, target, cancellationToken);

            DataRoot = target;

            // 整棵树一起移动，安装记录里的绝对路径需要跟着改写。
            RewritePathsAfterMove(oldRoot, target);

            // 迁移后把最新的设置与安装记录写进新位置。
            SaveAllConfigFiles();

            UpdateDataRootPointer(target);
            ApplyRuntimeDirectories();

            AppLog.Info($"数据根目录已切换为：{target}");
            SettingsChanged?.Invoke(this, EventArgs.Empty);
            InstalledServicesChanged?.Invoke(this, EventArgs.Empty);
            InstalledLanguagesChanged?.Invoke(this, EventArgs.Empty);
            return OperationResult.Ok("数据根目录已切换，所有数据已迁移到新位置。");
        }
        catch (Exception ex)
        {
            AppLog.Error("切换数据根目录失败", ex);
            return OperationResult.Fail($"切换数据根目录失败：{ex.Message}");
        }
    }

    private bool NormalizeSettings()
    {
        Settings.AppName = string.IsNullOrWhiteSpace(Settings.AppName)
            ? AppConstants.DefaultAppName
            : Settings.AppName.Trim();

        var menuCatalogMigrated = false;
        if (Settings.MenuCatalogVersion < AppConstants.CurrentMenuCatalogVersion)
        {
            // 老版本设置文件里没有 FTP / WebDAV；只补入新组件，不重新启用用户此前手动关闭的旧组件。
            Settings.EnabledServiceIds ??= [];
            foreach (var id in new[] { ComponentCatalog.FtpId, ComponentCatalog.WebDavId })
            {
                if (!Settings.EnabledServiceIds.Contains(id, StringComparer.OrdinalIgnoreCase))
                {
                    Settings.EnabledServiceIds.Add(id);
                }
            }

            Settings.MenuCatalogVersion = AppConstants.CurrentMenuCatalogVersion;
            menuCatalogMigrated = true;
        }

        Settings.EnabledServiceIds = NormalizeIdList(
            Settings.EnabledServiceIds,
            ComponentCatalog.Services.Where(item => item.IsAvailable).Select(item => item.Id));
        Settings.EnabledLanguageIds = NormalizeIdList(
            Settings.EnabledLanguageIds,
            LanguageMenuUnits.All.Where(item => item.IsAvailable).Select(item => item.Id));

        Settings.ServiceOrder = NormalizeOrder(
            Settings.ServiceOrder, ComponentCatalog.Services.Select(item => item.Id));
        Settings.LanguageOrder = NormalizeOrder(
            Settings.LanguageOrder, LanguageMenuUnits.All.Select(item => item.Id));

        // 配置文件可能被手动修改成不存在的枚举值，回退到默认保留时间。
        if (!Enum.IsDefined(Settings.ArchiveRetention))
        {
            Settings.ArchiveRetention = ArchiveRetentionPolicy.Keep30Days;
        }

        if (!Enum.IsDefined(Settings.CatalogSource))
        {
            Settings.CatalogSource = CatalogSourceKind.GitHub;
        }

        Settings.CustomCatalogLocation = (Settings.CustomCatalogLocation ?? string.Empty).Trim();
        Settings.GitHubProxyId = DownloadProxyCatalog.NormalizeId(Settings.GitHubProxyId);
        // 快捷启动只保存已安装服务记录的 Id；去重并清理空值，避免设置文件被手动改坏后显示异常。
        Settings.QuickLaunchServiceIds = (Settings.QuickLaunchServiceIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return menuCatalogMigrated;
    }

    /// <summary>
    /// 由数据根目录派生五个子目录，并尽量保证目录存在。
    /// 子目录创建失败只记录日志，不阻止应用启动。
    /// </summary>
    private void ApplyRuntimeDirectories()
    {
        TryCreateDirectory(ConfigDirectory, "配置目录");
        TryCreateDirectory(CacheDirectory, "缓存目录");
        TryCreateDirectory(LogDirectory, "日志目录");
        TryCreateDirectory(ServicesInstallRoot, "服务安装目录");
        TryCreateDirectory(LanguagesInstallRoot, "语言安装目录");
        TryCreateDirectory(FileServersRoot, "文件服务数据目录");

        AppLog.LogDirectory = LogDirectory;
    }

    private void SaveAllConfigFiles()
    {
        JsonFile.Save(SettingsFilePath, Settings);
        JsonFile.Save(InstalledServicesFilePath, InstalledServices);
        JsonFile.Save(InstalledLanguagesFilePath, InstalledLanguages);
        JsonFile.Save(RuntimeStateFilePath, RuntimeState);
    }

    private void RewritePathsAfterMove(string oldRoot, string newRoot)
    {
        foreach (var service in InstalledServices)
        {
            service.InstallPath = AppPaths.ReplaceRoot(service.InstallPath, oldRoot, newRoot);
        }

        foreach (var language in InstalledLanguages)
        {
            language.InstallPath = AppPaths.ReplaceRoot(language.InstallPath, oldRoot, newRoot);
        }

        RuntimeState.ActiveJavaPath = string.IsNullOrWhiteSpace(RuntimeState.ActiveJavaPath)
            ? RuntimeState.ActiveJavaPath
            : AppPaths.ReplaceRoot(RuntimeState.ActiveJavaPath, oldRoot, newRoot);
        RuntimeState.LastJavaBinPathInUserPath = string.IsNullOrWhiteSpace(RuntimeState.LastJavaBinPathInUserPath)
            ? RuntimeState.LastJavaBinPathInUserPath
            : AppPaths.ReplaceRoot(RuntimeState.LastJavaBinPathInUserPath, oldRoot, newRoot);
        RuntimeState.ActiveJavaScriptPath = string.IsNullOrWhiteSpace(RuntimeState.ActiveJavaScriptPath)
            ? RuntimeState.ActiveJavaScriptPath
            : AppPaths.ReplaceRoot(RuntimeState.ActiveJavaScriptPath, oldRoot, newRoot);
        RuntimeState.LastJavaScriptPathInUserPath = string.IsNullOrWhiteSpace(RuntimeState.LastJavaScriptPathInUserPath)
            ? RuntimeState.LastJavaScriptPathInUserPath
            : AppPaths.ReplaceRoot(RuntimeState.LastJavaScriptPathInUserPath, oldRoot, newRoot);
    }

    /// <summary>写入或清除 data-root.json。默认目录不需要指针。</summary>
    private static void UpdateDataRootPointer(string dataRoot)
    {
        try
        {
            if (AppPaths.PathsEqual(dataRoot, AppPaths.DefaultHomeDirectory))
            {
                FileSystemHelper.TryDeleteFile(AppPaths.DataRootPointerFilePath);
                return;
            }

            JsonFile.Save(
                AppPaths.DataRootPointerFilePath,
                new DataRootPointerPayload { DataRoot = dataRoot });
        }
        catch (Exception ex)
        {
            AppLog.Error("写入数据根目录指针失败", ex);
        }
    }

    /// <summary>data-root.json 的内容格式，与 AppPaths 启动时读取的字段一致。</summary>
    private sealed record DataRootPointerPayload
    {
        public string DataRoot { get; init; } = string.Empty;
    }

    private static string ResolveDataRoot()
    {
        var dataRoot = AppPaths.ResolveStartupDataRoot();
        try
        {
            Directory.CreateDirectory(dataRoot);

            // 指针内容等同于默认位置时不再需要指针文件。
            if (AppPaths.PathsEqual(dataRoot, AppPaths.DefaultHomeDirectory) &&
                File.Exists(AppPaths.DataRootPointerFilePath))
            {
                FileSystemHelper.TryDeleteFile(AppPaths.DataRootPointerFilePath);
            }

            return dataRoot;
        }
        catch (Exception ex)
        {
            AppLog.Error($"准备数据根目录失败：{dataRoot}", ex);
            return AppPaths.DefaultHomeDirectory;
        }
    }

    private static void TryCreateDirectory(string path, string label)
    {
        try
        {
            Directory.CreateDirectory(path);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"{label}无法创建：{path}，{ex.Message}");
        }
    }

    private void SaveInstalledServices()
    {
        try
        {
            JsonFile.Save(InstalledServicesFilePath, InstalledServices);
        }
        catch (Exception ex)
        {
            AppLog.Error("保存服务安装记录失败", ex);
        }
    }

    private void SaveInstalledLanguages()
    {
        try
        {
            JsonFile.Save(InstalledLanguagesFilePath, InstalledLanguages);
        }
        catch (Exception ex)
        {
            AppLog.Error("保存语言环境安装记录失败", ex);
        }
    }

    private static List<string> NormalizeIdList(IEnumerable<string>? values, IEnumerable<string> availableIds)
    {
        var allowed = availableIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (values ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id) && allowed.Contains(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<string> NormalizeOrder(IEnumerable<string>? values, IEnumerable<string> allIds)
    {
        var all = allIds.ToList();
        var allowed = all.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = (values ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id) && allowed.Contains(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var id in all.Where(id => !result.Contains(id, StringComparer.OrdinalIgnoreCase)))
        {
            result.Add(id);
        }

        return result;
    }

    private static bool ComponentSupportsId(string componentId) =>
        ComponentCatalog.SupportsId(componentId);
}
