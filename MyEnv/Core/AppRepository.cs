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
        // 升级到 MyEnvHome 布局时，先尝试迁移旧数据；迁移失败会自动回退到旧目录。
        LegacyLayoutMigrator.TryMigrate();

        DataRoot = ResolveDataRoot();
        Directory.CreateDirectory(DataRoot);
        Directory.CreateDirectory(ConfigDirectory);

        // 先指向实际数据目录，保证后面读取损坏 JSON 时的错误日志也写到当前数据根目录，
        // 而不是在默认 MyEnvHome 下提前创建 logs，导致以后切回默认目录时目标非空。
        AppLog.LogDirectory = LogDirectory;

        Settings = JsonFile.Load<AppSettings>(SettingsFilePath) ?? new AppSettings();
        NormalizeSettings();
        ApplyRuntimeDirectories();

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
            string? pointerBackup = null;

            // 切回默认目录时，默认 MyEnvHome 里可能只剩下 data-root.json 指针。
            // 先备份并删除指针，迁移失败时再恢复，避免目标目录非空导致移动失败。
            if (targetIsDefaultRoot && Directory.Exists(target))
            {
                var entries = Directory
                    .EnumerateFileSystemEntries(target)
                    .Where(entry => !AppPaths.PathsEqual(entry, AppPaths.DataRootPointerFilePath))
                    .ToList();

                if (entries.Count > 0)
                {
                    return OperationResult.Fail(
                        $"默认数据目录中还有其他文件，无法直接切回：{target}。请先手动清理该目录。");
                }

                if (File.Exists(AppPaths.DataRootPointerFilePath))
                {
                    pointerBackup = await File.ReadAllTextAsync(
                        AppPaths.DataRootPointerFilePath, cancellationToken);
                    File.Delete(AppPaths.DataRootPointerFilePath);
                }
            }

            SaveAllConfigFiles();

            try
            {
                await DataRootMigrator.MoveAsync(oldRoot, target, cancellationToken);
            }
            catch
            {
                RestoreDataRootPointer(pointerBackup);
                throw;
            }

            DataRoot = target;

            // 整棵树一起移动，安装记录里的绝对路径需要跟着改写；
            // 就地导入（IsInPlace）的路径不在数据根目录内，保持原样。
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

    private void NormalizeSettings()
    {
        Settings.AppName = string.IsNullOrWhiteSpace(Settings.AppName)
            ? AppConstants.DefaultAppName
            : Settings.AppName.Trim();

        Settings.EnabledServiceIds = NormalizeIdList(
            Settings.EnabledServiceIds,
            ComponentCatalog.Services.Where(item => item.IsAvailable).Select(item => item.Id));
        Settings.EnabledLanguageIds = NormalizeIdList(
            Settings.EnabledLanguageIds,
            ComponentCatalog.Languages.Where(item => item.IsAvailable).Select(item => item.Id));

        Settings.ServiceOrder = NormalizeOrder(
            Settings.ServiceOrder, ComponentCatalog.Services.Select(item => item.Id));
        Settings.LanguageOrder = NormalizeOrder(
            Settings.LanguageOrder, ComponentCatalog.Languages.Select(item => item.Id));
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
    }

    /// <summary>写入或清除 data-root.json。默认目录不需要指针。</summary>
    private static void UpdateDataRootPointer(string dataRoot)
    {
        try
        {
            // 数据根目录内部不应该残留指针文件（默认根目录整体搬走时会带过去）。
            var strayPointer = Path.Combine(dataRoot, AppConstants.DataRootPointerFileName);
            if (File.Exists(strayPointer))
            {
                File.Delete(strayPointer);
            }

            if (AppPaths.PathsEqual(dataRoot, AppPaths.DefaultHomeDirectory))
            {
                if (File.Exists(AppPaths.DataRootPointerFilePath))
                {
                    File.Delete(AppPaths.DataRootPointerFilePath);
                }

                return;
            }

            Directory.CreateDirectory(AppPaths.DefaultHomeDirectory);
            JsonFile.Save(
                AppPaths.DataRootPointerFilePath,
                new DataRootLocation { DataRoot = dataRoot });
        }
        catch (Exception ex)
        {
            AppLog.Error("写入数据根目录指针失败", ex);
        }
    }

    private static void RestoreDataRootPointer(string? pointerContent)
    {
        if (pointerContent is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(AppPaths.DefaultHomeDirectory);
            File.WriteAllText(AppPaths.DataRootPointerFilePath, pointerContent);
        }
        catch (Exception ex)
        {
            AppLog.Error("恢复数据根目录指针失败", ex);
        }
    }

    private static string ResolveDataRoot()
    {
        try
        {
            if (File.Exists(AppPaths.DataRootPointerFilePath))
            {
                var pointer = JsonFile.Load<DataRootLocation>(AppPaths.DataRootPointerFilePath);
                if (pointer is not null && !string.IsNullOrWhiteSpace(pointer.DataRoot))
                {
                    var dataRoot = AppPaths.NormalizeDirectory(pointer.DataRoot);
                    Directory.CreateDirectory(dataRoot);
                    return dataRoot;
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Error($"读取数据根目录指针失败：{AppPaths.DataRootPointerFilePath}", ex);
        }

        // 旧版允许单独修改配置目录，这个信息无法完整映射到单一数据根目录模型；
        // 这里保留提示，便于用户手动把旧配置复制回 MyEnvHome/config。
        if (File.Exists(AppPaths.LegacyConfigPointerFilePath))
        {
            AppLog.Warn("检测到旧版 config-location.json，当前版本改为单一数据根目录，旧配置目录指针不再生效。");
        }

        return AppPaths.DefaultHomeDirectory;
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
        ComponentCatalog.Find(componentId) is not null;

    private sealed class DataRootLocation
    {
        public string DataRoot { get; set; } = string.Empty;
    }
}
