using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.ViewModels;

namespace MyEnv.Pages;

/// <summary>
/// 语言环境页：管理已安装的 Java 版本，切换用户级 JAVA_HOME，并展示系统环境检测结果。
/// </summary>
public sealed partial class LanguagePage : Page, IComponentPage
{
    private readonly AppHost _host;
    private readonly ObservableCollection<LanguageVersionItem> _versions = [];

    private ComponentDefinition? _definition;
    private LanguageVersionItem? _selectedItem;
    private bool _isBusy;
    private bool _isRefreshingEnvironment;

    public string ComponentId { get; private set; } = ComponentCatalog.JavaId;

    public LanguagePage()
    {
        InitializeComponent();

        _host = AppHost.Current
            ?? throw new InvalidOperationException("应用尚未完成初始化。");

        VersionList.ItemsSource = _versions;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        if (e.Parameter is ComponentPageParameter parameter)
        {
            ComponentId = parameter.ComponentId;
        }

        _definition = ComponentCatalog.Find(ComponentId);
        if (_definition is not null)
        {
            LanguageNameText.Text = _definition.DisplayName;
            LanguageDescriptionText.Text = _definition.Description;
            LanguageIcon.Glyph = _definition.Glyph;

            // 优先显示组件官网 favicon；没有图标文件时保留字体图标。
            var iconImage = ComponentIcon.CreateImageSource(_definition.IconSource);
            LanguageIconImage.Source = iconImage;
            LanguageIconImage.Visibility = iconImage is null ? Visibility.Collapsed : Visibility.Visible;
            LanguageIcon.Visibility = iconImage is null ? Visibility.Visible : Visibility.Collapsed;
        }

        LoadVersions();
        _ = RefreshEnvironmentAsync();
    }

    private void LoadVersions()
    {
        var previousVersion = _selectedItem?.Model.Version;
        var installed = _host.Repository.GetInstalledLanguages(ComponentId);

        _versions.Clear();
        foreach (var language in installed)
        {
            _versions.Add(new LanguageVersionItem(language)
            {
                IsActive = _host.LanguageManager.IsActive(language)
            });
        }

        NoVersionsPanel.Visibility = _versions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var target = _versions.FirstOrDefault(item =>
                         string.Equals(item.Version, previousVersion, StringComparison.OrdinalIgnoreCase))
                     ?? _versions.FirstOrDefault();
        VersionList.SelectedItem = target;

        if (target is null)
        {
            ShowNoVersion();
        }
    }

    private void VersionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (VersionList.SelectedItem is LanguageVersionItem item)
        {
            ShowDetail(item);
        }
        else
        {
            ShowNoVersion();
        }
    }

    private void ShowDetail(LanguageVersionItem item)
    {
        _selectedItem = item;
        VersionDetailContent.Visibility = Visibility.Visible;
        NoVersionCard.Visibility = Visibility.Collapsed;
        PageInfoBar.IsOpen = false;

        var model = item.Model;
        DetailVersionText.Text = $"Java {item.Version}";
        DetailSourceValue.Text = string.IsNullOrWhiteSpace(model.SourceName) ? "-" : model.SourceName;
        DetailInstalledAtValue.Text = model.InstalledAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        DetailJavaHomeValue.Text = model.InstallPath;
        DetailPathValue.Text = model.InstallPath;

        UpdateActiveVisuals();
    }

    private void ShowNoVersion()
    {
        _selectedItem = null;
        VersionDetailContent.Visibility = Visibility.Collapsed;
        NoVersionCard.Visibility = Visibility.Visible;
        PageInfoBar.IsOpen = false;
    }

    private void UpdateActiveVisuals()
    {
        if (_selectedItem is null)
        {
            return;
        }

        foreach (var item in _versions)
        {
            item.IsActive = _host.LanguageManager.IsActive(item.Model);
        }

        var isActive = _selectedItem.IsActive;
        ActiveBadge.Visibility = isActive ? Visibility.Visible : Visibility.Collapsed;
        DetailStatusValue.Text = isActive ? "当前使用" : "已安装";
        SwitchEnvironmentButton.Content = isActive ? "当前使用" : "切换到此版本";
        SwitchEnvironmentButton.IsEnabled = !isActive && !_isBusy;
    }

    private async void SwitchEnvironmentButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _selectedItem.IsActive || _isBusy)
        {
            return;
        }

        var model = _selectedItem.Model;
        var confirm = new ContentDialog
        {
            Title = $"切换到 Java {model.Version}？",
            Content = "将修改当前用户的 JAVA_HOME，并把该版本的 bin 目录加入 PATH。"
                      + Environment.NewLine
                      + "如果系统级 PATH 会优先找到其他 Java，还会请求管理员权限，"
                      + "把系统 JAVA_HOME 同步到此版本。"
                      + Environment.NewLine
                      + "已经打开的终端、IDE 需要重新打开才会读取新环境。",
            PrimaryButtonText = "切换",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        if (await confirm.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        _isBusy = true;
        SwitchEnvironmentButton.IsEnabled = false;

        try
        {
            var result = await _host.LanguageManager.ActivateAsync(model);
            if (!result.Success)
            {
                await ShowMessageAsync("切换环境失败", result.Message);
                return;
            }

            UpdateActiveVisuals();
            App.ShowResult(result);
            await RefreshEnvironmentAsync();
        }
        finally
        {
            _isBusy = false;
            UpdateActiveVisuals();
        }
    }

    private async void UninstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _isBusy)
        {
            return;
        }

        var item = _selectedItem;
        var isActive = item.IsActive;
        var warning = item.Model.IsInPlace
            ? isActive
                ? "该版本直接使用原目录。移除记录会先清理 JAVA_HOME / PATH，但不会删除原目录中的文件。"
                : "该版本直接使用原目录。移除记录不会删除原目录中的文件。"
            : isActive
                ? "这是当前正在使用的版本。卸载会先清理 JAVA_HOME / PATH，再删除安装目录，此操作无法撤销。"
                : "卸载会删除安装目录，此操作无法撤销。";

        var confirm = new ContentDialog
        {
            Title = $"卸载 Java {item.Version}？",
            Content = warning,
            PrimaryButtonText = "卸载",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };

        if (await confirm.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        _isBusy = true;
        SwitchEnvironmentButton.IsEnabled = false;

        try
        {
            var result = await _host.LanguageManager.UninstallAsync(item.Model);
            if (!result.Success)
            {
                await ShowMessageAsync("卸载失败", result.Message);
                return;
            }

            LoadVersions();
            await RefreshEnvironmentAsync();
            App.ShowResult(result);
        }
        finally
        {
            _isBusy = false;
            UpdateActiveVisuals();
        }
    }

    private async void RefreshEnvironmentButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshEnvironmentAsync();
    }

    private async Task RefreshEnvironmentAsync()
    {
        if (_isRefreshingEnvironment)
        {
            return;
        }

        _isRefreshingEnvironment = true;
        try
        {
            var info = await _host.JavaEnvironmentService.DetectEnvironmentAsync();

            EnvUserJavaHomeText.Text = info.UserJavaHome ?? "未设置";
            EnvMachineJavaHomeText.Text = info.MachineJavaHome ?? "未设置";
            EnvPathJavaText.Text = info.PathJavaExecutable ?? "未找到（PATH 中没有 java.exe）";
            EnvJavaVersionText.Text = info.PathJavaVersion ?? "-";
        }
        catch (Exception ex)
        {
            AppLog.Error("读取 Java 环境信息失败", ex);
            PageInfoBar.Severity = InfoBarSeverity.Error;
            PageInfoBar.Message = $"读取 Java 环境信息失败：{ex.Message}";
            PageInfoBar.IsOpen = true;
        }
        finally
        {
            _isRefreshingEnvironment = false;
        }
    }

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is not null)
        {
            FileSystemHelper.OpenInExplorer(_selectedItem.Model.InstallPath);
        }
    }

    private void InstallVersionButton_Click(object sender, RoutedEventArgs e)
    {
        App.Shell?.NavigateToInstall(ComponentId);
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = "知道了",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        await dialog.ShowAsync();
    }
}
