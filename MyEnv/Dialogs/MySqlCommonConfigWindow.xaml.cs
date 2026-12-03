using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services;
using Windows.Graphics;

namespace MyEnv.Dialogs;

/// <summary>
/// MySQL 常用配置窗口。
///
/// 与配置编辑器一样使用独立 Window：标题栏整块可拖动，窗口可以调整大小。
/// 窗口只负责收集和初步校验输入，真正的写配置、重启和失败回滚由 MySqlService 完成，
/// 因此关闭窗口后仍然能看到保存进度和结果提示。
/// </summary>
public sealed partial class MySqlCommonConfigWindow : Window
{
    private static readonly List<MySqlCommonConfigWindow> OpenWindows = [];

    private readonly AppHost _host;
    private readonly InstalledService _service;
    private readonly MySqlCommonSettings _original;
    private readonly ThemeService _themeService = new();

    // 保存按钮只记录结果，等窗口真正关闭后再完成这个任务，
    // 避免页面在窗口还开着的时候就开始重启服务。
    private readonly TaskCompletionSource<MySqlCommonSettings?> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private MySqlCommonSettings? _result;

    public MySqlCommonConfigWindow(InstalledService service, MySqlCommonSettings settings)
    {
        InitializeComponent();

        _host = AppHost.Current
            ?? throw new InvalidOperationException("应用尚未完成初始化。");
        _service = service;
        _original = settings.Clone();

        Title = $"MySQL 常用配置 · {service.Version}";
        TitleBarText.Text = Title;
        ServiceText.Text = $"MySQL {service.Version}";

        // 数字框的范围来自常量，避免界面和服务的校验范围各写一份。
        PortNumberBox.Minimum = AppConstants.MinTcpPort;
        PortNumberBox.Maximum = AppConstants.MaxTcpPort;
        MaxConnectionsNumberBox.Minimum = 1;
        MaxConnectionsNumberBox.Maximum = AppConstants.MySqlMaxConnectionsLimit;
        LongQueryTimeNumberBox.Minimum = 0;
        LongQueryTimeNumberBox.Maximum = AppConstants.MySqlLongQueryTimeMaxSeconds;

        PortNumberBox.Value = settings.Port;
        RootPasswordTextBox.Text = settings.RootPassword;
        SaveAccountOnlyCheckBox.IsChecked = settings.SaveAccountOnly;
        MaxConnectionsNumberBox.Value = settings.MaxConnections;
        MaxAllowedPacketTextBox.Text = settings.MaxAllowedPacket;
        CharacterSetTextBox.Text = settings.CharacterSet;
        CollationTextBox.Text = settings.Collation;
        TimeZoneTextBox.Text = settings.DefaultTimeZone;
        SlowQueryLogToggle.IsOn = settings.SlowQueryLog;
        LongQueryTimeNumberBox.Value = settings.LongQueryTimeSeconds;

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
    public static Task<MySqlCommonSettings?> ShowAsync(
        InstalledService service,
        MySqlCommonSettings settings)
    {
        var existing = OpenWindows.FirstOrDefault(window =>
            AppPaths.PathsEqual(window._service.InstallPath, service.InstallPath));
        if (existing is not null)
        {
            existing.Activate();
            return existing._completion.Task;
        }

        var window = new MySqlCommonConfigWindow(service, settings);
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

    private void ConfigureWindow()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarDragRegion);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

        var workArea = DisplayArea
            .GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary)
            .WorkArea;

        var width = Math.Min(AppConstants.CommonConfigWindowWidth, workArea.Width);
        var height = Math.Min(AppConstants.CommonConfigWindowHeight, workArea.Height);
        var x = workArea.X + Math.Max(0, (workArea.Width - width) / 2);
        var y = workArea.Y + Math.Max(0, (workArea.Height - height) / 2);
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMaximizable = false;
            presenter.IsResizable = true;
            presenter.PreferredMinimumWidth = AppConstants.CommonConfigMinimumWidth;
            presenter.PreferredMinimumHeight = AppConstants.CommonConfigMinimumHeight;
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e) =>
        _themeService.Apply(_host.Repository.Settings);

    private void OnClosed(object sender, WindowEventArgs args)
    {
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
    private bool TryBuildResult(out MySqlCommonSettings settings, out string error)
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
                MaxConnectionsNumberBox,
                "最大连接数",
                1,
                AppConstants.MySqlMaxConnectionsLimit,
                out var maxConnections,
                out error))
        {
            return false;
        }

        if (double.IsNaN(LongQueryTimeNumberBox.Value))
        {
            error = "请填写慢查询阈值。";
            return false;
        }

        if (LongQueryTimeNumberBox.Value is < 0 or > AppConstants.MySqlLongQueryTimeMaxSeconds)
        {
            error = $"慢查询阈值必须在 0 到 {AppConstants.MySqlLongQueryTimeMaxSeconds} 秒之间。";
            return false;
        }

        settings.Port = port;
        settings.MaxConnections = maxConnections;
        settings.MaxAllowedPacket = MaxAllowedPacketTextBox.Text.Trim();
        settings.CharacterSet = CharacterSetTextBox.Text.Trim();
        settings.Collation = CollationTextBox.Text.Trim();
        settings.DefaultTimeZone = TimeZoneTextBox.Text.Trim();
        settings.SlowQueryLog = SlowQueryLogToggle.IsOn;
        settings.LongQueryTimeSeconds = LongQueryTimeNumberBox.Value;
        settings.RootPassword = RootPasswordTextBox.Text;
        settings.SaveAccountOnly = SaveAccountOnlyCheckBox.IsChecked == true;

        // 服务层还会校验密码长度、字符集命名、时区格式等，窗口直接复用同一份规则。
        error = MySqlService.ValidateCommonSettings(settings) ?? string.Empty;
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
