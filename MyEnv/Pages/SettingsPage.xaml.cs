using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.ViewModels;
using Windows.Foundation;
using Windows.System;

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

    public ObservableCollection<MenuSettingItem> ServiceMenuItems { get; } = [];

    public ObservableCollection<MenuSettingItem> LanguageMenuItems { get; } = [];

    public SettingsPage()
    {
        InitializeComponent();

        _host = AppHost.Current
            ?? throw new InvalidOperationException("应用尚未完成初始化。");

        // 顺序必须与第二侧栏的列表项顺序一致。
        _sections = [GeneralSection, DirectoriesSection, AppearanceSection, HotkeySection, MenuSection];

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
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        LoadSettings();
        _isSidebarScrolling = false;
        SettingsScrollViewer.ChangeView(null, 0, null, disableAnimation: true);
        SelectSection(0);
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

            HotkeyRecorderControl.SetSetting(settings.ToggleWindowHotkey);

            RefreshDirectoryTexts();

            _isBuildingMenu = true;
            BuildMenuItems(ServiceMenuItems, ComponentCatalog.Services, settings.ServiceOrder, settings.EnabledServiceIds);
            BuildMenuItems(LanguageMenuItems, ComponentCatalog.Languages, settings.LanguageOrder, settings.EnabledLanguageIds);
        }
        finally
        {
            _isBuildingMenu = false;
            _isLoading = false;
            PageInfoBar.IsOpen = false;
        }
    }

    private static SettingOption<T>? FindOption<T>(ComboBox comboBox, T value) =>
        comboBox.Items
            .OfType<SettingOption<T>>()
            .FirstOrDefault(option => EqualityComparer<T>.Default.Equals(option.Value, value));

    private void RefreshDirectoryTexts()
    {
        DataRootTextBox.Text = _host.Repository.DataRoot;
        DefaultDataRootRun.Text = AppPaths.DefaultHomeDirectory;
    }

    private bool SaveSettingsOrReport()
    {
        var result = _host.Repository.SaveSettings();
        if (result.Success)
        {
            return true;
        }

        ShowInfoBar(result.Message, InfoBarSeverity.Error);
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
            ShowInfoBar("应用名称不能为空。", InfoBarSeverity.Warning);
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
            await ApplyDataRootAsync(folder);
        }
    }

    private async void UseDefaultDataRoot_Click(object sender, RoutedEventArgs e)
    {
        if (_isChangingDataRoot)
        {
            return;
        }

        await ApplyDataRootAsync(AppPaths.DefaultHomeDirectory);
    }

    /// <summary>
    /// 切换数据根目录。config/cache/logs/services/languages 会作为一个整体移动，
    /// 因此先确认没有服务在运行，避免 exe 或日志文件被占用导致搬迁失败。
    /// </summary>
    private async Task ApplyDataRootAsync(string path)
    {
        string normalized;
        try
        {
            normalized = AppPaths.NormalizeDirectory(path);
            Directory.CreateDirectory(normalized);
        }
        catch (Exception ex)
        {
            ShowInfoBar($"数据根目录无效或无法创建：{ex.Message}", InfoBarSeverity.Error);
            return;
        }

        if (AppPaths.PathsEqual(normalized, _host.Repository.DataRoot))
        {
            RefreshDirectoryTexts();
            return;
        }

        // 运行中的 Nginx 会占用安装目录和日志文件，必须先停止。
        var runningServices = new List<string>();
        foreach (var service in _host.Repository.GetAllInstalledServices())
        {
            if (await _host.NginxService.IsRunningAsync(service))
            {
                var displayName = ComponentCatalog.Find(service.ServiceId)?.DisplayName
                                  ?? service.ServiceId;
                runningServices.Add($"{displayName} {service.Version}");
            }
        }

        if (runningServices.Count > 0)
        {
            ShowInfoBar(
                $"以下服务正在运行，请先停止后再修改数据根目录：{string.Join("、", runningServices)}",
                InfoBarSeverity.Warning);
            return;
        }

        SetDataRootBusy(true);
        try
        {
            var result = await _host.Repository.ChangeDataRootAsync(normalized);
            if (!result.Success)
            {
                ShowInfoBar(result.Message, InfoBarSeverity.Error);
                RefreshDirectoryTexts();
                return;
            }

            await ReactivateJavaEnvironmentAsync();
            RefreshDirectoryTexts();
            ShowInfoBar(result.Message, InfoBarSeverity.Success);
            App.ShowToast("数据根目录已切换。");
        }
        finally
        {
            SetDataRootBusy(false);
        }
    }

    /// <summary>
    /// 数据整体搬走后，已激活 Java 的安装路径发生了变化，
    /// 需要按新路径重新写入 JAVA_HOME 和用户 PATH，否则新开的终端仍指向旧目录。
    /// </summary>
    private async Task ReactivateJavaEnvironmentAsync()
    {
        var activePath = _host.Repository.RuntimeState.ActiveJavaPath;
        if (string.IsNullOrWhiteSpace(activePath))
        {
            return;
        }

        var language = _host.Repository.GetAllInstalledLanguages().FirstOrDefault(item =>
            string.Equals(item.LanguageId, ComponentCatalog.JavaId, StringComparison.OrdinalIgnoreCase)
            && AppPaths.PathsEqual(item.InstallPath, activePath));
        if (language is null)
        {
            return;
        }

        // 切换数据根目录后安装路径变了，重新激活可能需要同步系统 JAVA_HOME，
        // 因此走与语言页相同的异步流程。
        var result = await _host.JavaEnvironmentService.ActivateAsync(language);
        if (!result.Success)
        {
            ShowInfoBar($"Java 环境需要手动重新激活：{result.Message}", InfoBarSeverity.Warning);
        }
    }

    private void SetDataRootBusy(bool busy)
    {
        _isChangingDataRoot = busy;
        PickDataRootButton.IsEnabled = !busy;
        UseDefaultDataRootButton.IsEnabled = !busy;
        DataRootProgressRing.IsActive = busy;
        DataRootProgressRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenDataRoot_Click(object sender, RoutedEventArgs e)
    {
        FileSystemHelper.OpenInExplorer(_host.Repository.DataRoot);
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

    // ---------------------------------------------------------------- 快捷键

    private void ApplyHotkey_Click(object sender, RoutedEventArgs e)
    {
        var shell = App.Shell;
        if (shell is null)
        {
            ShowInfoBar("主窗口尚未准备好，暂时无法应用快捷键。", InfoBarSeverity.Error);
            return;
        }

        var settings = _host.Repository.Settings;
        var oldHotkey = CloneHotkey(settings.ToggleWindowHotkey);
        var newHotkey = CloneHotkey(HotkeyRecorderControl.Setting);

        // 先实际注册一次，确认没有被其他程序占用，再写入设置。
        var applyResult = shell.TryApplyHotkey(newHotkey);
        if (!applyResult.Success)
        {
            ShowInfoBar(applyResult.Message, InfoBarSeverity.Error);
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
            ShowInfoBar(saveResult.Message, InfoBarSeverity.Error);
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

    /// <summary>点击第二侧栏的分类时，滚动到对应卡片。</summary>
    private void SectionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || _isSyncingSectionSelection)
        {
            return;
        }

        var index = SectionList.SelectedIndex;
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

    private void ShowInfoBar(string message, InfoBarSeverity severity)
    {
        PageInfoBar.Severity = severity;
        PageInfoBar.Message = message;
        PageInfoBar.IsOpen = true;

        // 提示栏在内容顶部，出错时把视图带回顶部，避免用户看不到。
        SettingsScrollViewer.ChangeView(null, 0, null, disableAnimation: true);
    }

    /// <summary>下拉框选项：Value 写回设置，Label 用于显示。</summary>
    private sealed class SettingOption<T>(T value, string label)
    {
        public T Value { get; } = value;

        public string Label { get; } = label;

        public override string ToString() => Label;
    }
}
