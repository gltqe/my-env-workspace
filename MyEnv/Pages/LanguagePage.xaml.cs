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
/// 语言环境页：管理已安装的语言版本并切换环境。
/// Java 使用 JAVA_HOME + PATH；Node.js 只需要维护 PATH，并额外展示 / 切换 npm 安装源。
/// </summary>
public sealed partial class LanguagePage : Page, IComponentPage, IRefreshablePage
{
    private readonly AppHost _host;
    private readonly ObservableCollection<LanguageVersionItem> _versions = [];

    private ComponentDefinition? _definition;
    private LanguageVersionItem? _selectedItem;
    private bool _isBusy;
    private bool _isRefreshingEnvironment;

    public string ComponentId { get; private set; } = ComponentCatalog.JavaId;

    private bool IsJavaScript =>
        string.Equals(ComponentId, ComponentCatalog.JavaScriptId, StringComparison.OrdinalIgnoreCase);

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

        ConfigureLanguageSpecificTexts();
        LoadVersions();
        _ = RefreshEnvironmentAsync();
    }

    /// <summary>
    /// 后台安装任务完成后由主窗口调用：重新读取已安装语言版本和环境状态。
    /// 停留在语言页时新安装的 Java 会直接出现在列表中，不需要手动切页。
    /// </summary>
    public async Task RefreshFromExternalChangeAsync()
    {
        LoadVersions();
        await RefreshEnvironmentAsync();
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

        var model = item.Model;
        DetailVersionText.Text = $"{_definition?.DisplayName ?? ComponentId} {item.Version}";
        DetailSourceValue.Text = string.IsNullOrWhiteSpace(model.SourceName) ? "-" : model.SourceName;
        DetailInstalledAtValue.Text = model.InstalledAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        DetailJavaHomeValue.Text = model.InstallPath;
        DetailPathValue.Text = model.InstallPath;

        // npm 信息是 Node.js 专属内容，其他语言保持隐藏。
        NpmVersionPanel.Visibility = IsJavaScript ? Visibility.Visible : Visibility.Collapsed;
        NpmRegistryPanel.Visibility = IsJavaScript ? Visibility.Visible : Visibility.Collapsed;
        SwitchNpmRegistryButton.Visibility = IsJavaScript ? Visibility.Visible : Visibility.Collapsed;
        if (IsJavaScript)
        {
            DetailNpmRegistryValue.Text = NpmRegistryService.DescribeRegistry(
                _host.NpmRegistryService.ReadUserRegistry());
            _ = RefreshNpmVersionAsync(model);
        }

        UpdateActiveVisuals();
    }

    private void ShowNoVersion()
    {
        _selectedItem = null;
        VersionDetailContent.Visibility = Visibility.Collapsed;
        NoVersionCard.Visibility = Visibility.Visible;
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
        SwitchNpmRegistryButton.IsEnabled = !_isBusy;
    }

    private async void SwitchEnvironmentButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _selectedItem.IsActive || _isBusy)
        {
            return;
        }

        var model = _selectedItem.Model;

        // 先确认系统 PATH 中没有会抢占的可执行文件；有冲突时先引导用户手动删除，删干净才继续。
        var conflictsResolved = await SystemPathConflictPrompt.EnsureResolvedAsync(
            XamlRoot,
            _definition?.DisplayName ?? ComponentId,
            () => _host.LanguageManager.GetSystemPathConflicts(model));
        if (!conflictsResolved)
        {
            return;
        }

        var confirm = new ContentDialog
        {
            Title = $"切换到 {_definition?.DisplayName ?? ComponentId} {model.Version}？",
            Content = BuildSwitchConfirmationContent(),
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
                App.ShowToast($"切换环境失败：{result.Message}", InfoBarSeverity.Error);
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
        var warning = BuildUninstallWarningContent(item.Model.IsInPlace, isActive);

        var confirm = new ContentDialog
        {
            Title = $"卸载 {_definition?.DisplayName ?? ComponentId} {item.Version}？",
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
                App.ShowToast($"卸载失败：{result.Message}", InfoBarSeverity.Error);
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
        if (IsJavaScript)
        {
            var info = await _host.JavaScriptEnvironmentService.DetectEnvironmentAsync();
            EnvValue1Text.Text = info.PathNodeExecutable ?? "未找到（PATH 中没有 node.exe）";
            EnvValue2Text.Text = info.NodeVersion ?? "-";
            EnvValue3Text.Text = info.NpmVersion ?? "-";
            EnvValue4Text.Text = NpmRegistryService.DescribeRegistry(
                _host.NpmRegistryService.ReadUserRegistry());

            if (_selectedItem is not null)
            {
                DetailNpmRegistryValue.Text = EnvValue4Text.Text;
            }
        }
        else
        {
            var info = await _host.JavaEnvironmentService.DetectEnvironmentAsync();
            EnvValue1Text.Text = info.UserJavaHome ?? "未设置";
            EnvValue2Text.Text = info.MachineJavaHome ?? "未设置";
            EnvValue3Text.Text = info.PathJavaExecutable ?? "未找到（PATH 中没有 java.exe）";
            EnvValue4Text.Text = info.PathJavaVersion ?? "-";
        }
    }
    catch (Exception ex)
    {
        var languageName = _definition?.DisplayName ?? ComponentId;
        AppLog.Error($"读取 {languageName} 环境信息失败", ex);
        App.ShowToast($"读取 {languageName} 环境信息失败：{ex.Message}", InfoBarSeverity.Error);
    }
    finally
    {
        _isRefreshingEnvironment = false;
    }
}

/// <summary>查询选中 Node.js 版本自带的 npm 版本；用户手动升级过 npm 时也能显示实际版本。</summary>
private async Task RefreshNpmVersionAsync(InstalledLanguage language)
{
    DetailNpmVersionValue.Text = "正在读取…";
    var fallback = ComponentCatalog
        .FindVersion(ComponentCatalog.JavaScript, language.Version)?.NpmVersion;

    try
    {
        var version = await NpmRegistryService.GetNpmVersionAsync(language);
        if (!ReferenceEquals(_selectedItem?.Model, language))
        {
            // 读取期间用户切换了选中项，不要覆盖新版本的显示。
            return;
        }

        DetailNpmVersionValue.Text = !string.IsNullOrWhiteSpace(version)
            ? version
            : string.IsNullOrWhiteSpace(fallback)
                ? "未找到（npm 可能已被移除）"
                : fallback;
    }
    catch (Exception ex)
    {
        AppLog.Warn($"读取 npm 版本失败：{language.InstallPath}，{ex.Message}");
        DetailNpmVersionValue.Text = string.IsNullOrWhiteSpace(fallback) ? "读取失败" : fallback;
    }
}

/// <summary>选择预设安装源或填写自定义地址，写入当前用户的 .npmrc。</summary>
private async void SwitchNpmRegistryButton_Click(object sender, RoutedEventArgs e)
{
    if (!IsJavaScript || _isBusy)
    {
        return;
    }

    var currentRegistry = _host.NpmRegistryService.ReadUserRegistry()
                          ?? NpmRegistryCatalog.OfficialUrl;

    var registryBox = new TextBox
    {
        Text = currentRegistry,
        Header = "安装源地址",
        PlaceholderText = NpmRegistryCatalog.OfficialUrl
    };

    var presetComboBox = new ComboBox
    {
        ItemsSource = NpmRegistryCatalog.All,
        DisplayMemberPath = nameof(NpmRegistry.Name),
        SelectedItem = NpmRegistryCatalog.FindByUrl(currentRegistry),
        HorizontalAlignment = HorizontalAlignment.Stretch
    };
    presetComboBox.SelectionChanged += (_, _) =>
    {
        if (presetComboBox.SelectedItem is NpmRegistry registry)
        {
            registryBox.Text = registry.Url;
        }
    };

    var panel = new StackPanel { Spacing = 12 };
    panel.Children.Add(new TextBlock
    {
        Text = "选择预设安装源，或直接填写自定义地址。",
        TextWrapping = TextWrapping.Wrap
    });
    panel.Children.Add(presetComboBox);
    panel.Children.Add(registryBox);
    panel.Children.Add(new TextBlock
    {
        Text = "将写入当前用户的 .npmrc，只影响当前用户，不修改项目内的配置。",
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap
    });

    var dialog = new ContentDialog
    {
        Title = "切换 npm 安装源",
        Content = panel,
        PrimaryButtonText = "保存",
        CloseButtonText = "取消",
        DefaultButton = ContentDialogButton.Primary,
        XamlRoot = XamlRoot
    };

    if (await dialog.ShowAsync() != ContentDialogResult.Primary)
    {
        return;
    }

    var result = _host.NpmRegistryService.SetUserRegistry(registryBox.Text);
    if (!result.Success)
    {
        App.ShowToast(result.Message, InfoBarSeverity.Error);
        return;
    }

    App.ShowResult(result);
    await RefreshEnvironmentAsync();
}

/// <summary>配置与语言类型相关的标题、环境变量标签和空状态文案。</summary>
private void ConfigureLanguageSpecificTexts()
{
    if (_definition is null)
    {
        return;
    }

    PageTitleText.Text = $"{_definition.DisplayName} 环境";

    if (IsJavaScript)
    {
        EnvironmentCardTitle.Text = "系统 Node.js 环境";
        EnvLabel1.Text = "PATH 中的 node";
        EnvLabel2.Text = "node -v";
        EnvLabel3.Text = "npm -v";
        EnvLabel4.Text = "npm 安装源";
        NoVersionTitleText.Text = "还没有安装 Node.js";
        NoVersionHintText.Text = "点击左下角的“安装新版本”下载 Node.js，npm 会随版本一起安装，之后即可切换环境。";
        DetailEnvTargetLabel.Text = "PATH 目标";
    }
    else
    {
        EnvironmentCardTitle.Text = "系统 Java 环境";
        EnvLabel1.Text = "用户级 JAVA_HOME";
        EnvLabel2.Text = "系统级 JAVA_HOME";
        EnvLabel3.Text = "PATH 中的 java";
        EnvLabel4.Text = "java -version";
        NoVersionTitleText.Text = "还没有可管理的 Java 版本";
        NoVersionHintText.Text = "点击左下角的“安装新版本”下载 OpenJDK，安装完成后即可切换环境。";
        DetailEnvTargetLabel.Text = "环境变量目标";
    }
}

private string BuildSwitchConfirmationContent()
{
    if (IsJavaScript)
    {
        return "将把该版本的 Node.js 目录加入当前用户的 PATH，并移除本程序之前写入的 Node.js 路径。"
               + Environment.NewLine
               + "npm 会随 Node.js 一起切换。"
               + Environment.NewLine
               + "如果系统级 PATH 中存在其他 Node.js 路径，会先提示你手动删除。"
               + Environment.NewLine
               + "已经打开的终端、IDE 需要重新打开才会读取新环境。";
    }

    return "将修改当前用户的 JAVA_HOME，并把该版本的 bin 目录加入 PATH。"
           + Environment.NewLine
           + "如果系统级 PATH 中存在会抢占的 Java 路径，会先提示你手动删除。"
           + Environment.NewLine
           + "已经打开的终端、IDE 需要重新打开才会读取新环境。";
}

private string BuildUninstallWarningContent(bool isInPlace, bool isActive)
{
    if (IsJavaScript)
    {
        if (isInPlace)
        {
            return isActive
                ? "该版本直接使用原目录。移除记录会先清理 PATH，但不会删除原目录中的文件。"
                : "该版本直接使用原目录。移除记录不会删除原目录中的文件。";
        }

        return isActive
            ? "这是当前正在使用的版本。卸载会先清理 PATH，再删除安装目录，此操作无法撤销。"
            : "卸载会删除安装目录，此操作无法撤销。";
    }

    return isInPlace
        ? isActive
            ? "该版本直接使用原目录。移除记录会先清理 JAVA_HOME / PATH，但不会删除原目录中的文件。"
            : "该版本直接使用原目录。移除记录不会删除原目录中的文件。"
        : isActive
            ? "这是当前正在使用的版本。卸载会先清理 JAVA_HOME / PATH，再删除安装目录，此操作无法撤销。"
            : "卸载会删除安装目录，此操作无法撤销。";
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
}
