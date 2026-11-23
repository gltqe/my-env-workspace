using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services;
using Windows.Graphics;

namespace MyEnv.Dialogs;

/// <summary>
/// Redis 常用配置窗口。
///
/// 与配置编辑器一样使用独立 Window：标题栏整块可拖动，窗口可以调整大小。
/// 窗口只负责收集和初步校验输入，真正的写配置、重启和失败回滚由 RedisService 完成，
/// 因此关闭窗口后仍然能看到保存进度和结果提示。
/// </summary>
public sealed partial class RedisCommonConfigWindow : Window
{
    private static readonly List<RedisCommonConfigWindow> OpenWindows = [];

    private readonly AppHost _host;
    private readonly InstalledService _service;
    private readonly RedisCommonSettings _original;
    private readonly ThemeService _themeService = new();

    /// <summary>RDB 快照规则在界面上的每一行。顺序就是界面显示顺序。</summary>
    private readonly List<RdbRuleRow> _rdbRuleRows = [];

    // 保存按钮只记录结果，等窗口真正关闭后再完成这个任务，
    // 避免页面在窗口还开着的时候就开始重启服务。
    private readonly TaskCompletionSource<RedisCommonSettings?> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private RedisCommonSettings? _result;

    /// <summary>端口检测进行中时避免重复点击。</summary>
    private bool _isCheckingPort;

    /// <summary>窗口关闭后异步检测可能才返回，用这个标记避免再操作已关闭的控件。</summary>
    private bool _isClosed;

    public RedisCommonConfigWindow(InstalledService service, RedisCommonSettings settings)
    {
        InitializeComponent();

        _host = AppHost.Current
            ?? throw new InvalidOperationException("应用尚未完成初始化。");
        _service = service;
        _original = settings.Clone();

        Title = $"Redis 常用配置 · {service.Version}";
        TitleBarText.Text = Title;
        ServiceText.Text = $"Redis {service.Version}";

        // 数字框的范围来自常量，避免界面和服务的校验范围各写一份。
        PortNumberBox.Minimum = AppConstants.MinTcpPort;
        PortNumberBox.Maximum = AppConstants.MaxTcpPort;
        DatabasesNumberBox.Minimum = 1;
        DatabasesNumberBox.Maximum = AppConstants.RedisMaxDatabasesLimit;
        TimeoutNumberBox.Minimum = 0;
        TimeoutNumberBox.Maximum = AppConstants.RedisTimeoutMaxSeconds;
        MaxClientsNumberBox.Minimum = 1;
        MaxClientsNumberBox.Maximum = AppConstants.RedisMaxClientsLimit;

        PortNumberBox.Value = settings.Port;
        MaxMemoryTextBox.Text = settings.MaxMemory;
        AppendOnlyToggle.IsOn = settings.AppendOnly;
        DatabasesNumberBox.Value = settings.Databases;
        TimeoutNumberBox.Value = settings.TimeoutSeconds;
        MaxClientsNumberBox.Value = settings.MaxClients;
        PasswordTextBox.Text = settings.Password;

        InitializeChoiceComboBoxes(settings);
        InitializeRdbRuleRows(settings);

        ConfigureWindow();
        _themeService.Initialize(this);
        _themeService.Apply(_host.Repository.Settings);
        _host.Repository.SettingsChanged += OnSettingsChanged;

        Closed += OnClosed;
        OpenWindows.Add(this);
    }

    /// <summary>
    /// 打开窗口并等待用户保存或取消。
    /// 同一个安装目录已经打开时直接激活原窗口，避免两个窗口同时写同一份配置。
    /// 关闭窗口（包括右上角 X）返回 null。
    /// </summary>
    public static Task<RedisCommonSettings?> ShowAsync(
        InstalledService service,
        RedisCommonSettings settings)
    {
        var existing = OpenWindows.FirstOrDefault(window =>
            AppPaths.PathsEqual(window._service.InstallPath, service.InstallPath));
        if (existing is not null)
        {
            existing.Activate();
            return existing._completion.Task;
        }

        var window = new RedisCommonConfigWindow(service, settings);
        window.Activate();
        return window._completion.Task;
    }

    /// <summary>主窗口退出时关闭所有常用配置窗口，避免留下后台进程。</summary>
    public static void CloseAll()
    {
        foreach (var window in OpenWindows.ToArray())
        {
            window.Close();
        }
    }

    /// <summary>填充枚举下拉框；选项标签只在这里维护，读写配置统一走 RedisConfigValues。</summary>
    private void InitializeChoiceComboBoxes(RedisCommonSettings settings)
    {
        MaxMemoryPolicyComboBox.Items.Clear();
        foreach (var policy in Enum.GetValues<RedisMaxMemoryPolicy>())
        {
            MaxMemoryPolicyComboBox.Items.Add(new ComboBoxItem
            {
                Content = GetPolicyLabel(policy),
                Tag = policy
            });
        }

        SelectChoice(MaxMemoryPolicyComboBox, settings.MaxMemoryPolicy);

        LogLevelComboBox.Items.Clear();
        foreach (var level in Enum.GetValues<RedisLogLevel>())
        {
            LogLevelComboBox.Items.Add(new ComboBoxItem
            {
                Content = GetLogLevelLabel(level),
                Tag = level
            });
        }

        SelectChoice(LogLevelComboBox, settings.LogLevel);
    }

    private static void SelectChoice<T>(ComboBox comboBox, T value)
    {
        foreach (var item in comboBox.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is T candidate && EqualityComparer<T>.Default.Equals(candidate, value))
            {
                comboBox.SelectedItem = item;
                return;
            }
        }

        if (comboBox.Items.Count > 0)
        {
            comboBox.SelectedIndex = 0;
        }
    }

    private static string GetPolicyLabel(RedisMaxMemoryPolicy policy) => policy switch
    {
        RedisMaxMemoryPolicy.NoEviction => "noeviction：不淘汰，内存满时拒绝写入",
        RedisMaxMemoryPolicy.AllKeysLru => "allkeys-lru：所有 key 中淘汰最近最少使用",
        RedisMaxMemoryPolicy.AllKeysLfu => "allkeys-lfu：所有 key 中淘汰访问频率最低",
        RedisMaxMemoryPolicy.AllKeysRandom => "allkeys-random：所有 key 中随机淘汰",
        RedisMaxMemoryPolicy.VolatileLru => "volatile-lru：仅淘汰设置了过期时间的最近最少使用 key",
        RedisMaxMemoryPolicy.VolatileLfu => "volatile-lfu：仅淘汰设置了过期时间的访问频率最低 key",
        RedisMaxMemoryPolicy.VolatileRandom => "volatile-random：仅淘汰设置了过期时间的 key（随机）",
        RedisMaxMemoryPolicy.VolatileTtl => "volatile-ttl：优先淘汰剩余时间最短的 key",
        _ => policy.ToConfigValue()
    };

    private static string GetLogLevelLabel(RedisLogLevel level) => level switch
    {
        RedisLogLevel.Debug => "debug：调试信息（最详细）",
        RedisLogLevel.Verbose => "verbose：详细日志",
        RedisLogLevel.Notice => "notice：常规日志（默认）",
        RedisLogLevel.Warning => "warning：仅记录警告和错误",
        _ => level.ToConfigValue()
    };

    // ------------------------------------------------------------ RDB 快照规则

    /// <summary>按读取到的规则生成一行行输入框；规则为空时显示“已关闭快照”的提示。</summary>
    private void InitializeRdbRuleRows(RedisCommonSettings settings)
    {
        foreach (var rule in settings.RdbSaveRules)
        {
            AddRdbRuleRow(rule, focus: false);
        }

        UpdateRdbRulesState();
    }

    /// <summary>新增一行 RDB 规则。rule 为 null 时两个数字框留空，等待用户输入。</summary>
    private void AddRdbRuleRow(RedisRdbSaveRule? rule, bool focus)
    {
        if (_rdbRuleRows.Count >= AppConstants.RedisRdbSaveRuleMaxCount)
        {
            return;
        }

        var secondsBox = CreateRdbNumberBox("秒", rule?.Seconds);
        var changesBox = CreateRdbNumberBox("键数", rule?.Changes);

        // 布局：秒数框 + “秒内至少” + 修改键数框 + “个键发生变化” + 删除按钮。
        // 中间的说明文字让每条规则可以单独阅读，不需要依赖表头。
        var container = new Grid { ColumnSpacing = 8 };
        container.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        container.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        container.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        container.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        container.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var secondsHint = new TextBlock
        {
            Text = "秒内至少",
            VerticalAlignment = VerticalAlignment.Center
        };
        var changesHint = new TextBlock
        {
            Text = "个键发生变化",
            VerticalAlignment = VerticalAlignment.Center
        };
        var deleteButton = new Button
        {
            Content = "删除",
            VerticalAlignment = VerticalAlignment.Center
        };

        Grid.SetColumn(secondsBox, 0);
        Grid.SetColumn(secondsHint, 1);
        Grid.SetColumn(changesBox, 2);
        Grid.SetColumn(changesHint, 3);
        Grid.SetColumn(deleteButton, 4);

        container.Children.Add(secondsBox);
        container.Children.Add(secondsHint);
        container.Children.Add(changesBox);
        container.Children.Add(changesHint);
        container.Children.Add(deleteButton);

        var row = new RdbRuleRow(container, secondsBox, changesBox);
        // 删除按钮通过 Tag 找到自己所在的行，不用依赖控件索引。
        deleteButton.Tag = row;
        deleteButton.Click += DeleteRdbRuleButton_Click;

        _rdbRuleRows.Add(row);
        RdbRuleRowsPanel.Children.Add(container);
        UpdateRdbRulesState();

        if (focus)
        {
            secondsBox.Focus(FocusState.Programmatic);
        }
    }

    private static NumberBox CreateRdbNumberBox(string placeholder, int? value) =>
        new()
        {
            Minimum = 1,
            Maximum = AppConstants.RedisRdbSaveSecondsMax,
            SmallChange = 1,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden,
            PlaceholderText = placeholder,
            Value = value ?? double.NaN
        };

    private void AddRdbRuleButton_Click(object sender, RoutedEventArgs e) =>
        AddRdbRuleRow(null, focus: true);

    private void DeleteRdbRuleButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: RdbRuleRow row })
        {
            return;
        }

        _rdbRuleRows.Remove(row);
        RdbRuleRowsPanel.Children.Remove(row.Container);
        UpdateRdbRulesState();
    }

    /// <summary>根据当前行数更新空状态提示和“新增规则”按钮的可用状态。</summary>
    private void UpdateRdbRulesState()
    {
        RdbRulesEmptyText.Visibility = _rdbRuleRows.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        AddRdbRuleButton.IsEnabled =
            _rdbRuleRows.Count < AppConstants.RedisRdbSaveRuleMaxCount;
    }

    /// <summary>一行 RDB 规则包含的三个控件；容器用于从界面上整体删除。</summary>
    private sealed class RdbRuleRow
    {
        public RdbRuleRow(Grid container, NumberBox secondsBox, NumberBox changesBox)
        {
            Container = container;
            SecondsBox = secondsBox;
            ChangesBox = changesBox;
        }

        public Grid Container { get; }

        public NumberBox SecondsBox { get; }

        public NumberBox ChangesBox { get; }
    }

    // ------------------------------------------------------------ 端口检测

    private void PortNumberBox_ValueChanged(
        NumberBox sender,
        NumberBoxValueChangedEventArgs args)
    {
        // 端口改了以后旧的检测结果就失效了，先隐藏，等用户重新点击“检测”。
        ClearPortCheckResult();
    }

    private async void CheckPortButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isCheckingPort)
        {
            return;
        }

        if (!ConfigDialogInput.TryReadInteger(
                PortNumberBox,
                "端口",
                AppConstants.MinTcpPort,
                AppConstants.MaxTcpPort,
                out var port,
                out var error))
        {
            ShowPortCheckResult(error, isError: true);
            return;
        }

        _isCheckingPort = true;
        CheckPortButton.IsEnabled = false;
        var originalContent = CheckPortButton.Content;
        CheckPortButton.Content = "检测中";

        try
        {
            // 当前实例正在监听的端口当然会被判定为“占用”，
            // 这里单独识别出来，避免用户误以为端口冲突。
            if (await _host.RedisService.IsRunningAsync(_service) && port == _service.Port)
            {
                ShowPortCheckResult(
                    $"当前运行的 Redis 实例正在使用端口 {port}。",
                    isError: false);
                return;
            }

            if (_host.PortService.IsPortAvailable(port))
            {
                ShowPortCheckResult($"端口 {port} 当前可用。", isError: false);
                return;
            }

            var owners = await _host.PortService.GetPortOwnersAsync(port);
            ShowPortCheckResult(
                $"端口 {port} 已被占用。" +
                Environment.NewLine +
                PortService.DescribeOwners(owners),
                isError: true);
        }
        catch (Exception ex)
        {
            ShowPortCheckResult($"端口检测失败：{ex.Message}", isError: true);
        }
        finally
        {
            _isCheckingPort = false;

            // 检测期间窗口可能已经被关闭，此时不再操作控件。
            if (!_isClosed)
            {
                CheckPortButton.Content = originalContent;
                CheckPortButton.IsEnabled = true;
            }
        }
    }

    private void ShowPortCheckResult(string message, bool isError)
    {
        if (_isClosed)
        {
            return;
        }

        PortCheckResultText.Text = message;
        PortCheckResultText.Foreground = ResolveBrush(
            isError
                ? "SystemFillColorCriticalBrush"
                : "SystemFillColorSuccessBrush");
        PortCheckResultText.Visibility = Visibility.Visible;
    }

    private void ClearPortCheckResult()
    {
        if (_isClosed)
        {
            return;
        }

        PortCheckResultText.Text = string.Empty;
        PortCheckResultText.Visibility = Visibility.Collapsed;
    }

    private static Brush ResolveBrush(string resourceKey) =>
        Application.Current.Resources.TryGetValue(resourceKey, out var resource) && resource is Brush brush
            ? brush
            : new SolidColorBrush(Colors.Gray);

    // ------------------------------------------------------------ 窗口与保存

    private void ConfigureWindow()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarDragRegion);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

        var workArea = DisplayArea
            .GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary)
            .WorkArea;

        var width = Math.Min(AppConstants.RedisCommonConfigWindowWidth, workArea.Width);
        var height = Math.Min(AppConstants.RedisCommonConfigWindowHeight, workArea.Height);
        var x = workArea.X + Math.Max(0, (workArea.Width - width) / 2);
        var y = workArea.Y + Math.Max(0, (workArea.Height - height) / 2);
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMaximizable = false;
            presenter.IsResizable = true;
            presenter.PreferredMinimumWidth = AppConstants.RedisCommonConfigMinimumWidth;
            presenter.PreferredMinimumHeight = AppConstants.RedisCommonConfigMinimumHeight;
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e) =>
        _themeService.Apply(_host.Repository.Settings);

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        _host.Repository.SettingsChanged -= OnSettingsChanged;
        Closed -= OnClosed;
        OpenWindows.Remove(this);

        // 保存时会先设置 _result 再关闭窗口；点 X 或“取消”时 _result 为 null。
        _completion.TrySetResult(_result);
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TryBuildResult(out var settings, out var error))
        {
            ShowError(error);
            return;
        }

        HideError();
        _result = settings;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>把输入框转换为模型，并调用服务层的统一校验。</summary>
    private bool TryBuildResult(out RedisCommonSettings settings, out string error)
    {
        settings = _original.Clone();
        error = string.Empty;

        if (!ConfigDialogInput.TryReadInteger(
                PortNumberBox,
                "端口",
                AppConstants.MinTcpPort,
                AppConstants.MaxTcpPort,
                out var port,
                out error) ||
            !ConfigDialogInput.TryReadInteger(
                DatabasesNumberBox,
                "数据库数量",
                1,
                AppConstants.RedisMaxDatabasesLimit,
                out var databases,
                out error) ||
            !ConfigDialogInput.TryReadInteger(
                TimeoutNumberBox,
                "客户端空闲超时",
                0,
                AppConstants.RedisTimeoutMaxSeconds,
                out var timeoutSeconds,
                out error) ||
            !ConfigDialogInput.TryReadInteger(
                MaxClientsNumberBox,
                "最大客户端数",
                1,
                AppConstants.RedisMaxClientsLimit,
                out var maxClients,
                out error))
        {
            return false;
        }

        if (MaxMemoryPolicyComboBox.SelectedItem is not ComboBoxItem { Tag: RedisMaxMemoryPolicy policy })
        {
            error = "请选择内存淘汰策略。";
            return false;
        }

        if (LogLevelComboBox.SelectedItem is not ComboBoxItem { Tag: RedisLogLevel logLevel })
        {
            error = "请选择日志级别。";
            return false;
        }

        // 逐行读取快照规则；行号从 1 开始，报错时用户能直接定位到具体哪一行。
        var saveRules = new List<RedisRdbSaveRule>(_rdbRuleRows.Count);
        for (var index = 0; index < _rdbRuleRows.Count; index++)
        {
            var row = _rdbRuleRows[index];
            var rowNumber = index + 1;
            if (!ConfigDialogInput.TryReadInteger(
                    row.SecondsBox,
                    $"第 {rowNumber} 条 RDB 快照规则的秒数",
                    1,
                    AppConstants.RedisRdbSaveSecondsMax,
                    out var seconds,
                    out error) ||
                !ConfigDialogInput.TryReadInteger(
                    row.ChangesBox,
                    $"第 {rowNumber} 条 RDB 快照规则的修改键数",
                    1,
                    AppConstants.RedisRdbSaveChangesMax,
                    out var changes,
                    out error))
            {
                return false;
            }

            saveRules.Add(new RedisRdbSaveRule
            {
                Seconds = seconds,
                Changes = changes
            });
        }

        settings.Port = port;
        settings.MaxMemory = MaxMemoryTextBox.Text.Trim();
        settings.MaxMemoryPolicy = policy;
        settings.AppendOnly = AppendOnlyToggle.IsOn;
        settings.RdbSaveRules = saveRules;
        settings.Databases = databases;
        settings.TimeoutSeconds = timeoutSeconds;
        settings.MaxClients = maxClients;
        settings.LogLevel = logLevel;
        settings.Password = PasswordTextBox.Text;

        // 服务层还会校验端口范围、最大内存格式、密码长度和重复的快照规则，窗口直接复用同一份规则。
        error = RedisService.ValidateCommonSettings(settings) ?? string.Empty;
        return error.Length == 0;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void HideError()
    {
        ErrorText.Text = string.Empty;
        ErrorText.Visibility = Visibility.Collapsed;
    }
}