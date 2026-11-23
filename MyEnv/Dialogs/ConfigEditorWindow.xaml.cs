using System.Collections.ObjectModel;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using MyEnv.Core;
using MyEnv.Interop;
using MyEnv.Models;
using MyEnv.Services;
using MyEnv.Services.ConfigEditing;
using MyEnv.Services.ConfigHighlighting;
using MyEnv.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.System;
using Windows.UI.Core;

// 高亮区间记录颜色类型；这里显式起别名，避免 Windows.UI 与 Microsoft.UI 的 Colors 同名冲突。
using Color = Windows.UI.Color;

// Windows.System 中也有同名的 DispatcherQueueTimer，这里显式指定使用 UI 线程的版本。
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;

namespace MyEnv.Dialogs;

/// <summary>
/// 配置编辑窗口：独立窗口，可以自由拖动和调整大小。
/// 左侧列出主配置以及所有通过 include 加载的配置文件，右侧编辑选中文件；
/// 保存时先写盘再执行对应服务的配置校验，失败会自动还原。
/// </summary>
public sealed partial class ConfigEditorWindow : Window
{
    private const string DefaultNewFileName = "extra.conf";

    private static readonly List<ConfigEditorWindow> OpenWindows = [];

    private readonly AppHost _host;
    private readonly InstalledService _service;
    private readonly ComponentDefinition _definition;
    private readonly IConfigService _configService;
    private readonly IConfigFileDiscovery _fileDiscovery;
    private readonly IConfigFormatter _formatter;
    private readonly IConfigSyntaxHighlighter _highlighter;
    private readonly ObservableCollection<ConfigFileItem> _fileItems = [];
    private readonly DispatcherQueueTimer _highlightTimer;
    private readonly DispatcherQueueTimer _undoSnapshotTimer;
    private readonly ThemeService _themeService = new();

    // 每个文件的编辑草稿：文本、保存基准、光标和撤销历史都保存在这里。
    // 撤销历史按“编辑前快照”保存，连续输入在停顿或遇到分组边界时合并成一步。
    private readonly Dictionary<string, FileEditState> _drafts = new(StringComparer.OrdinalIgnoreCase);

    private IReadOnlyList<string> _suggestedDirectories = [];
    private ConfigFileItem? _currentItem;
    private FileEditState? _currentState;

    private string? _lastHighlightedText;
    private ScrollViewer? _editorScrollViewer;
    private bool _isEditorLoaded;
    private bool _isApplyingHighlight;
    private bool _isRefreshingFiles;
    private bool _isSaving;
    private bool _isPasting;
    private bool _isCloseConfirmed;
    private bool _isUnsavedDialogOpen;
    private bool _isRestoringUndo;
    private bool _isSelectionActive;
    private bool _isHighlightPending = true;

    // 语法规则匹配在后台线程进行；这个标记防止同一时间启动多次计算。
    // 它与 _isApplyingHighlight 分开：后者只包住真正写字符格式的短暂时段，
    // 用于忽略 RichEditBox 因格式变化自己触发的 TextChanged。
    private bool _isHighlightComputing;

    private bool _isEditorSyncScheduled;

    /// <summary>窗口是否已关闭；异步着色返回后据此避免访问已释放的控件。</summary>
    private bool _isClosed;

    public ConfigEditorWindow(InstalledService service, IConfigService configService)
    {
        InitializeComponent();

        _host = AppHost.Current
            ?? throw new InvalidOperationException("应用尚未完成初始化。");
        _service = service;
        _configService = configService;
        _definition = ComponentCatalog.Find(service.ServiceId)
            ?? throw new InvalidOperationException($"未知的组件：{service.ServiceId}。");

        _fileDiscovery = ConfigFileDiscoveryRegistry.Resolve(service.ServiceId);
        _formatter = ConfigFormatterRegistry.Resolve(service.ServiceId);
        _highlighter = ConfigSyntaxHighlighterRegistry.Resolve(service.ServiceId);

        Title = $"编辑 {_definition.DisplayName} 配置 · {service.Version}";
        TitleBarText.Text = Title;

        ConfigureServiceSpecificUi();
        ConfigureWindow();
        _themeService.Initialize(this);
        _themeService.Apply(_host.Repository.Settings);
        _host.Repository.SettingsChanged += OnSettingsChanged;

        FileList.ItemsSource = _fileItems;
        SetupEditorContextMenu();

        // 输入停顿后再重新着色，避免每敲一个字符都全量扫描。
        _highlightTimer = DispatcherQueue.CreateTimer();
        _highlightTimer.Interval =
            TimeSpan.FromMilliseconds(AppConstants.ConfigHighlightDebounceMilliseconds);
        _highlightTimer.IsRepeating = false;
        _highlightTimer.Tick += OnHighlightTimerTick;

        // 撤销快照也使用防抖：连续输入只在停顿后记录一步，和常见编辑器的行为一致。
        _undoSnapshotTimer = DispatcherQueue.CreateTimer();
        _undoSnapshotTimer.Interval =
            TimeSpan.FromMilliseconds(AppConstants.ConfigUndoSnapshotDelayMilliseconds);
        _undoSnapshotTimer.IsRepeating = false;
        _undoSnapshotTimer.Tick += OnUndoSnapshotTimerTick;

        RootGrid.Loaded += OnRootGridLoaded;
        AppWindow.Closing += OnAppWindowClosing;
        Closed += OnClosed;
        OpenWindows.Add(this);
    }

    /// <summary>打开配置窗口；同一安装目录已经打开时直接激活原窗口。</summary>
    public static void Show(InstalledService service, IConfigService configService)
    {
        var existing = OpenWindows.FirstOrDefault(window =>
            AppPaths.PathsEqual(window._service.InstallPath, service.InstallPath));
        if (existing is not null)
        {
            existing.Activate();
            return;
        }

        var window = new ConfigEditorWindow(service, configService);
        window.Activate();
    }

    /// <summary>
    /// 按组件调整界面文案与可用操作。
    /// MySQL 只有一份主配置（my.ini），没有 include 机制，
    /// 因此隐藏新建 / 删除多文件的操作，并把“保存并重载”改成“保存并重启”。
    /// </summary>
    private void ConfigureServiceSpecificUi()
    {
        SaveReloadButton.Content = _configService.SaveAndReloadButtonText;
        ToolTipService.SetToolTip(
            SaveReloadButton,
            _configService.SupportsMultipleConfigFiles
                ? "保存、校验并让运行中的服务重新加载配置"
                : "保存、校验并重启服务，让新配置生效");

        ToolTipService.SetToolTip(
            FormatButton,
            $"按 {_definition.DisplayName} 配置结构重新缩进");

        if (_configService.SupportsMultipleConfigFiles)
        {
            return;
        }

        NewFileButton.Visibility = Visibility.Collapsed;
        DeleteFileButton.Visibility = Visibility.Collapsed;
        UnloadedHintText.Visibility = Visibility.Collapsed;
        CurrentFileHintText.Text = $"主配置 · 修改后建议点击“{_configService.SaveAndReloadButtonText}”";
    }

    /// <summary>
    /// 主窗口退出时关闭所有配置窗口。此时用户已经明确要退出应用，
    /// 因此不再逐个弹出“未保存”确认，避免主窗口消失后留下无法操作的后台窗口。
    /// </summary>
    public static void CloseAll()
    {
        foreach (var window in OpenWindows.ToArray())
        {
            window._isCloseConfirmed = true;
            window.Close();
        }
    }

    private async void OnRootGridLoaded(object sender, RoutedEventArgs e)
    {
        RootGrid.Loaded -= OnRootGridLoaded;
        await RefreshFilesAsync(preferredPath: null);
    }

    private void ConfigureWindow()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarDragRegion);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

        var workArea = DisplayArea
            .GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary)
            .WorkArea;

        var width = Math.Min(AppConstants.ConfigEditorWindowWidth, workArea.Width);
        var height = Math.Min(AppConstants.ConfigEditorWindowHeight, workArea.Height);
        var x = workArea.X + Math.Max(0, (workArea.Width - width) / 2);
        var y = workArea.Y + Math.Max(0, (workArea.Height - height) / 2);
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMaximizable = true;
            presenter.PreferredMinimumWidth = AppConstants.ConfigEditorMinimumWidth;
            presenter.PreferredMinimumHeight = AppConstants.ConfigEditorMinimumHeight;
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        _themeService.Apply(_host.Repository.Settings);

        // 深色 / 浅色切换后需要按新主题重新取色；主题生效可能发生在本次布局之后，
        // 因此交给防抖定时器稍后再着色。
        _lastHighlightedText = null;
        _editorScrollViewer = null;
        _isHighlightPending = true;
        _highlightTimer.Stop();
        _highlightTimer.Start();
    }

    private async void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_isCloseConfirmed)
        {
            return;
        }

        if (_isSaving)
        {
            args.Cancel = true;
            ShowStatus("正在保存配置，请稍候再关闭窗口。", InfoBarSeverity.Informational);
            return;
        }

        // 先把当前编辑器里的内容写回对应文件的草稿，再检查所有文件是否还有未保存修改。
        CaptureCurrentFileState();
        if (!HasDirtyDrafts())
        {
            return;
        }

        // 有未保存内容时一律先拦截关闭；确认对话框已经打开时继续保持拦截，避免重复触发。
        args.Cancel = true;
        if (_isUnsavedDialogOpen)
        {
            return;
        }

        var choice = await PromptUnsavedChangesAsync();
        if (choice == UnsavedChoice.Cancel)
        {
            return;
        }

        if (choice == UnsavedChoice.Save && !await SaveAllDirtyFilesAsync())
        {
            return;
        }

        _isCloseConfirmed = true;
        Close();
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        _highlightTimer.Stop();
        _highlightTimer.Tick -= OnHighlightTimerTick;
        _undoSnapshotTimer.Stop();
        _undoSnapshotTimer.Tick -= OnUndoSnapshotTimerTick;
        _host.Repository.SettingsChanged -= OnSettingsChanged;
        AppWindow.Closing -= OnAppWindowClosing;
        OpenWindows.Remove(this);
    }

    /// <summary>
    /// 重新扫描配置文件列表。preferredPath 用于尽量保持当前选中的文件；
    /// reloadFile 为 false 时只更新列表和“未加载”标记，不重新读取编辑器内容
    /// （保存后刷新列表时使用，避免覆盖用户在保存等待期间继续输入的文字）。
    /// 返回 false 表示这个路径没有被发现（例如刚创建但还没被 include 的文件）。
    /// </summary>
    private async Task<bool> RefreshFilesAsync(string? preferredPath, bool reloadFile = true)
    {
        if (_isRefreshingFiles)
        {
            return false;
        }

        _isRefreshingFiles = true;
        RefreshFilesButton.IsEnabled = false;

        try
        {
            ConfigDiscoveryResult discovery;
            try
            {
                discovery = await _fileDiscovery.DiscoverAsync(_service, _definition);
            }
            catch (Exception ex)
            {
                AppLog.Error($"扫描配置文件失败：{_service.InstallPath}", ex);
                ShowStatus($"扫描配置文件失败：{ex.Message}", InfoBarSeverity.Error);
                return false;
            }

            _suggestedDirectories = discovery.SuggestedDirectories;

            // 重建列表前先保存当前文件的草稿和光标，否则会丢失尚未写回磁盘的修改。
            CaptureCurrentFileState();

            var previousPath = preferredPath ?? _currentItem?.FilePath;

            // 就地合并扫描结果：复用已有的列表项，避免整列重建造成闪烁，
            // 也不会因为控件重新生成容器而出现圆点闪一下的情况。
            ReconcileFileItems(discovery.Files);
            foreach (var item in _fileItems)
            {
                item.IsDirty = IsDraftDirty(item.FilePath);
            }

            FileCountText.Text = $"{_fileItems.Count} 个";

            if (_fileItems.Count == 0)
            {
                ShowNoConfigFile();
                return false;
            }

            var target = _fileItems.FirstOrDefault(item =>
                             AppPaths.PathsEqual(item.FilePath, previousPath))
                         ?? _fileItems[0];

            // 重建列表会触发 SelectionChanged；这里统一由下方逻辑处理，避免重复读取。
            FileList.SelectedItem = target;

            if (!reloadFile)
            {
                // 只刷新列表状态，不重新读取编辑器内容，避免覆盖当前正在编辑的文本。
                _currentItem = target;
                UpdateCurrentFileTexts(target);
                SetFileActionsEnabled(!_isSaving);
                UpdateDirtyState();

                return preferredPath is null ||
                       AppPaths.PathsEqual(target.FilePath, preferredPath);
            }

            var loaded = await LoadFileAsync(target);

            return loaded &&
                   (preferredPath is null || AppPaths.PathsEqual(target.FilePath, preferredPath));
        }
        finally
        {
            _isRefreshingFiles = false;
            RefreshFilesButton.IsEnabled = !_isSaving;
        }
    }

    /// <summary>
    /// 把最新扫描结果合并到现有集合：同一个路径复用原来的 ConfigFileItem，
    /// 只更新可变状态；新增的插入、消失的移除、顺序变化的移动。
    /// </summary>
    private void ReconcileFileItems(IReadOnlyList<ConfigFileEntry> entries)
    {
        var existing = new Dictionary<string, ConfigFileItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in _fileItems)
        {
            existing[item.FilePath] = item;
        }

        var targetItems = new List<ConfigFileItem>(entries.Count);
        foreach (var entry in entries)
        {
            if (existing.Remove(entry.FilePath, out var item))
            {
                item.UpdateFrom(entry);
            }
            else
            {
                item = new ConfigFileItem(entry);
            }

            targetItems.Add(item);
        }

        // 先移除扫描结果里已经不存在的项。
        for (var index = _fileItems.Count - 1; index >= 0; index--)
        {
            if (!targetItems.Contains(_fileItems[index]))
            {
                _fileItems.RemoveAt(index);
            }
        }

        // 再按扫描顺序插入 / 移动到正确位置。
        for (var index = 0; index < targetItems.Count; index++)
        {
            var item = targetItems[index];
            var currentIndex = _fileItems.IndexOf(item);
            if (currentIndex < 0)
            {
                _fileItems.Insert(index, item);
            }
            else if (currentIndex != index)
            {
                _fileItems.Move(currentIndex, index);
            }
        }
    }

    private void ShowNoConfigFile()
    {
        _currentItem = null;
        _currentState = null;
        _isEditorLoaded = false;
        _isHighlightPending = false;
        _isSelectionActive = false;
        ConfigEditor.IsEnabled = false;
        SetEditorText(string.Empty);
        CurrentFileText.Text = "未找到配置文件";
        CurrentFileHintText.Text = "请检查安装目录中的主配置文件是否存在。";
        FilePathText.Text = string.Empty;
        CloseSearchBar(focusEditor: false);
        SetFileActionsEnabled(false);
        UpdateDirtyState();
        ShowStatus("没有找到可编辑的配置文件，请确认安装是否完整。", InfoBarSeverity.Error);
    }

    /// <summary>
    /// 打开一个文件。若该文件已有草稿（之前改过但没保存），直接恢复草稿而不是重新读盘，
    /// 因此切换文件不会丢失修改，也不会弹出保存提示。
    /// </summary>
    private async Task<bool> LoadFileAsync(ConfigFileItem item)
    {
        try
        {
            // 切换前先把当前文件的最新内容、光标和撤销历史存档。
            CaptureCurrentFileState();

            var state = _drafts.GetValueOrDefault(item.FilePath);
            var isNewDraft = state is null;

            string text;
            if (isNewDraft)
            {
                text = await File.ReadAllTextAsync(item.FilePath);
                state = new FileEditState();
                _drafts[item.FilePath] = state;
            }
            else
            {
                text = state!.Text;
            }

            _currentItem = item;
            _currentState = state;
            _isEditorLoaded = false;
            _isHighlightPending = false;
            _isSelectionActive = false;
            SearchResultText.Text = string.Empty;

            // 关闭 RichEditBox 自带的撤销栈：语法着色会写入大量格式修改，
            // 自带撤销容易表现为“按 Ctrl+Z 没反应”。Ctrl+Z 改由下方自定义快照实现。
            ConfigEditor.Document.UndoLimit = 0;
            SetEditorText(text);
            _isEditorLoaded = true;

            if (isNewDraft)
            {
                // 用控件读回的实际文本建立基准：RichEditBox 会补段落标记、统一换行，
                // 只有以它为基准才不会出现“刚打开就提示未保存”的误报。
                state!.ResetBaseline(GetEditorText());
            }
            else
            {
                // 草稿文本可能经过控件归一化，这里同步一下，避免下一轮比较出现假变化。
                state!.Synchronize(GetEditorText());
                state.IsUndoGroupOpen = false;

                var maxPosition = state.Text.Length;
                var start = Math.Clamp(state.SelectionStart, 0, maxPosition);
                var end = Math.Clamp(state.SelectionEnd, 0, maxPosition);
                state.SelectionStart = start;
                state.SelectionEnd = end;
                ConfigEditor.Document.Selection.SetRange(start, end);
            }

            ConfigEditor.IsEnabled = !_isSaving;
            UpdateCurrentFileTexts(item);
            SetFileActionsEnabled(!_isSaving);
            UpdateDirtyState();
            ConfigEditor.Focus(FocusState.Programmatic);

            // 先让文件内容完成首次绘制，再在低优先级回调里着色。
            // 之前在这里同步 UpdateLayout + 全文着色，会阻塞打开速度；
            // 语法颜色晚一帧出现，但打开文件不再等待全文正则匹配和格式写入。
            QueueHighlightAfterLoad();
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error($"读取配置文件失败：{item.FilePath}", ex);
            ShowStatus($"读取配置文件失败：{ex.Message}", InfoBarSeverity.Error);
            return false;
        }
    }

    /// <summary>刷新右侧标题、路径提示和底部文件路径（不读取文件内容）。</summary>
    private void UpdateCurrentFileTexts(ConfigFileItem item)
    {
        ConfigEditor.IsEnabled = !_isSaving;
        CurrentFileText.Text = item.FileName;
        CurrentFileHintText.Text = item.IsMain
            ? $"主配置 · 修改后建议点击“{_configService.SaveAndReloadButtonText}”"
            : item.IsLoaded
                ? item.DisplayPath
                : $"{item.DisplayPath} · 当前未被 {_definition.DisplayName} 加载";
        FilePathText.Text = item.FilePath;
    }

    private void ConfigEditor_TextChanged(object sender, RoutedEventArgs e)
    {
        // SetText、撤销恢复和着色过程本身也会触发 TextChanged，这些情况不需要重新排队。
        if (_isApplyingHighlight || _isRestoringUndo || !_isEditorLoaded)
        {
            return;
        }

        // 一次按键可能触发多次 TextChanged；合并到一次低优先级同步，
        // 避免每个字符都读取全文、比较全文。
        ScheduleEditorSync();
    }

    /// <summary>
    /// 把“读取编辑器文本 + 同步草稿”推迟到当前输入处理完成之后，
    /// 同一批事件只执行一次。
    /// </summary>
    private void ScheduleEditorSync()
    {
        if (_isEditorSyncScheduled)
        {
            return;
        }

        _isEditorSyncScheduled = true;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _isEditorSyncScheduled = false;
            SynchronizeEditorText(closeGroup: false);
        });
    }

    /// <summary>
    /// 把编辑器里的实际文本同步回当前文件的草稿。
    /// 文本第一次发生变化时记录一份“编辑前”快照，后续输入归入同一个撤销分组；
    /// closeGroup 为 true 时结束当前分组（停顿、换行、点击、粘贴等边界）。
    /// </summary>
    private void SynchronizeEditorText(bool closeGroup)
    {
        if (!_isEditorLoaded || _currentState is null)
        {
            return;
        }

        var state = _currentState;
        var text = GetEditorText();

        if (!string.Equals(text, state.Text, StringComparison.Ordinal))
        {
            if (!state.IsUndoGroupOpen)
            {
                // 撤销栈保存“编辑前”的文本和光标；这样连续输入只需回退一次，
                // 不会出现“撤销把整段修改都撤掉”的情况。
                PushSnapshot(state.UndoStates, new EditorSnapshot(
                    state.Text,
                    Math.Clamp(state.SelectionStart, 0, state.Text.Length),
                    Math.Clamp(state.SelectionEnd, 0, state.Text.Length)));
                state.RedoStates.Clear();
                state.IsUndoGroupOpen = true;
            }

            state.Synchronize(text);
            UpdateDirtyState();

            // 内容真的变了才需要重新着色和重启“输入停顿”计时。
            _isHighlightPending = true;
            _highlightTimer.Stop();
            _highlightTimer.Start();

            _undoSnapshotTimer.Stop();
            _undoSnapshotTimer.Start();
        }

        if (closeGroup)
        {
            CloseUndoGroup(state);
            _undoSnapshotTimer.Stop();
        }
    }

    /// <summary>结束当前撤销分组；如果这一组没有产生实际文本变化，移除多余快照。</summary>
    private static void CloseUndoGroup(FileEditState state)
    {
        if (!state.IsUndoGroupOpen)
        {
            return;
        }

        state.IsUndoGroupOpen = false;

        if (state.UndoStates.Count > 0 &&
            string.Equals(state.UndoStates[^1].Text, state.Text, StringComparison.Ordinal))
        {
            state.UndoStates.RemoveAt(state.UndoStates.Count - 1);
        }
    }

    private void OnUndoSnapshotTimerTick(DispatcherQueueTimer sender, object args) =>
        SynchronizeEditorText(closeGroup: true);

    /// <summary>
    /// 压入历史栈。相同文本只保留一份，并限制总步数，超长文件反复编辑时不会无限增长。
    /// </summary>
    private static void PushSnapshot(List<EditorSnapshot> stack, EditorSnapshot snapshot)
    {
        if (stack.Count > 0 &&
            string.Equals(stack[^1].Text, snapshot.Text, StringComparison.Ordinal))
        {
            return;
        }

        stack.Add(snapshot);

        while (stack.Count > AppConstants.ConfigUndoMaxStates)
        {
            stack.RemoveAt(0);
        }
    }

    /// <summary>
    /// 撤销上一个编辑分组。快照保存的是“编辑前”的内容，
    /// 所以一串连续输入会一次撤销整组，而不是每敲一个字撤销一次。
    /// </summary>
    private void UndoLastEdit()
    {
        if (!_isEditorLoaded || _currentState is null)
        {
            return;
        }

        _undoSnapshotTimer.Stop();

        // 先把尚未同步的输入并入草稿并结束当前分组，保证撤销的是完整的一组。
        SynchronizeEditorText(closeGroup: true);

        var state = _currentState;
        if (state.UndoStates.Count == 0)
        {
            return;
        }

        var current = CaptureEditorSnapshot();
        var target = state.UndoStates[^1];
        state.UndoStates.RemoveAt(state.UndoStates.Count - 1);

        // 当前状态压入重做栈，Ctrl+Shift+Z 可以原样回来。
        PushSnapshot(state.RedoStates, current);
        ApplyEditorSnapshot(state, target);
    }

    /// <summary>恢复到最近一次被撤销的内容。</summary>
    private void RedoLastEdit()
    {
        if (!_isEditorLoaded || _currentState is null)
        {
            return;
        }

        _undoSnapshotTimer.Stop();

        // 同步时如果产生了新修改会清空重做栈，因此要在同步之后再检查。
        SynchronizeEditorText(closeGroup: true);

        var state = _currentState;
        if (state.RedoStates.Count == 0)
        {
            return;
        }

        var current = CaptureEditorSnapshot();
        var target = state.RedoStates[^1];
        state.RedoStates.RemoveAt(state.RedoStates.Count - 1);

        PushSnapshot(state.UndoStates, current);
        ApplyEditorSnapshot(state, target);
    }

    private EditorSnapshot CaptureEditorSnapshot()
    {
        var selection = ConfigEditor.Document.Selection;
        return new EditorSnapshot(
            GetEditorText(),
            selection.StartPosition,
            selection.EndPosition);
    }

    /// <summary>把当前编辑器的文本、光标位置写回该文件的草稿。</summary>
    private void CaptureCurrentFileState()
    {
        if (_currentItem is null || _currentState is null || !_isEditorLoaded)
        {
            return;
        }

        SynchronizeEditorText(closeGroup: true);

        var selection = ConfigEditor.Document.Selection;
        _currentState.SelectionStart = selection.StartPosition;
        _currentState.SelectionEnd = selection.EndPosition;
        UpdateDirtyState();
    }

    private bool IsDraftDirty(string filePath) =>
        _drafts.TryGetValue(filePath, out var state) && state.IsDirty;

    private IEnumerable<KeyValuePair<string, FileEditState>> GetDirtyDrafts() =>
        _drafts.Where(pair => pair.Value.IsDirty && File.Exists(pair.Key));

    private bool HasDirtyDrafts() => GetDirtyDrafts().Any();

    /// <summary>把整个编辑器内容替换为指定快照，并恢复光标 / 选择范围。</summary>
    private void ApplyEditorSnapshot(FileEditState state, EditorSnapshot snapshot)
    {
        _isRestoringUndo = true;
        _isEditorLoaded = false;
        try
        {
            SetEditorText(snapshot.Text);

            var maxPosition = snapshot.Text.Length;
            var start = Math.Clamp(snapshot.SelectionStart, 0, maxPosition);
            var end = Math.Clamp(snapshot.SelectionEnd, 0, maxPosition);
            ConfigEditor.Document.Selection.SetRange(start, end);

            state.SelectionStart = start;
            state.SelectionEnd = end;
        }
        finally
        {
            _isEditorLoaded = true;
            _isRestoringUndo = false;
        }

        // 撤销 / 恢复后同步草稿：内容回到已保存版本时，未保存圆点会自动消失。
        state.Synchronize(snapshot.Text);
        state.IsUndoGroupOpen = false;
        UpdateDirtyState();
        ConfigEditor.Focus(FocusState.Programmatic);

        // 文本被整体替换，重新着色。
        QueueHighlightAfterLayout();
    }

    private void OnHighlightTimerTick(DispatcherQueueTimer sender, object args)
    {
        // 没有新的文本变化就不做任何事：仅移动光标 / 选择不会触发全文着色。
        if (!_isHighlightPending)
        {
            return;
        }

        // 用户正在选择内容时不着色，避免格式重排打断选择 / 复制；
        // 选择结束后 SelectionChanged 会重新启动定时器。
        if (_isSelectionActive)
        {
            return;
        }

        _ = ApplyHighlightAsync();
    }

    /// <summary>
    /// 打开文件后不阻塞首帧：只登记待着色标记，交给下一轮低优先级回调。
    /// 正则匹配和字符格式写入都在那之后进行，文件内容可以先显示出来。
    /// </summary>
    private void QueueHighlightAfterLoad()
    {
        _isHighlightPending = true;

        // 只查找并应用滚动条样式（不强制布局），尽量在首帧前完成，避免滚动条样式闪烁；
        // 模板尚未创建时查找会返回 null，低优先级回调里还会再试一次。
        ApplyFullLengthScrollViewerStyle();
        QueueHighlightAfterLayout();
    }

    /// <summary>
    /// 等当前这一轮界面工作结束后再着色。
    /// 这里不再调用 UpdateLayout 强制同步布局：那会阻塞打开文件；
    /// 低优先级回调本身就在布局和首帧之后执行，足够让 RichEditBox 接受字符格式。
    /// </summary>
    private void QueueHighlightAfterLayout()
    {
        _isHighlightPending = true;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (_isClosed || !_isEditorLoaded || _currentItem is null)
            {
                return;
            }

            ApplyFullLengthScrollViewerStyle();

            if (!_isSelectionActive && _isHighlightPending)
            {
                _ = ApplyHighlightAsync();
            }
        });
    }

    /// <summary>
    /// 把文本框内部 ScrollViewer 换成“滚动条跨满末端”的模板。
    /// 控件模板里的 ScrollViewer 不一定会命中窗口级隐式样式，因此这里按名称显式应用。
    /// </summary>
    private void ApplyFullLengthScrollViewerStyle()
    {
        var scrollViewer = VisualTreeUtilities.FindDescendant<ScrollViewer>(ConfigEditor);
        if (scrollViewer is null)
        {
            return;
        }

        if (Application.Current.Resources.TryGetValue(
                AppConstants.FullLengthScrollViewerStyleKey,
                out var resource) &&
            resource is Style style)
        {
            scrollViewer.Style = style;
        }

        _editorScrollViewer = scrollViewer;
    }

    /// <summary>
    /// 编辑器快捷键统一在 PreviewKeyDown 处理。
    /// RichEditBox 内部会先消费 Ctrl+Z 等按键，普通 KeyDown 事件根本收不到。
    /// Ctrl+S 保存、Ctrl+Z 撤销、Ctrl+Shift+Z 恢复、Ctrl+D 复制当前行。
    /// </summary>
    private async void ConfigEditor_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!_isEditorLoaded)
        {
            return;
        }

        var controlState = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control);
        if ((controlState & CoreVirtualKeyStates.Down) == 0)
        {
            return;
        }

        var shiftState = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift);
        var isShiftDown = (shiftState & CoreVirtualKeyStates.Down) != 0;

        // 部分输入法 / 远程桌面环境会先上报 Ctrl，此时 InputKeyboardSource 读不到 Shift，
        // 再用 Win32 的 GetKeyState 兜底，确保 Ctrl+Shift+Z 能稳定识别为重做。
        if (!isShiftDown)
        {
            isShiftDown =
                (NativeMethods.GetKeyState((int)VirtualKey.Shift) & NativeMethods.KeyPressedMask) != 0;
        }

        switch (e.Key)
        {
            case VirtualKey.S:
                e.Handled = true;
                await SaveCurrentFileAsync(reload: false);
                break;

            case VirtualKey.Z when isShiftDown:
                e.Handled = true;
                RedoLastEdit();
                break;

            case VirtualKey.Z:
                e.Handled = true;
                UndoLastEdit();
                break;

            // Ctrl+Y 与 Ctrl+Shift+Z 等效，照顾习惯 Windows 编辑器重做键位的用户。
            case VirtualKey.Y:
                e.Handled = true;
                RedoLastEdit();
                break;

            case VirtualKey.D:
                e.Handled = true;
                DuplicateSelectedLines();
                break;

            // Ctrl+F 打开当前文件的搜索栏；再次按下时聚焦并全选已有搜索词。
            case VirtualKey.F:
                e.Handled = true;
                OpenSearchBar();
                break;

            case VirtualKey.C:
                e.Handled = CopySelectionToClipboard(cut: false);
                break;

            case VirtualKey.X:
                e.Handled = CopySelectionToClipboard(cut: true);
                break;

            // 换行和制表符是自然的编辑分组边界：让按键正常插入，
            // 但插入前先把已有输入收尾，这样撤销时不会跨越多行。
            case VirtualKey.Enter:
            case VirtualKey.Tab:
                SynchronizeEditorText(closeGroup: true);
                break;
        }
    }

    // ------------------------------------------------------------ 搜索

    private void SearchButton_Click(object sender, RoutedEventArgs e) => OpenSearchBar();

    /// <summary>展开搜索栏并聚焦搜索框；如果已经展开，则只全选搜索词。</summary>
    private void OpenSearchBar()
    {
        if (!_isEditorLoaded)
        {
            return;
        }

        SearchBar.Visibility = Visibility.Visible;
        SearchTextBox.Focus(FocusState.Programmatic);
        SearchTextBox.SelectAll();
    }

    private void CloseSearch_Click(object sender, RoutedEventArgs e) => CloseSearchBar();

    /// <summary>关闭搜索栏并清空结果计数；可选地把焦点还给编辑器。</summary>
    private void CloseSearchBar(bool focusEditor = true)
    {
        SearchBar.Visibility = Visibility.Collapsed;
        SearchResultText.Text = string.Empty;

        if (focusEditor && _isEditorLoaded)
        {
            ConfigEditor.Focus(FocusState.Programmatic);
        }
    }

    private void SearchPrevious_Click(object sender, RoutedEventArgs e) =>
        SearchFromEditor(forward: false, useSelectionEnd: false);

    private void SearchNext_Click(object sender, RoutedEventArgs e) =>
        SearchFromEditor(forward: true, useSelectionEnd: true);

    /// <summary>
    /// 搜索框里的内容变化时，从当前选区起点向后查找，
    /// 这样连续输入时结果会停留在同一处附近，而不是每次都跳到文件开头。
    /// </summary>
    private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isEditorLoaded || SearchBar.Visibility != Visibility.Visible)
        {
            return;
        }

        SearchFromEditor(forward: true, useSelectionEnd: false);
    }

    /// <summary>Enter 下一个、Shift+Enter 上一个、Esc 关闭搜索并回到编辑器。</summary>
    private void SearchTextBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!_isEditorLoaded)
        {
            return;
        }

        switch (e.Key)
        {
            case VirtualKey.Enter:
                e.Handled = true;
                var shiftState = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift);
                var isShiftDown = (shiftState & CoreVirtualKeyStates.Down) != 0;
                SearchFromEditor(forward: !isShiftDown, useSelectionEnd: !isShiftDown);
                break;

            case VirtualKey.Escape:
                e.Handled = true;
                CloseSearchBar();
                break;
        }
    }

    /// <summary>
    /// 在当前文件中查找搜索词并选中命中位置。
    /// forward 控制方向；useSelectionEnd 为 true 时从选区末尾继续（用于“下一个”），
    /// 否则从选区开头查找（用于输入变化和“上一个”）。
    /// </summary>
    private void SearchFromEditor(bool forward, bool useSelectionEnd)
    {
        if (!_isEditorLoaded)
        {
            return;
        }

        var query = NormalizeNewLines(SearchTextBox.Text);
        if (query.Length == 0)
        {
            SearchResultText.Text = string.Empty;
            return;
        }

        var text = GetEditorText();
        var matches = FindAllMatches(text, query);
        if (matches.Count == 0)
        {
            SearchResultText.Text = "无结果";
            return;
        }

        var selection = ConfigEditor.Document.Selection;
        var anchor = forward
            ? (useSelectionEnd ? selection.EndPosition : selection.StartPosition)
            : selection.StartPosition;

        int matchIndex;
        if (forward)
        {
            matchIndex = matches.FindIndex(position => position >= anchor);
            if (matchIndex < 0)
            {
                // 已经搜索到文件末尾，回到第一个结果。
                matchIndex = 0;
            }
        }
        else
        {
            matchIndex = matches.FindLastIndex(position => position < anchor);
            if (matchIndex < 0)
            {
                // 已经搜索到文件开头，回到最后一个结果。
                matchIndex = matches.Count - 1;
            }
        }

        var start = matches[matchIndex];
        selection.SetRange(start, start + query.Length);

        try
        {
            // 把命中位置滚动到可视区域；搜索框保持焦点，方便继续输入或按 Enter。
            selection.ScrollIntoView(PointOptions.None);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"滚动到搜索命中位置失败：{ex.Message}");
        }

        SearchResultText.Text = $"{matchIndex + 1}/{matches.Count}";
    }

    /// <summary>忽略大小写查找所有不重叠的命中位置。</summary>
    private static List<int> FindAllMatches(string text, string query)
    {
        var matches = new List<int>();
        var startIndex = 0;

        while (startIndex <= text.Length - query.Length)
        {
            var found = text.IndexOf(query, startIndex, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
            {
                break;
            }

            matches.Add(found);
            // 至少前进一个字符，避免空搜索词导致死循环；空搜索词已在调用方排除。
            startIndex = found + Math.Max(1, query.Length);
        }

        return matches;
    }

    /// <summary>
    /// 鼠标点击会移动光标，也是一个自然的编辑分组边界；
    /// 点击前先同步并结束当前分组。
    /// </summary>
    private void ConfigEditor_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_isEditorLoaded)
        {
            SynchronizeEditorText(closeGroup: true);
        }
    }

    /// <summary>
    /// 用纯文本右键菜单替换组件自带的富文本浮层（粗体 / 斜体 / 下划线等）。
    /// SelectionFlyout 已设为 null，避免选中文本时再弹出格式工具。
    /// </summary>
    private void SetupEditorContextMenu()
    {
        ConfigEditor.SelectionFlyout = null;

        var undoItem = new MenuFlyoutItem
        {
            Text = "撤销",
            Icon = new SymbolIcon(Symbol.Undo),
            KeyboardAcceleratorTextOverride = "Ctrl+Z"
        };
        undoItem.Click += (_, _) => UndoLastEdit();

        var redoItem = new MenuFlyoutItem
        {
            Text = "重做",
            Icon = new SymbolIcon(Symbol.Redo),
            KeyboardAcceleratorTextOverride = "Ctrl+Shift+Z"
        };
        redoItem.Click += (_, _) => RedoLastEdit();

        var cutItem = new MenuFlyoutItem
        {
            Text = "剪切",
            Icon = new SymbolIcon(Symbol.Cut),
            KeyboardAcceleratorTextOverride = "Ctrl+X"
        };
        cutItem.Click += (_, _) => CopySelectionToClipboard(cut: true);

        var copyItem = new MenuFlyoutItem
        {
            Text = "复制",
            Icon = new SymbolIcon(Symbol.Copy),
            KeyboardAcceleratorTextOverride = "Ctrl+C"
        };
        copyItem.Click += (_, _) => CopySelectionToClipboard(cut: false);

        var pasteItem = new MenuFlyoutItem
        {
            Text = "粘贴",
            Icon = new SymbolIcon(Symbol.Paste),
            KeyboardAcceleratorTextOverride = "Ctrl+V"
        };
        pasteItem.Click += async (_, _) => await PasteFromClipboardAsync();

        var menu = new MenuFlyout();
        menu.Items.Add(undoItem);
        menu.Items.Add(redoItem);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(cutItem);
        menu.Items.Add(copyItem);
        menu.Items.Add(pasteItem);

        // 右键打开时按当前状态更新可用项，避免出现看似可点但实际无效的菜单项。
        menu.Opening += (_, _) =>
        {
            var selection = ConfigEditor.Document.Selection;
            var hasSelection = selection.StartPosition != selection.EndPosition;

            undoItem.IsEnabled = _isEditorLoaded && _currentState is { UndoStates.Count: > 0 };
            redoItem.IsEnabled = _isEditorLoaded && _currentState is { RedoStates.Count: > 0 };
            cutItem.IsEnabled = _isEditorLoaded && hasSelection;
            copyItem.IsEnabled = _isEditorLoaded && hasSelection;
            pasteItem.IsEnabled = _isEditorLoaded && !_isSaving;
        };

        ConfigEditor.ContextFlyout = menu;
    }

    /// <summary>
    /// 复制（或剪切）选中内容。主动走纯文本剪贴板，避免 RichEditBox 生成富文本格式；
    /// 换行统一改成 CRLF，粘贴到记事本、浏览器等其他程序时不会挤成一行。
    /// </summary>
    private bool CopySelectionToClipboard(bool cut)
    {
        var selection = ConfigEditor.Document.Selection;
        if (selection.StartPosition == selection.EndPosition)
        {
            return false;
        }

        var text = selection.Text;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        try
        {
            var package = new DataPackage();
            package.SetText(ToClipboardText(text));
            Clipboard.SetContent(package);

            // 让系统立即接管剪贴板内容，避免源应用后续操作导致内容失效。
            Clipboard.Flush();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"复制配置文本失败：{ex.Message}");
            ShowStatus("复制失败，请重试。", InfoBarSeverity.Warning);

            // 已经处理过按键，不再让系统默认复制流程继续，避免重复写入剪贴板。
            return true;
        }

        if (cut)
        {
            // 剪切是独立的编辑步骤：先结束当前输入分组，删除后再统一同步。
            SynchronizeEditorText(closeGroup: true);
            selection.SetText(TextSetOptions.None, string.Empty);
            selection.Collapse(false);
            ScheduleEditorSync();
            ConfigEditor.Focus(FocusState.Programmatic);
        }

        return true;
    }

    /// <summary>
    /// 复制当前行；如果有选中内容，则复制选中范围覆盖的整行。
    /// 复制出来的内容插入到选中块的下一行，并把光标 / 选择移动到副本上。
    /// </summary>
    private void DuplicateSelectedLines()
    {
        // 复制行是独立的一步撤销：先收尾已有输入，再基于最新文本计算行边界。
        SynchronizeEditorText(closeGroup: true);

        ConfigEditor.Document.GetText(TextGetOptions.None, out var rawText);
        if (rawText.Length == 0)
        {
            return;
        }

        var selection = ConfigEditor.Document.Selection;
        var start = Math.Clamp(selection.StartPosition, 0, rawText.Length);
        var end = Math.Clamp(selection.EndPosition, 0, rawText.Length);
        if (start > end)
        {
            (start, end) = (end, start);
        }

        // RichEditBox 内部用 \r 表示换行，这里直接在原始文本上计算行边界。
        // 光标有可能停在文档最末端（最后一个段落标记之后），先夹回有效字符范围再向前找行首。
        var caretPosition = Math.Min(start, rawText.Length - 1);
        var lineStart = caretPosition == 0
            ? 0
            : rawText.LastIndexOf('\r', caretPosition - 1) + 1;

        // 有选中内容时，以选中范围最后一个字符所在的行作为块的结尾；
        // 没有选中内容（只有光标）时，直接找光标所在行的行尾。
        var lastSelectedChar = end > start ? end - 1 : end;
        var lineEnd = rawText.IndexOf('\r', Math.Min(lastSelectedChar, rawText.Length - 1));
        if (lineEnd < 0)
        {
            lineEnd = rawText.Length;
        }

        var lineText = rawText[lineStart..lineEnd];

        // 在原行换行符的位置插入“换行 + 原行内容”，等价于在原行下方复制一份。
        selection.SetRange(lineEnd, lineEnd);
        selection.SetText(TextSetOptions.None, "\r" + lineText);

        // 让光标 / 选择落在副本中相同的相对位置。
        var duplicateStart = lineEnd + 1;
        var newStart = duplicateStart + Math.Clamp(start - lineStart, 0, lineText.Length);
        var newEnd = duplicateStart + Math.Clamp(end - lineStart, 0, lineText.Length);
        selection.SetRange(newStart, newEnd);

        // 程序化插入文本后主动安排一次同步，保证未保存状态和撤销记录及时更新。
        ScheduleEditorSync();
        ConfigEditor.Focus(FocusState.Programmatic);
    }

    /// <summary>
    /// 选中内容期间推迟语法着色：着色会重排格式并恢复滚动位置，
    /// 在拖动选择或准备复制时执行会打断选择、让操作感觉不顺。
    /// 这里只记录光标位置并切换“正在选择”标记，不读取全文：
    /// 选择变化非常频繁，全文 GetText 正是拖选卡顿的主要来源。
    /// </summary>
    private void ConfigEditor_SelectionChanged(object sender, RoutedEventArgs e)
    {
        if (!_isEditorLoaded)
        {
            return;
        }

        var selection = ConfigEditor.Document.Selection;
        if (_currentState is not null)
        {
            _currentState.SelectionStart = selection.StartPosition;
            _currentState.SelectionEnd = selection.EndPosition;
        }

        var hasSelection = selection.StartPosition != selection.EndPosition;
        if (hasSelection == _isSelectionActive)
        {
            return;
        }

        _isSelectionActive = hasSelection;

        // 选择结束后，只有在内容确实变化过（有待处理的着色）时才重新排队。
        if (!hasSelection && _isHighlightPending)
        {
            _highlightTimer.Stop();
            _highlightTimer.Start();
        }
    }

    /// <summary>
    /// 只接受纯文本粘贴。RichEditBox 默认会解析剪贴板中的富文本、图片等格式，
    /// 粘贴大段或特殊内容时曾导致原生编辑组件崩溃；主动降级为纯文本可以绕开这条路径。
    /// </summary>
    private void ConfigEditor_Paste(object sender, TextControlPasteEventArgs e)
    {
        if (!_isEditorLoaded || _isSaving)
        {
            return;
        }

        // 不再交给控件执行默认粘贴：即使读取剪贴板失败，也避免重复插入或走富文本路径。
        e.Handled = true;
        _ = PasteFromClipboardAsync();
    }

    /// <summary>键盘粘贴和右键菜单共用同一套纯文本粘贴逻辑。</summary>
    private async Task PasteFromClipboardAsync()
    {
        if (!_isEditorLoaded || _isSaving || _isPasting)
        {
            return;
        }

        _isPasting = true;
        try
        {
            var clipboard = Clipboard.GetContent();
            if (!clipboard.Contains(StandardDataFormats.Text))
            {
                ShowStatus("剪贴板中没有可粘贴的文本。", InfoBarSeverity.Warning);
                return;
            }

            var text = await clipboard.GetTextAsync();
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            if (text.Length > AppConstants.ConfigPasteMaxLength)
            {
                ShowStatus(
                    $"粘贴内容超过 {AppConstants.ConfigPasteMaxLength:N0} 个字符，已取消。",
                    InfoBarSeverity.Warning);
                return;
            }

            // 粘贴内容作为单独的一步撤销：先收尾已有输入，再插入文本。
            SynchronizeEditorText(closeGroup: true);

            var selection = ConfigEditor.Document.Selection;
            selection.SetText(TextSetOptions.None, NormalizeNewLines(text));
            selection.Collapse(false);
            ScheduleEditorSync();
            ConfigEditor.Focus(FocusState.Programmatic);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"粘贴文本失败：{ex.Message}");
            ShowStatus("粘贴失败，请重试或改用较小的内容。", InfoBarSeverity.Warning);
        }
        finally
        {
            _isPasting = false;
        }
    }

    /// <summary>
    /// 按策略重新为全文着色。规则按顺序匹配，先命中的区间优先，
    /// 因此注释和字符串内部的关键字不会被二次着色。
    ///
    /// 优化点：
    /// 1. 正则匹配放到后台线程，UI 线程只负责最后的字符格式写入；
    /// 2. 相邻且颜色相同的区间会合并，减少对 ITextRange 的调用次数；
    /// 3. 整个写入过程复用同一个 ITextRange，并通过 BatchDisplayUpdates 只触发一次重绘。
    ///
    /// 着色只改变字体颜色，不改变文本；开始前记录滚动位置，结束后恢复，
    /// 避免输入后重新着色把正在阅读的位置拉回光标处。
    /// </summary>
    private async Task ApplyHighlightAsync()
    {
        if (!_isEditorLoaded ||
            _isClosed ||
            _isApplyingHighlight ||
            _isHighlightComputing ||
            !_isHighlightPending)
        {
            return;
        }

        string text;
        try
        {
            text = GetEditorText();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"读取编辑器文本失败：{ex.Message}");
            return;
        }

        if (string.Equals(_lastHighlightedText, text, StringComparison.Ordinal))
        {
            _isHighlightPending = false;
            return;
        }

        if (text.Length == 0)
        {
            // 空文件没有可着色的内容，记录一下避免反复进入。
            _lastHighlightedText = text;
            _isHighlightPending = false;
            return;
        }

        // 正常配置文件远小于这个规模；超过后跳过着色，保证超大内容仍然可以流畅编辑。
        if (text.Length > AppConstants.ConfigHighlightMaxLength)
        {
            _lastHighlightedText = text;
            _isHighlightPending = false;
            return;
        }

        _isHighlightComputing = true;
        try
        {
            // 主题在后台计算开始前读取一次，保证同一批颜色使用同一套明暗配色。
            var isDark = RootGrid.ActualTheme == ElementTheme.Dark;

            List<HighlightRun> runs;
            try
            {
                runs = await Task.Run(() => BuildHighlightRuns(text, isDark));
            }
            catch (Exception ex)
            {
                // 正则匹配也可能因超时等原因失败；记录后放弃本次着色，
                // 不能让后台任务的异常变成未观察异常。
                AppLog.Warn($"计算配置语法高亮失败：{ex.Message}");
                return;
            }

            // 等待期间窗口可能已关闭，或用户切换了文件；这两种情况都直接放弃结果。
            if (_isClosed || !_isEditorLoaded || _currentItem is null)
            {
                return;
            }

            // 计算期间用户可能继续输入。旧区间对应的字符位置已经不可靠，
            // 必须用最新文本确认后才能写入颜色，否则会把颜色涂到错误的位置。
            string currentText;
            try
            {
                currentText = GetEditorText();
            }
            catch (Exception ex)
            {
                AppLog.Warn($"读取编辑器文本失败：{ex.Message}");
                return;
            }

            if (!string.Equals(currentText, text, StringComparison.Ordinal))
            {
                // 文本已变化：保留待处理标记，稍后按最新内容重新计算。
                _isHighlightPending = true;
                QueueHighlightAfterLayout();
                return;
            }

            // 计算期间用户可能开始拖选 / 复制；这时不写入格式，
            // 等选择结束后 SelectionChanged 会重新启动防抖定时器。
            if (_isSelectionActive)
            {
                return;
            }

            var scrollViewer = GetEditorScrollViewer();
            var verticalOffset = scrollViewer?.VerticalOffset ?? 0;
            var horizontalOffset = scrollViewer?.HorizontalOffset ?? 0;
            var document = ConfigEditor.Document;
            var highlightSucceeded = false;

            // 从这里开始到结束都是同步的 UI 线程操作，中间没有 await，
            // 用户不可能在“确认文本”和“写入格式”之间插入修改。
            _isApplyingHighlight = true;
            try
            {
                // 暂停显示更新：整篇重新着色只触发一次重绘，明显减少重绘次数。
                document.BatchDisplayUpdates();

                var defaultColor = ConfigEditor.Foreground is SolidColorBrush foreground
                    ? foreground.Color
                    : Colors.Black;

                // 复用同一个范围对象：先把全文恢复成默认颜色，避免规则变化后残留旧的着色，
                // 然后逐个区间重新定位并写入颜色。
                var range = document.GetRange(0, 0);
                range.SetRange(0, text.Length);
                range.CharacterFormat.ForegroundColor = defaultColor;

                foreach (var run in runs)
                {
                    range.SetRange(run.Start, run.End);
                    range.CharacterFormat.ForegroundColor = run.Color;
                }

                highlightSucceeded = true;
            }
            catch (Exception ex)
            {
                AppLog.Warn($"配置语法高亮失败：{ex.Message}");
            }
            finally
            {
                try
                {
                    document.ApplyDisplayUpdates();

                    // 只有真正应用成功才记录，失败时保留 null 让下一次防抖 / 布局回调重试。
                    if (highlightSucceeded)
                    {
                        _lastHighlightedText = text;
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Warn($"应用语法高亮显示更新失败：{ex.Message}");
                }

                _isApplyingHighlight = false;

                // 只有当前文本仍然是刚刚着色的文本，才清除待处理标记；
                // 如果着色期间用户又改了内容，保留标记让下一轮继续处理。
                if (_currentState is null ||
                    string.Equals(_currentState.Text, text, StringComparison.Ordinal))
                {
                    _isHighlightPending = false;
                }

                RestoreEditorScroll(scrollViewer, horizontalOffset, verticalOffset);
            }
        }
        finally
        {
            _isHighlightComputing = false;
        }
    }

    /// <summary>在后台线程计算需要着色的区间；纯 CPU 工作，不访问任何 UI 控件。</summary>
    private List<HighlightRun> BuildHighlightRuns(string text, bool isDark)
    {
        // 用布尔数组标记已着色字符，重叠判断从 O(匹配数²) 降到 O(字符数)，
        // 粘贴大段配置时不会因为区间比较而卡住界面。
        var highlighted = new bool[text.Length];
        var runs = new List<HighlightRun>();

        foreach (var rule in _highlighter.Rules)
        {
            foreach (Match match in rule.Pattern.Matches(text))
            {
                if (match.Length == 0)
                {
                    continue;
                }

                var start = match.Index;
                var end = start + match.Length;

                var overlaps = false;
                for (var index = start; index < end; index++)
                {
                    if (highlighted[index])
                    {
                        overlaps = true;
                        break;
                    }
                }

                // 已经被更高优先级规则覆盖的文本不再着色。
                if (overlaps)
                {
                    continue;
                }

                var color = ConfigSyntaxPalette.GetColor(rule.Token, isDark);

                // 相邻且颜色相同的区间合并成一个范围，减少后面的格式写入次数。
                if (runs.Count > 0 &&
                    runs[^1].End == start &&
                    runs[^1].Color == color)
                {
                    runs[^1] = runs[^1] with { End = end };
                }
                else
                {
                    runs.Add(new HighlightRun(start, end, color));
                }

                for (var index = start; index < end; index++)
                {
                    highlighted[index] = true;
                }
            }
        }

        return runs;
    }

    /// <summary>后台线程算出的一个着色区间；Start 包含、End 不包含。</summary>
    private readonly record struct HighlightRun(int Start, int End, Color Color);

    private void RestoreEditorScroll(
        ScrollViewer? scrollViewer,
        double horizontalOffset,
        double verticalOffset)
    {
        if (scrollViewer is null)
        {
            return;
        }

        // 等本次布局结束后再恢复，否则会被随后的自动布局覆盖。
        DispatcherQueue.TryEnqueue(
            DispatcherQueuePriority.Low,
            () => scrollViewer.ChangeView(
                horizontalOffset,
                verticalOffset,
                zoomFactor: null,
                disableAnimation: true));
    }

    private ScrollViewer? GetEditorScrollViewer()
    {
        // RichEditBox 的滚动条在模板内部；模板刚创建时可能还取不到，因此每次都重试查找。
        _editorScrollViewer ??= VisualTreeUtilities.FindDescendant<ScrollViewer>(ConfigEditor);
        return _editorScrollViewer;
    }

    private async void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isRefreshingFiles || _isSaving)
        {
            return;
        }

        if (FileList.SelectedItem is not ConfigFileItem item ||
            ReferenceEquals(item, _currentItem))
        {
            return;
        }

        // 切换文件不提示保存：当前修改会留在该文件的草稿里，切回来时原样恢复。
        var previousItem = _currentItem;
        if (!await LoadFileAsync(item))
        {
            RestoreSelection(previousItem);
        }
    }

    private void RestoreSelection(ConfigFileItem? item)
    {
        _isRefreshingFiles = true;
        try
        {
            FileList.SelectedItem = item;
        }
        finally
        {
            _isRefreshingFiles = false;
        }
    }

    private void FormatButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isEditorLoaded || _isSaving)
        {
            return;
        }

        var originalText = GetEditorText();

        string formattedText;
        try
        {
            formattedText = _formatter.Format(originalText);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"格式化配置失败：{ex.Message}");
            ShowStatus("格式化失败，配置内容未做改动。", InfoBarSeverity.Error);
            return;
        }

        // 已经是规范格式时什么都不做；格式化本身不需要提示，避免打扰。
        if (string.Equals(formattedText, originalText, StringComparison.Ordinal))
        {
            return;
        }

        var scrollViewer = GetEditorScrollViewer();
        var horizontalOffset = scrollViewer?.HorizontalOffset ?? 0;
        var verticalOffset = scrollViewer?.VerticalOffset ?? 0;

        // 先收尾正在进行的输入，再把格式化前的内容记成独立的一步撤销。
        SynchronizeEditorText(closeGroup: true);

        var state = _currentState;
        if (state is null)
        {
            return;
        }

        var selection = ConfigEditor.Document.Selection;
        var selectionStart = selection.StartPosition;
        var selectionEnd = selection.EndPosition;

        PushSnapshot(state.UndoStates, new EditorSnapshot(
            state.Text,
            Math.Clamp(state.SelectionStart, 0, state.Text.Length),
            Math.Clamp(state.SelectionEnd, 0, state.Text.Length)));
        state.RedoStates.Clear();

        SetEditorText(formattedText);
        state.Synchronize(formattedText);
        state.IsUndoGroupOpen = false;

        var maxPosition = formattedText.Length;
        var start = Math.Clamp(selectionStart, 0, maxPosition);
        var end = Math.Clamp(selectionEnd, 0, maxPosition);
        ConfigEditor.Document.Selection.SetRange(start, end);
        state.SelectionStart = start;
        state.SelectionEnd = end;
        UpdateDirtyState();

        _isHighlightPending = true;
        _ = ApplyHighlightAsync();

        // 格式化是原地调整，不应把用户正在阅读的位置拉回顶部。
        RestoreEditorScroll(scrollViewer, horizontalOffset, verticalOffset);
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e) =>
        await SaveCurrentFileAsync(reload: false);

    private async void SaveReloadButton_Click(object sender, RoutedEventArgs e) =>
        await SaveCurrentFileAsync(reload: true);

    private async Task<bool> SaveCurrentFileAsync(bool reload)
    {
        if (_currentItem is null || _currentState is null || !_isEditorLoaded || _isSaving)
        {
            return false;
        }

        // 保存前先同步并结束当前撤销分组，保证写盘内容就是草稿里的最新文本。
        SynchronizeEditorText(closeGroup: true);

        var savedItem = _currentItem;
        var savedState = _currentState;
        var content = savedState.Text;

        SetSaving(true);
        try
        {
            var saveResult = await _configService.SaveConfigFileAsync(
                _service,
                savedItem.FilePath,
                content);

            if (!saveResult.Success)
            {
                ShowStatus(saveResult.Message, InfoBarSeverity.Error);
                return false;
            }

            // 保存成功时只更新保存基准，用户在等待期间继续输入的内容仍会保持“未保存”状态。
            savedState.SetBaseline(content);
            UpdateDirtyState();

            // 保存后重新扫描 include：主配置刚加入 include 时，
            // 之前显示“未加载”的文件需要在列表里立即变成已加载。
            // 这里只刷新列表，不重新读取编辑器，避免覆盖等待期间继续输入的内容。
            await RefreshFilesAsync(savedItem.FilePath, reloadFile: false);

            if (!reload)
            {
                ShowStatus(
                    $"配置已保存并通过校验。若服务正在运行，可点击“{_configService.SaveAndReloadButtonText}”立即生效。",
                    InfoBarSeverity.Success);
                return true;
            }

            var wasRunning = await _configService.IsRunningAsync(_service);
            var reloadResult = await _configService.ReloadAsync(_service);
            ShowStatus(
                reloadResult.Message,
                reloadResult.Success
                    ? (wasRunning ? InfoBarSeverity.Success : InfoBarSeverity.Informational)
                    : InfoBarSeverity.Error);

            return true;
        }
        finally
        {
            SetSaving(false);
        }
    }

    /// <summary>
    /// 关闭窗口前保存所有有修改的文件。任何一个保存 / 校验失败都会中止，
    /// 窗口保持打开，用户可以修正后再关闭。
    /// </summary>
    private async Task<bool> SaveAllDirtyFilesAsync()
    {
        CaptureCurrentFileState();

        var dirtyFiles = GetDirtyDrafts()
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (dirtyFiles.Count == 0)
        {
            return true;
        }

        SetSaving(true);
        try
        {
            foreach (var (path, state) in dirtyFiles)
            {
                var result = await _configService.SaveConfigFileAsync(_service, path, state.Text);
                if (!result.Success)
                {
                    ShowStatus(result.Message, InfoBarSeverity.Error);
                    return false;
                }

                state.MarkSaved();
            }

            foreach (var item in _fileItems)
            {
                item.IsDirty = IsDraftDirty(item.FilePath);
            }

            UpdateDirtyState();
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error($"保存全部配置文件失败：{_service.InstallPath}", ex);
            ShowStatus($"保存配置文件失败：{ex.Message}", InfoBarSeverity.Error);
            return false;
        }
        finally
        {
            SetSaving(false);
        }
    }

    private void SetSaving(bool saving)
    {
        _isSaving = saving;

        BusyRing.IsActive = saving;
        BusyRing.Visibility = saving ? Visibility.Visible : Visibility.Collapsed;
        NewFileButton.IsEnabled = !saving;
        RefreshFilesButton.IsEnabled = !saving;
        FileList.IsEnabled = !saving;
        ConfigEditor.IsEnabled = !saving && _isEditorLoaded;
        SetFileActionsEnabled(!saving && _currentItem is not null);
    }

    private void SetFileActionsEnabled(bool enabled)
    {
        SearchButton.IsEnabled = enabled;
        FormatButton.IsEnabled = enabled;
        SaveButton.IsEnabled = enabled;
        SaveReloadButton.IsEnabled = enabled;
        DeleteFileButton.IsEnabled = enabled && _currentItem is { IsMain: false };
    }

    private async void RefreshFilesButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isSaving)
        {
            return;
        }

        // 刷新只重新扫描 include；当前文件的未保存修改会从草稿恢复，不会丢失。
        await RefreshFilesAsync(_currentItem?.FilePath);
    }

    private async void NewFileButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isSaving)
        {
            return;
        }

        var newFilePath = await PromptNewFilePathAsync();
        if (newFilePath is null)
        {
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(newFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            if (!File.Exists(newFilePath))
            {
                await File.WriteAllTextAsync(
                    newFilePath,
                    string.Empty,
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
        }
        catch (Exception ex)
        {
            AppLog.Error($"新建配置文件失败：{newFilePath}", ex);
            ShowStatus($"新建配置文件失败：{ex.Message}", InfoBarSeverity.Error);
            return;
        }

        var discovered = await RefreshFilesAsync(newFilePath);
        if (!discovered)
        {
            // 兜底：极端情况下扫描没有返回新文件（例如目录暂时不可读），
            // 仍然手动加入列表，保证用户能找到刚创建的文件。
            var newItem = new ConfigFileItem(new ConfigFileEntry(
                newFilePath,
                ConfigPathHelper.GetDisplayPath(newFilePath, _service.InstallPath),
                IsMain: false,
                IsLoaded: false));
            _fileItems.Add(newItem);
            FileCountText.Text = $"{_fileItems.Count} 个";
            RestoreSelection(newItem);
            await LoadFileAsync(newItem);
        }

        if (_currentItem is { IsLoaded: false })
        {
            ShowStatus(
                "文件已创建，但主配置没有 include 它，Nginx 还不会加载这个文件。" +
                "左侧列表中会用“未加载”标记提醒。",
                InfoBarSeverity.Warning);
            return;
        }

        ShowStatus("配置文件已创建。", InfoBarSeverity.Success);
    }

    private async void DeleteFileButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentItem is null || _currentItem.IsMain || _isSaving)
        {
            return;
        }

        var item = _currentItem;
        var confirm = new ContentDialog
        {
            Title = $"删除 {item.FileName}？",
            Content = "只会删除这个文件，不会自动移除主配置中的 include 指令。" +
                      "如果主配置仍引用它，Nginx 校验会失败。",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootGrid.XamlRoot
        };

        if (await confirm.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            File.Delete(item.FilePath);
        }
        catch (Exception ex)
        {
            AppLog.Error($"删除配置文件失败：{item.FilePath}", ex);
            ShowStatus($"删除配置文件失败：{ex.Message}", InfoBarSeverity.Error);
            return;
        }

        // 文件已被删除，对应草稿也随之废弃，避免关闭窗口时还要求保存它。
        _drafts.Remove(item.FilePath);
        _currentItem = null;
        _currentState = null;
        await RefreshFilesAsync(preferredPath: null);
        ShowStatus(
            "文件已删除。若主配置中仍有指向它的 include，请同步修改。",
            InfoBarSeverity.Informational);
    }

    /// <summary>
    /// 关闭窗口时的统一提示：列出所有有未保存修改的文件。
    /// 切换文件时不会调用这里。
    /// </summary>
    private async Task<UnsavedChoice> PromptUnsavedChangesAsync()
    {
        if (_isUnsavedDialogOpen)
        {
            return UnsavedChoice.Cancel;
        }

        _isUnsavedDialogOpen = true;
        try
        {
            var dirtyPaths = GetDirtyDrafts()
                .Select(pair => pair.Key)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var fileList = string.Join(
                Environment.NewLine,
                dirtyPaths.Select(path => $"• {GetDraftDisplayPath(path)}"));

            var dialog = new ContentDialog
            {
                Title = "有未保存的修改",
                Content = $"以下文件还没有保存：{Environment.NewLine}{fileList}"
                          + $"{Environment.NewLine}{Environment.NewLine}关闭窗口前要保存全部修改吗？",
                PrimaryButtonText = "全部保存",
                SecondaryButtonText = "放弃修改",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = RootGrid.XamlRoot
            };

            ContentDialogResult result;
            try
            {
                result = await dialog.ShowAsync();
            }
            catch (Exception ex)
            {
                // 窗口正在关闭等情况下 XamlRoot 可能已经不可用；按“取消”处理，不继续危险操作。
                AppLog.Warn($"显示未保存提示失败：{ex.Message}");
                return UnsavedChoice.Cancel;
            }

            return result switch
            {
                ContentDialogResult.Primary => UnsavedChoice.Save,
                ContentDialogResult.Secondary => UnsavedChoice.Discard,
                _ => UnsavedChoice.Cancel
            };
        }
        finally
        {
            _isUnsavedDialogOpen = false;
        }
    }

    /// <summary>选择保存目录并输入文件名；返回 null 表示用户取消或校验未通过。</summary>
    private async Task<string?> PromptNewFilePathAsync()
    {
        var directories = _suggestedDirectories.Count > 0
            ? _suggestedDirectories.ToList()
            : [GetDefaultConfigDirectory()];

        var directoryDisplays = directories
            .Select(directory =>
            {
                var display = ConfigPathHelper.GetDisplayPath(directory, _service.InstallPath);
                return Directory.Exists(directory)
                    ? display
                    : display + "（不存在，将自动创建）";
            })
            .ToList();

        var directoryComboBox = new ComboBox
        {
            ItemsSource = directoryDisplays,
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var fileNameBox = new TextBox
        {
            Header = "文件名",
            Text = DefaultNewFileName,
            PlaceholderText = "例如 extra.conf"
        };

        var hintText = new TextBlock
        {
            Text = "新建的文件只有在主配置 include 覆盖该目录时才会被 Nginx 加载。",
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
        layout.Children.Add(new TextBlock
        {
            Text = "保存位置",
            FontSize = 12,
            Opacity = 0.7
        });
        layout.Children.Add(directoryComboBox);
        layout.Children.Add(fileNameBox);
        layout.Children.Add(hintText);
        layout.Children.Add(errorText);

        string? resultPath = null;
        var dialog = new ContentDialog
        {
            Title = "新建配置文件",
            Content = layout,
            PrimaryButtonText = "创建",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot
        };

        dialog.PrimaryButtonClick += (_, args) =>
        {
            var directory = directories[Math.Max(0, directoryComboBox.SelectedIndex)];
            var fileName = fileNameBox.Text.Trim();
            var validationError = ValidateNewFileName(directory, fileName);
            if (validationError is not null)
            {
                errorText.Text = validationError;
                errorText.Visibility = Visibility.Visible;
                args.Cancel = true;
                return;
            }

            resultPath = Path.Combine(directory, fileName);
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary
            ? resultPath
            : null;
    }

    private string GetDefaultConfigDirectory()
    {
        var mainConfigPath = ConfigPathHelper.GetMainConfigPath(_service, _definition);
        var directory = mainConfigPath is null
            ? null
            : Path.GetDirectoryName(mainConfigPath);

        return string.IsNullOrWhiteSpace(directory) ? _service.InstallPath : directory;
    }

    private static string? ValidateNewFileName(string directory, string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return "请输入文件名。";
        }

        if (fileName is "." or "..")
        {
            return "文件名不能是 . 或 ..。";
        }

        if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            fileName.Contains(Path.DirectorySeparatorChar) ||
            fileName.Contains(Path.AltDirectorySeparatorChar))
        {
            return "文件名不能包含路径分隔符或非法字符。";
        }

        var path = Path.Combine(directory, fileName);
        if (File.Exists(path) || Directory.Exists(path))
        {
            return "同名文件或目录已经存在，请换一个名称。";
        }

        return null;
    }

    /// <summary>未保存状态显示在左侧文件列表对应项的圆点上。</summary>
    private void UpdateDirtyState()
    {
        if (_currentItem is not null && _currentState is not null)
        {
            _currentItem.IsDirty = _currentState.IsDirty;
        }
    }

    private string GetDraftDisplayPath(string path) =>
        _fileItems.FirstOrDefault(item => AppPaths.PathsEqual(item.FilePath, path))?.DisplayPath
        ?? ConfigPathHelper.GetDisplayPath(path, _service.InstallPath);

    /// <summary>RichEditBox 内部用单个 \r 表示换行，统一成 \n 后再交给正则匹配。</summary>
    private static string NormalizeNewLines(string text) =>
        text.Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>复制到剪贴板前统一换行：Windows 程序普遍按 CRLF 识别换行。</summary>
    private static string ToClipboardText(string text) =>
        NormalizeNewLines(text).Replace("\n", AppConstants.ClipboardLineEnding);

    /// <summary>
    /// 把 RichEditBox 读出的原文整理成用于比较 / 着色的文本。
    /// 控件总会在末尾附加一个段落标记，这里只去掉这一个；
    /// 用户自己输入的空行会保留。
    /// </summary>
    private static string ExtractEditorText(string rawText)
    {
        var text = NormalizeNewLines(rawText);
        return text.EndsWith('\n') ? text[..^1] : text;
    }

    private void SetEditorText(string text)
    {
        _isApplyingHighlight = true;
        try
        {
            ConfigEditor.Document.SetText(TextSetOptions.None, NormalizeNewLines(text));
        }
        finally
        {
            _isApplyingHighlight = false;
        }

        // 文本被整体替换，下一次必须重新着色。
        _lastHighlightedText = null;
    }

    private string GetEditorText()
    {
        ConfigEditor.Document.GetText(TextGetOptions.None, out var rawText);
        return ExtractEditorText(rawText);
    }

    /// <summary>所有提示都走浮动层：盖在窗口内容上方、自动关闭，不占用布局空间。</summary>
    private void ShowStatus(string message, InfoBarSeverity severity) =>
        ToastElement.Show(message, severity);

    private enum UnsavedChoice
    {
        Save,
        Discard,
        Cancel
    }

    /// <summary>撤销历史中的一步：完整文本 + 当时的光标 / 选择范围。</summary>
    private sealed record EditorSnapshot(string Text, int SelectionStart, int SelectionEnd);

    /// <summary>
    /// 单个文件的草稿状态。切换文件时把文本、光标和撤销 / 重做历史存到这里，
    /// 再次打开时原样恢复；关闭窗口时才统一提示保存。
    /// 撤销栈保存“编辑前”的快照，连续输入按编辑分组只记录一次。
    /// </summary>
    private sealed class FileEditState
    {
        /// <summary>最后一次读取或保存时编辑器里的文本，用于判断是否有未保存修改。</summary>
        public string BaselineText { get; private set; } = string.Empty;

        /// <summary>当前草稿文本（可能包含未保存修改）。</summary>
        public string Text { get; private set; } = string.Empty;

        public bool IsDirty { get; private set; }

        /// <summary>是否还有尚未结束的撤销分组；同组内的连续输入共用一份“编辑前”快照。</summary>
        public bool IsUndoGroupOpen { get; set; }

        public int SelectionStart { get; set; }

        public int SelectionEnd { get; set; }

        public List<EditorSnapshot> UndoStates { get; } = [];

        public List<EditorSnapshot> RedoStates { get; } = [];

        /// <summary>把编辑器里的最新文本同步进来，返回文本是否发生变化。</summary>
        public bool Synchronize(string text)
        {
            if (string.Equals(Text, text, StringComparison.Ordinal))
            {
                return false;
            }

            Text = text;
            IsDirty = !string.Equals(Text, BaselineText, StringComparison.Ordinal);
            return true;
        }

        /// <summary>首次读取文件时建立保存基准，内容与基准一致，不算未保存。</summary>
        public void ResetBaseline(string text)
        {
            BaselineText = text;
            Text = text;
            IsDirty = false;
            IsUndoGroupOpen = false;
        }

        /// <summary>保存成功后只更新基准，不覆盖当前草稿文本。</summary>
        public void SetBaseline(string baseline)
        {
            BaselineText = baseline;
            IsDirty = !string.Equals(Text, BaselineText, StringComparison.Ordinal);
        }

        /// <summary>批量保存成功后的状态更新：当前文本就是新的保存基准。</summary>
        public void MarkSaved()
        {
            BaselineText = Text;
            IsDirty = false;
            IsUndoGroupOpen = false;
        }
    }
}
