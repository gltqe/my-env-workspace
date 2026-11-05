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

    private readonly AppHost _host;
    private readonly ThemeService _themeService = new();
    private readonly HotkeyService _hotkeyService = new();
    private readonly WindowMessageRouter _windowMessageRouter = new();

    private System.Drawing.Icon? _trayDrawingIcon;
    private Stream? _trayIconStream;
    private HotkeySetting? _appliedHotkey;
    private NavigationViewItem? _downloadsNavItem;
    private uint _showWindowMessage;
    private bool _suppressSelectionChange;
    private bool _isExiting;
    private bool _isStoppingServicesOnExit;
    private bool _stopServicesOnExitCompleted;

    public MainWindow()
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
        Navigation.SelectionChanged += OnNavigationSelectionChanged;
        ContentFrame.Navigated += OnContentFrameNavigated;
        AppWindow.Closing += OnAppWindowClosing;
        Closed += OnClosed;

        SelectTag(OverviewTag);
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

    /// <summary>切换到设置页。</summary>
    public void NavigateToSettings() => SelectTag(SettingsTag);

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

        _suppressSelectionChange = true;
        Navigation.MenuItems.Clear();
        Navigation.FooterMenuItems.Clear();

        Navigation.MenuItems.Add(CreateNavItem("概览", "\uE80F", OverviewTag));
        _downloadsNavItem = CreateNavItem("下载", "\uE896", DownloadsTag);
        Navigation.MenuItems.Add(_downloadsNavItem);
        Navigation.MenuItems.Add(CreateGroupItem(
            "服务",
            "\uE9F9",
            settings.ServiceOrder,
            settings.EnabledServiceIds));
        Navigation.MenuItems.Add(CreateGroupItem(
            "语言",
            "\uE943",
            settings.LanguageOrder,
            settings.EnabledLanguageIds));
        Navigation.FooterMenuItems.Add(CreateNavItem("设置", "\uE713", SettingsTag));

        _suppressSelectionChange = false;
        UpdateDownloadBadge();

        // 重建菜单会丢失选中项，这里尽量恢复原来的页面；组件被禁用时回到概览。
        if (currentTag is not null && TrySelectTag(currentTag))
        {
            return;
        }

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
        foreach (var id in order.Where(enabledSet.Contains))
        {
            var definition = ComponentCatalog.Find(id);
            if (definition is null || !definition.IsAvailable)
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

        group.IsExpanded = true;
        return group;
    }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_suppressSelectionChange)
        {
            return;
        }

        if (args.SelectedItemContainer is NavigationViewItem item)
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
                    ? typeof(ServicePage)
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
            case var type when type == typeof(ServicePage) || type == typeof(LanguagePage):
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
        if (!TrySelectTag(tag))
        {
            return;
        }

        // 选中项所在的分组保持展开，保证当前页面在菜单中可见。
        if (Navigation.SelectedItem is NavigationViewItem { } selected)
        {
            ExpandAncestors(selected);
        }
    }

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

    private void ExpandAncestors(NavigationViewItem selectedItem)
    {
        foreach (var entry in Navigation.MenuItems)
        {
            if (entry is NavigationViewItem item && item.MenuItems.Contains(selectedItem))
            {
                item.IsExpanded = true;
                return;
            }
        }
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
        BuildMenu();
    }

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
    private void OnInstallJobStateChanged(object? sender, InstallJob job) =>
        DispatcherQueue.TryEnqueue(UpdateDownloadBadge);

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
        // 日志查看器、配置编辑等独立窗口随主窗口一起关闭，否则进程会被残留在后台。
        LogViewerWindow.CloseAll();
        ConfigEditorWindow.CloseAll();

        _host.Repository.SettingsChanged -= OnSettingsChanged;
        _host.Repository.InstalledServicesChanged -= OnInstalledComponentsChanged;
        _host.Repository.InstalledLanguagesChanged -= OnInstalledComponentsChanged;
        _host.InstallJobManager.JobStateChanged -= OnInstallJobStateChanged;
        Navigation.SelectionChanged -= OnNavigationSelectionChanged;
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
