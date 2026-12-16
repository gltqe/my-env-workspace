using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using MyEnv.Core;
using MyEnv.Dialogs;
using MyEnv.Models;
using MyEnv.Services;
using MyEnv.ViewModels;
using Windows.Foundation;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

// Windows.System 中也有同名的 DispatcherQueueTimer，这里显式指定使用 UI 线程的版本。
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace MyEnv.Pages;

/// <summary>
/// 设置页。选项类设置（关闭行为、主题、材质、菜单显示与排序）修改后立即写入并生效；
/// 输入类设置（应用名称、全局快捷键）需要通过“应用”按钮确认。
/// 第二侧栏和右侧内容双向联动：点击分类滚动到对应卡片，滚动内容时自动选中对应分类。
/// </summary>
public sealed partial class SettingsPage : Page
{
    private readonly AppHost _host;
    private readonly FrameworkElement[] _sections;
    private readonly DispatcherQueueTimer _sectionSyncTimer;
    private readonly DispatcherQueueTimer _scrollSuppressTimer;

    private bool _isLoading;
    private bool _isBuildingMenu;
    private bool _isSyncingSectionSelection;
    private bool _isSidebarScrolling;
    private bool _isChangingDataRoot;
    private bool _isSwitchingCatalog;
    private bool _isCatalogSubscribed;

    // 通过导航参数进入设置页时，需要等页面完成布局后再滚动到目标分类。
    private SettingsSection? _pendingSection;

    public ObservableCollection<MenuSettingItem> ServiceMenuItems { get; } = [];

    public ObservableCollection<MenuSettingItem> LanguageMenuItems { get; } = [];

    public SettingsPage()
    {
        InitializeComponent();

        _host = AppHost.Current
            ?? throw new InvalidOperationException("应用尚未完成初始化。");

        // 顺序必须与第二侧栏的列表项顺序一致。
        _sections =
        [
            GeneralSection,
            DirectoriesSection,
            CacheSection,
            DownloadSection,
            AppearanceSection,
            HotkeySection,
            MenuSection
        ];

        ServiceMenuItemsControl.ItemsSource = ServiceMenuItems;
        LanguageMenuItemsControl.ItemsSource = LanguageMenuItems;

        // 滚动停止后再同步侧栏，避免滚动过程中选中项快速跳动。
        _sectionSyncTimer = DispatcherQueue.CreateTimer();
        _sectionSyncTimer.Interval = TimeSpan.FromMilliseconds(AppConstants.SettingsSectionSyncDebounceMilliseconds);
        _sectionSyncTimer.IsRepeating = false;
        _sectionSyncTimer.Tick += (_, _) => SyncSectionSelectionWithScroll();

        // 点击侧栏后有一小段滚动动画，这期间不根据滚动位置反向修改选中项。
        _scrollSuppressTimer = DispatcherQueue.CreateTimer();
        _scrollSuppressTimer.Interval = TimeSpan.FromMilliseconds(AppConstants.SettingsSectionScrollSuppressMilliseconds);
        _scrollSuppressTimer.IsRepeating = false;
        _scrollSuppressTimer.Tick += (_, _) => _isSidebarScrolling = false;

        InitializeOptionSources();

        // 页面创建时布局尚未完成，这里只同步选中项，不触发滚动。
        _isSyncingSectionSelection = true;
        SectionList.SelectedIndex = 0;
        _isSyncingSectionSelection = false;

        Loaded += SettingsPage_Loaded;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        _pendingSection = e.Parameter is SettingsPageParameter parameter ? parameter.Section : null;
        LoadSettings();
        _isSidebarScrolling = false;
        SettingsScrollViewer.ChangeView(null, 0, null, disableAnimation: true);
        SelectSection(0);

        if (!_isCatalogSubscribed)
        {
            _isCatalogSubscribed = true;
            _host.CatalogService.StateChanged += OnCatalogStateChanged;
        }

        RefreshCatalogControls();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        if (_isCatalogSubscribed)
        {
            _isCatalogSubscribed = false;
            _host.CatalogService.StateChanged -= OnCatalogStateChanged;
        }
    }

    /// <summary>页面布局完成后再处理导航参数，确保目标卡片已经可以滚动定位。</summary>
    private void SettingsPage_Loaded(object sender, RoutedEventArgs e)
    {
        if (_pendingSection is not { } section)
        {
            return;
        }

        _pendingSection = null;
        NavigateToSection(section);
    }

    /// <summary>下拉框的选项全部使用中文，显示内容与内部枚举值分开。</summary>
    private void InitializeOptionSources()
    {
        CloseBehaviorComboBox.ItemsSource = new[]
        {
            new SettingOption<CloseBehavior>(CloseBehavior.MinimizeToTray, "最小化到系统托盘"),
            new SettingOption<CloseBehavior>(CloseBehavior.Exit, "退出应用")
        };

        ThemeComboBox.ItemsSource = new[]
        {
            new SettingOption<AppThemeMode>(AppThemeMode.System, "跟随系统"),
            new SettingOption<AppThemeMode>(AppThemeMode.Light, "浅色"),
            new SettingOption<AppThemeMode>(AppThemeMode.Dark, "深色")
        };

        BackdropComboBox.ItemsSource = new[]
        {
            new SettingOption<BackdropKind>(BackdropKind.Mica, "云母"),
            new SettingOption<BackdropKind>(BackdropKind.Acrylic, "亚克力")
        };

        CatalogSourceComboBox.ItemsSource = new[]
        {
            new SettingOption<CatalogSourceKind>(CatalogSourceKind.GitHub, "GitHub"),
            new SettingOption<CatalogSourceKind>(CatalogSourceKind.Gitee, "Gitee"),
            new SettingOption<CatalogSourceKind>(CatalogSourceKind.Custom, "自定义")
        };

        GitHubProxyComboBox.ItemsSource = DownloadProxyCatalog.All
            .Select(proxy => new SettingOption<string>(proxy.Id, proxy.DisplayName))
            .ToArray();

        // 选项顺序和文案与需求保持一致；具体天数由枚举映射，不在这里参与计算。
        ArchiveRetentionComboBox.ItemsSource = new[]
        {
            new SettingOption<ArchiveRetentionPolicy>(
                ArchiveRetentionPolicy.DeleteImmediately,
                "立刻删除"),
            new SettingOption<ArchiveRetentionPolicy>(
                ArchiveRetentionPolicy.Keep3Days,
                $"{AppConstants.ArchiveRetentionThreeDays} 天"),
            new SettingOption<ArchiveRetentionPolicy>(
                ArchiveRetentionPolicy.Keep7Days,
                $"{AppConstants.ArchiveRetentionSevenDays} 天"),
            new SettingOption<ArchiveRetentionPolicy>(
                ArchiveRetentionPolicy.Keep30Days,
                $"{AppConstants.ArchiveRetentionThirtyDays} 天"),
            new SettingOption<ArchiveRetentionPolicy>(
                ArchiveRetentionPolicy.Keep150Days,
                $"{AppConstants.ArchiveRetentionOneHundredFiftyDays} 天"),
            new SettingOption<ArchiveRetentionPolicy>(
                ArchiveRetentionPolicy.Never,
                "不删除")
        };
    }

    /// <summary>把当前设置加载到界面。加载期间屏蔽控件事件，避免误写配置。</summary>
    private void LoadSettings()
    {
        _isLoading = true;
        try
        {
            var settings = _host.Repository.Settings;

            AppNameTextBox.Text = settings.AppName;
            CloseBehaviorComboBox.SelectedItem = FindOption(CloseBehaviorComboBox, settings.CloseBehavior);
            StopServicesOnExitCheckBox.IsChecked = settings.StopServicesOnExit;
            ThemeComboBox.SelectedItem = FindOption(ThemeComboBox, settings.Theme);
            BackdropComboBox.SelectedItem = FindOption(BackdropComboBox, settings.Backdrop);
            ArchiveRetentionComboBox.SelectedItem =
                FindOption(ArchiveRetentionComboBox, settings.ArchiveRetention);

            HotkeyRecorderControl.SetSetting(settings.ToggleWindowHotkey);

            CatalogSourceComboBox.SelectedItem = FindOption(CatalogSourceComboBox, settings.CatalogSource);
            CustomCatalogLocationTextBox.Text = settings.CustomCatalogLocation;
            UseGitHubProxyCheckBox.IsChecked = settings.UseGitHubDownloadProxy;
            GitHubProxyComboBox.SelectedItem = FindOption(GitHubProxyComboBox, settings.GitHubProxyId);
            UpdateCustomCatalogPanel();
            UpdateProxyControls();

            RefreshDirectoryTexts();

            _isBuildingMenu = true;
            BuildMenuItems(ServiceMenuItems, ComponentCatalog.Services, settings.ServiceOrder, settings.EnabledServiceIds);
            BuildLanguageMenuItems();
        }
        finally
        {
            _isBuildingMenu = false;
            _isLoading = false;
        }
    }

    private static SettingOption<T>? FindOption<T>(ComboBox comboBox, T value) =>
        comboBox.Items
            .OfType<SettingOption<T>>()
            .FirstOrDefault(option => EqualityComparer<T>.Default.Equals(option.Value, value));

    private void RefreshDirectoryTexts()
    {
        DataRootTextBox.Text = _host.Repository.DataRoot;
        ExecutablePathTextBox.Text = AppPaths.ExecutablePath;

        var canRelocate = false;
        var hint = string.Empty;

        try
        {
            var targetExecutable = AppPaths.GetExecutablePathForDataRoot(_host.Repository.DataRoot);
            var coLocated = AppPaths.PathsEqual(targetExecutable, AppPaths.ExecutablePath);

            if (coLocated)
            {
                hint = "MyEnv.exe 已经与数据根目录位于同一个目录，备份时直接复制整个文件夹即可。";
            }
            else if (!AppRelocationService.IsSelfRelocationSupported)
            {
                hint = "当前不是单文件发布版，无法自动迁移 MyEnv.exe。如需移动程序，请手动移动整个程序文件夹。";
            }
            else
            {
                canRelocate = true;
                hint = $"与数据根目录同级的程序位置：{targetExecutable}。点击“迁移程序”后，应用会在退出时自动移动并重新启动。";
            }
        }
        catch (Exception ex)
        {
            hint = $"无法计算程序位置：{ex.Message}";
        }

        ExecutableLocationHintIcon.Text = hint;
        RelocateExecutableButton.IsEnabled = canRelocate && !_isChangingDataRoot;
    }

    private bool SaveSettingsOrReport()
    {
        var result = _host.Repository.SaveSettings();
        if (result.Success)
        {
            return true;
        }

        ReportMessage(result.Message, InfoBarSeverity.Error);
        return false;
    }

    // ---------------------------------------------------------------- 通用

    private void ApplyAppName_Click(object sender, RoutedEventArgs e) => ApplyAppName();

    private void AppNameTextBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
        {
            return;
        }

        e.Handled = true;
        ApplyAppName();
    }

    private void ApplyAppName()
    {
        var appName = AppNameTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(appName))
        {
            ReportMessage("应用名称不能为空。", InfoBarSeverity.Warning);
            AppNameTextBox.Focus(FocusState.Programmatic);
            return;
        }

        var settings = _host.Repository.Settings;
        if (string.Equals(settings.AppName, appName, StringComparison.Ordinal))
        {
            AppNameTextBox.Text = settings.AppName;
            return;
        }

        settings.AppName = appName;
        if (!SaveSettingsOrReport())
        {
            return;
        }

        // NormalizeSettings 会再次修剪名称，这里显示最终真正写入的值。
        AppNameTextBox.Text = _host.Repository.Settings.AppName;
        App.ShowToast("应用名称已更新。");
    }

    private void CloseBehaviorComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || CloseBehaviorComboBox.SelectedItem is not SettingOption<CloseBehavior> option)
        {
            return;
        }

        var settings = _host.Repository.Settings;
        if (settings.CloseBehavior == option.Value)
        {
            return;
        }

        settings.CloseBehavior = option.Value;
        SaveSettingsOrReport();
    }

    /// <summary>
    /// “退出时停止所有服务”是选项类设置，勾选或取消后立即写入，
    /// 主窗口下次退出时会读取这个值决定是否先停止服务。
    /// </summary>
    private void StopServicesOnExitCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (_isLoading)
        {
            return;
        }

        var settings = _host.Repository.Settings;
        var enabled = StopServicesOnExitCheckBox.IsChecked == true;
        if (settings.StopServicesOnExit == enabled)
        {
            return;
        }

        settings.StopServicesOnExit = enabled;
        if (SaveSettingsOrReport())
        {
            App.ShowToast(enabled ? "退出应用时将停止所有服务。" : "退出应用时将保留正在运行的服务。");
            return;
        }

        // 写入失败时把勾选状态还原，避免界面与 settings.json 不一致。
        StopServicesOnExitCheckBox.IsChecked = !enabled;
    }

    // ---------------------------------------------------------------- 目录

    private async void PickDataRoot_Click(object sender, RoutedEventArgs e)
    {
        if (_isChangingDataRoot)
        {
            return;
        }

        var folder = await FolderPickerHelper.PickFolderAsync();
        if (folder is not null)
        {
            await ShowMigrationDialogAsync(folder);
        }
    }

    private async void UseDefaultDataRoot_Click(object sender, RoutedEventArgs e)
    {
        if (_isChangingDataRoot)
        {
            return;
        }

        await ShowMigrationDialogAsync(AppPaths.DefaultHomeDirectory);
    }

    /// <summary>
    /// 先弹出确认对话框，展示迁移前后的路径，并由用户决定是否将 MyEnv.exe 同步迁移到新文件夹。
    /// 只有用户点击“开始迁移”后才真正搬动数据目录。
    /// </summary>
    private async Task ShowMigrationDialogAsync(string selectedDirectory)
    {
        string target;
        try
        {
            target = AppPaths.ResolveDataRootSelection(selectedDirectory);
        }
        catch (Exception ex)
        {
            ReportMessage($"所选位置无效：{ex.Message}", InfoBarSeverity.Error);
            return;
        }

        if (AppPaths.PathsEqual(target, _host.Repository.DataRoot))
        {
            ReportMessage(
                "数据根目录没有变化。如果只想移动 MyEnv.exe，请使用“程序位置”中的“迁移程序”。",
                InfoBarSeverity.Informational);
            return;
        }

        var dialog = new DataRootMigrationDialog(_host.Repository.DataRoot, target)
        {
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        await ApplyDataRootAsync(target, dialog.MoveExecutable);
    }

    /// <summary>
    /// 切换数据根目录。用户选中的是“存放位置”，真正的数据根目录固定是其中的 MyEnvHome；
    /// config/cache/logs/services/languages 会作为一个整体移动，
    /// 因此先确认没有服务或安装任务在运行，避免 exe、日志或下载文件被占用导致搬迁失败。
    /// </summary>
    private async Task ApplyDataRootAsync(string path, bool moveExecutable)
    {
        if (_isChangingDataRoot)
        {
            return;
        }

        // 复选框默认勾选，用户可能没注意。真正搬迁前再确认一次，
        // 允许改为只迁移数据，避免程序被意外搬走。
        if (moveExecutable)
        {
            var executableDialog = new SyncExecutableMigrationDialog(
                path,
                SyncExecutableMigrationScenario.DataRoot)
            {
                XamlRoot = XamlRoot
            };

            var executableChoice = await executableDialog.ShowAsync();
            if (executableChoice == ContentDialogResult.None)
            {
                return;
            }

            moveExecutable = executableChoice == ContentDialogResult.Primary;
        }

        // 真正改动磁盘前先按实际需要探测权限；权限不足时询问是否提权重启。
        var access = _host.DataRootManager.CheckAccess(path, moveExecutable);
        if (await ElevationService.EnsureAccessAsync(access, "迁移数据根目录失败", XamlRoot) !=
            AccessDecision.Proceed)
        {
            return;
        }

        SetDataRootBusy(true);
        try
        {
            App.ShowToast(
                moveExecutable
                    ? "正在迁移数据根目录，并准备移动 MyEnv.exe，请稍候…"
                    : "正在检查并迁移数据根目录，请稍候…",
                InfoBarSeverity.Informational);

            var outcome = await _host.DataRootManager.ChangeAsync(path, moveExecutable);
            if (!outcome.Success)
            {
                ReportMessage(outcome.Message, InfoBarSeverity.Error);
                RefreshDirectoryTexts();
                return;
            }

            RefreshDirectoryTexts();

            // 迁移成功但 Java / Node.js 环境需要手动重新激活、或 exe 未能安排迁移时，用警告样式提醒。
            if (!string.IsNullOrWhiteSpace(outcome.Warning))
            {
                ReportMessage(
                    outcome.Message + Environment.NewLine + outcome.Warning,
                    InfoBarSeverity.Warning);
            }

            if (outcome.ExecutableRelocationScheduled)
            {
                // 数据已经搬完，exe 还在运行；这里询问是否立刻退出完成迁移。
                await ConfirmRestartForRelocationAsync(outcome.TargetExecutablePath);
                return;
            }

            if (string.IsNullOrWhiteSpace(outcome.Warning))
            {
                App.ShowToast(outcome.Message);
            }
        }
        finally
        {
            SetDataRootBusy(false);
        }
    }

    /// <summary>
    /// 数据迁移完成后引导用户重启。点击“立即重启”会正常退出应用，
    /// 隐藏的辅助进程随后把 exe 搬到新位置并重新启动。
    /// </summary>
    private async Task ConfirmRestartForRelocationAsync(string? targetExecutable)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "数据已迁移",
            Content = new TextBlock
            {
                Text = "MyEnv.exe 将在退出应用后自动移动到新位置，并重新启动。"
                       + (string.IsNullOrWhiteSpace(targetExecutable)
                           ? string.Empty
                           : Environment.NewLine + Environment.NewLine + targetExecutable),
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = "立即重启",
            CloseButtonText = "稍后",
            DefaultButton = ContentDialogButton.Primary
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            App.Shell?.RequestExit();
            return;
        }

        App.ShowToast("数据已迁移。MyEnv.exe 会在下次退出应用时自动移动并重启。");
    }

    /// <summary>
    /// 只迁移程序位置：数据目录保持不变，把 exe 搬到当前 MyEnvHome 的上级目录。
    /// 适用于之前只迁移过数据、程序仍留在旧目录的情况。
    /// </summary>
    private async void RelocateExecutable_Click(object sender, RoutedEventArgs e)
    {
        if (_isChangingDataRoot)
        {
            return;
        }

        if (!AppRelocationService.IsSelfRelocationSupported)
        {
            ReportMessage(
                "当前不是单文件发布版，无法自动迁移 MyEnv.exe。请手动移动整个程序文件夹。",
                InfoBarSeverity.Warning);
            return;
        }

        var targetExecutable = AppPaths.GetExecutablePathForDataRoot(_host.Repository.DataRoot);
        if (AppPaths.PathsEqual(targetExecutable, AppPaths.ExecutablePath))
        {
            ReportMessage("MyEnv.exe 已经与数据根目录位于同一目录，无需移动。", InfoBarSeverity.Informational);
            return;
        }

        var targetDirectory = Path.GetDirectoryName(targetExecutable);
        if (string.IsNullOrWhiteSpace(targetDirectory))
        {
            ReportMessage("无法确定 MyEnv.exe 的目标目录。", InfoBarSeverity.Error);
            return;
        }

        var oldDirectory = Path.GetDirectoryName(AppPaths.ExecutablePath) ?? string.Empty;
        var access = AccessGuard.Combine(
            AccessGuard.CheckDirectoryWritable(targetDirectory),
            AccessGuard.CheckDirectoryWritable(oldDirectory));
        if (await ElevationService.EnsureAccessAsync(access, "迁移程序位置失败", XamlRoot) !=
            AccessDecision.Proceed)
        {
            return;
        }

        var validation = AppRelocationService.ValidateTarget(_host.Repository.DataRoot);
        if (!validation.Success)
        {
            ReportMessage(validation.Message, InfoBarSeverity.Error);
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "迁移程序位置",
            Content = new TextBlock
            {
                Text = "MyEnv.exe 当前所在："
                       + Environment.NewLine
                       + AppPaths.ExecutablePath
                       + Environment.NewLine
                       + Environment.NewLine
                       + "将移动到："
                       + Environment.NewLine
                       + targetExecutable
                       + Environment.NewLine
                       + Environment.NewLine
                       + "点击“退出并迁移”后应用会关闭，移动完成后自动重新启动。",
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = "退出并迁移",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        // 先把按钮和进度状态锁住，避免用户在退出前重复点击。
        SetDataRootBusy(true);
        var scheduleResult = await AppRelocationService.ScheduleAsync(_host.Repository.DataRoot);
        if (!scheduleResult.Success)
        {
            SetDataRootBusy(false);
            ReportMessage(scheduleResult.Message, InfoBarSeverity.Error);
            return;
        }

        App.Shell?.RequestExit();
    }

    private void SetDataRootBusy(bool busy)
    {
        _isChangingDataRoot = busy;
        PickDataRootButton.IsEnabled = !busy;
        UseDefaultDataRootButton.IsEnabled = !busy;
        DataRootProgressRing.IsActive = busy;
        DataRootProgressRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;

        // 迁移过程中程序位置也可能变化，统一在这里刷新按钮状态。
        RefreshDirectoryTexts();
    }

    private void OpenDataRoot_Click(object sender, RoutedEventArgs e)
    {
        FileSystemHelper.OpenInExplorer(_host.Repository.DataRoot);
    }

    private void OpenExecutableDirectory_Click(object sender, RoutedEventArgs e)
    {
        FileSystemHelper.OpenInExplorer(AppPaths.AppDirectory);
    }

    private void OpenConfigDirectory_Click(object sender, RoutedEventArgs e)
    {
        FileSystemHelper.OpenInExplorer(_host.Repository.ConfigDirectory);
    }

    private void OpenCacheDirectory_Click(object sender, RoutedEventArgs e)
    {
        FileSystemHelper.OpenInExplorer(_host.Repository.CacheDirectory);
    }

    private void OpenLogDirectory_Click(object sender, RoutedEventArgs e)
    {
        FileSystemHelper.OpenInExplorer(_host.Repository.LogDirectory);
    }

    private void OpenServicesDirectory_Click(object sender, RoutedEventArgs e)
    {
        FileSystemHelper.OpenInExplorer(_host.Repository.ServicesInstallRoot);
    }

    private void OpenLanguagesDirectory_Click(object sender, RoutedEventArgs e)
    {
        FileSystemHelper.OpenInExplorer(_host.Repository.LanguagesInstallRoot);
    }

    // ---------------------------------------------------------------- 下载配置

    private void OnCatalogStateChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isCatalogSubscribed)
            {
                RefreshCatalogControls();
            }
        });
    }

    private void CatalogSourceComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || _isSwitchingCatalog ||
            CatalogSourceComboBox.SelectedItem is not SettingOption<CatalogSourceKind> option)
        {
            return;
        }

        UpdateCustomCatalogPanel();
        if (option.Value == _host.Repository.Settings.CatalogSource)
        {
            return;
        }

        // 自定义来源需要先填写地址或选择文件，由“应用”按钮触发生效。
        if (option.Value == CatalogSourceKind.Custom)
        {
            return;
        }

        _ = SwitchCatalogSourceAsync(option.Value, null);
    }

    private async void ApplyCustomCatalogButton_Click(object sender, RoutedEventArgs e)
    {
        await SwitchCatalogSourceAsync(CatalogSourceKind.Custom, CustomCatalogLocationTextBox.Text);
    }

    private async void PickCatalogFileButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.Shell is null)
        {
            return;
        }

        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary
        };
        picker.FileTypeFilter.Add(".json");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.Shell));

        var file = await picker.PickSingleFileAsync();
        if (file is not null)
        {
            CustomCatalogLocationTextBox.Text = file.Path;
            CatalogSourceComboBox.SelectedItem = FindOption(CatalogSourceComboBox, CatalogSourceKind.Custom);
        }
    }

    /// <summary>切换清单来源：先抓取并校验候选清单，成功后才替换当前来源与缓存。</summary>
    private async Task SwitchCatalogSourceAsync(CatalogSourceKind kind, string? customLocation)
    {
        if (_isSwitchingCatalog)
        {
            return;
        }

        _isSwitchingCatalog = true;
        SetCatalogBusy(true);
        try
        {
            var result = await _host.CatalogService.SwitchSourceAsync(kind, customLocation);
            if (!result.Success)
            {
                ReportMessage(result.Message, InfoBarSeverity.Error);
                RestoreCatalogSelection();
                return;
            }

            CustomCatalogLocationTextBox.Text = _host.Repository.Settings.CustomCatalogLocation;
            ReportMessage(result.Message, InfoBarSeverity.Success);
        }
        finally
        {
            _isSwitchingCatalog = false;
            SetCatalogBusy(false);
            UpdateCustomCatalogPanel();
            RefreshCatalogControls();
        }
    }

    private void RestoreCatalogSelection()
    {
        var previous = _isLoading;
        _isLoading = true;
        try
        {
            var settings = _host.Repository.Settings;
            CatalogSourceComboBox.SelectedItem = FindOption(CatalogSourceComboBox, settings.CatalogSource);
            CustomCatalogLocationTextBox.Text = settings.CustomCatalogLocation;
        }
        finally
        {
            _isLoading = previous;
        }
    }

    private async void RefreshCatalogSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_host.CatalogService.ActiveLocation is null)
        {
            ReportMessage("当前没有可用的清单来源，请先选择或应用一个清单来源。", InfoBarSeverity.Warning);
            return;
        }

        var result = await _host.CatalogService.RefreshAsync();
        ReportMessage(
            result.Message,
            result.Success ? InfoBarSeverity.Success : InfoBarSeverity.Error);
    }

    private void UseGitHubProxyCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (_isLoading)
        {
            return;
        }

        var settings = _host.Repository.Settings;
        var enabled = UseGitHubProxyCheckBox.IsChecked == true;
        if (settings.UseGitHubDownloadProxy == enabled)
        {
            return;
        }

        settings.UseGitHubDownloadProxy = enabled;
        if (SaveSettingsOrReport())
        {
            UpdateProxyControls();
            App.ShowToast(enabled ? "已启用 GitHub 代理。" : "已关闭 GitHub 代理。");
            return;
        }

        UseGitHubProxyCheckBox.IsChecked = !enabled;
    }

    private void GitHubProxyComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || GitHubProxyComboBox.SelectedItem is not SettingOption<string> option)
        {
            return;
        }

        var settings = _host.Repository.Settings;
        if (string.Equals(settings.GitHubProxyId, option.Value, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        settings.GitHubProxyId = option.Value;
        SaveSettingsOrReport();
    }

    private void UpdateCustomCatalogPanel()
    {
        var isCustom = (CatalogSourceComboBox.SelectedItem as SettingOption<CatalogSourceKind>)?.Value
                       == CatalogSourceKind.Custom;
        CustomCatalogPanel.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateProxyControls()
    {
        var enabled = UseGitHubProxyCheckBox.IsChecked == true;
        GitHubProxyComboBox.IsEnabled = enabled;
    }

    private void SetCatalogBusy(bool busy)
    {
        CatalogSourceComboBox.IsEnabled = !busy;
        RefreshCatalogSettingsButton.IsEnabled = !busy;
        PickCatalogFileButton.IsEnabled = !busy;
    }

    private void RefreshCatalogControls()
    {
        var service = _host.CatalogService;
        var snapshot = service.Current;
        var source = snapshot?.Source ?? service.ActiveLocation;
        var sourceText = source?.DisplayName ?? "未配置来源";
        if (snapshot is null)
        {
            CatalogStatusText.Text = $"当前来源：{sourceText} · 尚未获取到可用清单";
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
            CatalogStatusText.Text =
                $"当前来源：{snapshot.Source.DisplayName} · {provenance} · 更新时间 {snapshot.FetchedAt.ToLocalTime():yyyy-MM-dd HH:mm}";
        }

        var busy = service.IsRefreshing;
        CatalogSettingsProgressRing.IsActive = busy;
        CatalogSettingsProgressRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        CatalogSourceComboBox.IsEnabled = !busy && !_isSwitchingCatalog;
        RefreshCatalogSettingsButton.IsEnabled = !busy && !_isSwitchingCatalog && service.ActiveLocation is not null;

        var error = service.LastError;
        CatalogErrorText.Text = error ?? string.Empty;
        CatalogErrorText.Visibility = string.IsNullOrWhiteSpace(error)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    // ---------------------------------------------------------------- 外观

    private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || ThemeComboBox.SelectedItem is not SettingOption<AppThemeMode> option)
        {
            return;
        }

        var settings = _host.Repository.Settings;
        if (settings.Theme == option.Value)
        {
            return;
        }

        settings.Theme = option.Value;
        SaveSettingsOrReport();
    }

    private void BackdropComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || BackdropComboBox.SelectedItem is not SettingOption<BackdropKind> option)
        {
            return;
        }

        var settings = _host.Repository.Settings;
        if (settings.Backdrop == option.Value)
        {
            return;
        }

        settings.Backdrop = option.Value;
        SaveSettingsOrReport();
    }

    // ---------------------------------------------------------------- 缓存

    /// <summary>
    /// 安装包保留时间属于选项类设置，修改后立即保存。
    /// 清理动作只在下次启动时执行，因此这里不需要立即扫描缓存。
    /// </summary>
    private void ArchiveRetentionComboBox_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (_isLoading ||
            ArchiveRetentionComboBox.SelectedItem is not SettingOption<ArchiveRetentionPolicy> option)
        {
            return;
        }

        var settings = _host.Repository.Settings;
        if (settings.ArchiveRetention == option.Value)
        {
            return;
        }

        settings.ArchiveRetention = option.Value;
        SaveSettingsOrReport();
    }

    // ---------------------------------------------------------------- 快捷键

    private void ApplyHotkey_Click(object sender, RoutedEventArgs e)
    {
        var shell = App.Shell;
        if (shell is null)
        {
            ReportMessage("主窗口尚未准备好，暂时无法应用快捷键。", InfoBarSeverity.Error);
            return;
        }

        var settings = _host.Repository.Settings;
        var oldHotkey = CloneHotkey(settings.ToggleWindowHotkey);
        var newHotkey = CloneHotkey(HotkeyRecorderControl.Setting);

        // 先实际注册一次，确认没有被其他程序占用，再写入设置。
        var applyResult = shell.TryApplyHotkey(newHotkey);
        if (!applyResult.Success)
        {
            ReportMessage(applyResult.Message, InfoBarSeverity.Error);
            HotkeyRecorderControl.SetSetting(oldHotkey);
            return;
        }

        settings.ToggleWindowHotkey = newHotkey;
        var saveResult = _host.Repository.SaveSettings();
        if (!saveResult.Success)
        {
            // 写入失败时把注册和内存中的设置一起回滚，避免界面与实际不一致。
            settings.ToggleWindowHotkey = oldHotkey;
            shell.TryApplyHotkey(oldHotkey);
            ReportMessage(saveResult.Message, InfoBarSeverity.Error);
            return;
        }

        HotkeyRecorderControl.SetSetting(newHotkey);
        App.ShowToast("快捷键已应用。");
    }

    private void ClearHotkey_Click(object sender, RoutedEventArgs e)
    {
        // 这里只清空输入；与录制一样需要点击“应用”后才会真正取消快捷键。
        HotkeyRecorderControl.Clear();
    }

    private static HotkeySetting? CloneHotkey(HotkeySetting? setting) =>
        setting is null
            ? null
            : new HotkeySetting
            {
                Modifiers = setting.Modifiers,
                VirtualKey = setting.VirtualKey
            };

    // ---------------------------------------------------------------- 左侧菜单

    private void BuildMenuItems(
        ObservableCollection<MenuSettingItem> target,
        IReadOnlyList<ComponentDefinition> allComponents,
        IEnumerable<string> order,
        IEnumerable<string> enabledIds)
    {
        foreach (var existing in target)
        {
            existing.PropertyChanged -= MenuItem_PropertyChanged;
        }

        target.Clear();

        var enabled = enabledIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var byId = allComponents.ToDictionary(item => item.Id, StringComparer.OrdinalIgnoreCase);
        var ordered = new List<ComponentDefinition>();

        foreach (var id in order)
        {
            if (byId.TryGetValue(id, out var definition) && !ordered.Contains(definition))
            {
                ordered.Add(definition);
            }
        }

        foreach (var definition in allComponents.Where(definition => !ordered.Contains(definition)))
        {
            ordered.Add(definition);
        }

        foreach (var definition in ordered)
        {
            var item = new MenuSettingItem(definition, enabled.Contains(definition.Id));
            item.PropertyChanged += MenuItem_PropertyChanged;
            target.Add(item);
        }
    }

    private void BuildLanguageMenuItems()
    {
        foreach (var existing in LanguageMenuItems)
        {
            existing.PropertyChanged -= MenuItem_PropertyChanged;
        }

        LanguageMenuItems.Clear();

        var settings = _host.Repository.Settings;
        var enabled = settings.EnabledLanguageIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var byId = LanguageMenuUnits.All.ToDictionary(item => item.Id, StringComparer.OrdinalIgnoreCase);
        var ordered = new List<LanguageMenuUnit>();

        foreach (var id in settings.LanguageOrder)
        {
            if (byId.TryGetValue(id, out var unit) && !ordered.Contains(unit))
            {
                ordered.Add(unit);
            }
        }

        foreach (var unit in LanguageMenuUnits.All.Where(unit => !ordered.Contains(unit)))
        {
            ordered.Add(unit);
        }

        foreach (var unit in ordered)
        {
            var item = new MenuSettingItem(unit, enabled.Contains(unit.Id));
            item.PropertyChanged += MenuItem_PropertyChanged;
            LanguageMenuItems.Add(item);
        }
    }

    private void MenuItem_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isLoading || _isBuildingMenu || e.PropertyName != nameof(MenuSettingItem.IsEnabled))
        {
            return;
        }

        SaveMenuSettings();
    }

    /// <summary>菜单的勾选和排序都是选项类操作，修改后立即持久化并刷新左侧导航。</summary>
    private void SaveMenuSettings()
    {
        var settings = _host.Repository.Settings;

        settings.EnabledServiceIds = ServiceMenuItems
            .Where(item => item.IsAvailable && item.IsEnabled)
            .Select(item => item.Id)
            .ToList();
        settings.ServiceOrder = ServiceMenuItems.Select(item => item.Id).ToList();

        settings.EnabledLanguageIds = LanguageMenuItems
            .Where(item => item.IsAvailable && item.IsEnabled)
            .Select(item => item.Id)
            .ToList();
        settings.LanguageOrder = LanguageMenuItems.Select(item => item.Id).ToList();

        SaveSettingsOrReport();
    }

    private void MoveServiceUp_Click(object sender, RoutedEventArgs e) =>
        MoveItem(ServiceMenuItems, sender, -1);

    private void MoveServiceDown_Click(object sender, RoutedEventArgs e) =>
        MoveItem(ServiceMenuItems, sender, 1);

    private void MoveLanguageUp_Click(object sender, RoutedEventArgs e) =>
        MoveItem(LanguageMenuItems, sender, -1);

    private void MoveLanguageDown_Click(object sender, RoutedEventArgs e) =>
        MoveItem(LanguageMenuItems, sender, 1);

    private void MoveItem(ObservableCollection<MenuSettingItem> items, object sender, int offset)
    {
        if (sender is not Button { Tag: string id })
        {
            return;
        }

        var item = items.FirstOrDefault(entry =>
            string.Equals(entry.Id, id, StringComparison.OrdinalIgnoreCase));
        if (item is null)
        {
            return;
        }

        var index = items.IndexOf(item);
        var targetIndex = index + offset;
        if (targetIndex < 0 || targetIndex >= items.Count)
        {
            return;
        }

        items.Move(index, targetIndex);
        SaveMenuSettings();
    }

    // ---------------------------------------------------------------- 侧栏联动

    /// <summary>定位到指定设置分类：同步侧栏选中项并把对应卡片滚动到顶部。</summary>
    public void NavigateToSection(SettingsSection section)
    {
        var index = Array.IndexOf(_sections, ResolveSection(section));
        if (index < 0)
        {
            return;
        }

        SelectSection(index);
        BringSectionIntoView(index);
    }

    /// <summary>把设置分类枚举映射到对应的卡片元素，避免直接依赖侧栏顺序的下标。</summary>
    private FrameworkElement ResolveSection(SettingsSection section) => section switch
    {
        SettingsSection.General => GeneralSection,
        SettingsSection.Directories => DirectoriesSection,
        SettingsSection.Cache => CacheSection,
        SettingsSection.Download => DownloadSection,
        SettingsSection.Appearance => AppearanceSection,
        SettingsSection.Hotkey => HotkeySection,
        SettingsSection.Menu => MenuSection,
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, null)
    };

    /// <summary>点击第二侧栏的分类时，滚动到对应卡片。</summary>
    private void SectionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || _isSyncingSectionSelection)
        {
            return;
        }

        BringSectionIntoView(SectionList.SelectedIndex);
    }

    private void BringSectionIntoView(int index)
    {
        if (index < 0 || index >= _sections.Length)
        {
            return;
        }

        // 滚动动画期间暂停“滚动位置 → 侧栏选中”的反向同步。
        _isSidebarScrolling = true;
        _scrollSuppressTimer.Stop();
        _scrollSuppressTimer.Start();

        _sections[index].StartBringIntoView(new BringIntoViewOptions
        {
            AnimationDesired = true,
            VerticalAlignmentRatio = 0
        });
    }

    /// <summary>滚动结束后，根据当前停在顶部的卡片选中对应分类。</summary>
    private void SettingsScrollViewer_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
    {
        if (_isLoading || _isSidebarScrolling)
        {
            return;
        }

        _sectionSyncTimer.Stop();
        _sectionSyncTimer.Start();
    }

    private void SyncSectionSelectionWithScroll()
    {
        if (_isSidebarScrolling || XamlRoot is null)
        {
            return;
        }

        var index = 0;
        var offset = SettingsScrollViewer.VerticalOffset;

        if (SettingsScrollViewer.ScrollableHeight - offset <= 1)
        {
            // 已经滚到底部，直接选中最后一类。
            index = _sections.Length - 1;
        }
        else
        {
            for (var i = 0; i < _sections.Length; i++)
            {
                var top = _sections[i]
                    .TransformToVisual(SettingsScrollViewer)
                    .TransformPoint(new Point(0, 0)).Y;

                if (top <= AppConstants.SettingsSectionScrollThreshold)
                {
                    index = i;
                }
            }
        }

        SelectSection(index);
    }

    private void Section_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (_isLoading || sender is not FrameworkElement element)
        {
            return;
        }

        // 点击卡片或卡片内的设置项时，只同步侧栏选中项，不额外滚动页面。
        var index = Array.IndexOf(_sections, element);
        SelectSection(index);
    }

    private void SelectSection(int index)
    {
        if (index < 0 || index >= _sections.Length || SectionList.SelectedIndex == index)
        {
            return;
        }

        _isSyncingSectionSelection = true;
        try
        {
            SectionList.SelectedIndex = index;
        }
        finally
        {
            _isSyncingSectionSelection = false;
        }
    }

    /// <summary>
    /// 设置页的所有报错、警告和提示统一走窗口顶部的浮动提示：
    /// 自动消失、不占布局，也不会把滚动位置拉回页面顶部。
    /// </summary>
    private static void ReportMessage(string message, InfoBarSeverity severity) =>
        App.ShowToast(message, severity);

    /// <summary>下拉框选项：Value 写回设置，Label 用于显示。</summary>
    private sealed class SettingOption<T>(T value, string label)
    {
        public T Value { get; } = value;

        public string Label { get; } = label;

        public override string ToString() => Label;
    }
}
