using CommunityToolkit.Mvvm.Input;
using H.NotifyIcon;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using MyEnv.Core;
using MyEnv.Dialogs;
using MyEnv.Interop;
using MyEnv.Models;
using MyEnv.Pages;
using MyEnv.Services;
using Windows.Graphics;
using WinRT.Interop;

namespace MyEnv;

/// <summary>
/// 应用主窗口：左侧主菜单、右侧内容页、自定义标题栏、系统托盘和全局快捷键。
/// 所有子页面都通过 Frame 导航，左侧菜单根据设置动态生成。
/// </summary>
public sealed partial class MainWindow : Window
{
    private const string OverviewTag = "overview";
    private const string DownloadsTag = "downloads";
    private const string SettingsTag = "settings";
    // 左侧菜单分组：数据库（MySQL / PostgreSQL / Redis）、Web 服务（Nginx）、文件服务（FTP / WebDAV）。
    private const string DatabaseGroupTitle = "数据库";
    private const string WebServerGroupTitle = "Web 服务";
    private const string FileServerGroupTitle = "文件服务";
    private const string LanguagesGroupTitle = "语言";

    private readonly AppHost _host;
    private readonly ThemeService _themeService = new();
    private readonly HotkeyService _hotkeyService = new();
    private readonly WindowMessageRouter _windowMessageRouter = new();

    // 记录创建主窗口的时刻，作为“立刻删除”策略的截止时间。
    // 使用固定时刻而不是清理时的当前时间，避免把本次启动后刚下载的文件误删。
    private readonly DateTime _startupTimeUtc = DateTime.UtcNow;

    private System.Drawing.Icon? _trayDrawingIcon;
    private Stream? _trayIconStream;
    private HotkeySetting? _appliedHotkey;
    private NavigationViewItem? _downloadsNavItem;
    private uint _showWindowMessage;
    private string? _menuSignature;
    private bool _suppressSelectionChange;
    private bool _isExiting;
    private bool _shutdownForElevation;
    private bool _isStoppingServicesOnExit;
    private bool _stopServicesOnExitCompleted;

    // 菜单重建时保留顶层分组和 Java 子目录的展开状态。
    private bool _databaseGroupExpanded = true;
    private bool _webServerGroupExpanded = true;
    private bool _fileServerGroupExpanded = true;
    private bool _languageGroupExpanded = true;
    private bool _javaMenuExpanded = true;

    // exe 迁移相关的自动重启状态：等待安装结束、已经安排重启。
    // 其他安装任务失败 / 取消时阻止自动重启，避免把错误提示直接关掉。
    private bool _relocationRestartPending;
    private bool _relocationRestartScheduled;
    private bool _relocationRestartBlocked;
    private bool _relocationRestartWaitingNotified;

    public MainWindow(NavigationRoute? startupRoute = null)
    {
        InitializeComponent();

        _host = AppHost.Current
            ?? throw new InvalidOperationException("应用尚未完成初始化，无法创建主窗口。");

        ConfigureWindow();
        _themeService.Initialize(this);

        BuildMenu();
        UpdateAppName();
        _themeService.Apply(_host.Repository.Settings);
        ConfigureTrayIcon();
        ConfigureHotkey();

        _host.Repository.SettingsChanged += OnSettingsChanged;
        _host.Repository.InstalledServicesChanged += OnInstalledComponentsChanged;
        _host.Repository.InstalledLanguagesChanged += OnInstalledComponentsChanged;
        _host.InstallJobManager.JobStateChanged += OnInstallJobStateChanged;
        // 用 ItemInvoked 而不是 SelectionChanged：点击已经选中的菜单项时仍会触发 ItemInvoked，
        // 这样才能从安装页直接点左侧菜单返回对应的主菜单页面。
        Navigation.ItemInvoked += OnNavigationItemInvoked;
        ContentFrame.Navigated += OnContentFrameNavigated;
        AppWindow.Closing += OnAppWindowClosing;
        Closed += OnClosed;

        // 缓存清理必须等窗口真正显示后再开始，且只在后台执行一次。
        // 这里不使用定时器，也没有任何必须等待的 UI 操作。
        RootGrid.Loaded += OnRootGridLoadedForArchiveCleanup;

        SelectTag(OverviewTag);

        // 提权重启后只恢复原主页面；不恢复任何对话框、未保存内容或自动重放操作。
        if (startupRoute is not null && startupRoute.Kind != NavigationRouteKind.Overview)
        {
            NavigateToRoute(startupRoute);
        }
    }

    /// <summary>供权限对话框获取 XamlRoot。</summary>
    public XamlRoot? RootXamlRoot => RootGrid.XamlRoot;

    /// <summary>当前页面对应的可恢复路由；用于提权重启后回到原页面。</summary>
    public NavigationRoute CaptureCurrentRoute() => ContentFrame.Content switch
    {
        InstallPage page => NavigationRoute.ForInstall(page.ComponentId),
        ServicePage page => NavigationRoute.ForService(page.ComponentId),
        FileServerPage page => NavigationRoute.ForService(page.ComponentId),
        LanguagePage page => NavigationRoute.ForLanguage(page.ComponentId),
        SettingsPage => NavigationRoute.Settings,
        _ => NavigationRoute.Overview
    };

    /// <summary>导航到指定路由，并同步左侧菜单选中与展开状态。</summary>
    public void NavigateToRoute(NavigationRoute route)
    {
        switch (route.Kind)
        {
            case NavigationRouteKind.Settings:
                NavigateToSettings();
                break;
            case NavigationRouteKind.Install when route.ComponentId is not null:
                NavigateToInstall(route.ComponentId);
                break;
            case NavigationRouteKind.Service or NavigationRouteKind.Language
                when route.ComponentId is not null:
                NavigateToComponent(route.ComponentId);
                break;
            default:
                SelectTag(OverviewTag);
                break;
        }
    }

    /// <summary>
    /// 提权重启专用退出：跳过托盘关闭拦截、退出时停止服务等普通退出逻辑。
    /// 已运行的服务进程和下载断点文件保持原样，只清理托盘、热键等进程内资源。
    /// </summary>
    public void ShutdownForElevation()
    {
        if (_shutdownForElevation)
        {
            return;
        }

        _shutdownForElevation = true;
        _isExiting = true;
        Close();
    }

    /// <summary>
    /// 启动后的缓存清理入口：窗口加载完成后触发一次，随后立即取消订阅。
    /// 整个清理过程在后台线程完成，主界面可以正常使用。
    /// </summary>
    private void OnRootGridLoadedForArchiveCleanup(object sender, RoutedEventArgs e)
    {
        RootGrid.Loaded -= OnRootGridLoadedForArchiveCleanup;
        _ = CleanupArchiveCacheAsync();
        _ = RefreshCatalogOnStartupAsync();
    }

    /// <summary>
    /// 主窗口显示后在后台刷新在线版本清单；失败只弹一次全局提示，
    /// 有旧缓存时继续使用缓存，首次无缓存时在安装页显示重试 / 换源入口。
    /// </summary>
    private async Task RefreshCatalogOnStartupAsync()
    {
        try
        {
            var result = await _host.CatalogService.RefreshOnStartupAsync();
            if (result.Success)
            {
                return;
            }

            var hasCache = _host.CatalogService.Current is not null;
            var message = hasCache
                ? $"刷新在线版本清单失败，继续使用上次缓存的清单：{result.Message}"
                : $"无法获取在线版本清单：{result.Message}。请在安装页点击“刷新”，或到“设置 > 下载配置”更换清单来源。";
            DispatcherQueue.TryEnqueue(() => ShowToast(
                message,
                hasCache ? InfoBarSeverity.Warning : InfoBarSeverity.Error));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"启动时刷新在线版本清单失败：{ex.Message}");
        }
    }

    private async Task CleanupArchiveCacheAsync()
    {
        try
        {
            var settings = _host.Repository.Settings;
            var result = await ArchiveCacheMaintenance.CleanupAsync(
                _host.Repository.CacheDirectory,
                settings.ArchiveRetention,
                _startupTimeUtc);

            if (result.DeletedFileCount == 0)
            {
                return;
            }

            var message =
                $"已清理 {result.DeletedFileCount} 个过期安装包缓存，" +
                $"释放 {FormatHelper.FormatBytes(result.FreedBytes)}。";
            DispatcherQueue.TryEnqueue(() => ShowToast(message));
        }
        catch (Exception ex)
        {
            // 清理失败不能影响应用启动，只记录日志。
            AppLog.Warn($"启动时清理安装包缓存失败：{ex.Message}");
        }
    }

    /// <summary>供页面调用的全局快捷键验证入口。验证成功后再写入设置，失败则保留旧快捷键。</summary>
    public OperationResult TryApplyHotkey(HotkeySetting? setting)
    {
        var result = _hotkeyService.Apply(setting);
        if (result.Success)
        {
            _appliedHotkey = CloneHotkey(setting);
        }

        return result;
    }

    /// <summary>切换到指定组件的页面（概览页快捷入口使用）。</summary>
    public void NavigateToComponent(string componentId)
    {
        var tag = new ComponentPageParameter(componentId);
        if (TrySelectTag(tag) && Navigation.SelectedItem is NavigationViewItem item)
        {
            NavigateToItem(item);
        }
    }

    /// <summary>切换到下载任务页面。</summary>
    public void NavigateToDownloads() => SelectTag(DownloadsTag);

    /// <summary>切换到设置页，可直接定位到指定设置分类（如“下载配置”）。</summary>
    public void NavigateToSettings(SettingsSection? section = null)
    {
        if (section is not null &&
            ContentFrame.CurrentSourcePageType == typeof(SettingsPage) &&
            ContentFrame.Content is SettingsPage currentPage)
        {
            currentPage.NavigateToSection(section.Value);
        }
        else
        {
            NavigateIfNeeded(typeof(SettingsPage), section is null ? null : new SettingsPageParameter(section.Value));
        }

        // 设置入口不在 NavigationView 的菜单项里，直接调用时不会触发导航事件，
        // 这里主动同步一次导航栏与齿轮按钮的选中状态。
        SyncSelection(SettingsTag);
    }

    /// <summary>打开指定组件的安装页（保留左侧菜单的选中状态）。</summary>
    public void NavigateToInstall(string componentId)
    {
        if (ContentFrame.CurrentSourcePageType == typeof(InstallPage))
        {
            return;
        }

        ContentFrame.Navigate(
            typeof(InstallPage),
            new InstallPageParameter(componentId),
            new SuppressNavigationTransitionInfo());
    }

    /// <summary>安装页返回上一页。</summary>
    public void GoBack()
    {
        if (ContentFrame.CanGoBack)
        {
            ContentFrame.GoBack();
        }
    }

    /// <summary>从托盘或快捷键恢复窗口并置于最前。</summary>
    public void ShowMainWindow()
    {
        if (!AppWindow.IsVisible)
        {
            AppWindow.Show();
        }

        var handle = WindowNative.GetWindowHandle(this);
        NativeMethods.ShowWindow(handle, NativeMethods.SwRestore);
        Activate();
        NativeMethods.SetForegroundWindow(handle);
    }

    /// <summary>退出应用。托盘菜单和设置中的退出操作都走这里。</summary>
    public void RequestExit()
    {
        _isExiting = true;
        Close();
    }

    /// <summary>在主窗口顶部显示会自动消失的浮动提示。</summary>
    public void ShowToast(string message, InfoBarSeverity severity = InfoBarSeverity.Success) =>
        ToastHostElement.Show(message, severity);

    private void ConfigureWindow()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

        var workArea = DisplayArea
            .GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary)
            .WorkArea;

        var width = Math.Min(AppConstants.DefaultWindowWidth, workArea.Width);
        var height = Math.Min(AppConstants.DefaultWindowHeight, workArea.Height);
        var x = workArea.X + Math.Max(0, (workArea.Width - width) / 2);
        var y = workArea.Y + Math.Max(0, (workArea.Height - height) / 2);
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));

        // 限制最小尺寸，避免内容被挤坏。Windows App SDK 2.x 支持该属性。
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = AppConstants.MinimumWindowWidth;
            presenter.PreferredMinimumHeight = AppConstants.MinimumWindowHeight;
        }
    }

    /// <summary>
    /// 根据设置生成左侧菜单。服务 / 语言的二级菜单只显示被启用且当前版本支持的项。
    /// </summary>
    private void BuildMenu()
    {
        var currentTag = GetCurrentPageTag();
        var settings = _host.Repository.Settings;
        _menuSignature = BuildMenuSignature(settings);
        CaptureMenuExpansionState();

        _suppressSelectionChange = true;
        Navigation.MenuItems.Clear();
        Navigation.FooterMenuItems.Clear();

        Navigation.MenuItems.Add(CreateNavItem("概览", "\uE80F", OverviewTag));
        Navigation.MenuItems.Add(CreateGroupItem(
            DatabaseGroupTitle,
            "\uE9F9",
            ServiceCategory.Database,
            settings.ServiceOrder,
            settings.EnabledServiceIds,
            _databaseGroupExpanded));
        Navigation.MenuItems.Add(CreateGroupItem(
            WebServerGroupTitle,
            "\uE774",
            ServiceCategory.WebServer,
            settings.ServiceOrder,
            settings.EnabledServiceIds,
            _webServerGroupExpanded));
        Navigation.MenuItems.Add(CreateGroupItem(
            FileServerGroupTitle,
            "\uE8B7",
            ServiceCategory.FileServer,
            settings.ServiceOrder,
            settings.EnabledServiceIds,
            _fileServerGroupExpanded));
        Navigation.MenuItems.Add(CreateLanguageGroupItem(
            LanguagesGroupTitle,
            "\uE943",
            settings.LanguageOrder,
            settings.EnabledLanguageIds));

        // 下载入口放在“语言”之后：概览 → 数据库 → Web 服务 → 文件服务 → 语言 → 下载。
        _downloadsNavItem = CreateNavItem("下载", "\uE896", DownloadsTag);
        Navigation.MenuItems.Add(_downloadsNavItem);

        _suppressSelectionChange = false;
        UpdateDownloadBadge();

        // 重建菜单会丢失选中项，这里尽量恢复原来的页面；组件被禁用时回到概览。
        if (currentTag is not null)
        {
            // 设置页没有对应的 NavigationViewItem，只恢复齿轮按钮的高亮，不导航到其他页面。
            if (TagsEqual(currentTag, SettingsTag))
            {
                ClearNavigationSelection();
                UpdateSettingsButtonState(true);
                return;
            }

            if (TrySelectTag(currentTag))
            {
                UpdateSettingsButtonState(false);
                return;
            }
        }

        UpdateSettingsButtonState(false);
        SelectTag(OverviewTag);
    }

    private static NavigationViewItem CreateNavItem(string text, string glyph, object tag) =>
        new()
        {
            Content = text,
            Icon = new FontIcon { Glyph = glyph },
            Tag = tag
        };

    private NavigationViewItem CreateGroupItem(
        string text,
        string glyph,
        ServiceCategory category,
        IEnumerable<string> order,
        IReadOnlyCollection<string> enabledIds,
        bool isExpanded)
    {
        var group = new NavigationViewItem
        {
            Content = text,
            Icon = new FontIcon { Glyph = glyph },
            SelectsOnInvoked = false
        };

        var enabledSet = enabledIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var id in order.Where(enabledSet.Contains))
        {
            var definition = ComponentCatalog.Find(id);
            if (definition is null || !definition.IsAvailable ||
                definition.Kind != ComponentKind.Service || definition.Category != category)
            {
                continue;
            }

            group.MenuItems.Add(new NavigationViewItem
            {
                Content = definition.DisplayName,
                // 优先使用组件官网的 favicon；图标文件缺失时自动退回字体图标。
                Icon = ComponentIcon.CreateNavigationIcon(definition),
                Tag = new ComponentPageParameter(definition.Id)
            });
        }

        group.IsExpanded = isExpanded;
        return group;
    }

    /// <summary>
    /// 生成“语言”分组。普通语言直接作为可选中菜单项；
    /// Java 目录渲染为不可直接选中、可展开的父项，子项为 OpenJDK / OracleJDK / ZuluJDK。
    /// 启停和排序以顶层 LanguageMenuUnit 为准。
    /// </summary>
    private NavigationViewItem CreateLanguageGroupItem(
        string text,
        string glyph,
        IEnumerable<string> order,
        IReadOnlyCollection<string> enabledIds)
    {
        var group = new NavigationViewItem
        {
            Content = text,
            Icon = new FontIcon { Glyph = glyph },
            SelectsOnInvoked = false
        };

        var enabledSet = enabledIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var unitId in order.Where(enabledSet.Contains))
        {
            var unit = LanguageMenuUnits.Find(unitId);
            if (unit is null || !unit.IsAvailable)
            {
                continue;
            }

            var components = LanguageMenuUnits.GetComponents(unit)
                .Where(component => component.IsAvailable)
                .ToList();
            if (components.Count == 0)
            {
                continue;
            }

            if (components.Count == 1)
            {
                group.MenuItems.Add(CreateComponentNavItem(components[0]));
                continue;
            }

            var parent = new NavigationViewItem
            {
                Content = unit.DisplayName,
                // 父项使用语言单元自己的图标（如 Java 通用图标），不复用第一个子项的图标。
                Icon = ComponentIcon.CreateNavigationIcon(unit.IconSource, unit.Glyph),
                SelectsOnInvoked = false,
                Tag = null,
                IsExpanded = _javaMenuExpanded
            };

            foreach (var component in components)
            {
                parent.MenuItems.Add(CreateComponentNavItem(component));
            }

            group.MenuItems.Add(parent);
        }

        group.IsExpanded = _languageGroupExpanded;
        return group;
    }

    private static NavigationViewItem CreateComponentNavItem(ComponentDefinition definition)
    {
        // 优先使用组件官网的 favicon；图标文件缺失时自动退回字体图标。
        return new NavigationViewItem
        {
            Content = definition.DisplayName,
            Icon = ComponentIcon.CreateNavigationIcon(definition),
            Tag = new ComponentPageParameter(definition.Id)
        };
    }

    /// <summary>重建菜单前记录顶层分组与 Java 子目录的展开状态。</summary>
    private void CaptureMenuExpansionState()
    {
        foreach (var entry in Navigation.MenuItems)
        {
            if (entry is not NavigationViewItem item || item.MenuItems.Count == 0)
            {
                continue;
            }

            if (item.Tag is string tag && tag == OverviewTag)
            {
                continue;
            }

            if (Equals(item.Content, DatabaseGroupTitle))
            {
                _databaseGroupExpanded = item.IsExpanded;
                continue;
            }

            if (Equals(item.Content, WebServerGroupTitle))
            {
                _webServerGroupExpanded = item.IsExpanded;
                continue;
            }

            if (Equals(item.Content, FileServerGroupTitle))
            {
                _fileServerGroupExpanded = item.IsExpanded;
                continue;
            }

            if (Equals(item.Content, LanguagesGroupTitle))
            {
                _languageGroupExpanded = item.IsExpanded;
                foreach (var child in item.MenuItems)
                {
                    if (child is NavigationViewItem { Tag: null, MenuItems.Count: > 0 } nested)
                    {
                        _javaMenuExpanded = nested.IsExpanded;
                    }
                }
            }
        }
    }

    /// <summary>
    /// 用户在左侧菜单点击 / 选择某一项时导航。
    /// 与 SelectionChanged 不同，即使点击的是当前已选中的项（例如安装页对应的组件），
    /// ItemInvoked 也会触发，因此可以直接从安装页回到该组件的主页面。
    /// </summary>
    private void OnNavigationItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (_suppressSelectionChange)
        {
            return;
        }

        if (args.InvokedItemContainer is NavigationViewItem item)
        {
            NavigateToItem(item);
        }
    }

    private void NavigateToItem(NavigationViewItem item)
    {
        switch (item.Tag)
        {
            case string tag when tag == OverviewTag:
                NavigateIfNeeded(typeof(OverviewPage), null);
                break;
            case string tag when tag == DownloadsTag:
                NavigateIfNeeded(typeof(DownloadPage), null);
                break;
            case string tag when tag == SettingsTag:
                NavigateIfNeeded(typeof(SettingsPage), null);
                break;
            case ComponentPageParameter parameter:
                var definition = ComponentCatalog.Find(parameter.ComponentId);
                if (definition is null)
                {
                    return;
                }

                var pageType = definition.Kind == ComponentKind.Service
                    ? definition.Category == ServiceCategory.FileServer
                        ? typeof(FileServerPage)
                        : typeof(ServicePage)
                    : typeof(LanguagePage);
                NavigateIfNeeded(pageType, parameter);
                break;
        }
    }

    private void NavigateIfNeeded(Type pageType, object? parameter)
    {
        if (ContentFrame.CurrentSourcePageType == pageType &&
            ParameterEquals(ContentFrame.Content, parameter))
        {
            return;
        }

        ContentFrame.Navigate(pageType, parameter, new SuppressNavigationTransitionInfo());
    }

    private static bool ParameterEquals(object? currentPage, object? parameter) =>
        (currentPage, parameter) switch
        {
            (OverviewPage, null) => true,
            (DownloadPage, null) => true,
            (SettingsPage, null) => true,
            (IComponentPage page, ComponentPageParameter value) =>
                string.Equals(page.ComponentId, value.ComponentId, StringComparison.OrdinalIgnoreCase),
            _ => false
        };

    private void OnContentFrameNavigated(object sender, NavigationEventArgs e)
    {
        switch (e.SourcePageType)
        {
            case var type when type == typeof(OverviewPage):
                SyncSelection(OverviewTag);
                break;
            case var type when type == typeof(DownloadPage):
                SyncSelection(DownloadsTag);
                break;
            case var type when type == typeof(SettingsPage):
                SyncSelection(SettingsTag);
                break;
            case var type when type == typeof(ServicePage) || type == typeof(FileServerPage) ||
                               type == typeof(LanguagePage):
                if (e.Parameter is ComponentPageParameter parameter)
                {
                    SyncSelection(parameter);
                }

                break;
            case var type when type == typeof(InstallPage):
                if (e.Parameter is InstallPageParameter installParameter)
                {
                    SyncSelection(new ComponentPageParameter(installParameter.ComponentId));
                }

                break;
        }
    }

    private void SyncSelection(object tag)
    {
        // 设置页使用独立的齿轮按钮，不参与 NavigationView 的选中项。
        if (TagsEqual(tag, SettingsTag))
        {
            ClearNavigationSelection();
            UpdateSettingsButtonState(true);
            return;
        }

        if (!TrySelectTag(tag))
        {
            return;
        }

        UpdateSettingsButtonState(false);

        // 选中项所在的分组保持展开，保证当前页面在菜单中可见。
        if (Navigation.SelectedItem is NavigationViewItem { } selected)
        {
            ExpandAncestors(selected);
        }
    }

    private void ClearNavigationSelection()
    {
        _suppressSelectionChange = true;
        Navigation.SelectedItem = null;
        _suppressSelectionChange = false;
    }

    /// <summary>
    /// 设置页选中时显示强调色底和强调色底专用的齿轮图标，其余页面恢复普通齿轮。
    /// 所有颜色都写在 XAML 的 ThemeResource 里，这里只负责切换可见性，
    /// 这样主题（深色 / 浅色）切换时颜色会自动跟随。
    /// </summary>
    private void UpdateSettingsButtonState(bool selected)
    {
        SettingsSelectedIndicator.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        SettingsNavIcon.Visibility = selected ? Visibility.Collapsed : Visibility.Visible;
        SettingsNavIconSelected.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SettingsNavButton_Click(object sender, RoutedEventArgs e) => NavigateToSettings();

    private bool TrySelectTag(object tag)
    {
        var item = FindItemByTag(Navigation.MenuItems, tag)
                   ?? FindItemByTag(Navigation.FooterMenuItems, tag);
        if (item is null)
        {
            return false;
        }

        _suppressSelectionChange = true;
        Navigation.SelectedItem = item;
        _suppressSelectionChange = false;
        return true;
    }

    private bool SelectTag(object tag)
    {
        if (!TrySelectTag(tag))
        {
            return false;
        }

        if (Navigation.SelectedItem is NavigationViewItem item)
        {
            NavigateToItem(item);
        }

        return true;
    }

    private static NavigationViewItem? FindItemByTag(IEnumerable<object> items, object tag)
    {
        foreach (var entry in items)
        {
            if (entry is not NavigationViewItem item)
            {
                continue;
            }

            if (TagsEqual(item.Tag, tag))
            {
                return item;
            }

            var nested = FindItemByTag(item.MenuItems, tag);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static bool TagsEqual(object? left, object? right) => (left, right) switch
    {
        (string a, string b) => string.Equals(a, b, StringComparison.Ordinal),
        (ComponentPageParameter a, ComponentPageParameter b) =>
            string.Equals(a.ComponentId, b.ComponentId, StringComparison.OrdinalIgnoreCase),
        _ => false
    };

    private void ExpandAncestors(NavigationViewItem selectedItem) =>
        ExpandAncestors(Navigation.MenuItems, selectedItem);

    /// <summary>递归展开选中项的所有祖先（含 Java 子目录的父项和“语言”分组）。</summary>
    private static bool ExpandAncestors(IEnumerable<object> items, NavigationViewItem target)
    {
        foreach (var entry in items)
        {
            if (entry is not NavigationViewItem item || item.MenuItems.Count == 0)
            {
                continue;
            }

            if (item.MenuItems.Contains(target))
            {
                item.IsExpanded = true;
                return true;
            }

            if (ExpandAncestors(item.MenuItems, target))
            {
                item.IsExpanded = true;
                return true;
            }
        }

        return false;
    }

    private object? GetCurrentPageTag() => ContentFrame.Content switch
    {
        IComponentPage componentPage => new ComponentPageParameter(componentPage.ComponentId),
        DownloadPage => DownloadsTag,
        SettingsPage => SettingsTag,
        OverviewPage => OverviewTag,
        _ => null
    };

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        var settings = _host.Repository.Settings;

        UpdateAppName();
        _themeService.Apply(settings);
        ApplyHotkeyIfChanged(settings.ToggleWindowHotkey);

        // 只有影响菜单结构的设置变化时才重建菜单。
        // 窗口尺寸、主题等改动会频繁触发 SettingsChanged，重建菜单会闪烁并丢失展开状态。
        if (!string.Equals(BuildMenuSignature(settings), _menuSignature, StringComparison.Ordinal))
        {
            BuildMenu();
        }
    }

    /// <summary>
    /// 菜单内容只由“服务顺序 / 启用的服务 / 语言顺序 / 启用的语言”决定，
    /// 把它们拼成一个签名用于判断是否需要重建。
    /// </summary>
    private static string BuildMenuSignature(AppSettings settings) =>
        string.Join(
            '\u001F',
            string.Join(',', settings.ServiceOrder),
            string.Join(',', settings.EnabledServiceIds.OrderBy(id => id, StringComparer.OrdinalIgnoreCase)),
            string.Join(',', settings.LanguageOrder),
            string.Join(',', settings.EnabledLanguageIds.OrderBy(id => id, StringComparer.OrdinalIgnoreCase)));

    /// <summary>
    /// 安装、卸载或迁移数据后触发。事件可能来自后台线程，
    /// 这里切换到 UI 线程，只刷新当前正在显示的页面（概览 / 服务 / 语言）。
    /// </summary>
    private void OnInstalledComponentsChanged(object? sender, EventArgs e) =>
        DispatcherQueue.TryEnqueue(RefreshCurrentPage);

    private async void RefreshCurrentPage()
    {
        if (ContentFrame.Content is not IRefreshablePage page)
        {
            return;
        }

        try
        {
            await page.RefreshFromExternalChangeAsync();
        }
        catch (Exception ex)
        {
            // 自动刷新失败不应打断用户操作，记录日志即可，页面下一次轮询会再试。
            AppLog.Warn($"自动刷新当前页面失败：{ex.Message}");
        }
    }

    /// <summary>任务开始、暂停、继续、完成或失败时更新左侧“下载”菜单上的数量徽标。</summary>
    private void OnInstallJobStateChanged(object? sender, InstallJob job)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            UpdateDownloadBadge();
            HandleExecutableRelocationRestart(job);
        });
    }

    /// <summary>
    /// 如果安装任务是在“同步迁移 MyEnv.exe”流程中启动的，任务成功后自动退出并重启：
    /// 退出后由辅助进程把 exe 搬到新位置，再启动新 exe。
    ///
    /// 并发安装的处理：
    /// - 还有其他任务在下载 / 安装时先等待，绝不中途退出；
    /// - 等待期间任何其他任务失败或被取消，就不再自动重启，避免用户还没看完错误提示
    ///   应用就消失；迁移计划仍保留，下次手动退出时执行；
    /// - 所有任务都成功结束后才自动重启。
    /// </summary>
    private void HandleExecutableRelocationRestart(InstallJob job)
    {
        // 新一轮“同步迁移 exe”的安装开始，重置上一轮留下的等待 / 阻断状态。
        if (job.State == InstallJobState.Running && job.RestartAfterCompletion)
        {
            _relocationRestartPending = false;
            _relocationRestartBlocked = false;
            _relocationRestartWaitingNotified = false;
        }

        if (job.State == InstallJobState.Completed && job.RestartAfterCompletion)
        {
            _relocationRestartPending = true;
        }

        // 任意任务失败或取消，都说明用户可能还需要停留在当前界面处理问题，
        // 此时不自动退出；只要迁移计划还在，手动退出时仍会移动 exe。
        if (job.State is InstallJobState.Failed or InstallJobState.Canceled)
        {
            _relocationRestartBlocked = true;
        }

        if (!_relocationRestartPending || _relocationRestartScheduled || _isExiting)
        {
            return;
        }

        // 用户可能又修改了数据根目录，旧迁移计划已经取消，这时不需要再重启。
        if (!AppRelocationService.HasPendingRelocation)
        {
            _relocationRestartPending = false;
            return;
        }

        if (_host.InstallJobManager.HasActiveJobs)
        {
            // 还有任务在运行或暂停，先等待；只提示一次，避免每次任务事件都弹提示。
            if (!_relocationRestartWaitingNotified)
            {
                _relocationRestartWaitingNotified = true;
                ShowToast(
                    "安装完成。还有其他安装任务在进行，全部结束后会自动重启，以完成 MyEnv.exe 迁移。",
                    InfoBarSeverity.Informational);
            }

            return;
        }

        if (_relocationRestartBlocked)
        {
            _relocationRestartPending = false;
            ShowToast(
                "有其他安装任务未完成，MyEnv.exe 迁移将在退出应用后执行。",
                InfoBarSeverity.Warning);
            return;
        }

        _relocationRestartScheduled = true;
        ShowToast(
            $"安装完成，应用将在 {AppConstants.RelocationRestartDelayMilliseconds / 1000} 秒后自动重启，"
            + "以完成 MyEnv.exe 迁移…",
            InfoBarSeverity.Informational);
        _ = RestartForExecutableRelocationAsync();
    }

    /// <summary>留出短暂时间让用户看到提示，然后正常退出，交给辅助进程完成 exe 迁移。</summary>
    private async Task RestartForExecutableRelocationAsync()
    {
        await Task.Delay(AppConstants.RelocationRestartDelayMilliseconds);

        if (_isExiting)
        {
            return;
        }

        // 等待期间用户可能又启动了别的安装，或另一个任务失败 / 取消，或迁移计划被取消。
        // 这些情况下都不能直接退出；等下一次任务状态变化再决定，或者留给手动退出。
        if (_host.InstallJobManager.HasActiveJobs ||
            _relocationRestartBlocked ||
            !AppRelocationService.HasPendingRelocation)
        {
            _relocationRestartScheduled = false;

            if (_relocationRestartBlocked)
            {
                _relocationRestartPending = false;
                ShowToast(
                    "有其他安装任务未完成，MyEnv.exe 迁移将在退出应用后执行。",
                    InfoBarSeverity.Warning);
            }

            return;
        }

        RequestExit();
    }

    /// <summary>徽标只统计仍在进行或暂停的任务；失败任务在下载页里单独显示。</summary>
    private void UpdateDownloadBadge()
    {
        if (_downloadsNavItem is null)
        {
            return;
        }

        var activeCount = _host.InstallJobManager.GetAllJobs()
            .Count(job => job.State is InstallJobState.Running or InstallJobState.Paused);

        _downloadsNavItem.InfoBadge = activeCount > 0
            ? new InfoBadge { Value = activeCount }
            : null;
    }

    private void UpdateAppName()
    {
        var appName = _host.Repository.Settings.AppName;

        Title = appName;
        AppTitleText.Text = appName;

        if (TrayIconElement is not null)
        {
            TrayIconElement.ToolTipText = appName;
        }
    }

    private void ConfigureTrayIcon()
    {
        try
        {
            TrayIconElement.ToolTipText = _host.Repository.Settings.AppName;

            _trayIconStream = typeof(App).Assembly.GetManifestResourceStream(
                AppConstants.EmbeddedTrayIconName);
            if (_trayIconStream is not null)
            {
                _trayDrawingIcon = new System.Drawing.Icon(_trayIconStream);
                TrayIconElement.Icon = _trayDrawingIcon;
            }

            // SecondWindow 模式会新建一个透明窗口来承载 XAML MenuFlyout，
            // 因而能显示 WinUI 3 原生的圆角、亚克力与 Segoe Fluent 图标；
            // 默认的 PopupMenu 模式会转换成旧的 Win32 菜单样式。
            var menu = new MenuFlyout
            {
                MenuFlyoutPresenterStyle =
                    (Style)Application.Current.Resources["TrayMenuFlyoutPresenterStyle"]
            };

            var openItem = new MenuFlyoutItem
            {
                Text = "打开主窗口",
                Icon = new FontIcon { Glyph = "\uE8A7" },
                Command = new RelayCommand(() => DispatcherQueue.TryEnqueue(ShowMainWindow))
            };

            var settingsItem = new MenuFlyoutItem
            {
                Text = "设置",
                Icon = new FontIcon { Glyph = "\uE713" },
                Command = new RelayCommand(() => DispatcherQueue.TryEnqueue(() =>
                {
                    ShowMainWindow();
                    NavigateToSettings();
                }))
            };

            var exitItem = new MenuFlyoutItem
            {
                Text = "退出",
                Icon = new FontIcon { Glyph = "\uE7E8" },
                Command = new RelayCommand(() => DispatcherQueue.TryEnqueue(RequestExit))
            };

            menu.Items.Add(openItem);
            menu.Items.Add(settingsItem);
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(exitItem);

            TrayIconElement.ContextMenuMode = ContextMenuMode.SecondWindow;
            TrayIconElement.ContextFlyout = menu;
            TrayIconElement.LeftClickCommand = new RelayCommand(ShowMainWindow);
            TrayIconElement.NoLeftClickDelay = true;

            // 参数 false 表示不启用“效率模式”，避免隐藏到托盘时页面刷新被系统节流。
            TrayIconElement.ForceCreate(false);
        }
        catch (Exception ex)
        {
            AppLog.Error("初始化托盘图标失败", ex);
        }
    }

    private void ConfigureHotkey()
    {
        var handle = WindowNative.GetWindowHandle(this);
        _showWindowMessage = NativeMethods.RegisterWindowMessage(AppConstants.SingleInstanceShowMessageName);

        if (_windowMessageRouter.Initialize(handle))
        {
            // 只把单实例唤醒消息加入白名单，其余窗口消息不会进入事件分发。
            if (_showWindowMessage != 0)
            {
                _windowMessageRouter.WatchMessage(_showWindowMessage);
            }

            _windowMessageRouter.MessageReceived += OnWindowMessage;
        }

        _hotkeyService.Initialize(_windowMessageRouter);
        _hotkeyService.Pressed += OnHotkeyPressed;

        var initialHotkey = _host.Repository.Settings.ToggleWindowHotkey;
        var result = _hotkeyService.Apply(initialHotkey);
        if (result.Success)
        {
            _appliedHotkey = CloneHotkey(initialHotkey);
        }
        else
        {
            AppLog.Warn($"启动时注册全局快捷键失败：{result.Message}");
        }
    }

    /// <summary>处理单实例广播：重复启动 exe 时把已经运行的窗口显示到前台。</summary>
    private void OnWindowMessage(object? sender, WindowMessageEventArgs args)
    {
        if (_showWindowMessage == 0 || args.Message != _showWindowMessage)
        {
            return;
        }

        args.Handled = true;
        DispatcherQueue.TryEnqueue(ShowMainWindow);
    }

    private void ApplyHotkeyIfChanged(HotkeySetting? setting)
    {
        if (HotkeysEqual(_appliedHotkey, setting))
        {
            return;
        }

        var result = _hotkeyService.Apply(setting);
        if (result.Success)
        {
            _appliedHotkey = CloneHotkey(setting);
        }
        else
        {
            AppLog.Warn($"应用新的全局快捷键失败：{result.Message}");
        }
    }

    private void OnHotkeyPressed(object? sender, EventArgs e)
    {
        var handle = WindowNative.GetWindowHandle(this);
        if (AppWindow.IsVisible && NativeMethods.GetForegroundWindow() == handle)
        {
            AppWindow.Hide();
        }
        else
        {
            ShowMainWindow();
        }
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_shutdownForElevation)
        {
            // 提权重启退出：不拦截到托盘、不停服务、不进入关闭确认流程。
            _isExiting = true;
            return;
        }

        if (!_isExiting)
        {
            if (_host.Repository.Settings.CloseBehavior == CloseBehavior.MinimizeToTray)
            {
                args.Cancel = true;
                AppWindow.Hide();
                return;
            }

            _isExiting = true;
        }

        if (!ShouldStopServicesOnExit())
        {
            return;
        }

        // 停止服务是异步操作，不能阻塞 Closing；先取消本次关闭，
        // 等所有服务处理完毕后再调用 Close() 真正退出。
        args.Cancel = true;
        if (_isStoppingServicesOnExit)
        {
            return;
        }

        _isStoppingServicesOnExit = true;
        _ = StopServicesAndExitAsync();
    }

    /// <summary>
    /// 只在“确实要退出应用”且设置开启时停止服务。
    /// 关闭到托盘不算退出，因此不会触发停止。
    /// </summary>
    private bool ShouldStopServicesOnExit() =>
        _isExiting &&
        !_stopServicesOnExitCompleted &&
        _host.Repository.Settings.StopServicesOnExit;

    private async Task StopServicesAndExitAsync()
    {
        try
        {
            ShowToast("正在停止所有正在运行的服务…", InfoBarSeverity.Informational);
            var failures = await _host.ServiceManager.StopAllRunningAsync();
            // 进程内文件服务器（FTP / WebDAV）不在安装记录中，单独停止。
            failures = failures.Concat(await _host.StopAllFileServersAsync()).ToList();
            if (failures.Count > 0)
            {
                // 个别服务停止失败不应该阻止用户退出，记录日志后继续关闭。
                AppLog.Warn(
                    $"退出前有 {failures.Count} 个服务未能停止：{string.Join("；", failures)}");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("退出应用前停止服务失败", ex);
        }
        finally
        {
            _stopServicesOnExitCompleted = true;
            _isStoppingServicesOnExit = false;
            Close();
        }
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        // 日志查看器、配置编辑、常用配置等独立窗口随主窗口一起关闭，否则进程会被残留在后台。
        LogViewerWindow.CloseAll();
        FileServerLogWindow.CloseAll();
        ConfigEditorWindow.CloseAll();
        MySqlCommonConfigWindow.CloseAll();
        PostgreSqlCommonConfigWindow.CloseAll();
        RedisCommonConfigWindow.CloseAll();

        _host.Repository.SettingsChanged -= OnSettingsChanged;
        _host.Repository.InstalledServicesChanged -= OnInstalledComponentsChanged;
        _host.Repository.InstalledLanguagesChanged -= OnInstalledComponentsChanged;
        _host.InstallJobManager.JobStateChanged -= OnInstallJobStateChanged;
        Navigation.ItemInvoked -= OnNavigationItemInvoked;
        ContentFrame.Navigated -= OnContentFrameNavigated;
        AppWindow.Closing -= OnAppWindowClosing;

        _hotkeyService.Pressed -= OnHotkeyPressed;
        _hotkeyService.Dispose();
        _windowMessageRouter.MessageReceived -= OnWindowMessage;
        _windowMessageRouter.Dispose();

        try
        {
            TrayIconElement.Dispose();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"释放托盘图标失败：{ex.Message}");
        }

        _trayDrawingIcon?.Dispose();
        _trayDrawingIcon = null;
        _trayIconStream?.Dispose();
        _trayIconStream = null;
    }

    private static HotkeySetting? CloneHotkey(HotkeySetting? setting) =>
        setting is null
            ? null
            : new HotkeySetting
            {
                Modifiers = setting.Modifiers,
                VirtualKey = setting.VirtualKey
            };

    private static bool HotkeysEqual(HotkeySetting? left, HotkeySetting? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        return left.Modifiers == right.Modifiers && left.VirtualKey == right.VirtualKey;
    }
}
