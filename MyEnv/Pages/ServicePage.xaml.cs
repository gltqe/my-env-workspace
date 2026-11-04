using System.Collections.ObjectModel;
using Microsoft.UI;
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
public sealed partial class ServicePage : Page, IComponentPage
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

        _refreshTimer = DispatcherQueue.CreateTimer();
        _refreshTimer.Interval = TimeSpan.FromMilliseconds(AppConstants.ServicePageRefreshIntervalMilliseconds);
        _refreshTimer.Tick += async (_, _) => await RefreshStatusesAsync();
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

        // MySQL 没有“修改进程名”的用法，改为提供 root 密码 / 连接范围设置。
        var isMySql = IsMySql;
        RenameExecutableButton.Visibility = isMySql ? Visibility.Collapsed : Visibility.Visible;
        ViewRootPasswordButton.Visibility = isMySql ? Visibility.Visible : Visibility.Collapsed;
        ChangeRootPasswordButton.Visibility = isMySql ? Visibility.Visible : Visibility.Collapsed;
        MySqlRootInfoPanel.Visibility = isMySql ? Visibility.Visible : Visibility.Collapsed;
        MySqlServerVersionPanel.Visibility = isMySql ? Visibility.Visible : Visibility.Collapsed;
        MySqlConnectionPanel.Visibility = isMySql ? Visibility.Visible : Visibility.Collapsed;

        LoadVersions();
        _refreshTimer.Start();
    }

    private bool IsMySql =>
        string.Equals(ComponentId, ComponentCatalog.MysqlId, StringComparison.OrdinalIgnoreCase);

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _refreshTimer.Stop();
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
            foreach (var item in _versions.ToList())
            {
                try
                {
                    item.IsRunning = await _host.ServiceManager.IsRunningAsync(item.Model);
                }
                catch (Exception ex)
                {
                    AppLog.Warn($"刷新服务状态失败：{item.Model.InstallPath}，{ex.Message}");
                }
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

        // 文件版本异步读取：Nginx / Java 运行版本命令，MySQL 读取 exe 版本资源，避免卡住页面切换。
        DetailFileVersionValue.Text = "读取中…";
        DetailFileVersionValue.Foreground = ResolveBrush("TextFillColorTertiaryBrush");
        _ = LoadFileVersionAsync(item);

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
        DetailExecutableValue.Text = IsMySql
            ? _host.MySqlService.GetExecutableFileName(model)
            : _host.NginxService.GetExecutableFileName(model);
        DetailPathValue.Text = model.InstallPath;

        if (IsMySql)
        {
            var scopeText = model.MySqlRootAccessScope switch
            {
                MySqlRootAccessScope.LocalOnly => "仅本机（root@localhost）",
                MySqlRootAccessScope.AnyHost => "任意主机（root@'%'）",
                _ => "沿用导入前的配置（未知）"
            };
            var credentialText = model.HasStoredMySqlRootPassword
                ? "密码已加密保存"
                : "未保存密码";
            DetailMySqlRootValue.Text = $"{scopeText} · {credentialText}";

            UpdateMySqlVersionTexts(model);
            DetailMySqlConnectionValue.Text = BuildMySqlConnectionCommand(model);
        }
    }

    /// <summary>
    /// 显示初始化时通过 SELECT VERSION() 读到的真实服务器版本。
    /// 与安装记录不一致时标红，避免“记录是 8.4，实际连到 9.7”这类问题被忽略。
    /// </summary>
    private void UpdateMySqlVersionTexts(InstalledService model)
    {
        if (string.IsNullOrWhiteSpace(model.MySqlActualVersion))
        {
            DetailMySqlServerVersionValue.Text = "未记录（导入的已有实例不会自动查询）";
            DetailMySqlServerVersionValue.Foreground = ResolveBrush("TextFillColorTertiaryBrush");
            return;
        }

        if (VersionText.Matches(model.Version, model.MySqlActualVersion))
        {
            DetailMySqlServerVersionValue.Text = model.MySqlActualVersion;
            DetailMySqlServerVersionValue.Foreground = ResolveBrush("TextFillColorPrimaryBrush");
            return;
        }

        DetailMySqlServerVersionValue.Text =
            $"{model.MySqlActualVersion}（与安装记录的 {model.Version} 不一致）";
        DetailMySqlServerVersionValue.Foreground = ResolveBrush("SystemFillColorCriticalBrush");
    }

    /// <summary>
    /// 生成带完整路径和明确端口的连接命令。
    /// 同时安装多个 MySQL 版本时，最容易出错的就是省略 -P 后用客户端默认端口去连，
    /// 结果查到了另一个实例的版本。
    /// </summary>
    private static string BuildMySqlConnectionCommand(InstalledService model)
    {
        var clientPath = Path.Combine(
            model.InstallPath,
            AppConstants.MySqlBinFolderName,
            AppConstants.MySqlClientFileName);
        return $"\"{clientPath}\" -h 127.0.0.1 -P {model.Port} -u root -p";
    }

    /// <summary>读取安装目录中的实际文件版本，用于和安装记录核对。</summary>
    private async Task LoadFileVersionAsync(ServiceVersionItem item)
    {
        if (_definition is null)
        {
            return;
        }

        // MySQL 的识别器读取 exe 版本资源，不会启动程序；其他组件才会运行版本命令。
        var detector = LocalVersionDetectorRegistry.Find(ComponentId);
        if (detector is null)
        {
            ApplyFileVersionText(item, null, "当前组件没有配置版本识别器。");
            return;
        }

        LocalVersionDetectionResult result;
        try
        {
            result = await detector.DetectAsync(_definition, item.Model.InstallPath, CancellationToken.None);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"读取 {item.DisplayName} 程序文件版本失败：{item.Model.InstallPath}，{ex.Message}");
            result = new LocalVersionDetectionResult(null, ex.Message);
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
            DetailFileVersionValue.Foreground = ResolveBrush("TextFillColorTertiaryBrush");
            ToolTipService.SetToolTip(DetailFileVersionValue, detail);
            return;
        }

        ToolTipService.SetToolTip(DetailFileVersionValue, null);

        if (VersionText.Matches(item.Model.Version, detectedVersion))
        {
            DetailFileVersionValue.Text = detectedVersion;
            DetailFileVersionValue.Foreground = ResolveBrush("TextFillColorPrimaryBrush");
            return;
        }

        DetailFileVersionValue.Text =
            $"{detectedVersion}（与安装记录的 {item.Model.Version} 不一致）";
        DetailFileVersionValue.Foreground = ResolveBrush("SystemFillColorCriticalBrush");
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
        var activeBrush = ResolveBrush(running ? "SystemFillColorSuccessBrush" : "TextFillColorTertiaryBrush");
        var secondaryBrush = ResolveBrush("TextFillColorSecondaryBrush");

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
        ViewRootPasswordButton.IsEnabled = !_isBusy;
        ChangeRootPasswordButton.IsEnabled = !_isBusy;

        PortEditorHintText.Text = running
            ? "请先停止服务，再修改端口。"
            : "保存时会检查端口是否被占用。";
        SavePortButton.IsEnabled = !running && !_isBusy;
    }

    private static Brush ResolveBrush(string resourceKey) =>
        Application.Current.Resources.TryGetValue(resourceKey, out var resource) && resource is Brush brush
            ? brush
            : new SolidColorBrush(Colors.Gray);

    private async void PrimaryActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _isBusy)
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
                await ShowMessageAsync(wasRunning ? "停止服务失败" : "启动服务失败", result.Message);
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
            await ShowMessageAsync("请先停止服务", "服务运行中不能修改端口，请先停止服务再试。");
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
            await ShowMessageAsync("端口无效", "请输入 1 到 65535 之间的端口号。");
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
                await ShowMessageAsync(occupied ? "端口被占用" : "修改端口失败", result.Message);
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
            await ShowMessageAsync("请先停止服务", "服务运行中不能重命名可执行文件，请先停止服务再试。");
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

        var hintText = new TextBlock
        {
            Text = "无需输入 .exe，程序会自动补全。建议带上端口或用途，例如 nginx-8080；" +
                   "重命名后任务管理器中的进程名称会随之改变，下次启动生效。",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.7
        };

        var errorText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Visibility = Visibility.Collapsed
        };
        if (Application.Current.Resources.TryGetValue(
                "SystemFillColorCriticalBrush",
                out var criticalBrush) &&
            criticalBrush is Brush brush)
        {
            errorText.Foreground = brush;
        }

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

        _isBusy = true;
        RenameExecutableButton.IsEnabled = false;

        try
        {
            var result = await service.RenameExecutableAsync(_selectedItem.Model, nameBox.Text);
            if (!result.Success)
            {
                await ShowMessageAsync("修改进程名失败", result.Message);
                return;
            }

            UpdateDetailTexts();
            App.ShowToast(result.Message);

            // 可执行文件改名后，按默认文件名读取的版本会失效，这里重新检测一次并给出提示。
            DetailFileVersionValue.Text = "读取中…";
            DetailFileVersionValue.Foreground = ResolveBrush("TextFillColorTertiaryBrush");
            _ = LoadFileVersionAsync(_selectedItem);
        }
        finally
        {
            _isBusy = false;
            UpdateStatusVisuals(_selectedItem?.IsRunning ?? false);
        }
    }

    /// <summary>
    /// 查看安装时保存的 MySQL root 密码。
    /// 密码以 DPAPI 密文保存在安装目录，只有当前 Windows 用户能解密；
    /// 这里只在内存中显示并允许复制，不会写回明文文件。
    /// </summary>
    private async void ViewRootPasswordButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null)
        {
            return;
        }

        var service = _selectedItem.Model;
        var password = _host.MySqlService.TryGetStoredRootPassword(service);
        if (string.IsNullOrEmpty(password))
        {
            await ShowMessageAsync(
                "没有保存 root 密码",
                $"MySQL {service.Version} 没有可读取的 root 密码。{Environment.NewLine}{Environment.NewLine}"
                + "常见原因是本地导入时沿用了原实例的密码，或者凭据文件被删除、无法由当前 Windows 用户解密。"
                + "可以点击“修改 root 密码”设置一个新密码，之后就能在这里查看。");
            return;
        }

        // 密码框只读但内容清晰可见，用户也可以手动选中复制。
        var passwordBox = new TextBox
        {
            Text = password,
            IsReadOnly = true,
            FontFamily = new FontFamily("Consolas"),
            TextWrapping = TextWrapping.Wrap
        };

        var copyButton = new Button
        {
            Content = "复制密码",
            HorizontalAlignment = HorizontalAlignment.Right
        };

        var statusText = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };

        copyButton.Click += (_, _) =>
        {
            try
            {
                var package = new DataPackage();
                package.SetText(password);
                Clipboard.SetContent(package);
                Clipboard.Flush();
                statusText.Text = "已复制到剪贴板。";
            }
            catch (Exception ex)
            {
                AppLog.Warn($"复制 MySQL root 密码失败：{ex.Message}");
                statusText.Text = "复制失败，请手动选中密码后按 Ctrl+C。";
            }

            statusText.Visibility = Visibility.Visible;
        };

        var layout = new StackPanel { Spacing = 12 };
        layout.Children.Add(new TextBlock
        {
            Text = $"MySQL {service.Version} · 端口 {service.Port}",
            FontSize = 12,
            Opacity = 0.7
        });
        layout.Children.Add(passwordBox);
        layout.Children.Add(copyButton);
        layout.Children.Add(new TextBlock
        {
            Text = "密码使用 Windows DPAPI 加密保存在安装目录内，只有当前 Windows 用户能解密；"
                   + "这里只在内存中显示，不会在磁盘上新增明文密码。",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.7
        });
        layout.Children.Add(statusText);

        var dialog = new ContentDialog
        {
            Title = "root 密码",
            Content = layout,
            CloseButtonText = "关闭",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };

        await dialog.ShowAsync();
    }

    /// <summary>
    /// 修改 MySQL root 密码和允许连接的来源范围。
    /// 与“修改进程名”在 Nginx 中的位置一致：都属于对已安装实例的管理操作。
    /// </summary>
    private async void ChangeRootPasswordButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _isBusy)
        {
            return;
        }

        var service = _selectedItem.Model;
        var currentPasswordBox = new PasswordBox
        {
            Header = "当前 root 密码（留空则使用安装时保存的密码）"
        };
        var newPasswordBox = new PasswordBox
        {
            Header = "新的 root 密码",
            PlaceholderText = "至少 8 个字符"
        };
        var confirmPasswordBox = new PasswordBox
        {
            Header = "确认新密码"
        };

        // 导入的目录可能不知道原来的连接范围，默认按更安全的“仅本机”处理。
        var scopeButtons = new RadioButtons
        {
            Header = "允许连接的来源范围",
            MaxColumns = 2
        };
        scopeButtons.Items.Add("仅本机（localhost / 127.0.0.1）");
        scopeButtons.Items.Add("任意主机（root@'%'，允许远程连接）");
        scopeButtons.SelectedIndex = service.MySqlRootAccessScope == MySqlRootAccessScope.AnyHost ? 1 : 0;

        var hintText = new TextBlock
        {
            Text = "MySQL 5.7 使用 mysql_native_password，8.4 / 9.7 使用 caching_sha2_password，"
                   + "程序会按版本自动选择修改方式。修改期间如果服务未运行，会临时启动后再恢复停止状态。",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.7
        };

        var errorText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Visibility = Visibility.Collapsed
        };
        if (Application.Current.Resources.TryGetValue(
                "SystemFillColorCriticalBrush",
                out var criticalBrush) &&
            criticalBrush is Brush brush)
        {
            errorText.Foreground = brush;
        }

        var layout = new StackPanel { Spacing = 12 };
        layout.Children.Add(currentPasswordBox);
        layout.Children.Add(newPasswordBox);
        layout.Children.Add(confirmPasswordBox);
        layout.Children.Add(scopeButtons);
        layout.Children.Add(hintText);
        layout.Children.Add(errorText);

        var dialog = new ContentDialog
        {
            Title = "修改 root 密码",
            Content = layout,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        dialog.PrimaryButtonClick += (_, args) =>
        {
            var validationError = MySqlService.ValidatePassword(newPasswordBox.Password);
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

        var currentPassword = string.IsNullOrEmpty(currentPasswordBox.Password)
            ? null
            : currentPasswordBox.Password;
        var accessScope = scopeButtons.SelectedIndex == 1
            ? MySqlRootAccessScope.AnyHost
            : MySqlRootAccessScope.LocalOnly;

        _isBusy = true;
        ChangeRootPasswordButton.IsEnabled = false;
        try
        {
            var result = await _host.MySqlService.ChangeRootPasswordAsync(
                service,
                currentPassword,
                newPasswordBox.Password,
                accessScope);

            if (!result.Success)
            {
                await ShowMessageAsync("修改 root 密码失败", result.Message);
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

    private async void EditConfigButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null)
        {
            return;
        }

        var configService = _host.ServiceManager.GetConfigService(_selectedItem.Model);
        if (configService is null)
        {
            await ShowMessageAsync("无法编辑配置", "当前组件没有可用的配置编辑服务。");
            return;
        }

        ConfigEditorWindow.Show(_selectedItem.Model, configService);
    }

    private void ViewLogsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null)
        {
            return;
        }

        var window = new LogViewerWindow(
            _definition?.DisplayName ?? _selectedItem.DisplayName,
            _selectedItem.Model,
            _host.ServiceManager.GetLogFiles(_selectedItem.Model));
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
        var uninstallContent = item.Model.IsInPlace
            ? "该版本直接使用原目录。卸载会先停止服务，然后只移除安装记录，不会删除原目录中的文件。"
            : IsMySql
                ? "卸载会先停止 MySQL（普通进程，不注册 Windows 服务），然后删除整个安装目录，"
                  + "包括 data 数据、my.ini 配置和加密保存的 root 密码。此操作无法撤销。"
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

        _isBusy = true;
        PrimaryActionButton.IsEnabled = false;

        try
        {
            var result = await _host.ServiceManager.UninstallAsync(item.Model);
            if (!result.Success)
            {
                await ShowMessageAsync("卸载失败", result.Message);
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
