using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyEnv.Core;
using MyEnv.Services;
using MyEnv.Services.FileServers;
using Windows.Graphics;

namespace MyEnv.Dialogs;

/// <summary>
/// 文件服务器（FTP / WebDAV）日志窗口：
/// 独立窗口，标题栏可拖动、窗口可调整大小，不再遮挡主窗口或把点击透传给主界面按钮；
/// 默认开启“实时刷新”，按固定间隔读取日志末尾若干行，新日志出现后自动更新并可跟随滚动。
/// </summary>
public sealed partial class FileServerLogWindow : Window
{
    private static readonly List<FileServerLogWindow> OpenWindows = [];

    private readonly AppHost _host;
    private readonly IFileServerService _service;
    private readonly ThemeService _themeService = new();
    private readonly DispatcherQueueTimer _refreshTimer;
    private ScrollViewer? _logScrollViewer;
    private bool _isRefreshing;
    private bool _scrollToEndOnNextRefresh;

    private FileServerLogWindow(IFileServerService service)
    {
        InitializeComponent();

        _host = AppHost.Current
            ?? throw new InvalidOperationException("应用尚未完成初始化。");
        _service = service;

        Title = $"{service.ProtocolName} 日志";
        TitleBarText.Text = Title;
        LogPathText.Text = $"日志文件：{service.LogPath}";

        ConfigureWindow();
        _themeService.Initialize(this);
        _themeService.Apply(_host.Repository.Settings);
        _host.Repository.SettingsChanged += OnSettingsChanged;

        LineCountComboBox.ItemsSource = AppConstants.LogLineOptions;
        LineCountComboBox.SelectedItem = AppConstants.DefaultLogLineCount;

        _refreshTimer = DispatcherQueue.CreateTimer();
        _refreshTimer.Interval = TimeSpan.FromMilliseconds(AppConstants.LogRefreshIntervalMilliseconds);
        _refreshTimer.Tick += OnRefreshTimerTick;

        RootGrid.Loaded += OnRootGridLoaded;
        Closed += OnClosed;
        OpenWindows.Add(this);
    }

    /// <summary>打开指定文件服务的日志窗口；同一服务已打开时直接激活原窗口。</summary>
    public static void Show(IFileServerService service)
    {
        var existing = OpenWindows.FirstOrDefault(window =>
            string.Equals(window._service.ComponentId, service.ComponentId, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            if (existing.AppWindow.Presenter is OverlappedPresenter
                {
                    State: OverlappedPresenterState.Minimized
                } presenter)
            {
                presenter.Restore();
            }

            existing.Activate();
            return;
        }

        var window = new FileServerLogWindow(service);
        window.Activate();
    }

    /// <summary>关闭所有文件服务日志窗口。主窗口退出时调用，避免残留窗口让进程继续驻留。</summary>
    public static void CloseAll()
    {
        foreach (var window in OpenWindows.ToArray())
        {
            window.Close();
        }
    }

    private async void OnRootGridLoaded(object sender, RoutedEventArgs e)
    {
        RootGrid.Loaded -= OnRootGridLoaded;
        await RefreshLogAsync();

        // 默认开启实时刷新；页面加载完成后启动定时器，避免构造阶段定时器就已开始空转。
        if (LiveRefreshToggle.IsOn)
        {
            _refreshTimer.Start();
        }
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _refreshTimer.Stop();
        _refreshTimer.Tick -= OnRefreshTimerTick;
        _host.Repository.SettingsChanged -= OnSettingsChanged;
        OpenWindows.Remove(this);
    }

    private async void OnRefreshTimerTick(DispatcherQueueTimer sender, object args) =>
        await RefreshLogAsync();

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        _themeService.Apply(_host.Repository.Settings);

        // 主题切换可能导致控件模板重建，缓存的内部滚动器可能失效。
        _logScrollViewer = null;
    }

    private void ConfigureWindow()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarDragRegion);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

        var workArea = DisplayArea
            .GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary)
            .WorkArea;

        var width = Math.Min(AppConstants.FileServerLogWindowWidth, workArea.Width);
        var height = Math.Min(AppConstants.FileServerLogWindowHeight, workArea.Height);
        var x = workArea.X + Math.Max(0, (workArea.Width - width) / 2);
        var y = workArea.Y + Math.Max(0, (workArea.Height - height) / 2);
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = true;
            presenter.IsMaximizable = true;
            presenter.PreferredMinimumWidth = AppConstants.FileServerLogMinimumWidth;
            presenter.PreferredMinimumHeight = AppConstants.FileServerLogMinimumHeight;
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        _scrollToEndOnNextRefresh = true;
        await RefreshLogAsync("已刷新。");
    }

    private async void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _service.ClearLog();
            _scrollToEndOnNextRefresh = true;
            await RefreshLogAsync("日志已清空。");
        }
        catch (Exception ex)
        {
            ShowStatus($"清空日志失败：{ex.Message}", isError: true);
        }
    }

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var directory = Path.GetDirectoryName(_service.LogPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
            FileSystemHelper.OpenInExplorer(directory);
        }
    }

    private void LiveRefreshToggle_Toggled(object sender, RoutedEventArgs e)
    {
        // 构造函数里初始化 ToggleSwitch 时可能触发一次 Toggled，此时定时器尚未创建。
        if (_refreshTimer is null)
        {
            return;
        }

        if (LiveRefreshToggle.IsOn)
        {
            _refreshTimer.Start();
        }
        else
        {
            _refreshTimer.Stop();
        }
    }

    private async void LineCountComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!RootGrid.IsLoaded || _refreshTimer is null)
        {
            return;
        }

        _scrollToEndOnNextRefresh = true;
        await RefreshLogAsync();
    }

    private async Task RefreshLogAsync(string? successMessage = null)
    {
        if (_isRefreshing)
        {
            return;
        }

        _isRefreshing = true;
        try
        {
            var lineCount = LineCountComboBox.SelectedItem is int value
                ? value
                : AppConstants.DefaultLogLineCount;

            var content = await _service.ReadLogLinesAsync(lineCount);
            var message = string.IsNullOrWhiteSpace(content)
                ? File.Exists(_service.LogPath)
                    ? "（日志文件当前为空）"
                    : $"日志文件还不存在，服务启动后会自动生成：{_service.LogPath}"
                : content;

            // 内容没有变化时不要重设 Text：TextBox 每次赋值都会重置滚动位置。
            if (!string.Equals(LogTextBox.Text, message, StringComparison.Ordinal))
            {
                var scrollViewer = GetLogScrollViewer();
                var shouldFollowEnd = _scrollToEndOnNextRefresh || IsLogNearBottom(scrollViewer);
                var horizontalOffset = scrollViewer?.HorizontalOffset ?? 0;
                var verticalOffset = scrollViewer?.VerticalOffset ?? 0;

                LogTextBox.Text = message;

                if (shouldFollowEnd)
                {
                    ScrollToEnd(scrollViewer);
                }
                else
                {
                    RestoreScroll(scrollViewer, horizontalOffset, verticalOffset);
                }
            }

            ShowStatus(successMessage ?? $"最后更新 {DateTime.Now:HH:mm:ss}", isError: false);
        }
        catch (Exception ex)
        {
            ShowStatus($"读取日志失败：{ex.Message}", isError: true);
        }
        finally
        {
            _isRefreshing = false;
            _scrollToEndOnNextRefresh = false;
        }
    }

    /// <summary>
    /// 判断用户是否停留在日志末尾附近。使用 TextBox 内部 ScrollViewer 的实际滚动位置，
    /// 比用选择位置可靠：设置 Text 后选择位置会回到开头，无法反映用户看到的位置。
    /// </summary>
    private static bool IsLogNearBottom(ScrollViewer? scrollViewer)
    {
        if (scrollViewer is null)
        {
            return true;
        }

        return scrollViewer.ScrollableHeight <= 0 ||
               scrollViewer.VerticalOffset >=
               scrollViewer.ScrollableHeight - AppConstants.LogAutoScrollBottomThreshold;
    }

    private void ScrollToEnd(ScrollViewer? scrollViewer)
    {
        if (scrollViewer is null)
        {
            LogTextBox.SelectionStart = LogTextBox.Text.Length;
            return;
        }

        // 先让新文本完成布局，再滚动到底部。
        LogTextBox.UpdateLayout();
        scrollViewer.ChangeView(
            horizontalOffset: null,
            verticalOffset: scrollViewer.ScrollableHeight,
            zoomFactor: null,
            disableAnimation: true);
    }

    private void RestoreScroll(
        ScrollViewer? scrollViewer,
        double horizontalOffset,
        double verticalOffset)
    {
        if (scrollViewer is null)
        {
            return;
        }

        // 等本次布局结束后再恢复，避免被随后的自动布局覆盖。
        DispatcherQueue.TryEnqueue(
            DispatcherQueuePriority.Low,
            () =>
            {
                LogTextBox.UpdateLayout();
                scrollViewer.ChangeView(
                    horizontalOffset,
                    verticalOffset,
                    zoomFactor: null,
                    disableAnimation: true);
            });
    }

    private ScrollViewer? GetLogScrollViewer()
    {
        if (_logScrollViewer is not null)
        {
            return _logScrollViewer;
        }

        var scrollViewer = VisualTreeUtilities.FindDescendant<ScrollViewer>(LogTextBox);
        if (scrollViewer is null)
        {
            return null;
        }

        // 控件模板里的 ScrollViewer 不一定会命中窗口级隐式样式，这里按名称显式应用。
        if (Application.Current.Resources.TryGetValue(
                AppConstants.FullLengthScrollViewerStyleKey,
                out var resource) &&
            resource is Style style)
        {
            scrollViewer.Style = style;
        }

        _logScrollViewer = scrollViewer;
        return _logScrollViewer;
    }

    private void ShowStatus(string message, bool isError)
    {
        StatusText.Text = message;
        StatusText.Foreground = ThemeBrushes.Resolve(
            StatusText,
            isError ? ThemeBrushes.StatusCriticalBrush : ThemeBrushes.StatusSecondaryTextBrush);
        StatusText.Visibility = Visibility.Visible;
    }
}
