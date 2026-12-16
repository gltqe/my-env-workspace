using System.Collections.ObjectModel;
using Microsoft.UI.Dispatching;
using Windows.ApplicationModel.DataTransfer;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using MyEnv.Core;
using MyEnv.Dialogs;
using MyEnv.Models;
using MyEnv.Services;
using MyEnv.ViewModels;

namespace MyEnv.Pages;

/// <summary>
/// 服务详情页：左侧是已安装版本，右侧是选中版本的详情与管理操作。
/// 当前只实现 Nginx，但所有显示内容都取自组件清单，后续可以扩展其他服务。
/// </summary>
public sealed partial class ServicePage : Page, IComponentPage, IRefreshablePage
{
    private readonly AppHost _host;
    private readonly DispatcherQueueTimer _refreshTimer;
    private readonly ObservableCollection<ServiceVersionItem> _versions = [];

    private ComponentDefinition? _definition;
    private ServiceVersionItem? _selectedItem;
    private bool _isRefreshing;
    private bool _isBusy;

    public string ComponentId { get; private set; } = ComponentCatalog.NginxId;

    public ServicePage()
    {
        InitializeComponent();

        _host = AppHost.Current
            ?? throw new InvalidOperationException("应用尚未完成初始化。");

        VersionList.ItemsSource = _versions;

        // 端口范围来自常量，和保存时的校验共用同一份定义。
        PortNumberBox.Minimum = AppConstants.MinTcpPort;
        PortNumberBox.Maximum = AppConstants.MaxTcpPort;

        _refreshTimer = DispatcherQueue.CreateTimer();
        _refreshTimer.Interval = TimeSpan.FromMilliseconds(AppConstants.ServicePageRefreshIntervalMilliseconds);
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
            ServiceNameText.Text = _definition.DisplayName;
            ServiceIcon.Glyph = _definition.Glyph;

            // 优先显示组件官网 favicon；没有图标文件时保留字体图标。
            var iconImage = ComponentIcon.CreateImageSource(_definition.IconSource);
            ServiceIconImage.Source = iconImage;
            ServiceIconImage.Visibility = iconImage is null ? Visibility.Collapsed : Visibility.Visible;
            ServiceIcon.Visibility = iconImage is null ? Visibility.Visible : Visibility.Collapsed;
        }

        // MySQL / PostgreSQL / Redis 的详情只保留对日常使用有意义的信息：
        // 不显示可执行文件名、程序文件版本；密码入口按组件切换。
        // Nginx 仍然保留可执行文件名与程序文件版本（支持修改进程名、核对实际版本）。
        var isMySql = IsMySql;
        var isPostgreSql = IsPostgreSql;
        var isRedis = IsRedis;
        var isNginx = !isMySql && !isPostgreSql && !isRedis;
        RenameExecutableButton.Visibility = isNginx ? Visibility.Visible : Visibility.Collapsed;
        RootPasswordButton.Visibility = isMySql || isPostgreSql ? Visibility.Visible : Visibility.Collapsed;
        RedisPasswordButton.Visibility = isRedis ? Visibility.Visible : Visibility.Collapsed;
        OpenRedisCliButton.Visibility = isRedis ? Visibility.Visible : Visibility.Collapsed;
        CommonConfigButton.Visibility = isMySql || isPostgreSql || isRedis
            ? Visibility.Visible
            : Visibility.Collapsed;
        ExecutableInfoPanel.Visibility = isNginx ? Visibility.Visible : Visibility.Collapsed;
        FileVersionInfoPanel.Visibility = isNginx ? Visibility.Visible : Visibility.Collapsed;

        // MySQL 和 PostgreSQL 共用同一个密码入口。PostgreSQL 的超级用户名可以在安装时自定义，
        // 也可能在常用配置里被重命名，按钮使用通用文案，具体账号名在选中版本后写入提示。
        RootPasswordButton.Content = isPostgreSql ? "超级用户密码" : "root 密码";
        ToolTipService.SetToolTip(
            RootPasswordButton,
            isPostgreSql
                ? "查看已保存的超级用户密码，或更新密码记录、同步修改数据库密码"
                : "查看已保存的 root 密码，或更新密码记录、同步修改数据库密码");

        LoadVersions();
        _refreshTimer.Tick += OnRefreshTimerTick;
        _refreshTimer.Start();
    }

    private async void OnRefreshTimerTick(DispatcherQueueTimer sender, object args) =>
        await RefreshStatusesAsync();

    private bool IsMySql =>
        string.Equals(ComponentId, ComponentCatalog.MysqlId, StringComparison.OrdinalIgnoreCase);

    private bool IsPostgreSql =>
        string.Equals(ComponentId, ComponentCatalog.PostgreSqlId, StringComparison.OrdinalIgnoreCase);

    private bool IsRedis =>
        string.Equals(ComponentId, ComponentCatalog.RedisId, StringComparison.OrdinalIgnoreCase);

    private bool IsNginx =>
        string.Equals(ComponentId, ComponentCatalog.NginxId, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 后台安装任务完成后由主窗口调用：重新读取已安装版本列表。
    /// 停留在当前页面时新版本会直接出现在左侧列表中，不需要手动切页。
    /// </summary>
    public Task RefreshFromExternalChangeAsync()
    {
        LoadVersions();
        return Task.CompletedTask;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _refreshTimer.Stop();
        // 页面不会被缓存复用，离开时取消订阅，避免定时器把页面留在内存里。
        _refreshTimer.Tick -= OnRefreshTimerTick;
    }

    private void LoadVersions()
    {
        var previousVersion = _selectedItem?.Model.Version;
        var installed = _host.Repository.GetInstalledServices(ComponentId);

        _versions.Clear();
        foreach (var service in installed)
        {
            _versions.Add(new ServiceVersionItem(service));
        }

        NoVersionsPanel.Visibility = _versions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var target = _versions.FirstOrDefault(item =>
                         string.Equals(item.Version, previousVersion, StringComparison.OrdinalIgnoreCase))
                     ?? _versions.FirstOrDefault();
        VersionList.SelectedItem = target;

        if (target is null)
        {
            ShowNoSelection();
        }

        _ = RefreshStatusesAsync();
    }

    private async Task RefreshStatusesAsync()
    {
        // 启动 / 停止期间暂停轮询：mysqld 进程刚出现不代表端口已经可用，
        // 继续刷新会让界面先显示“运行中”，随后又弹出启动失败。
        if (_isBusy || _isRefreshing || _versions.Count == 0)
        {
            return;
        }

        _isRefreshing = true;
        try
        {
            var items = _versions.ToList();
            IReadOnlyDictionary<string, bool> runningStates;

            try
            {
                runningStates = await _host.ServiceManager.GetRunningStatesAsync(
                    items.Select(item => item.Model).ToList());
            }
            catch (Exception ex)
            {
                AppLog.Warn($"刷新服务状态失败：{ex.Message}");
                return;
            }

            foreach (var item in items)
            {
                item.IsRunning = runningStates.TryGetValue(item.Model.Id, out var isRunning) && isRunning;
            }

            if (_selectedItem is not null)
            {
                UpdateStatusVisuals(_selectedItem.IsRunning);
            }
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private async Task RefreshSingleStatusAsync(ServiceVersionItem item)
    {
        if (_isBusy)
        {
            return;
        }

        try
        {
            item.IsRunning = await _host.ServiceManager.IsRunningAsync(item.Model);
            if (ReferenceEquals(_selectedItem, item))
            {
                UpdateStatusVisuals(item.IsRunning);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"刷新服务状态失败：{item.Model.InstallPath}，{ex.Message}");
        }
    }

    private void VersionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (VersionList.SelectedItem is ServiceVersionItem item)
        {
            ShowDetail(item);
        }
        else
        {
            ShowNoSelection();
        }
    }

    private void ShowDetail(ServiceVersionItem item)
    {
        _selectedItem = item;
        DetailPanel.Visibility = Visibility.Visible;
        NoSelectionPanel.Visibility = Visibility.Collapsed;
        PortEditorPanel.Visibility = Visibility.Collapsed;

        DetailVersionText.Text = item.Version;
        DetailSubtitleText.Text = _definition is null
            ? item.DisplayName
            : $"{_definition.DisplayName} 版本详情";
        UpdateDetailTexts();
        UpdateStatusVisuals(item.IsRunning);

        // 文件版本异步读取：Nginx 运行版本命令。MySQL / Redis 详情不展示这一项，直接跳过。
        if (IsNginx)
        {
            DetailFileVersionValue.Text = "读取中…";
            DetailFileVersionValue.Foreground = ThemeBrushes.Resolve(this, ThemeBrushes.StatusTertiaryTextBrush);
            _ = LoadFileVersionAsync(item);
        }

        _ = RefreshSingleStatusAsync(item);
    }

    private void UpdateDetailTexts()
    {
        if (_selectedItem is null)
        {
            return;
        }

        var model = _selectedItem.Model;
        DetailPortValue.Text = model.Port.ToString();
        DetailSourceValue.Text = string.IsNullOrWhiteSpace(model.SourceName) ? "-" : model.SourceName;
        DetailInstalledAtValue.Text = model.InstalledAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        DetailPathValue.Text = model.InstallPath;

        if (IsNginx)
        {
            DetailExecutableValue.Text = _host.NginxService.GetExecutableFileName(model);
        }

        if (IsPostgreSql)
        {
            // 超级用户名可能是安装时自定义的，也可能在常用配置里改过；
            // 提示里显示实际账号名，避免用户仍按默认的 postgres 去找。
            var accountName = PostgreSqlService.GetSuperUserName(model);
            ToolTipService.SetToolTip(
                RootPasswordButton,
                $"查看已保存的 {accountName} 密码，或更新密码记录、同步修改数据库密码");
        }
    }

    /// <summary>读取安装目录中的实际文件版本，用于和安装记录核对。</summary>
    private async Task LoadFileVersionAsync(ServiceVersionItem item)
    {
        if (_definition is null)
        {
            return;
        }

        // MySQL 的识别器读取 exe 版本资源，不会启动程序；其他组件才会运行版本命令。
        var detector = InstalledVersionDetectorRegistry.Find(ComponentId);
        if (detector is null)
        {
            ApplyFileVersionText(item, null, "当前组件没有配置版本识别器。");
            return;
        }

        InstalledVersionDetectionResult result;
        try
        {
            result = await detector.DetectAsync(_definition, item.Model.InstallPath, CancellationToken.None);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"读取 {item.DisplayName} 程序文件版本失败：{item.Model.InstallPath}，{ex.Message}");
            result = new InstalledVersionDetectionResult(null, ex.Message);
        }

        ApplyFileVersionText(item, result.Version, result.Detail);
    }

    private void ApplyFileVersionText(ServiceVersionItem item, string? detectedVersion, string detail)
    {
        // 检测期间用户可能已经切换到别的版本，旧结果不能再覆盖当前详情。
        if (!ReferenceEquals(_selectedItem, item) || XamlRoot is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(detectedVersion))
        {
            DetailFileVersionValue.Text = "无法识别（可执行文件可能已被重命名）";
            DetailFileVersionValue.Foreground = ThemeBrushes.Resolve(this, ThemeBrushes.StatusTertiaryTextBrush);
            ToolTipService.SetToolTip(DetailFileVersionValue, detail);
            return;
        }

        ToolTipService.SetToolTip(DetailFileVersionValue, null);

        if (VersionText.Matches(item.Model.Version, detectedVersion))
        {
            DetailFileVersionValue.Text = detectedVersion;
            DetailFileVersionValue.Foreground = ThemeBrushes.Resolve(this, ThemeBrushes.StatusPrimaryTextBrush);
            return;
        }

        DetailFileVersionValue.Text =
            $"{detectedVersion}（与安装记录的 {item.Model.Version} 不一致）";
        DetailFileVersionValue.Foreground = ThemeBrushes.Resolve(this, ThemeBrushes.StatusCriticalBrush);
    }

    private void ShowNoSelection()
    {
        _selectedItem = null;
        DetailPanel.Visibility = Visibility.Collapsed;

        var hasInstalledVersions = _versions.Count > 0;
        NoSelectionText.Text = hasInstalledVersions
            ? "选择一个已安装版本查看详情"
            : $"还没有安装 {_definition?.DisplayName ?? "任何服务"}";
        NoSelectionHintText.Visibility = hasInstalledVersions ? Visibility.Collapsed : Visibility.Visible;
        EmptyInstallButton.Visibility = hasInstalledVersions ? Visibility.Collapsed : Visibility.Visible;
        NoSelectionPanel.Visibility = Visibility.Visible;
    }

    private void UpdateStatusVisuals(bool running)
    {
        // 按页面当前主题取色：主题切换在窗口根元素上完成，
        // 不能使用 Application.Current.Resources（那是应用级主题，可能已过期）。
        var activeBrush = ThemeBrushes.Resolve(
            this,
            running ? ThemeBrushes.StatusSuccessBrush : ThemeBrushes.StatusTertiaryTextBrush);
        var secondaryBrush = ThemeBrushes.Resolve(this, ThemeBrushes.StatusSecondaryTextBrush);

        DetailStatusDot.Fill = activeBrush;
        DetailStatusText.Text = running ? "运行中" : "已停止";
        DetailStatusText.Foreground = running ? activeBrush : secondaryBrush;
        DetailRunStateValue.Text = running ? "运行中" : "已停止";
        DetailRunStateValue.Foreground = running ? activeBrush : secondaryBrush;

        PrimaryActionButton.Content = running ? "停止" : "启动";
        PrimaryActionButton.IsEnabled = !_isBusy;

        // 按钮保持可点击：运行中点击时给出“请先停止服务”的明确提示，
        // 只把按钮置灰会让用户不知道原因。
        RenameExecutableButton.IsEnabled = !_isBusy;
        RootPasswordButton.IsEnabled = !_isBusy;
        RedisPasswordButton.IsEnabled = !_isBusy;
        OpenRedisCliButton.IsEnabled = !_isBusy;
        CommonConfigButton.IsEnabled = !_isBusy;

        PortEditorHintIcon.Text = running
            ? "请先停止服务，再修改端口。"
            : "保存时会检查端口是否被占用。";
        SavePortButton.IsEnabled = !running && !_isBusy;
    }

    /// <summary>探测当前选中服务的安装目录是否可写，必要时再带上数据根目录。</summary>
    private AccessCheckResult CheckSelectedServiceAccess(bool includeDataRoot = false)
    {
        if (_selectedItem is null)
        {
            return AccessCheckResult.Allowed;
        }

        var checks = new List<AccessCheckResult>
        {
            AccessGuard.CheckDirectoryWritable(_selectedItem.Model.InstallPath)
        };

        if (includeDataRoot)
        {
            checks.Add(AccessGuard.CheckDirectoryWritable(_host.Repository.DataRoot));
        }

        return AccessGuard.Combine(checks.ToArray());
    }

    /// <summary>按当前主题刷新的状态色在 UpdateStatusVisuals 中以 ThemeBrushes 统一解析。</summary>
    private async void PrimaryActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _isBusy)
        {
            return;
        }

        // 启动会写入运行日志 / 临时文件，停止可能更新配置状态，先确认安装目录可写。
        if (await ElevationService.EnsureAccessAsync(
                CheckSelectedServiceAccess(),
                "操作服务失败",
                XamlRoot) != AccessDecision.Proceed)
        {
            return;
        }

        _isBusy = true;
        UpdateStatusVisuals(_selectedItem.IsRunning);

        try
        {
            var wasRunning = await _host.ServiceManager.IsRunningAsync(_selectedItem.Model);
            var result = wasRunning
                ? await _host.ServiceManager.StopAsync(_selectedItem.Model)
                : await _host.ServiceManager.StartAsync(_selectedItem.Model);

            if (result.Success)
            {
                App.ShowToast(result.Message);
            }
            else
            {
                App.ShowToast(
                    $"{(wasRunning ? "停止" : "启动")}服务失败：{result.Message}",
                    InfoBarSeverity.Error);
            }
        }
        finally
        {
            _isBusy = false;
            UpdateStatusVisuals(_selectedItem?.IsRunning ?? false);
        }

        // 操作期间轮询被暂停，结束后补一次刷新，让状态点和按钮立即反映真实结果。
        await RefreshStatusesAsync();
    }

    private async void ChangePortButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null)
        {
            return;
        }

        if (_selectedItem.IsRunning)
        {
            App.ShowToast("服务运行中不能修改端口，请先停止服务再试。", InfoBarSeverity.Warning);
            return;
        }

        PortNumberBox.Value = _selectedItem.Model.Port;
        PortEditorPanel.Visibility = Visibility.Visible;
        PortNumberBox.Focus(FocusState.Programmatic);
    }

    private void CancelPortButton_Click(object sender, RoutedEventArgs e)
    {
        PortEditorPanel.Visibility = Visibility.Collapsed;
    }

    private async void SavePortButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _isBusy)
        {
            return;
        }

        if (double.IsNaN(PortNumberBox.Value))
        {
            App.ShowToast("请输入 1 到 65535 之间的端口号。", InfoBarSeverity.Warning);
            return;
        }

        if (await ElevationService.EnsureAccessAsync(
                CheckSelectedServiceAccess(),
                "修改端口失败",
                XamlRoot) != AccessDecision.Proceed)
        {
            return;
        }

        var newPort = (int)PortNumberBox.Value;
        _isBusy = true;
        SavePortButton.IsEnabled = false;

        try
        {
            var result = await _host.ServiceManager.ChangePortAsync(_selectedItem.Model, newPort);
            if (!result.Success)
            {
                var occupied = result.Message.Contains("已被占用", StringComparison.Ordinal);
                App.ShowToast(
                    $"{(occupied ? "端口被占用：" : "修改端口失败：")}{result.Message}",
                    InfoBarSeverity.Error);
                return;
            }

            PortEditorPanel.Visibility = Visibility.Collapsed;
            _selectedItem.NotifyPortChanged();
            UpdateDetailTexts();
            App.ShowToast(result.Message);
        }
        finally
        {
            _isBusy = false;
            SavePortButton.IsEnabled = _selectedItem is { IsRunning: false };
        }
    }

    /// <summary>
    /// 修改主程序文件名。任务管理器没有给普通 exe 设置“友好名称”的接口，
    /// 文件名就是进程列表里的名称，所以重命名是区分多个 Nginx 实例最直接的方式。
    /// </summary>
    private async void RenameExecutableButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _isBusy)
        {
            return;
        }

        if (_selectedItem.IsRunning)
        {
            App.ShowToast("服务运行中不能重命名可执行文件，请先停止服务再试。", InfoBarSeverity.Warning);
            return;
        }

        var service = _host.NginxService;
        var currentFileName = service.GetExecutableFileName(_selectedItem.Model);

        var nameBox = new TextBox
        {
            Header = "可执行文件名",
            // 只显示名称主体，避免用户还要手动删掉 .exe。
            Text = Path.GetFileNameWithoutExtension(currentFileName),
            PlaceholderText = "例如 nginx-8080"
        };

        var hintText = CreateDialogHint(
            "无需输入 .exe，程序会自动补全。建议带上端口或用途，例如 nginx-8080；" +
            "重命名后任务管理器中的进程名称会随之改变，下次启动生效。");

        var errorText = CreateDialogErrorText();

        var layout = new StackPanel { Spacing = 12 };
        layout.Children.Add(nameBox);
        layout.Children.Add(hintText);
        layout.Children.Add(errorText);

        var dialog = new ContentDialog
        {
            Title = "修改进程名",
            Content = layout,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        dialog.PrimaryButtonClick += (clickedSender, args) =>
        {
            var error = NginxService.ValidateExecutableFileName(nameBox.Text, out _);
            if (error is not null)
            {
                errorText.Text = error;
                errorText.Visibility = Visibility.Visible;
                args.Cancel = true;
            }
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        if (await ElevationService.EnsureAccessAsync(
                CheckSelectedServiceAccess(),
                "修改进程名失败",
                XamlRoot) != AccessDecision.Proceed)
        {
            return;
        }

        _isBusy = true;
        RenameExecutableButton.IsEnabled = false;

        try
        {
            var result = await service.RenameExecutableAsync(_selectedItem.Model, nameBox.Text);
            if (!result.Success)
            {
                App.ShowToast($"修改进程名失败：{result.Message}", InfoBarSeverity.Error);
                return;
            }

            UpdateDetailTexts();
            App.ShowToast(result.Message);

            // 可执行文件改名后，按默认文件名读取的版本会失效，这里重新检测一次并给出提示。
            DetailFileVersionValue.Text = "读取中…";
            DetailFileVersionValue.Foreground = ThemeBrushes.Resolve(this, ThemeBrushes.StatusTertiaryTextBrush);
            _ = LoadFileVersionAsync(_selectedItem);
        }
        finally
        {
            _isBusy = false;
            UpdateStatusVisuals(_selectedItem?.IsRunning ?? false);
        }
    }

    /// <summary>
    /// MySQL / PostgreSQL 共用的密码入口：查看已保存的密码，并可选择两种更新方式：
    /// 仅保存记录（只更新本机 DPAPI 记录，不连接数据库），
    /// 同步修改数据库密码（必要时自动启动实例，完成后恢复原来的运行状态）。
    /// 两者的差别只有账号名和具体的服务实现，因此对话流程完全共用。
    /// </summary>
    private async void RootPasswordButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _isBusy)
        {
            return;
        }

        var service = _selectedItem.Model;
        var isPostgreSql = IsPostgreSql;
        var productName = isPostgreSql ? "PostgreSQL" : "MySQL";
        var accountLabel = isPostgreSql ? PostgreSqlService.GetSuperUserName(service) : "root";

        var storedPassword = isPostgreSql
            ? _host.PostgreSqlService.TryGetStoredRootPassword(service)
            : _host.MySqlService.TryGetStoredRootPassword(service);

        var layout = new StackPanel { Spacing = 12 };

        layout.Children.Add(CreateDialogHint($"{productName} {service.Version} · 端口 {service.Port}"));

        // 已保存的密码直接显示在只读框中，用户在别处改过密码后也能回来核对记录。
        if (!string.IsNullOrEmpty(storedPassword))
        {
            var passwordBox = new TextBox
            {
                Header = $"当前保存的 {accountLabel} 密码",
                Text = storedPassword,
                IsReadOnly = true,
                FontFamily = CodeFontFamily,
                TextWrapping = TextWrapping.Wrap
            };
            layout.Children.Add(passwordBox);
            layout.Children.Add(CreateCopyPasswordButton(storedPassword));
        }
        else
        {
            layout.Children.Add(CreateDialogHint(
                $"当前没有保存的 {accountLabel} 密码。可能是凭据文件被删除、"
                + "由其他 Windows 用户保存，或无法由当前 Windows 用户解密。"
                + "你仍然可以在下面输入密码并保存记录。"));
        }

        var currentPasswordBox = new PasswordBox
        {
            Header = "当前数据库密码（可选，留空则使用已保存的密码）"
        };
        var newPasswordBox = new PasswordBox
        {
            Header = $"新的 {accountLabel} 密码",
            PlaceholderText = "至少 8 个字符"
        };
        var confirmPasswordBox = new PasswordBox
        {
            Header = "确认新密码"
        };

        layout.Children.Add(currentPasswordBox);
        layout.Children.Add(newPasswordBox);
        layout.Children.Add(confirmPasswordBox);

        layout.Children.Add(CreateDialogHint(
            "仅保存记录：只更新本机加密保存的密码，不会连接数据库。"
            + "适合你已经在别处改过密码、只想让程序记住新密码。"
            + Environment.NewLine
            + $"同步修改数据库密码：会通过 {productName} 真正修改密码；"
            + "服务未运行时会临时启动，完成后再恢复为停止状态。"
            + (isPostgreSql
                ? Environment.NewLine + "PostgreSQL 的连接来源范围在安装时已经确定，这里只修改密码本身。"
                : string.Empty)));

        var errorText = CreateDialogErrorText();

        layout.Children.Add(errorText);

        var dialog = new ContentDialog
        {
            Title = isPostgreSql ? "超级用户密码" : $"{accountLabel} 密码",
            Content = layout,
            PrimaryButtonText = "同步修改数据库密码",
            SecondaryButtonText = "仅保存记录",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        // 两种保存方式都必须先通过新密码校验，校验失败时对话框保持打开。
        void ValidateInput(ContentDialogButtonClickEventArgs args)
        {
            var validationError = ValidateNewPassword(
                newPasswordBox.Password,
                confirmPasswordBox.Password);
            if (validationError is not null)
            {
                errorText.Text = validationError;
                errorText.Visibility = Visibility.Visible;
                args.Cancel = true;
            }
        }

        dialog.PrimaryButtonClick += (_, args) => ValidateInput(args);
        dialog.SecondaryButtonClick += (_, args) => ValidateInput(args);

        var action = await dialog.ShowAsync();
        if (action == ContentDialogResult.None)
        {
            return;
        }

        var newPassword = newPasswordBox.Password;

        if (await ElevationService.EnsureAccessAsync(
                CheckSelectedServiceAccess(),
                "保存密码失败",
                XamlRoot) != AccessDecision.Proceed)
        {
            return;
        }

        // 仅保存记录：不连接数据库、不启动服务，只更新 DPAPI 凭据和安装记录。
        if (action == ContentDialogResult.Secondary)
        {
            var storeResult = isPostgreSql
                ? _host.PostgreSqlService.StoreRootPassword(service, newPassword)
                : _host.MySqlService.StoreRootPassword(service, newPassword);
            App.ShowToast(
                storeResult.Message,
                storeResult.Success ? InfoBarSeverity.Success : InfoBarSeverity.Error);

            if (storeResult.Success)
            {
                UpdateDetailTexts();
            }

            return;
        }

        _isBusy = true;
        RootPasswordButton.IsEnabled = false;
        try
        {
            var currentPassword = string.IsNullOrEmpty(currentPasswordBox.Password)
                ? null
                : currentPasswordBox.Password;

            OperationResult result;
            if (isPostgreSql)
            {
                // 连接范围在安装时已经写入，这里传 null 表示只改密码。
                result = await _host.PostgreSqlService.ChangeRootPasswordAsync(
                    service,
                    currentPassword,
                    newPassword,
                    accessScope: null);
            }
            else
            {
                // MySQL 连接范围沿用安装时记录的范围。
                result = await _host.MySqlService.ChangeRootPasswordAsync(
                    service,
                    currentPassword,
                    newPassword,
                    service.MySqlRootAccessScope);
            }

            if (!result.Success)
            {
                App.ShowToast(
                    $"修改 {accountLabel} 密码失败：{result.Message}",
                    InfoBarSeverity.Error);
                return;
            }

            UpdateDetailTexts();
            App.ShowToast(result.Message);
        }
        finally
        {
            _isBusy = false;
            UpdateStatusVisuals(_selectedItem?.IsRunning ?? false);
        }

        // 修改密码可能临时启动 / 停止实例，结束后刷新一次真实状态。
        await RefreshStatusesAsync();
    }

    /// <summary>
    /// “Redis 密码”入口：显示 redis.conf 中的 requirepass，并允许设置新密码。
    /// 服务运行中会通过 redis-cli 同步修改内存中的密码，无需重启；
    /// 新密码留空表示清除密码。
    /// </summary>
    private async void RedisPasswordButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _isBusy)
        {
            return;
        }

        var service = _selectedItem.Model;

        // redis.conf 的读取是同步磁盘 IO，放到后台线程，避免打开对话框时卡住界面。
        var storedPassword = await Task.Run(() => _host.RedisService.GetConfiguredPassword(service));

        var layout = new StackPanel { Spacing = 12 };
        layout.Children.Add(CreateDialogHint($"Redis {service.Version} · 端口 {service.Port}"));

        if (!string.IsNullOrEmpty(storedPassword))
        {
            var passwordBox = new TextBox
            {
                Header = "当前密码（来自 redis.conf）",
                Text = storedPassword,
                IsReadOnly = true,
                FontFamily = CodeFontFamily,
                TextWrapping = TextWrapping.Wrap
            };
            layout.Children.Add(passwordBox);
            layout.Children.Add(CreateCopyPasswordButton(storedPassword));
        }
        else
        {
            layout.Children.Add(CreateDialogHint(
                "当前没有设置密码（redis.conf 中没有 requirepass）。"
                + "只要能访问该端口的本机程序都可以直接连接，建议设置密码。"));
        }

        var currentPasswordBox = new PasswordBox
        {
            Header = "当前密码（可选，留空则使用 redis.conf 中的密码）"
        };
        var newPasswordBox = new PasswordBox
        {
            Header = "新密码（留空表示清除密码）",
            PlaceholderText = $"最多 {AppConstants.RedisPasswordMaxLength} 个字符"
        };
        var confirmPasswordBox = new PasswordBox
        {
            Header = "确认新密码"
        };

        layout.Children.Add(currentPasswordBox);
        layout.Children.Add(newPasswordBox);
        layout.Children.Add(confirmPasswordBox);

        layout.Children.Add(CreateDialogHint(
            "服务运行中：保存后立即生效，不需要重启。"
            + Environment.NewLine
            + "服务已停止：只写入 redis.conf，下次启动后生效。"
            + Environment.NewLine
            + "如果密码已在外部被修改，请填写“当前密码”后再保存。"));

        var errorText = CreateDialogErrorText();

        layout.Children.Add(errorText);

        var dialog = new ContentDialog
        {
            Title = "Redis 密码",
            Content = layout,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        dialog.PrimaryButtonClick += (_, args) =>
        {
            var validationError = RedisService.ValidatePassword(newPasswordBox.Password);
            if (validationError is null &&
                !string.Equals(
                    newPasswordBox.Password,
                    confirmPasswordBox.Password,
                    StringComparison.Ordinal))
            {
                validationError = "两次输入的新密码不一致。";
            }

            if (validationError is not null)
            {
                errorText.Text = validationError;
                errorText.Visibility = Visibility.Visible;
                args.Cancel = true;
            }
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        if (await ElevationService.EnsureAccessAsync(
                CheckSelectedServiceAccess(),
                "修改 Redis 密码失败",
                XamlRoot) != AccessDecision.Proceed)
        {
            return;
        }

        _isBusy = true;
        RedisPasswordButton.IsEnabled = false;

        try
        {
            var result = await _host.RedisService.ChangePasswordAsync(
                service,
                string.IsNullOrEmpty(currentPasswordBox.Password)
                    ? null
                    : currentPasswordBox.Password,
                newPasswordBox.Password);

            if (!result.Success)
            {
                App.ShowToast($"修改 Redis 密码失败：{result.Message}", InfoBarSeverity.Error);
                return;
            }

            App.ShowToast(result.Message);
        }
        finally
        {
            _isBusy = false;
            UpdateStatusVisuals(_selectedItem?.IsRunning ?? false);
        }
    }

    /// <summary>
    /// 打开 redis-cli 控制台并自动连接当前实例。
    /// 客户端会使用独立控制台窗口；关闭窗口即可退出，不影响 redis-server。
    /// </summary>
    private async void OpenRedisCliButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _isBusy)
        {
            return;
        }

        _isBusy = true;
        UpdateStatusVisuals(_selectedItem.IsRunning);

        try
        {
            var result = await _host.RedisService.LaunchClientAsync(_selectedItem.Model);
            App.ShowToast(
                result.Message,
                result.Success ? InfoBarSeverity.Success : InfoBarSeverity.Error);
        }
        finally
        {
            _isBusy = false;
            UpdateStatusVisuals(_selectedItem?.IsRunning ?? false);
        }
    }

    /// <summary>
    /// MySQL / PostgreSQL / Redis 的常用配置入口。
    /// 独立窗口负责收集参数，保存动作放在页面里执行，这样关闭窗口后仍能显示结果提示，
    /// 也能在服务自动重启后刷新左侧列表和详情里的运行状态、端口。
    /// </summary>
    private async void CommonConfigButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _isBusy)
        {
            return;
        }

        if (await ElevationService.EnsureAccessAsync(
                CheckSelectedServiceAccess(),
                "修改常用配置失败",
                XamlRoot) != AccessDecision.Proceed)
        {
            return;
        }

        _isBusy = true;
        UpdateStatusVisuals(_selectedItem.IsRunning);

        try
        {
            if (IsMySql)
            {
                await ShowMySqlCommonConfigAsync(_selectedItem);
            }
            else if (IsPostgreSql)
            {
                await ShowPostgreSqlCommonConfigAsync(_selectedItem);
            }
            else if (IsRedis)
            {
                await ShowRedisCommonConfigAsync(_selectedItem);
            }
        }
        finally
        {
            _isBusy = false;
            UpdateStatusVisuals(_selectedItem?.IsRunning ?? false);
        }

        // 保存过程可能停止 / 启动服务，结束后统一刷新一次真实状态。
        await RefreshStatusesAsync();
    }

    private async Task ShowMySqlCommonConfigAsync(ServiceVersionItem item)
    {
        var (settings, loadError) = await _host.MySqlService.LoadCommonSettingsAsync(item.Model);
        if (loadError is not null)
        {
            App.ShowToast(loadError, InfoBarSeverity.Error);
            return;
        }

        var updatedSettings = await MySqlCommonConfigWindow.ShowAsync(item.Model, settings);
        if (updatedSettings is null)
        {
            return;
        }

        var result = await _host.MySqlService.SaveCommonSettingsAsync(item.Model, updatedSettings);
        if (result.Success)
        {
            item.NotifyPortChanged();
            UpdateDetailTexts();
        }

        App.ShowResult(result);
    }

    private async Task ShowPostgreSqlCommonConfigAsync(ServiceVersionItem item)
    {
        var (settings, loadError) = await _host.PostgreSqlService.LoadCommonSettingsAsync(item.Model);
        if (loadError is not null)
        {
            App.ShowToast(loadError, InfoBarSeverity.Error);
            return;
        }

        var updatedSettings = await PostgreSqlCommonConfigWindow.ShowAsync(item.Model, settings);
        if (updatedSettings is null)
        {
            return;
        }

        var result = await _host.PostgreSqlService.SaveCommonSettingsAsync(item.Model, updatedSettings);
        if (result.Success)
        {
            // 常用配置里也能改端口，成功后同步左侧列表和详情的端口显示。
            item.NotifyPortChanged();
            UpdateDetailTexts();
        }

        App.ShowResult(result);
    }

    private async Task ShowRedisCommonConfigAsync(ServiceVersionItem item)
    {
        var (settings, loadError) = await _host.RedisService.LoadCommonSettingsAsync(item.Model);
        if (loadError is not null)
        {
            App.ShowToast(loadError, InfoBarSeverity.Error);
            return;
        }

        var updatedSettings = await RedisCommonConfigWindow.ShowAsync(item.Model, settings);
        if (updatedSettings is null)
        {
            return;
        }

        var result = await _host.RedisService.SaveCommonSettingsAsync(item.Model, updatedSettings);
        if (result.Success)
        {
            // Redis 常用配置里也能改端口，成功后同步左侧列表和详情的端口显示。
            item.NotifyPortChanged();
            UpdateDetailTexts();
        }

        App.ShowResult(result);
    }

    /// <summary>按当前数据库组件校验新密码，并确认两次输入一致。</summary>
    private string? ValidateNewPassword(string newPassword, string confirmPassword)
    {
        var validationError = IsPostgreSql
            ? PostgreSqlService.ValidatePassword(newPassword)
            : MySqlService.ValidatePassword(newPassword);
        if (validationError is not null)
        {
            return validationError;
        }

        return string.Equals(newPassword, confirmPassword, StringComparison.Ordinal)
            ? null
            : "两次输入的新密码不一致。";
    }

    /// <summary>对话框里的说明文字：统一 12px + 次要文字色，不靠整体透明度模拟灰字。</summary>
    private static TextBlock CreateDialogHint(string text) =>
        new()
        {
            Text = text,
            Style = (Style)Application.Current.Resources[AppConstants.DialogHintTextStyleKey]
        };

    /// <summary>对话框里的错误文字：默认隐藏，校验失败时由调用方填入文本并显示。</summary>
    private static TextBlock CreateDialogErrorText() =>
        new()
        {
            Style = (Style)Application.Current.Resources[AppConstants.DialogErrorTextStyleKey],
            Visibility = Visibility.Collapsed
        };

    private static FontFamily CodeFontFamily =>
        (FontFamily)Application.Current.Resources[AppConstants.CodeFontFamilyKey];

    /// <summary>创建“复制密码”按钮，复制结果统一用浮动提示反馈。</summary>
    private static Button CreateCopyPasswordButton(string password)
    {
        var copyButton = new Button
        {
            Content = "复制密码",
            HorizontalAlignment = HorizontalAlignment.Left
        };

        copyButton.Click += (_, _) =>
        {
            try
            {
                var package = new DataPackage();
                package.SetText(password);
                Clipboard.SetContent(package);
                Clipboard.Flush();
                App.ShowToast("密码已复制到剪贴板。");
            }
            catch (Exception ex)
            {
                AppLog.Warn($"复制密码失败：{ex.Message}");
                App.ShowToast("复制失败，请手动选中密码后按 Ctrl+C。", InfoBarSeverity.Error);
            }
        };

        return copyButton;
    }

    private async void EditConfigButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null)
        {
            return;
        }

        var configService = _host.ServiceManager.GetConfigService(_selectedItem.Model);
        if (configService is null)
        {
            App.ShowToast("当前组件没有可用的配置编辑服务。", InfoBarSeverity.Warning);
            return;
        }

        if (await ElevationService.EnsureAccessAsync(
                CheckSelectedServiceAccess(),
                "打开配置编辑器失败",
                XamlRoot) != AccessDecision.Proceed)
        {
            return;
        }

        ConfigEditorWindow.Show(_selectedItem.Model, configService);
    }

    private async void ViewLogsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null)
        {
            return;
        }

        // MySQL / PostgreSQL / Redis 需要读取配置文件来确定日志路径，放到后台线程执行。
        var logFiles = await Task.Run(() => _host.ServiceManager.GetLogFiles(_selectedItem.Model));
        var window = new LogViewerWindow(
            _definition?.DisplayName ?? _selectedItem.DisplayName,
            _selectedItem.Model,
            logFiles);
        window.Activate();
    }

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is not null)
        {
            FileSystemHelper.OpenInExplorer(_selectedItem.Model.InstallPath);
        }
    }

    private void ServiceWebsiteButton_Click(object sender, RoutedEventArgs e)
    {
        if (_definition is not null)
        {
            FileSystemHelper.OpenUrl(_definition.DownloadPageUrl);
        }
    }

    private async void UninstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _isBusy)
        {
            return;
        }

        var item = _selectedItem;
        var name = _definition?.DisplayName ?? item.DisplayName;
        var uninstallContent = IsMySql
            ? "卸载会先停止 MySQL（普通进程，不注册 Windows 服务），然后删除整个安装目录，"
              + "包括 data 数据、my.ini 配置和加密保存的 root 密码。此操作无法撤销。"
            : IsPostgreSql
                ? "卸载会先停止 PostgreSQL（普通进程，不注册 Windows 服务），然后删除整个安装目录，"
                  + "包括 data 数据、postgresql.conf / pg_hba.conf 配置和加密保存的超级用户密码。此操作无法撤销。"
                : IsRedis
                    ? "卸载会先停止 Redis（普通进程，不注册 Windows 服务），然后删除整个安装目录，"
                      + "包括 redis.conf、data 持久化数据和 logs 日志。此操作无法撤销。"
                    : "卸载会先停止服务，然后删除安装目录和其中的配置。此操作无法撤销。";
        var confirm = new ContentDialog
        {
            Title = $"卸载 {name} {item.Version}？",
            Content = uninstallContent,
            PrimaryButtonText = "卸载",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };

        if (await confirm.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        if (await ElevationService.EnsureAccessAsync(
                CheckSelectedServiceAccess(includeDataRoot: true),
                "卸载失败",
                XamlRoot) != AccessDecision.Proceed)
        {
            return;
        }

        _isBusy = true;
        PrimaryActionButton.IsEnabled = false;

        try
        {
            var result = await _host.ServiceManager.UninstallAsync(item.Model);
            if (!result.Success)
            {
                App.ShowToast($"卸载失败：{result.Message}", InfoBarSeverity.Error);
                return;
            }

            LoadVersions();
            App.ShowToast(result.Message);
        }
        finally
        {
            _isBusy = false;
            UpdateStatusVisuals(_selectedItem?.IsRunning ?? false);
        }
    }

    private void InstallVersionButton_Click(object sender, RoutedEventArgs e)
    {
        App.Shell?.NavigateToInstall(ComponentId);
    }
}
