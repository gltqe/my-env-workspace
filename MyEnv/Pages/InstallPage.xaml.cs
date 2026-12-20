using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MyEnv.Core;
using MyEnv.Dialogs;
using MyEnv.Models;
using MyEnv.Services;
using MyEnv.ViewModels;

namespace MyEnv.Pages;

/// <summary>
/// 安装页：列出在线版本清单中该组件支持的版本，安装包始终通过下载获得。
/// 安装任务交给 InstallJobManager 持有，因此离开本页不会中断下载，下载完成后也会自动解压并写入安装记录。
/// 同一个组件可以同时安装多个版本，每个版本单独暂停 / 继续 / 取消。
/// </summary>
public sealed partial class InstallPage : Page, IComponentPage
{
    private readonly AppHost _host;

    // 当前组件的全部版本行；筛选、分页只改变 _visibleItems，不丢弃进度和安装状态。
    private readonly ObservableCollection<InstallVersionItem> _items = [];

    // 当前页实际显示在 ItemsControl 中的版本行。
    private readonly ObservableCollection<InstallVersionItem> _visibleItems = [];

    private readonly Queue<InstallJob> _activationQueue = [];

    private ComponentDefinition? _definition;
    private bool _isSubscribedToJobs;
    private bool _isSubscribedToCatalog;
    private bool _isActivationPromptOpen;

    // 版本列表分页状态：只在支持版本超过一页时启用。
    private int _currentPage = 1;
    private int _pageCount = 1;

    // 防止用户连续点击安装按钮时重复弹出设置对话框或重复启动任务。
    private bool _isStartingInstall;

    public string ComponentId { get; private set; } = ComponentCatalog.NginxId;

    public InstallPage()
    {
        InitializeComponent();

        _host = AppHost.Current
            ?? throw new InvalidOperationException("应用尚未完成初始化。");

        VersionItems.ItemsSource = _visibleItems;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        if (e.Parameter is InstallPageParameter parameter)
        {
            ComponentId = parameter.ComponentId;
        }

        _definition = ComponentCatalog.Find(ComponentId);
        if (_definition is null || !_definition.IsAvailable ||
            ComponentCatalog.IsFileServer(_definition.Id))
        {
            PageTitleText.Text = "安装新版本";
            PageSubtitleText.Text = "该组件暂未支持安装。";
            OfficialSiteLink.Visibility = Visibility.Collapsed;
            VersionStatePanel.Visibility = Visibility.Visible;
            VersionStateText.Text = "该组件暂未支持安装。";
            var availableNames = string.Join(
                "、",
                ComponentCatalog.All
                    .Where(item => item.IsAvailable && !ComponentCatalog.IsFileServer(item.Id))
                    .Select(item => item.DisplayName));
            App.ShowToast($"当前版本只支持安装 {availableNames}。", InfoBarSeverity.Warning);
            return;
        }

        PageTitleText.Text = $"安装 {_definition.DisplayName}";
        PageSubtitleText.Text = _definition.Description;
        UpdatePageHeader();
        UpdateCatalogStatus();
        SubscribeJobEvents();
        SubscribeCatalogEvents();
        LoadVersions(resetPage: true);

        if (_host.CatalogService.Current is null && !_host.CatalogService.IsRefreshing)
        {
            _ = _host.CatalogService.RefreshAsync();
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);

        // 只取消界面订阅，不取消安装任务：下载和安装由 InstallJobManager 在后台继续。
        UnsubscribeJobEvents();
        UnsubscribeCatalogEvents();
    }

    // ------------------------------------------------------------ 页面头部与清单状态

    /// <summary>显示当前组件图标、官网入口，图标缺失时退回字体图标。</summary>
    private void UpdatePageHeader()
    {
        if (_definition is null)
        {
            return;
        }

        var iconImage = ComponentIcon.CreateImageSource(_definition.IconSource);
        PageIconImage.Source = iconImage;
        PageIconImage.Visibility = iconImage is null ? Visibility.Collapsed : Visibility.Visible;
        PageIconGlyph.Glyph = _definition.Glyph;
        PageIconGlyph.Visibility = iconImage is null ? Visibility.Visible : Visibility.Collapsed;

        if (!string.IsNullOrWhiteSpace(_definition.DownloadPageUrl))
        {
            OfficialSiteLink.Content = "访问官网";
            OfficialSiteLink.Visibility = Visibility.Visible;
            ToolTipService.SetToolTip(OfficialSiteLink, _definition.DownloadPageUrl);
        }
        else
        {
            OfficialSiteLink.Visibility = Visibility.Collapsed;
        }
    }

    private void OfficialSiteLink_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_definition?.DownloadPageUrl))
        {
            FileSystemHelper.OpenUrl(_definition.DownloadPageUrl);
        }
    }

    private void SubscribeCatalogEvents()
    {
        if (_isSubscribedToCatalog)
        {
            return;
        }

        _isSubscribedToCatalog = true;
        _host.CatalogService.StateChanged += OnCatalogStateChanged;
    }

    private void UnsubscribeCatalogEvents()
    {
        if (!_isSubscribedToCatalog)
        {
            return;
        }

        _isSubscribedToCatalog = false;
        _host.CatalogService.StateChanged -= OnCatalogStateChanged;
    }

    private void OnCatalogStateChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_isSubscribedToCatalog || _definition is null)
            {
                return;
            }

            UpdateCatalogStatus();
            LoadVersions(resetPage: false);
        });
    }

    /// <summary>刷新版本清单或源信息变化时更新顶部状态区。</summary>
    private void UpdateCatalogStatus()
    {
        if (CatalogSourceText is null || CatalogStateText is null)
        {
            return;
        }

        var service = _host.CatalogService;
        var location = service.ActiveLocation;
        var snapshot = service.Current;
        var source = snapshot?.Source ?? location;

        CatalogSourceText.Text = source is null
            ? "版本清单 · 未配置来源"
            : $"版本清单 · {source.DisplayName}";

        if (snapshot is null)
        {
            CatalogStateText.Text = service.IsRefreshing
                ? "正在获取在线版本清单…"
                : "尚未获取到可用的版本清单。";
        }
        else
        {
            var provenance = snapshot.Provenance switch
            {
                CatalogProvenance.Remote => "网络获取",
                CatalogProvenance.LocalFile => "本地文件",
                CatalogProvenance.Cache => "本地缓存",
                _ => "未知"
            };
            CatalogStateText.Text = $"{provenance} · 更新时间 {snapshot.FetchedAt.ToLocalTime():yyyy-MM-dd HH:mm}";
        }

        CatalogRefreshRing.IsActive = service.IsRefreshing;
        CatalogRefreshRing.Visibility = service.IsRefreshing ? Visibility.Visible : Visibility.Collapsed;
        RefreshCatalogButton.IsEnabled = !service.IsRefreshing && location is not null;

        var error = service.LastError;
        CatalogErrorText.Text = error ?? string.Empty;
        CatalogErrorText.Visibility = string.IsNullOrWhiteSpace(error)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private async void RefreshCatalogButton_Click(object sender, RoutedEventArgs e)
    {
        var result = await _host.CatalogService.RefreshAsync();
        if (result.Success)
        {
            App.ShowToast(result.Message);
        }
        else
        {
            App.ShowToast(result.Message, InfoBarSeverity.Error);
        }
    }

    private void CatalogSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        // 清单来源与 GitHub 代理都在设置页的“下载配置”分类中，直接跳转到该分类。
        App.Shell?.NavigateToSettings(SettingsSection.Download);
    }

    // ------------------------------------------------------------ 版本列表

    /// <summary>
    /// 按当前清单快照重建版本行。热刷新时 resetPage 为 false，
    /// 保留搜索词、筛选和页码，页码越界会自动收敛。
    /// </summary>
    private void LoadVersions(bool resetPage)
    {
        _items.Clear();

        if (_definition is null)
        {
            RefreshVisibleItems(resetPage: true);
            return;
        }

        var settings = _host.Repository.Settings;
        foreach (var version in _host.CatalogService.GetVersions(_definition.Id))
        {
            var item = new InstallVersionItem(version)
            {
                IsInstalled = _host.Repository.IsVersionInstalled(_definition.Id, version.Version)
            };
            item.DownloadHostText = DescribeDownloadAddress(version, settings);
            UpdateItemSettings(item);
            _items.Add(item);
        }

        // 任务可能对应清单已下架的版本，恢复任务时会补行并合并进来。
        RestoreRunningJobs();
        RefreshAllInstalledHint();
        RefreshVisibleItems(resetPage: resetPage);
    }

    private static string DescribeDownloadAddress(SupportedVersion version, AppSettings settings)
    {
        try
        {
            var resolved = DownloadUrlResolver.Resolve(version.DownloadUrl, settings);
            return $"下载：{resolved.DisplayName}";
        }
        catch
        {
            return string.Empty;
        }
    }

    // ------------------------------------------------------------ 版本筛选与分页

    private void VersionSearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) =>
        RefreshVisibleItems(resetPage: true);

    private void VersionFilter_Changed(object sender, RoutedEventArgs e) =>
        RefreshVisibleItems(resetPage: true);

    private void PreviousPageButton_Click(object sender, RoutedEventArgs e)
    {
        _currentPage--;
        RefreshVisibleItems();
    }

    private void NextPageButton_Click(object sender, RoutedEventArgs e)
    {
        _currentPage++;
        RefreshVisibleItems();
    }

    /// <summary>
    /// 根据搜索词和安装状态筛选全部版本，再按当前页号截取要显示的 5 条。
    /// 两个安装状态都不勾选或都勾选时表示不筛选；只勾选一个时按该状态过滤。
    /// </summary>
    private void RefreshVisibleItems(bool resetPage = false)
    {
        if (_definition is null)
        {
            return;
        }

        if (_items.Count == 0)
        {
            VersionToolbar.Visibility = Visibility.Collapsed;
            AllInstalledHintText.Visibility = Visibility.Collapsed;
            NoMatchHintText.Visibility = Visibility.Collapsed;
            ReplaceVisibleItems([]);
            UpdateVersionState();
            return;
        }

        VersionStatePanel.Visibility = Visibility.Collapsed;
        var pageSize = AppConstants.InstallVersionPageSize;
        var enablePagination = _items.Count > pageSize;
        VersionToolbar.Visibility = enablePagination ? Visibility.Visible : Visibility.Collapsed;

        if (!enablePagination)
        {
            _currentPage = 1;
            _pageCount = 1;
            ReplaceVisibleItems(_items);
            NoMatchHintText.Visibility = Visibility.Collapsed;
            return;
        }

        IEnumerable<InstallVersionItem> filtered = _items;

        var keyword = VersionSearchBox.Text.Trim();
        if (keyword.Length > 0)
        {
            filtered = filtered.Where(item =>
                item.VersionNumber.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        var showInstalled = InstalledFilterCheckBox.IsChecked == true;
        var showNotInstalled = NotInstalledFilterCheckBox.IsChecked == true;
        if (showInstalled != showNotInstalled)
        {
            filtered = showInstalled
                ? filtered.Where(item => item.IsInstalled)
                : filtered.Where(item => !item.IsInstalled);
        }

        var filteredItems = filtered.ToList();
        _pageCount = Math.Max(1, (filteredItems.Count + pageSize - 1) / pageSize);
        if (resetPage)
        {
            _currentPage = 1;
        }

        _currentPage = Math.Clamp(_currentPage, 1, _pageCount);
        ReplaceVisibleItems(
            filteredItems.Skip((_currentPage - 1) * pageSize).Take(pageSize));

        NoMatchHintText.Visibility = filteredItems.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        VersionCountText.Text = $"共 {filteredItems.Count} 个版本";
        PageInfoText.Text = $"第 {_currentPage} / {_pageCount} 页";
        PreviousPageButton.IsEnabled = _currentPage > 1;
        NextPageButton.IsEnabled = _currentPage < _pageCount;
    }

    private void ReplaceVisibleItems(IEnumerable<InstallVersionItem> items)
    {
        _visibleItems.Clear();
        foreach (var item in items)
        {
            _visibleItems.Add(item);
        }
    }

    private bool IsMySql =>
        _definition is not null &&
        string.Equals(_definition.Id, ComponentCatalog.MysqlId, StringComparison.OrdinalIgnoreCase);

    private bool IsPostgreSql =>
        _definition is not null &&
        string.Equals(_definition.Id, ComponentCatalog.PostgreSqlId, StringComparison.OrdinalIgnoreCase);

    private bool IsJava =>
        _definition is not null &&
        ComponentCatalog.IsJavaLanguageId(_definition.Id);

    private bool IsJavaScript =>
        _definition is not null &&
        string.Equals(_definition.Id, ComponentCatalog.JavaScriptId, StringComparison.OrdinalIgnoreCase);

    /// <summary>数据库组件都需要确认安装路径和管理员密码，共用同一套安装设置流程。</summary>
    private bool IsDatabase => IsMySql || IsPostgreSql;

    /// <summary>当前数据库组件是否允许该安装路径。PostgreSQL 全部版本都要求 ASCII。</summary>
    private bool IsPathSupportedForCurrentComponent(string version, string path) =>
        IsPostgreSql
            ? PostgreSqlService.IsPathSupported(version, path)
            : MySqlService.IsPathSupported(version, path);

    private string BuildUnsupportedPathMessageForCurrentComponent(string version, string path) =>
        IsPostgreSql
            ? PostgreSqlService.BuildUnsupportedPathMessage(version, path)
            : MySqlService.BuildUnsupportedPathMessage(version, path);

    private string CurrentDatabaseProductName =>
        _definition?.DisplayName ?? (IsPostgreSql ? "PostgreSQL" : "MySQL");

    // ------------------------------------------------------------ 数据库安装设置（按版本）

    /// <summary>
    /// 确认 MySQL / PostgreSQL 的安装目录。
    /// 安装时如果默认安装目录包含中文，会让用户选择“更换目录 / 迁移 MyEnvHome / 仍然继续”，
    /// 不会强制阻断安装。返回值中的字符串是自定义安装目录，null 表示使用默认目录；
    /// ExecutableRelocationScheduled 表示已经安排“安装完成后退出并迁移 MyEnv.exe”。
    /// </summary>
    private async Task<(bool Proceed, string? InstallDirectory, bool ExecutableRelocationScheduled)>
        ResolveDatabaseInstallDirectoryAsync(SupportedVersion version)
    {
        if (_definition is null)
        {
            return (false, null, false);
        }

        var defaultInstallPath = _host.Repository.GetServiceInstallPath(_definition, version);
        if (IsPathSupportedForCurrentComponent(version.Version, defaultInstallPath))
        {
            return (true, null, false);
        }

        var pathDialog = new AsciiInstallPathDialog(
            _definition.DisplayName,
            version.Version,
            defaultInstallPath,
            _host.Repository.DataRoot)
        {
            XamlRoot = XamlRoot
        };

        if (await pathDialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return (false, null, false);
        }

        switch (pathDialog.Choice)
        {
            case AsciiInstallPathChoice.CustomDirectory:
                return (true, pathDialog.CustomInstallDirectory, false);

            case AsciiInstallPathChoice.MigrateDataRoot:
                var newDataRoot = pathDialog.NewDataRoot;
                if (string.IsNullOrWhiteSpace(newDataRoot))
                {
                    return (false, null, false);
                }

                // 复选框默认勾选，用户可能没有注意。再确认一次，并允许改为只迁移数据；
                // 取消则终止整个安装，避免用户以为没有勾选却把程序搬走。
                var moveExecutable = pathDialog.MoveExecutable;
                if (moveExecutable)
                {
                    var executableDialog = new SyncExecutableMigrationDialog(
                        newDataRoot,
                        SyncExecutableMigrationScenario.Install)
                    {
                        XamlRoot = XamlRoot
                    };

                    var executableChoice = await executableDialog.ShowAsync();
                    if (executableChoice == ContentDialogResult.None)
                    {
                        return (false, null, false);
                    }

                    moveExecutable = executableChoice == ContentDialogResult.Primary;
                }

                // 迁移会移动整棵 MyEnvHome，运行中的服务和活动安装任务由 DataRootManager 统一拦截。
                // exe 不会立刻移动，而是在本次安装结束、应用退出后由辅助进程完成。
                var dataRootAccess = _host.DataRootManager.CheckAccess(newDataRoot, moveExecutable);
                if (await ElevationService.EnsureAccessAsync(
                        dataRootAccess,
                        "迁移数据根目录失败",
                        XamlRoot) != AccessDecision.Proceed)
                {
                    return (false, null, false);
                }

                ShowInfoBar(
                    moveExecutable
                        ? "正在迁移 MyEnvHome，并准备在安装完成后迁移 MyEnv.exe，请稍候…"
                        : "正在迁移 MyEnvHome 数据根目录，请稍候…",
                    InfoBarSeverity.Informational);

                var outcome = await _host.DataRootManager.ChangeAsync(
                    newDataRoot,
                    moveExecutable,
                    $"{_definition.DisplayName} {version.Version}");

                if (!outcome.Success)
                {
                    ShowInfoBar(outcome.Message, InfoBarSeverity.Error);
                    return (false, null, false);
                }

                // 警告（例如 Java 环境需要重新激活）和 exe 迁移提示要一起显示，避免互相覆盖。
                var migrationMessages = new List<string>();
                if (!string.IsNullOrWhiteSpace(outcome.Warning))
                {
                    migrationMessages.Add(outcome.Warning);
                }

                if (outcome.ExecutableRelocationScheduled)
                {
                    // 安装先继续；安装成功结束后会自动退出并重启，由辅助进程完成 exe 迁移。
                    migrationMessages.Add(
                        "数据目录已迁移，可以继续安装。本次安装完成后应用会自动重启，以完成 MyEnv.exe 迁移。");
                }

                if (migrationMessages.Count > 0)
                {
                    ShowInfoBar(
                        string.Join(Environment.NewLine, migrationMessages),
                        string.IsNullOrWhiteSpace(outcome.Warning)
                            ? InfoBarSeverity.Success
                            : InfoBarSeverity.Warning);
                }

                // 迁移后默认安装目录已经变成新位置，这里再校验一次，避免版本号本身包含非 ASCII 字符。
                var migratedPath = _host.Repository.GetServiceInstallPath(_definition, version);
                if (!IsPathSupportedForCurrentComponent(version.Version, migratedPath))
                {
                    ShowInfoBar(
                        BuildUnsupportedPathMessageForCurrentComponent(version.Version, migratedPath),
                        InfoBarSeverity.Error);
                    return (false, null, false);
                }

                return (true, null, outcome.ExecutableRelocationScheduled);

            default:
                // 用户明确选择继续使用当前目录：不阻断，初始化阶段会给出具体错误。
                return (true, null, false);
        }
    }

    /// <summary>
    /// 得到本次安装使用的 MySQL 选项。
    /// 该版本已经保存过设置、且端口仍然可用时直接复用，不再弹出对话框；
    /// 只有首次安装、或保存的端口已被占用时才需要用户确认。
    /// </summary>
    private async Task<(bool Success, MySqlInstallOptions? Options)> ResolveMySqlInstallOptionsAsync(
        SupportedVersion version,
        bool requiresInitialization,
        string? customInstallDirectory)
    {
        if (!IsMySql)
        {
            return (true, null);
        }

        var draft = _host.MySqlSetupDrafts.Load(version.Version);
        var suggestedPort = await SuggestDatabasePortAsync(version.Version);

        // SuggestMySqlPortAsync 在保存的端口仍然可用时会原样返回；
        // 返回值不同说明端口被其他程序或版本占用，必须让用户确认新的端口。
        var savedPortUnavailable = draft.Exists &&
                                   draft.Port is int savedPort &&
                                   suggestedPort != savedPort;

        if (draft.Exists && !savedPortUnavailable)
        {
            var (passwordReady, password) = await EnsureMySqlPasswordAsync(
                version.Version,
                requiresInitialization,
                draft);
            if (!passwordReady)
            {
                return (false, null);
            }

            return (true, new MySqlInstallOptions
            {
                Port = draft.Port,
                RootPassword = password,
                RootAccessScope = draft.RootAccessScope,
                InstallDirectory = customInstallDirectory
            });
        }

        var warning = savedPortUnavailable
            ? $"该版本保存的端口 {draft.Port} 已被其他程序或版本占用，" +
              (suggestedPort is int freePort
                  ? $"已为你预选空闲端口 {freePort}。"
                  : "暂时没有找到空闲端口，请手动填写。")
            : null;

        return await PromptMySqlInstallOptionsAsync(
            version,
            requiresInitialization,
            customInstallDirectory,
            warning);
    }

    /// <summary>
    /// 弹出该版本的初始化设置对话框；确认后保存草稿，并返回本次安装捕获的选项。
    /// 密码留空时在这里生成并展示，避免安装完成后用户拿不到实际密码。
    /// </summary>
    private async Task<(bool Success, MySqlInstallOptions? Options)> PromptMySqlInstallOptionsAsync(
        SupportedVersion version,
        bool requiresInitialization,
        string? customInstallDirectory,
        string? portWarning)
    {
        if (_definition is null)
        {
            return (false, null);
        }

        var draft = _host.MySqlSetupDrafts.Load(version.Version);
        var suggestedPort = await SuggestDatabasePortAsync(version.Version);
        var dialog = new DatabaseInstallSettingsDialog(
            CreateMySqlInstallDialogContext(
                version,
                requiresInitialization,
                draft,
                portWarning,
                suggestedPort),
            MySqlService.ValidatePassword)
        {
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return (false, null);
        }

        var port = dialog.Port;
        var password = dialog.Password;
        var scope = dialog.AllowAnyHost
            ? MySqlRootAccessScope.AnyHost
            : MySqlRootAccessScope.LocalOnly;
        _host.MySqlSetupDrafts.Save(version.Version, port, scope, password);

        if (requiresInitialization && string.IsNullOrEmpty(password))
        {
            var (passwordReady, generatedPassword) = await EnsureMySqlPasswordAsync(
                version.Version,
                requiresInitialization: true,
                _host.MySqlSetupDrafts.Load(version.Version));
            if (!passwordReady)
            {
                return (false, null);
            }

            password = generatedPassword;
        }

        return (true, new MySqlInstallOptions
        {
            Port = port,
            RootPassword = password,
            RootAccessScope = scope,
            InstallDirectory = customInstallDirectory
        });
    }

    /// <summary>
    /// 得到本次安装使用的 PostgreSQL 选项。
    /// 保存过设置且端口仍然可用时直接复用，否则让用户确认端口、超级用户名、密码和连接范围。
    /// </summary>
    private async Task<(bool Success, PostgreSqlInstallOptions? Options)>
        ResolvePostgreSqlInstallOptionsAsync(
            SupportedVersion version,
            bool requiresInitialization,
            string? customInstallDirectory)
    {
        if (!IsPostgreSql)
        {
            return (true, null);
        }

        var draft = _host.PostgreSqlSetupDrafts.Load(version.Version);
        var suggestedPort = await SuggestDatabasePortAsync(version.Version);
        var savedPortUnavailable = draft.Exists &&
                                   draft.Port is int savedPort &&
                                   suggestedPort != savedPort;

        if (draft.Exists && !savedPortUnavailable)
        {
            var (passwordReady, password) = await EnsurePostgreSqlPasswordAsync(
                version.Version,
                requiresInitialization,
                draft);
            if (!passwordReady)
            {
                return (false, null);
            }

            return (true, new PostgreSqlInstallOptions
            {
                SuperUserName = draft.SuperUserName,
                Port = draft.Port,
                PostgresPassword = password,
                AccessScope = draft.AccessScope,
                InstallDirectory = customInstallDirectory
            });
        }

        var warning = savedPortUnavailable
            ? $"该版本保存的端口 {draft.Port} 已被其他程序或版本占用，" +
              (suggestedPort is int freePort
                  ? $"已为你预选空闲端口 {freePort}。"
                  : "暂时没有找到空闲端口，请手动填写。")
            : null;

        return await PromptPostgreSqlInstallOptionsAsync(
            version,
            requiresInitialization,
            customInstallDirectory,
            warning);
    }

    /// <summary>
    /// 弹出 PostgreSQL 该版本的初始化设置对话框；确认后保存草稿，并返回本次安装捕获的选项。
    /// 密码留空时在这里生成并展示，避免安装完成后用户拿不到实际密码。
    /// </summary>
    private async Task<(bool Success, PostgreSqlInstallOptions? Options)>
        PromptPostgreSqlInstallOptionsAsync(
            SupportedVersion version,
            bool requiresInitialization,
            string? customInstallDirectory,
            string? portWarning)
    {
        if (_definition is null)
        {
            return (false, null);
        }

        var draft = _host.PostgreSqlSetupDrafts.Load(version.Version);
        var suggestedPort = await SuggestDatabasePortAsync(version.Version);
        var dialog = new DatabaseInstallSettingsDialog(
            CreatePostgreSqlInstallDialogContext(
                version,
                requiresInitialization,
                draft,
                portWarning,
                suggestedPort),
            PostgreSqlService.ValidatePassword)
        {
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return (false, null);
        }

        var port = dialog.Port;
        var password = dialog.Password;
        var superUserName = PostgreSqlService.NormalizeSuperUserName(dialog.SuperUserName);
        var scope = dialog.AllowAnyHost
            ? PostgreSqlAccessScope.AnyHost
            : PostgreSqlAccessScope.LocalOnly;
        _host.PostgreSqlSetupDrafts.Save(
            version.Version,
            superUserName,
            port,
            scope,
            password);

        if (requiresInitialization && string.IsNullOrEmpty(password))
        {
            var (passwordReady, generatedPassword) = await EnsurePostgreSqlPasswordAsync(
                version.Version,
                requiresInitialization: true,
                _host.PostgreSqlSetupDrafts.Load(version.Version));
            if (!passwordReady)
            {
                return (false, null);
            }

            password = generatedPassword;
        }

        return (true, new PostgreSqlInstallOptions
        {
            SuperUserName = superUserName,
            Port = port,
            PostgresPassword = password,
            AccessScope = scope,
            InstallDirectory = customInstallDirectory
        });
    }

    /// <summary>
    /// 版本行内“设置”按钮：只保存设置，不开始安装。
    /// 返回 true 表示设置已保存，调用方需要刷新该行的摘要。
    /// </summary>
    private async Task<bool> EditVersionSettingsAsync(SupportedVersion version)
    {
        if (_definition is null)
        {
            return false;
        }

        if (IsMySql)
        {
            var draft = _host.MySqlSetupDrafts.Load(version.Version);
            var suggestedPort = await SuggestDatabasePortAsync(version.Version);

            // 这里只是保存设置，不会立即安装，所以端口原样显示用户上次保存的值。
            // 如果它刚好被占用，只给出提示，不能悄悄换成别的端口，否则用户会以为设置丢了。
            var portWarning = draft.Exists &&
                              draft.Port is int savedPort &&
                              suggestedPort != savedPort
                ? $"该版本保存的端口 {savedPort} 当前被占用（可能是另一个 MySQL 实例）。"
                  + "这里仍按保存值显示；点击安装时会重新检查，并让你确认可用端口。"
                : null;

            var dialog = new DatabaseInstallSettingsDialog(
                CreateMySqlInstallDialogContext(
                    version,
                    requiresInitialization: true,
                    draft,
                    portWarning,
                    suggestedPort: draft.Port,
                    settingsOnly: true),
                MySqlService.ValidatePassword)
            {
                XamlRoot = XamlRoot
            };

            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return false;
            }

            _host.MySqlSetupDrafts.Save(
                version.Version,
                dialog.Port,
                dialog.AllowAnyHost ? MySqlRootAccessScope.AnyHost : MySqlRootAccessScope.LocalOnly,
                dialog.Password);
            return true;
        }

        if (IsPostgreSql)
        {
            var draft = _host.PostgreSqlSetupDrafts.Load(version.Version);
            var suggestedPort = await SuggestDatabasePortAsync(version.Version);
            var portWarning = draft.Exists &&
                              draft.Port is int savedPort &&
                              suggestedPort != savedPort
                ? $"该版本保存的端口 {savedPort} 当前被占用（可能是另一个 PostgreSQL 实例）。"
                  + "这里仍按保存值显示；点击安装时会重新检查，并让你确认可用端口。"
                : null;

            var dialog = new DatabaseInstallSettingsDialog(
                CreatePostgreSqlInstallDialogContext(
                    version,
                    requiresInitialization: true,
                    draft,
                    portWarning,
                    suggestedPort: draft.Port,
                    settingsOnly: true),
                PostgreSqlService.ValidatePassword)
            {
                XamlRoot = XamlRoot
            };

            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return false;
            }

            _host.PostgreSqlSetupDrafts.Save(
                version.Version,
                PostgreSqlService.NormalizeSuperUserName(dialog.SuperUserName),
                dialog.Port,
                dialog.AllowAnyHost
                    ? PostgreSqlAccessScope.AnyHost
                    : PostgreSqlAccessScope.LocalOnly,
                dialog.Password);
            return true;
        }

        return false;
    }

    /// <summary>
    /// 确保首次初始化有 root 密码：草稿里有密码就直接用；
    /// 没有时生成强密码并弹窗让用户复制，确认后写回该版本的草稿。
    /// </summary>
    private async Task<(bool Success, string Password)> EnsureMySqlPasswordAsync(
        string version,
        bool requiresInitialization,
        MySqlSetupDraftSnapshot draft)
    {
        if (!requiresInitialization)
        {
            return (true, string.Empty);
        }

        if (draft.HasPassword)
        {
            return (true, draft.RootPassword);
        }

        var password = MySqlService.GenerateDefaultPassword();
        var passwordDialog = new GeneratedPasswordDialog(
            CurrentDatabaseProductName,
            version,
            password,
            "root")
        {
            XamlRoot = XamlRoot
        };

        if (await passwordDialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return (false, string.Empty);
        }

        _host.MySqlSetupDrafts.Save(version, draft.Port, draft.RootAccessScope, password);
        return (true, password);
    }

    /// <summary>
    /// 确保首次初始化有超级用户密码：草稿里有密码就直接用；
    /// 没有时生成强密码并弹窗让用户复制，确认后写回该版本的草稿。
    /// </summary>
    private async Task<(bool Success, string Password)> EnsurePostgreSqlPasswordAsync(
        string version,
        bool requiresInitialization,
        PostgreSqlSetupDraftSnapshot draft)
    {
        if (!requiresInitialization)
        {
            return (true, string.Empty);
        }

        if (draft.HasPassword)
        {
            return (true, draft.PostgresPassword);
        }

        var password = PostgreSqlService.GenerateDefaultPassword();
        var passwordDialog = new GeneratedPasswordDialog(
            CurrentDatabaseProductName,
            version,
            password,
            draft.SuperUserName)
        {
            XamlRoot = XamlRoot
        };

        if (await passwordDialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return (false, string.Empty);
        }

        _host.PostgreSqlSetupDrafts.Save(
            version,
            draft.SuperUserName,
            draft.Port,
            draft.AccessScope,
            password);
        return (true, password);
    }

    /// <summary>把某个数据库版本保存的设置同步到版本行的摘要。</summary>
    private void UpdateItemSettings(InstallVersionItem item)
    {
        if (!IsDatabase)
        {
            item.UpdateMySqlSettings(null);
            return;
        }

        // 已安装的版本以安装记录里的端口为准：设置里留空端口时由安装器自动分配，
        // 只有安装记录才知道最终用的是哪个端口。
        var installedService = _host.Repository.GetInstalledServices(ComponentId)
            .FirstOrDefault(service =>
                string.Equals(service.Version, item.VersionNumber, StringComparison.OrdinalIgnoreCase));

        if (IsPostgreSql)
        {
            item.UpdatePostgreSqlSettings(
                _host.PostgreSqlSetupDrafts.Load(item.VersionNumber),
                installedService?.Port,
                installedService is null
                    ? null
                    : PostgreSqlService.GetSuperUserName(installedService));
            return;
        }

        item.UpdateMySqlSettings(
            _host.MySqlSetupDrafts.Load(item.VersionNumber),
            installedService?.Port);
    }

    private DatabaseInstallDialogContext CreateMySqlInstallDialogContext(
        SupportedVersion version,
        bool requiresInitialization,
        MySqlSetupDraftSnapshot draft,
        string? portWarning,
        int? suggestedPort = null,
        bool settingsOnly = false)
    {
        var savedAt = draft.UpdatedAt is DateTimeOffset time
            ? $"保存于 {time.ToLocalTime():yyyy-MM-dd HH:mm}"
            : "已保存";
        var savedPort = draft.Port is int value ? $"端口 {value}" : "端口自动分配";
        var savedScope = draft.RootAccessScope == MySqlRootAccessScope.AnyHost
            ? "允许任意主机"
            : "仅本机";
        var savedPassword = draft.HasPassword ? "root 密码已保存" : "未保存 root 密码";

        return new DatabaseInstallDialogContext(
            CurrentDatabaseProductName,
            version.Version,
            requiresInitialization,
            draft.Port,
            draft.RootPassword,
            draft.RootAccessScope == MySqlRootAccessScope.AnyHost,
            draft.Exists
                ? $"已载入设置：{savedPort} · {savedScope} · {savedPassword}（{savedAt}）。"
                : null,
            suggestedPort,
            settingsOnly,
            portWarning,
            ComponentCatalog.Mysql.SuggestedPortStart,
            "root",
            "root@'%'，允许远程连接",
            "不修改时默认仅本机；选择“任意主机”后会额外创建 root@'%' 账号，请只在确实需要远程连接时使用。");
    }

    private DatabaseInstallDialogContext CreatePostgreSqlInstallDialogContext(
        SupportedVersion version,
        bool requiresInitialization,
        PostgreSqlSetupDraftSnapshot draft,
        string? portWarning,
        int? suggestedPort = null,
        bool settingsOnly = false)
    {
        var savedAt = draft.UpdatedAt is DateTimeOffset time
            ? $"保存于 {time.ToLocalTime():yyyy-MM-dd HH:mm}"
            : "已保存";
        var savedPort = draft.Port is int value ? $"端口 {value}" : "端口自动分配";
        var savedScope = draft.AccessScope == PostgreSqlAccessScope.AnyHost
            ? "允许任意主机"
            : "仅本机";
        var savedPassword = draft.HasPassword ? "密码已保存" : "未保存密码";

        return new DatabaseInstallDialogContext(
            CurrentDatabaseProductName,
            version.Version,
            requiresInitialization,
            draft.Port,
            draft.PostgresPassword,
            draft.AccessScope == PostgreSqlAccessScope.AnyHost,
            draft.Exists
                ? $"已载入设置：超级用户名 {draft.SuperUserName} · {savedPort} · {savedScope} · {savedPassword}（{savedAt}）。"
                : null,
            suggestedPort,
            settingsOnly,
            portWarning,
            ComponentCatalog.PostgreSql.SuggestedPortStart,
            "超级用户",
            "允许远程连接",
            "不修改时默认仅本机；选择“任意主机”后会监听所有网卡并允许远程连接，"
            + "请只在确实需要远程连接时使用。",
            ShowSuperUserNameEditor: true,
            SuperUserName: draft.SuperUserName,
            ValidateSuperUserName: PostgreSqlService.ValidateSuperUserName);
    }

    /// <summary>
    /// 计算设置对话框里预填的端口。
    /// 保存的端口仍然可用时直接沿用；被其他版本、正在进行的安装或系统占用时换一个空闲端口。
    /// </summary>
    private async Task<int?> SuggestDatabasePortAsync(string version)
    {
        var draftPort = IsPostgreSql
            ? _host.PostgreSqlSetupDrafts.Load(version).Port
            : _host.MySqlSetupDrafts.Load(version).Port;
        if (draftPort is not int port)
        {
            return null;
        }

        var usedPorts = _host.Repository.GetAllInstalledServices()
            .Select(service => service.Port)
            .ToHashSet();

        // 正在下载 / 解压的任务已经在 ServiceManager 里预留了端口，
        // 这些端口还没写进安装记录，必须一起排除。
        usedPorts.UnionWith(_host.ServiceManager.GetReservedPorts());

        // 已暂停的任务不占用系统端口、也没有预留记录，但继续时会使用任务创建时
        // 捕获的端口，所以仍然要排除。
        foreach (var job in _host.InstallJobManager.GetJobs(ComponentId))
        {
            if (job.State is InstallJobState.Running or InstallJobState.Paused &&
                job.InstallOptions?.Port is int jobPort)
            {
                usedPorts.Add(jobPort);
            }
        }

        if (!usedPorts.Contains(port) && _host.PortService.IsPortAvailable(port))
        {
            return port;
        }

        var startPort = _definition?.SuggestedPortStart
                        ?? ComponentCatalog.Mysql.SuggestedPortStart;
        return await _host.PortService.FindFreePortAsync(startPort, usedPorts);
    }

    /// <summary>首次无缓存、正在刷新、清单没有版本时的空状态提示。</summary>
    private void UpdateVersionState()
    {
        var service = _host.CatalogService;
        if (service.Current is null)
        {
            VersionStatePanel.Visibility = Visibility.Visible;
            VersionStateRing.IsActive = service.IsRefreshing;
            VersionStateRing.Visibility = service.IsRefreshing ? Visibility.Visible : Visibility.Collapsed;
            VersionStateText.Text = service.IsRefreshing
                ? "正在加载版本清单…"
                : string.IsNullOrWhiteSpace(service.LastError)
                    ? "尚未获取到版本清单，请点击上方“刷新”重试，或到清单设置更换来源。"
                    : $"无法加载版本清单：{service.LastError}";
            return;
        }

        VersionStatePanel.Visibility = Visibility.Visible;
        VersionStateRing.IsActive = false;
        VersionStateRing.Visibility = Visibility.Collapsed;
        VersionStateText.Text = "当前清单中没有该组件的可用版本。可以稍后刷新清单，或到清单设置更换来源。";
    }

    // ------------------------------------------------------------ 开始安装

    private async void InstallVersion_Click(object sender, RoutedEventArgs e)
    {
        if (_isStartingInstall ||
            sender is not Button { Tag: string version } ||
            _definition is null)
        {
            return;
        }

        var item = FindItem(version);
        if (item is null || item.IsInstalled)
        {
            return;
        }

        _isStartingInstall = true;
        try
        {
            // 所有安装包都来自在线清单；解压出来的一定是没有 data 的新目录，必须确认数据库初始化设置。
            ComponentInstallOptions? installOptions = null;
            var restartAfterRelocation = false;
            if (IsDatabase)
            {
                var (proceed, installDirectory, relocationScheduled) =
                    await ResolveDatabaseInstallDirectoryAsync(item.Version);
                if (!proceed)
                {
                    return;
                }

                restartAfterRelocation = relocationScheduled;

                if (IsPostgreSql)
                {
                    var (configured, options) = await ResolvePostgreSqlInstallOptionsAsync(
                        item.Version,
                        requiresInitialization: true,
                        installDirectory);
                    if (!configured)
                    {
                        return;
                    }

                    installOptions = options;
                }
                else
                {
                    var (configured, options) = await ResolveMySqlInstallOptionsAsync(
                        item.Version,
                        requiresInitialization: true,
                        installDirectory);
                    if (!configured)
                    {
                        return;
                    }

                    installOptions = options;
                }

                UpdateItemSettings(item);
            }

            // 点击安装时按当前清单与代理设置冻结下载地址，之后刷新清单或改代理不影响该任务。
            InstallPackage package;
            try
            {
                package = InstallPackage.Create(_definition, item.Version, _host.Repository.Settings);
            }
            catch (Exception ex)
            {
                ShowInfoBar($"下载地址无效，无法开始安装：{ex.Message}", InfoBarSeverity.Error);
                return;
            }

            // 安装前按实际写入目标探测权限；权限不足时询问是否提权重启，不创建安装任务。
            if (await ElevationService.EnsureInstallAccessAsync(
                    _definition,
                    item.Version,
                    installOptions,
                    _host.Repository,
                    "开始安装失败",
                    XamlRoot) != AccessDecision.Proceed)
            {
                return;
            }

            _host.InstallJobManager.Start(
                _definition,
                item.Version,
                package,
                installOptions,
                restartAfterRelocation);
        }
        finally
        {
            _isStartingInstall = false;
        }
    }

    /// <summary>
    /// 版本行内的“设置”按钮：只编辑并保存该版本的初始化设置，不开始安装。
    /// 安装中 / 暂停 / 已安装时按钮会被禁用，避免影响已经捕获选项的任务。
    /// </summary>
    private async void VersionSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isStartingInstall ||
            sender is not Button { Tag: string version })
        {
            return;
        }

        var item = FindItem(version);
        if (item is null || item.IsInstalled || item.IsBusy || item.IsPaused)
        {
            return;
        }

        _isStartingInstall = true;
        try
        {
            if (await EditVersionSettingsAsync(item.Version))
            {
                UpdateItemSettings(item);
            }
        }
        finally
        {
            _isStartingInstall = false;
        }
    }

    private InstallVersionItem? FindItem(string version) =>
        _items.FirstOrDefault(entry =>
            string.Equals(entry.Version.Version, version, StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------ 后台任务事件

    private void SubscribeJobEvents()
    {
        if (_isSubscribedToJobs)
        {
            return;
        }

        _isSubscribedToJobs = true;
        _host.InstallJobManager.JobProgressChanged += OnJobProgressChanged;
        _host.InstallJobManager.JobStateChanged += OnJobStateChanged;
    }

    private void UnsubscribeJobEvents()
    {
        if (!_isSubscribedToJobs)
        {
            return;
        }

        _isSubscribedToJobs = false;
        _host.InstallJobManager.JobProgressChanged -= OnJobProgressChanged;
        _host.InstallJobManager.JobStateChanged -= OnJobStateChanged;
    }

    private void OnJobProgressChanged(object? sender, InstallJob job)
    {
        if (!string.Equals(job.ComponentId, ComponentId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var item = EnsureItem(job);
        if (item is not null)
        {
            ApplyProgress(item, job);
        }
    }

    private void OnJobStateChanged(object? sender, InstallJob job)
    {
        if (!string.Equals(job.ComponentId, ComponentId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        ApplyJobState(job);
    }

    /// <summary>打开页面时，把仍在运行 / 暂停 / 失败的任务恢复到对应版本行。</summary>
    private void RestoreRunningJobs()
    {
        foreach (var job in _host.InstallJobManager.GetJobs(ComponentId))
        {
            ApplyJobState(job);
        }
    }

    private void ApplyJobState(InstallJob job)
    {
        var item = EnsureItem(job);
        if (item is null)
        {
            return;
        }

        switch (job.State)
        {
            case InstallJobState.Running:
                item.IsInstalled = _host.Repository.IsVersionInstalled(job.ComponentId, job.VersionNumber);
                item.IsBusy = true;
                item.IsPaused = false;
                ApplyProgress(item, job);
                break;

            case InstallJobState.Paused:
                item.IsBusy = false;
                item.IsPaused = true;
                ApplyProgress(item, job);
                break;

            case InstallJobState.Completed:
                item.IsInstalled = true;
                item.IsBusy = false;
                item.IsPaused = false;
                ApplyProgress(item, job);

                // 安装记录里已经写入真实端口，立即刷新摘要，避免仍显示“端口自动分配”。
                UpdateItemSettings(item);
                RefreshAllInstalledHint();

                // “已安装 / 未安装”筛选可能因为状态变化而需要重新排列。
                RefreshVisibleItems();
                if (job.Definition.Kind == ComponentKind.Language)
                {
                    _ = PromptActivateLanguageAsync(job);
                }

                break;

            case InstallJobState.Failed:
                item.IsBusy = false;
                item.IsPaused = false;
                ApplyProgress(item, job);
                ShowInfoBar(job.Progress.Message, InfoBarSeverity.Error);
                break;

            case InstallJobState.Canceled:
                item.IsBusy = false;
                item.IsPaused = false;
                item.HideProgress();
                break;
        }
    }

    /// <summary>
    /// 找到任务对应的版本行；清单热刷新后版本可能已下架，
    /// 此时用任务冻结的版本信息补一行，保证进度和操作按钮仍能看到。
    /// </summary>
    private InstallVersionItem? EnsureItem(InstallJob job)
    {
        var item = FindItem(job.VersionNumber);
        if (item is not null)
        {
            return item;
        }

        item = new InstallVersionItem(job.Version)
        {
            IsInstalled = _host.Repository.IsVersionInstalled(job.ComponentId, job.VersionNumber)
        };
        item.DownloadHostText = $"下载：{job.Package.DisplayName}";
        UpdateItemSettings(item);
        _items.Insert(0, item);

        // 下架版本补进列表后同步到当前页。
        RefreshVisibleItems();
        return item;
    }

    /// <summary>把任务的阶段和网络统计写到对应版本行。</summary>
    private void ApplyProgress(InstallVersionItem item, InstallJob job)
    {
        var info = job.Progress;

        item.ShowProgress = true;
        item.ProgressMessage = info.Message;
        item.IsBusy = job.State == InstallJobState.Running;
        item.IsPaused = job.State == InstallJobState.Paused;

        switch (info.Phase)
        {
            case InstallPhase.Downloading:
                item.ProgressTitle = BuildProgressTitle(item, "正在安装");
                item.IsProgressRingActive = true;
                item.IsProgressIndeterminate = info.Percentage is null;
                if (info.Percentage is double percentage)
                {
                    item.ProgressValue = percentage;
                    item.ProgressPercent = $"{Math.Round(percentage)}%";
                }
                else
                {
                    item.ProgressPercent = string.Empty;
                }

                item.ProgressDetail = BuildDownloadDetail(info);
                item.ShowPauseResume = true;
                item.PauseResumeText = "暂停";
                item.CanPauseResume = true;
                item.CancelButtonText = "取消";
                item.CanCancel = true;
                break;

            case InstallPhase.Extracting:
            case InstallPhase.Finalizing:
                item.ProgressTitle = BuildProgressTitle(item, "正在安装");
                item.IsProgressRingActive = true;
                item.IsProgressIndeterminate = true;
                item.ProgressPercent = string.Empty;
                item.ProgressDetail = string.Empty;
                item.ShowPauseResume = false;
                item.CancelButtonText = "取消";
                item.CanCancel = true;
                break;

            case InstallPhase.Paused:
                item.ProgressTitle = BuildProgressTitle(item, "已暂停");
                item.IsProgressRingActive = false;
                item.IsProgressIndeterminate = false;
                item.ProgressPercent = "已暂停";
                item.ProgressDetail = string.Empty;
                item.ShowPauseResume = true;
                item.PauseResumeText = "继续下载";
                item.CanPauseResume = true;
                item.CancelButtonText = "关闭";
                item.CanCancel = true;
                break;

            case InstallPhase.Completed:
                item.ProgressTitle = BuildProgressTitle(item, "安装完成");
                item.IsProgressRingActive = false;
                item.IsProgressIndeterminate = false;
                item.ProgressValue = 100;
                item.ProgressPercent = "100%";
                item.ProgressDetail = string.Empty;
                item.ShowPauseResume = false;
                item.CancelButtonText = "关闭";
                item.CanCancel = true;
                break;

            case InstallPhase.Failed:
                item.ProgressTitle = BuildProgressTitle(item, "安装失败");
                item.IsProgressRingActive = false;
                item.IsProgressIndeterminate = false;
                item.ProgressPercent = "失败";
                item.ProgressDetail = string.Empty;
                item.ShowPauseResume = false;
                item.CancelButtonText = "关闭";
                item.CanCancel = true;
                break;

            default:
                item.ProgressTitle = BuildProgressTitle(item, "正在安装");
                item.IsProgressRingActive = true;
                item.IsProgressIndeterminate = true;
                item.ProgressPercent = string.Empty;
                item.ProgressDetail = string.Empty;
                item.ShowPauseResume = false;
                item.CancelButtonText = "取消";
                item.CanCancel = true;
                break;
        }
    }

    /// <summary>统一生成“组件名 + 空格 + 版本 + 空格 + 状态”，避免文案粘连或出现前导空格。</summary>
    private string BuildProgressTitle(InstallVersionItem item, string state)
    {
        var name = _definition?.DisplayName ?? ComponentCatalog.Nginx.DisplayName;
        return $"{name} {item.VersionNumber} {state}";
    }

    private static string BuildDownloadDetail(InstallProgressInfo info)
    {
        var received = info.ReceivedBytes ?? 0;
        var sizeText = info.TotalBytes is long total && total > 0
            ? $"{FormatHelper.FormatBytes(received)} / {FormatHelper.FormatBytes(total)}"
            : FormatHelper.FormatBytes(received);

        return info.BytesPerSecond > 0
            ? $"{sizeText} · {FormatHelper.FormatSpeed(info.BytesPerSecond)}"
            : sizeText;
    }

    private void RefreshAllInstalledHint()
    {
        AllInstalledHintText.Visibility = _items.Count > 0 && _items.All(item => item.IsInstalled)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    // ------------------------------------------------------------ 单行操作按钮

    private async void ItemPauseResumeButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string version })
        {
            return;
        }

        var item = FindItem(version);
        if (item is null)
        {
            return;
        }

        var job = _host.InstallJobManager.Find(ComponentId, version);
        if (job is null)
        {
            item.HideProgress();
            return;
        }

        switch (job.State)
        {
            case InstallJobState.Running:
                // 先禁用按钮，避免重复点击；状态事件到达后会重新启用。
                item.CanPauseResume = false;
                _host.InstallJobManager.Pause(job);
                break;

            case InstallJobState.Paused:
                // 继续会重新写安装目录和缓存，先确认权限。
                if (await ElevationService.EnsureInstallAccessAsync(
                        job.Definition,
                        job.Package.ToSupportedVersion(),
                        job.InstallOptions,
                        _host.Repository,
                        "继续安装失败",
                        XamlRoot) != AccessDecision.Proceed)
                {
                    return;
                }

                if (!ReferenceEquals(_host.InstallJobManager.Find(ComponentId, version), job) ||
                    job.State != InstallJobState.Paused)
                {
                    return;
                }

                item.CanPauseResume = false;
                _host.InstallJobManager.Resume(job);
                break;

            default:
                item.HideProgress();
                break;
        }
    }

    private void ItemCancelButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string version })
        {
            return;
        }

        var item = FindItem(version);
        if (item is null)
        {
            return;
        }

        var job = _host.InstallJobManager.Find(ComponentId, version);
        if (job is null)
        {
            // 已完成的任务已经从管理器移除，这里的“关闭”只隐藏进度行。
            item.HideProgress();
            return;
        }

        if (job.State == InstallJobState.Running)
        {
            item.CanPauseResume = false;
            item.CanCancel = false;

            // 运行中的“取消”会中断下载，并删除该任务对应的缓存。
            _host.InstallJobManager.Cancel(job);
            return;
        }

        // 暂停 / 失败时按钮是“关闭”：只隐藏进度、保留断点缓存，方便下次继续或重新下载。
        _host.InstallJobManager.Dismiss(job);
        item.HideProgress();
    }

    // ------------------------------------------------------------ 安装完成后的切换提示

    /// <summary>
    /// 语言安装完成后询问是否立即切换环境，避免未经允许修改用户变量。
    /// 同时完成多个版本时依次询问，避免 WinUI 不允许同时打开多个 ContentDialog。
    /// </summary>
    private async Task PromptActivateLanguageAsync(InstallJob job)
    {
        _activationQueue.Enqueue(job);
        if (_isActivationPromptOpen)
        {
            return;
        }

        _isActivationPromptOpen = true;
        try
        {
            while (_activationQueue.Count > 0)
            {
                // 页面已经切走或窗口正在关闭时不再弹窗，后台任务本身已经完成。
                if (!_isSubscribedToJobs || XamlRoot is null)
                {
                    _activationQueue.Clear();
                    return;
                }

                await ShowActivationDialogAsync(_activationQueue.Dequeue());
            }
        }
        finally
        {
            _isActivationPromptOpen = false;
        }
    }

    private async Task ShowActivationDialogAsync(InstallJob job)
    {
        if (_definition is null || XamlRoot is null)
        {
            return;
        }

        var installed = _host.Repository.GetInstalledLanguages(_definition.Id)
            .FirstOrDefault(entry =>
                string.Equals(entry.Version, job.VersionNumber, StringComparison.OrdinalIgnoreCase));
        if (installed is null)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            Title = "安装完成",
            Content = BuildActivationPromptContent(job.VersionNumber),
            PrimaryButtonText = "立即切换",
            CloseButtonText = "稍后",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        ContentDialogResult dialogResult;
        try
        {
            dialogResult = await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            // 页面在弹窗过程中被卸载时 XamlRoot 会失效，直接跳过切换询问。
            AppLog.Warn($"显示语言切换提示失败：{ex.Message}");
            return;
        }

        if (dialogResult != ContentDialogResult.Primary)
        {
            return;
        }

        // 切换环境会写入当前用户环境变量，先确认 HKCU\Environment 可写。
        if (await ElevationService.EnsureAccessAsync(
                AccessGuard.CheckUserEnvironmentWritable(),
                "切换环境失败",
                XamlRoot) != AccessDecision.Proceed)
        {
            return;
        }

        // 尚未提权且权限不足时上面已退出；这里直接写入用户级环境变量，
        // 系统 PATH 抢占时切换结果会带警告，由用户按 README 自行删除。
        var result = await _host.LanguageManager.ActivateAsync(installed);
        if (result.Success)
        {
            App.ShowResult(result);
        }
        else
        {
            ShowInfoBar(result.Message, InfoBarSeverity.Error);
        }
    }

    /// <summary>根据语言类型生成切换提示，避免把 JAVA_HOME 的说法套到 Node.js 上。</summary>
private string BuildActivationPromptContent(string version)
{
    if (IsJavaScript)
    {
        return $"Node.js {version} 已安装。是否立即把当前用户的 PATH 切换到此版本？"
               + Environment.NewLine
               + "npm 会随 Node.js 一起切换，不需要单独安装。";
    }

    if (IsJava)
    {
        var sourceName = _definition?.DisplayName ?? "Java";
        return $"{sourceName} {version} 已安装。是否立即把当前用户的 JAVA_HOME 切换到此版本？";
    }

    return $"{_definition?.DisplayName} {version} 已安装。是否立即切换到此版本？";
}

private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.Shell is not null)
        {
            App.Shell.GoBack();
        }
    }

    /// <summary>安装页的提示统一走窗口顶部浮动层，自动消失，不改变页面滚动位置。</summary>
    private static void ShowInfoBar(string message, InfoBarSeverity severity) =>
        App.ShowToast(message, severity);
}
