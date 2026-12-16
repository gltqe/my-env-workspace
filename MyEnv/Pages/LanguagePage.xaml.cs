using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MyEnv.Core;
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

    public string ComponentId { get; private set; } = ComponentCatalog.JavaOpenJdkId;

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
            // 读取用户 .npmrc 是磁盘操作，放到后台并异步回填，选中列表时不卡顿。
            _ = RefreshNpmRegistryValueAsync();
            _ = RefreshNpmVersionAsync(model);
        }

        UpdateActiveVisuals();
    }

    /// <summary>读取当前用户的 npm 安装源并显示；后台执行，避免选择版本时同步读盘。</summary>
    private async Task RefreshNpmRegistryValueAsync()
    {
        try
        {
            var description = await Task.Run(() =>
                NpmRegistryService.DescribeRegistry(_host.NpmRegistryService.ReadUserRegistry()));

            // 读取期间用户可能已切换到非 JavaScript 组件；只有仍显示 Node.js 详情时才回填。
            if (IsJavaScript)
            {
                DetailNpmRegistryValue.Text = description;
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"读取 npm 安装源失败：{ex.Message}");
        }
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

        // 切换环境会写入当前用户的 JAVA_HOME / PATH，先确认注册表用户环境可写。
        if (await ElevationService.EnsureAccessAsync(
                AccessGuard.CheckUserEnvironmentWritable(),
                "切换环境失败",
                XamlRoot) != AccessDecision.Proceed)
        {
            return;
        }

        _isBusy = true;
        SwitchEnvironmentButton.IsEnabled = false;

        try
        {
            // 直接写入用户级环境变量；如果系统 PATH 中还有用户自己配置的路径抢占，
            // 切换结果会带警告，由用户按 README 自行删除系统 PATH 条目。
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
        var warning = BuildUninstallWarningContent(isActive);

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

        // 卸载会删除安装目录，活动版本还会改写用户环境变量；先检查对应位置权限。
        var access = AccessGuard.Combine(
            AccessGuard.CheckDirectoryWritable(item.Model.InstallPath),
            AccessGuard.CheckDirectoryWritable(_host.Repository.DataRoot),
            AccessGuard.CheckUserEnvironmentWritable());
        if (await ElevationService.EnsureAccessAsync(access, "卸载失败", XamlRoot) !=
            AccessDecision.Proceed)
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
                await Task.Run(() => _host.NpmRegistryService.ReadUserRegistry()));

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
            ActiveJavaSourceText.Text = DescribeActiveJavaSource();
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

/// <summary>
/// 由运行时记录中的 ActiveJavaPath 反查当前生效的 Java 来源与版本，
/// 便于在任意一个 JDK 来源页面看到真正生效的是哪一个来源。
/// </summary>
private string DescribeActiveJavaSource()
{
    var activePath = _host.Repository.RuntimeState.ActiveJavaPath;
    if (string.IsNullOrWhiteSpace(activePath))
    {
        return "未设置";
    }

    var language = _host.Repository.GetAllInstalledLanguages().FirstOrDefault(item =>
        ComponentCatalog.IsJavaLanguageId(item.LanguageId) &&
        AppPaths.PathsEqual(item.InstallPath, activePath));
    if (language is null)
    {
        return $"未匹配到已安装记录：{activePath}";
    }

    var sourceName = ComponentCatalog.Find(language.LanguageId)?.DisplayName ?? language.LanguageId;
    return $"{sourceName} {language.Version}";
}

/// <summary>查询选中 Node.js 版本自带的 npm 版本；用户手动升级过 npm 时也能显示实际版本。</summary>
private async Task RefreshNpmVersionAsync(InstalledLanguage language)
{
    DetailNpmVersionValue.Text = "正在读取…";
    var fallback = _host.CatalogService
        .FindVersion(ComponentCatalog.JavaScriptId, language.Version)?.NpmVersion ?? string.Empty;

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

    var currentRegistry = await Task.Run(() => _host.NpmRegistryService.ReadUserRegistry())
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

    var npmConfigAccess = AccessGuard.CheckFileWritable(_host.NpmRegistryService.UserConfigPath);
    if (await ElevationService.EnsureAccessAsync(
            npmConfigAccess,
            "切换 npm 安装源失败",
            XamlRoot) != AccessDecision.Proceed)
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
        ActiveJavaSourcePanel.Visibility = Visibility.Collapsed;
    }
    else
    {
        EnvironmentCardTitle.Text = "系统 Java 环境";
        EnvLabel1.Text = "用户级 JAVA_HOME";
        EnvLabel2.Text = "系统级 JAVA_HOME";
        EnvLabel3.Text = "PATH 中的 java";
        EnvLabel4.Text = "java -version";
        NoVersionTitleText.Text = "还没有可管理的 Java 版本";
        NoVersionHintText.Text = "点击左下角的“安装新版本”下载 OpenJDK、OracleJDK 或 ZuluJDK，安装完成后即可切换环境。";
        DetailEnvTargetLabel.Text = "环境变量目标";
        ActiveJavaSourcePanel.Visibility = Visibility.Visible;
    }
}

private string BuildUninstallWarningContent(bool isActive)
{
    if (IsJavaScript)
    {
        return isActive
            ? "这是当前正在使用的版本。卸载会先清理 PATH，再删除安装目录，此操作无法撤销。"
            : "卸载会删除安装目录，此操作无法撤销。";
    }

    return isActive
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
