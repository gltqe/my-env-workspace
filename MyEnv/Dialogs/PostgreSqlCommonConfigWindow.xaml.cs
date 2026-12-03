using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services;
using Windows.Graphics;

namespace MyEnv.Dialogs;

/// <summary>
/// PostgreSQL 常用配置窗口。
///
/// 结构与 MySQL 常用配置窗口一致：独立 Window、整块标题栏可拖动、窗口可以调整大小。
/// 窗口只负责收集和初步校验输入，真正的写配置、重启和失败回滚由 PostgreSqlService 完成，
/// 因此保存成功后会继续走页面的“保存并重启”提示流程。
/// </summary>
public sealed partial class PostgreSqlCommonConfigWindow : Window
{
    private static readonly List<PostgreSqlCommonConfigWindow> OpenWindows = [];

    private readonly AppHost _host;
    private readonly InstalledService _service;
    private readonly PostgreSqlCommonSettings _original;
    private readonly ThemeService _themeService = new();

    // 保存按钮只记录结果，等窗口真正关闭后再完成这个任务，
    // 避免页面在窗口还开着的时候就开始写配置和重启服务。
    private readonly TaskCompletionSource<PostgreSqlCommonSettings?> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private PostgreSqlCommonSettings? _result;

    public PostgreSqlCommonConfigWindow(InstalledService service, PostgreSqlCommonSettings settings)
    {
        InitializeComponent();

        _host = AppHost.Current
            ?? throw new InvalidOperationException("应用尚未完成初始化。");
        _service = service;
        _original = settings.Clone();

        Title = $"PostgreSQL 常用配置 · {service.Version}";
        TitleBarText.Text = Title;
        ServiceText.Text = $"PostgreSQL {service.Version}";

        // 数字框的范围来自常量，避免界面和服务的校验范围各写一份。
        PortNumberBox.Minimum = AppConstants.MinTcpPort;
        PortNumberBox.Maximum = AppConstants.MaxTcpPort;
        MaxConnectionsNumberBox.Minimum = 1;
        MaxConnectionsNumberBox.Maximum = AppConstants.PostgreSqlMaxConnectionsLimit;
        LogMinDurationNumberBox.Minimum = -1;
        LogMinDurationNumberBox.Maximum = AppConstants.PostgreSqlLogMinDurationMaxMilliseconds;

        PortNumberBox.Value = settings.Port;
        SuperUserNameTextBox.Text = settings.SuperUserName;
        PostgresPasswordTextBox.Text = settings.PostgresPassword;
        SaveAccountOnlyCheckBox.IsChecked = settings.SaveAccountOnly;
        MaxConnectionsNumberBox.Value = settings.MaxConnections;
        SharedBuffersTextBox.Text = settings.SharedBuffers;
        WorkMemTextBox.Text = settings.WorkMem;
        MaintenanceWorkMemTextBox.Text = settings.MaintenanceWorkMem;
        EffectiveCacheSizeTextBox.Text = settings.EffectiveCacheSize;
        TimeZoneTextBox.Text = settings.TimeZone;
        LogMinDurationNumberBox.Value = settings.LogMinDurationMilliseconds;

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
    public static Task<PostgreSqlCommonSettings?> ShowAsync(
        InstalledService service,
        PostgreSqlCommonSettings settings)
    {
        var existing = OpenWindows.FirstOrDefault(window =>
            AppPaths.PathsEqual(window._service.InstallPath, service.InstallPath));
        if (existing is not null)
        {
            existing.Activate();
            return existing._completion.Task;
        }

        var window = new PostgreSqlCommonConfigWindow(service, settings);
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

        var width = Math.Min(AppConstants.PostgreSqlCommonConfigWindowWidth, workArea.Width);
        var height = Math.Min(AppConstants.PostgreSqlCommonConfigWindowHeight, workArea.Height);
        var x = workArea.X + Math.Max(0, (workArea.Width - width) / 2);
        var y = workArea.Y + Math.Max(0, (workArea.Height - height) / 2);
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMaximizable = false;
            presenter.IsResizable = true;
            presenter.PreferredMinimumWidth = AppConstants.PostgreSqlCommonConfigMinimumWidth;
            presenter.PreferredMinimumHeight = AppConstants.PostgreSqlCommonConfigMinimumHeight;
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
    private bool TryBuildResult(out PostgreSqlCommonSettings settings, out string error)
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
                AppConstants.PostgreSqlMaxConnectionsLimit,
                out var maxConnections,
                out error) ||
            !ConfigDialogInput.TryReadInteger(
                LogMinDurationNumberBox,
                "慢查询阈值",
                -1,
                AppConstants.PostgreSqlLogMinDurationMaxMilliseconds,
                out var logMinDuration,
                out error))
        {
            return false;
        }

        settings.Port = port;
        settings.SuperUserName = SuperUserNameTextBox.Text.Trim();
        settings.SaveAccountOnly = SaveAccountOnlyCheckBox.IsChecked == true;
        settings.MaxConnections = maxConnections;
        settings.SharedBuffers = SharedBuffersTextBox.Text.Trim();
        settings.WorkMem = WorkMemTextBox.Text.Trim();
        settings.MaintenanceWorkMem = MaintenanceWorkMemTextBox.Text.Trim();
        settings.EffectiveCacheSize = EffectiveCacheSizeTextBox.Text.Trim();
        settings.TimeZone = TimeZoneTextBox.Text.Trim();
        settings.LogMinDurationMilliseconds = logMinDuration;
        settings.PostgresPassword = PostgresPasswordTextBox.Text;

        // 服务层还会校验内存大小写法、时区格式、密码长度等，窗口直接复用同一份规则。
        error = PostgreSqlService.ValidateCommonSettings(settings) ?? string.Empty;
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