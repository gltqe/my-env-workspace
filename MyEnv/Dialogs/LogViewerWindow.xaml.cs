using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services;
using Windows.Graphics;

namespace MyEnv.Dialogs;

/// <summary>
/// 日志查看窗口：独立窗口可以拖动和调整大小；只读取文件末尾若干行，并可按固定间隔自动刷新。
/// 读取时允许共享读写，因此服务正在写日志也不会被锁住。
/// </summary>
public sealed partial class LogViewerWindow : Window
{
    private static readonly List<LogViewerWindow> OpenWindows = [];

    private readonly AppHost _host;
    private readonly IReadOnlyList<LogFileInfo> _logFiles;
    private readonly ThemeService _themeService = new();
    private readonly DispatcherQueueTimer _refreshTimer;
    private ScrollViewer? _logScrollViewer;
    private bool _isRefreshing;
    private bool _scrollToEndOnNextRefresh;
    private DateTime _lastErrorToastAt = DateTime.MinValue;
    private string? _lastErrorToastMessage;

    public LogViewerWindow(
        string componentName,
        InstalledService service,
        IReadOnlyList<LogFileInfo> logFiles)
    {
        InitializeComponent();

        _host = AppHost.Current
            ?? throw new InvalidOperationException("应用尚未完成初始化。");
        _logFiles = logFiles;

        // 日志窗口同时用于 Nginx、MySQL 等服务，标题必须使用当前组件的显示名，
        // 不能写死为某一个组件，否则 MySQL 日志会被标成 Nginx。
        Title = $"查看日志 · {componentName} {service.Version}";
        TitleBarText.Text = Title;

        ConfigureWindow();
        _themeService.Initialize(this);
        _themeService.Apply(_host.Repository.Settings);
        _host.Repository.SettingsChanged += OnSettingsChanged;

        FileComboBox.ItemsSource = _logFiles;
        LineCountComboBox.ItemsSource = AppConstants.LogLineOptions;
        FileComboBox.SelectedIndex = _logFiles.Count > 0 ? 0 : -1;
        LineCountComboBox.SelectedItem = AppConstants.DefaultLogLineCount;

        _refreshTimer = DispatcherQueue.CreateTimer();
        _refreshTimer.Interval = TimeSpan.FromMilliseconds(AppConstants.LogRefreshIntervalMilliseconds);
        _refreshTimer.Tick += OnRefreshTimerTick;

        RootGrid.Loaded += OnRootGridLoaded;
        Closed += OnClosed;
        OpenWindows.Add(this);
    }

    /// <summary>关闭所有日志窗口。主窗口退出时调用，避免残留窗口让进程继续驻留。</summary>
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

    /// <summary>设置里的主题或材质变化时，日志窗口同步刷新。</summary>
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

        var width = Math.Min(AppConstants.LogViewerWindowWidth, workArea.Width);
        var height = Math.Min(AppConstants.LogViewerWindowHeight, workArea.Height);
        var x = workArea.X + Math.Max(0, (workArea.Width - width) / 2);
        var y = workArea.Y + Math.Max(0, (workArea.Height - height) / 2);
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMaximizable = false;
            presenter.PreferredMinimumWidth = AppConstants.LogViewerMinimumWidth;
            presenter.PreferredMinimumHeight = AppConstants.LogViewerMinimumHeight;
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshLogAsync();
    }

    private async void Filter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // 构造函数里设置默认选中项时窗口还没显示，等 Loaded 后再统一刷新一次。
        if (!RootGrid.IsLoaded || _refreshTimer is null)
        {
            return;
        }

        // 切换日志文件时用户通常想看最新内容，直接滚到末尾。
        _scrollToEndOnNextRefresh = true;
        await RefreshLogAsync();
    }

    private void LiveRefreshToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (LiveRefreshToggle.IsOn)
        {
            _refreshTimer.Start();
        }
        else
        {
            _refreshTimer.Stop();
        }
    }

    private async Task RefreshLogAsync()
    {
        if (_isRefreshing || FileComboBox.SelectedItem is not LogFileInfo logFile)
        {
            return;
        }

        _isRefreshing = true;
        try
        {
            var lineCount = LineCountComboBox.SelectedItem is int value
                ? value
                : AppConstants.DefaultLogLineCount;

            var content = await LogTailReader.ReadLastLinesAsync(logFile.FilePath, lineCount);
            var message = string.IsNullOrWhiteSpace(content)
                ? File.Exists(logFile.FilePath)
                    ? "（日志文件当前为空）"
                    : $"日志文件还不存在，服务启动后会自动生成：{logFile.FilePath}"
                : content;

            // 读取恢复后清空错误标记，下一次出错可以立即提示。
            _lastErrorToastMessage = null;

            // 内容没有变化时不要重设 Text：TextBox 每次赋值都会把滚动位置重置到开头，
            // 自动刷新时就会表现为“拉下去又弹回来”。
            if (string.Equals(LogTextBox.Text, message, StringComparison.Ordinal))
            {
                return;
            }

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
        catch (Exception ex)
        {
            var message = $"读取日志失败：{ex.Message}";
            var now = DateTime.UtcNow;

            // 自动刷新每 1.5 秒执行一次；同一个错误按固定间隔提示，避免提示不断弹出。
            if (!string.Equals(_lastErrorToastMessage, message, StringComparison.Ordinal) ||
                now - _lastErrorToastAt >=
                TimeSpan.FromMilliseconds(AppConstants.LogErrorToastIntervalMilliseconds))
            {
                _lastErrorToastMessage = message;
                _lastErrorToastAt = now;
                ToastElement.Show(message, InfoBarSeverity.Error);
            }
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
        // 拿不到内部滚动器时沿用“跟随末尾”的行为，保证自动刷新仍然可读。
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
        // TextBox 的滚动条在模板内部；模板刚创建时可能还取不到，因此每次都重试查找。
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
}
