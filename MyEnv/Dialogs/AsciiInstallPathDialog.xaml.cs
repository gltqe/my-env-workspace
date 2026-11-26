using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyEnv.Core;

namespace MyEnv.Dialogs;

/// <summary>安装路径包含非 ASCII 字符时，用户选择的处理方式。</summary>
public enum AsciiInstallPathChoice
{
    /// <summary>换一个纯英文的安装目录。</summary>
    CustomDirectory,

    /// <summary>把整个 MyEnvHome 数据根目录迁移到英文路径。</summary>
    MigrateDataRoot,

    /// <summary>不修改路径，仍然按当前默认目录安装。</summary>
    UseCurrentDirectory
}

/// <summary>
/// MySQL / PostgreSQL 的默认安装目录包含中文时显示的处理对话框。
/// 同时提供“更换安装目录”“迁移 MyEnvHome”“仍然用当前目录安装”三种选择，
/// 用户不做任何路径调整也可以继续，程序不会因为路径问题强行阻止安装。
/// </summary>
public sealed partial class AsciiInstallPathDialog : ContentDialog
{
    private readonly string _displayName;
    private readonly string _version;
    private readonly string _dataRoot;

    private string? _selectedInstallParent;
    private string? _selectedDataRoot;
    private string? _targetExecutable;

    public AsciiInstallPathDialog(
        string displayName,
        string version,
        string defaultInstallPath,
        string dataRoot)
    {
        InitializeComponent();

        _displayName = displayName;
        _version = version;
        _dataRoot = dataRoot;

        Title = $"{displayName} 安装路径包含中文";
        IntroText.Text = $"{displayName} {version} 无法从包含中文或其他非 ASCII 字符的目录运行。"
                         + "当前默认安装目录不符合要求，你可以更换安装目录，或者把整个 MyEnvHome 迁移到英文路径。";
        DefaultInstallPathText.Text = defaultInstallPath;
        CustomDirectoryRadioButton.Content = $"更换 {displayName} 安装目录（推荐）";
        UseCurrentHintText.Text =
            $"{displayName} {version} 无法从包含中文的目录运行，选择此项仍会开始安装，"
            + "但初始化阶段可能失败并提示路径问题。";

        // 默认选中推荐方案“更换安装目录”，用户需要主动选择纯英文的父目录。
        // 仍然保留“迁移整个 MyEnvHome”和“仍然使用当前目录”，不做强制阻断。
        CustomDirectoryRadioButton.IsChecked = true;
        InitializeExecutableChoice();
        UpdateChoicePanels();

        // 默认选中“更换安装目录”，但此时还没有选择父目录：
        // 主按钮先保持禁用，避免用户没选目录就点“继续安装”。
        RefreshValidationState();
    }

    /// <summary>用户选择的处理方式。</summary>
    public AsciiInstallPathChoice Choice { get; private set; } =
        AsciiInstallPathChoice.CustomDirectory;

    /// <summary>自定义安装目录的最终路径（父目录 + 版本号）；其他选择时为 null。</summary>
    public string? CustomInstallDirectory { get; private set; }

    /// <summary>迁移后的新 MyEnvHome 根目录；其他选择时为 null。</summary>
    public string? NewDataRoot { get; private set; }

    /// <summary>是否在迁移数据目录后，同时安排 MyEnv.exe 在退出应用时移动。</summary>
    public bool MoveExecutable { get; private set; }

    private void ChoiceRadioButton_Checked(object sender, RoutedEventArgs e)
    {
        // InitializeComponent 期间控件可能还没创建，直接忽略即可。
        if (CustomDirectoryPanel is null)
        {
            return;
        }

        UpdateChoicePanels();
        HideError();

        // 切换选项后同步“继续安装”是否可用：
        // 未选择目录、路径非纯英文或目标已存在时按钮保持灰色。
        RefreshValidationState();
    }

    /// <summary>
    /// 根据当前选择刷新主按钮的可用状态。
    /// “更换安装目录”和“迁移 MyEnvHome”都需要先选出有效位置；
    /// “仍然使用当前目录”不需要额外输入，始终可以继续。
    /// </summary>
    private void RefreshValidationState()
    {
        if (CustomDirectoryRadioButton.IsChecked == true)
        {
            var isValid = TryBuildCustomInstallPath(out _, out var error);
            IsPrimaryButtonEnabled = isValid;

            // 还没选择目录时，面板里的说明已经足够，不额外报错；
            // 一旦选过目录且不合格，就把具体原因（例如包含中文）显示出来。
            if (_selectedInstallParent is not null)
            {
                if (isValid)
                {
                    HideError();
                }
                else
                {
                    ShowError(error);
                }
            }

            return;
        }

        if (MigrateDataRootRadioButton.IsChecked == true)
        {
            var isValid = TryValidateSelectedDataRoot(out _, out var error);
            IsPrimaryButtonEnabled = isValid;

            if (_selectedDataRoot is not null)
            {
                if (isValid)
                {
                    HideError();
                }
                else
                {
                    ShowError(error);
                }
            }

            return;
        }

        IsPrimaryButtonEnabled = true;
        HideError();
    }

    private void UpdateChoicePanels()
    {
        // StackPanel 不是 Control，没有 IsEnabled；用命中测试和透明度表示该选项当前未选中。
        var customSelected = CustomDirectoryRadioButton.IsChecked == true;
        CustomDirectoryPanel.IsHitTestVisible = customSelected;
        CustomDirectoryPanel.Opacity = customSelected ? 1 : 0.55;

        var migrateSelected = MigrateDataRootRadioButton.IsChecked == true;
        MigrateDataRootPanel.IsHitTestVisible = migrateSelected;
        MigrateDataRootPanel.Opacity = migrateSelected ? 1 : 0.55;
    }

    private async void ChooseInstallParentButton_Click(object sender, RoutedEventArgs e)
    {
        var folder = await FolderPickerHelper.PickFolderAsync();
        if (folder is null)
        {
            return;
        }

        _selectedInstallParent = folder;

        if (TryBuildCustomInstallPath(out var target, out var error))
        {
            CustomInstallPathText.Text = $"安装目录：{target}";
            HideError();
            RefreshValidationState();
            return;
        }

        // 选择阶段就给出反馈，避免用户点“继续安装”后才发现路径仍然不可用。
        CustomInstallPathText.Text = $"安装目录：{folder}{Path.DirectorySeparatorChar}{_version}";
        ShowError(error);
        RefreshValidationState();
    }

    private async void ChooseDataRootButton_Click(object sender, RoutedEventArgs e)
    {
        var folder = await FolderPickerHelper.PickFolderAsync();
        if (folder is null)
        {
            return;
        }

        _selectedDataRoot = folder;

        if (TryValidateSelectedDataRoot(out var target, out var error))
        {
            NewDataRootText.Text = $"新的 MyEnvHome：{target}";
            UpdateExecutableChoice(target);
            HideError();
            RefreshValidationState();
            return;
        }

        NewDataRootText.Text = $"新的 MyEnvHome：{TryDescribeResolvedDataRoot(folder)}";
        ResetExecutableChoice();
        ShowError(error);
        RefreshValidationState();
    }

    /// <summary>选择有效的数据根目录后，再按目标位置初始化“同步迁移 exe”选项。</summary>
    private void UpdateExecutableChoice(string targetDataRoot)
    {
        _targetExecutable = null;

        if (!AppRelocationService.IsSelfRelocationSupported)
        {
            MoveExecutableCheckBox.IsChecked = false;
            MoveExecutableCheckBox.IsEnabled = false;
            ExecutableRelocationHint.Text =
                "当前不是单文件发布版，无法自动移动 MyEnv.exe，本次只迁移数据目录。";
            return;
        }

        try
        {
            _targetExecutable = AppRelocationService.GetTargetExecutablePath(targetDataRoot);
        }
        catch (Exception ex)
        {
            MoveExecutableCheckBox.IsChecked = false;
            MoveExecutableCheckBox.IsEnabled = false;
            ExecutableRelocationHint.Text = $"无法计算 MyEnv.exe 的新位置：{ex.Message}";
            return;
        }

        if (AppPaths.PathsEqual(_targetExecutable, AppPaths.ExecutablePath))
        {
            MoveExecutableCheckBox.IsChecked = false;
            MoveExecutableCheckBox.IsEnabled = false;
            ExecutableRelocationHint.Text =
                "MyEnv.exe 已经与新的 MyEnvHome 位于同一目录，无需移动。";
            return;
        }

        MoveExecutableCheckBox.IsEnabled = true;
        MoveExecutableCheckBox.IsChecked = true;
        ExecutableRelocationHint.Text =
            $"退出应用后自动把 MyEnv.exe 移动到：{_targetExecutable}，移动完成后自动重启。";
    }

    private void ResetExecutableChoice()
    {
        _targetExecutable = null;
        MoveExecutableCheckBox.IsChecked = false;
        MoveExecutableCheckBox.IsEnabled = false;
        ExecutableRelocationHint.Text =
            AppRelocationService.IsSelfRelocationSupported
                ? "选定有效的数据根目录后，可以将 MyEnv.exe 同步迁移到该文件夹下。"
                : "当前不是单文件发布版，无法自动移动 MyEnv.exe，只能迁移数据目录。";
    }

    private void InitializeExecutableChoice()
    {
        if (!AppRelocationService.IsSelfRelocationSupported)
        {
            ResetExecutableChoice();
            return;
        }

        MoveExecutableCheckBox.IsChecked = false;
        MoveExecutableCheckBox.IsEnabled = false;
        ExecutableRelocationHint.Text =
            "选定数据根目录的新位置后，可以同时把 MyEnv.exe 迁移到新目录并自动重启。";
    }

    private void MoveExecutableCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        // InitializeComponent 期间控件可能还没创建，直接忽略。
        if (ErrorText is null)
        {
            return;
        }

        HideError();
    }

    private void Dialog_PrimaryButtonClick(
        ContentDialog sender,
        ContentDialogButtonClickEventArgs args)
    {
        CustomInstallDirectory = null;
        NewDataRoot = null;
        MoveExecutable = false;

        if (CustomDirectoryRadioButton.IsChecked == true)
        {
            if (!TryBuildCustomInstallPath(out var target, out var error))
            {
                args.Cancel = true;
                ShowError(error);
                return;
            }

            Choice = AsciiInstallPathChoice.CustomDirectory;
            CustomInstallDirectory = target;
            HideError();
            return;
        }

        if (MigrateDataRootRadioButton.IsChecked == true)
        {
            if (!TryValidateSelectedDataRoot(out var target, out var error))
            {
                args.Cancel = true;
                ShowError(error);
                return;
            }

            // 勾选了同步迁移 exe 时，必须在搬数据之前确认目标 exe 位置可用。
            // 数据搬完再发现 exe 搬不了，会留下“数据在新位置、程序在旧位置”的半完成状态。
            if (MoveExecutableCheckBox.IsChecked == true)
            {
                var executableValidation = AppRelocationService.ValidateTarget(target);
                if (!executableValidation.Success)
                {
                    args.Cancel = true;
                    ShowError(executableValidation.Message);
                    return;
                }

                MoveExecutable = true;
            }

            Choice = AsciiInstallPathChoice.MigrateDataRoot;
            NewDataRoot = target;
            HideError();
            return;
        }

        Choice = AsciiInstallPathChoice.UseCurrentDirectory;
        HideError();
    }

    /// <summary>
    /// 把用户选择的父目录和版本号拼成最终安装目录，并检查路径是否符合数据库组件的要求。
    /// </summary>
    private bool TryBuildCustomInstallPath(out string target, out string error)
    {
        target = string.Empty;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(_selectedInstallParent))
        {
            error = "请先点击“选择安装位置”，选择一个纯英文的父目录。";
            return false;
        }

        try
        {
            target = Path.Combine(
                AppPaths.NormalizeDirectory(_selectedInstallParent),
                _version);
        }
        catch (Exception ex)
        {
            error = $"安装目录无效：{ex.Message}";
            return false;
        }

        if (!IsAsciiPath(target))
        {
            error = $"安装目录仍然包含中文或其他非 ASCII 字符：{target}。请重新选择纯英文路径。";
            return false;
        }

        if (Directory.Exists(target) || File.Exists(target))
        {
            error = $"安装目录已存在，请选择其他位置或先手动清理：{target}";
            return false;
        }

        if (FileSystemHelper.IsPathInside(target, _dataRoot) ||
            FileSystemHelper.IsPathInside(_dataRoot, target))
        {
            error = "自定义安装目录不能位于 MyEnvHome 数据根目录内，也不能是它的上级目录。"
                    + "如果想整体迁移，请选择“迁移整个 MyEnvHome 数据根目录”。";
            return false;
        }

        return true;
    }

    /// <summary>检查新的 MyEnvHome 目录是否可以作为迁移目标。</summary>
    private bool TryValidateSelectedDataRoot(out string target, out string error)
    {
        target = string.Empty;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(_selectedDataRoot))
        {
            error = "请先点击“选择新的存放位置”，程序会在所选目录中新建 MyEnvHome。";
            return false;
        }

        try
        {
            // 用户选择的是“存放位置”，真正的数据根目录是其中的 MyEnvHome。
            target = AppPaths.ResolveDataRootSelection(_selectedDataRoot);
        }
        catch (Exception ex)
        {
            error = $"数据根目录无效：{ex.Message}";
            return false;
        }

        if (!IsAsciiPath(target))
        {
            error = $"MyEnvHome 的完整路径仍然包含中文或其他非 ASCII 字符：{target}。请重新选择纯英文路径。";
            return false;
        }

        if (AppPaths.PathsEqual(target, _dataRoot))
        {
            error = "新的数据根目录不能与当前目录相同，请选择其他位置。";
            return false;
        }

        if (FileSystemHelper.IsPathInside(target, _dataRoot) ||
            FileSystemHelper.IsPathInside(_dataRoot, target))
        {
            error = "新的数据根目录不能位于当前数据目录内部，也不能是当前数据目录的上级目录。";
            return false;
        }

        try
        {
            // 旧版指针文件不算数据；升级后的默认 MyEnvHome 里可能只剩它。
            if (Directory.Exists(target) &&
                Directory.EnumerateFileSystemEntries(target).Any(entry =>
                    !AppPaths.PathsEqual(entry, AppPaths.LegacyDataRootPointerFilePath)))
            {
                error = $"所选目录下已经存在非空的 MyEnvHome：{target}。"
                        + "请选择其他目录，或先把该 MyEnvHome 备份并移走。";
                return false;
            }
        }
        catch (Exception ex)
        {
            error = $"无法检查目标目录：{ex.Message}";
            return false;
        }

        return true;
    }

    /// <summary>错误预览时也要显示真正会被创建 / 使用的 MyEnvHome 路径。</summary>
    private static string TryDescribeResolvedDataRoot(string selectedDirectory)
    {
        try
        {
            return AppPaths.ResolveDataRootSelection(selectedDirectory);
        }
        catch
        {
            return selectedDirectory;
        }
    }

    /// <summary>数据库组件安装目录只允许 ASCII，避免 initdb / mysqld 丢失参数或无法创建文件。</summary>
    private static bool IsAsciiPath(string path) =>
        path.All(character => character <= 0x7F);

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;

        // 对话框内容较长时，用户可能正停留在下方选择目录；
        // 主动把顶部错误提示滚入视野，保证完整显示。
        ErrorText.StartBringIntoView();
    }

    private void HideError()
    {
        ErrorText.Text = string.Empty;
        ErrorText.Visibility = Visibility.Collapsed;
    }
}