using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyEnv.Core;

namespace MyEnv.Dialogs;

/// <summary>
/// 设置页的“迁移数据根目录”确认对话框。
/// 展示迁移前后的路径，并让用户决定是否把 MyEnv.exe 也搬到新 MyEnvHome 的上级目录。
/// exe 不能在运行时被移动，因此勾选后只是登记计划，退出应用后由辅助进程完成。
/// </summary>
public sealed partial class DataRootMigrationDialog : ContentDialog
{
    private readonly string _targetDataRoot;
    private readonly bool _canMoveExecutable;
    private readonly string? _targetExecutable;

    public DataRootMigrationDialog(string currentDataRoot, string targetDataRoot)
    {
        InitializeComponent();

        _targetDataRoot = targetDataRoot;
        CurrentRootText.Text = currentDataRoot;
        TargetRootText.Text = targetDataRoot;

        _canMoveExecutable = AppRelocationService.IsSelfRelocationSupported;

        try
        {
            // 数据根目录的上级目录就是新的程序位置，例如 D:\Tools\MyEnvHome 对应 D:\Tools\MyEnv.exe。
            _targetExecutable = AppRelocationService.GetTargetExecutablePath(targetDataRoot);
        }
        catch
        {
            _targetExecutable = null;
        }

        InitializeExecutableChoice();
    }

    /// <summary>用户是否勾选了“将MyEnv.exe同步迁移到此文件夹下”。</summary>
    public bool MoveExecutable =>
        _canMoveExecutable
        && _targetExecutable is not null
        && MoveExecutableCheckBox.IsChecked == true;

    private void InitializeExecutableChoice()
    {
        if (!_canMoveExecutable)
        {
            // 开发环境或多文件发布时，exe 旁边还有 dll，单独移动 exe 会让程序无法启动。
            MoveExecutableCheckBox.IsChecked = false;
            MoveExecutableCheckBox.IsEnabled = false;
            TargetExecutableText.Text = "不会自动迁移";
            ExecutableHintText.Text =
                "当前不是单文件发布版，无法安全地自动移动 MyEnv.exe。"
                + "本次只会迁移数据目录；如需程序与数据位于同一目录，请手动移动整个程序文件夹。";
            return;
        }

        if (_targetExecutable is null)
        {
            MoveExecutableCheckBox.IsChecked = false;
            MoveExecutableCheckBox.IsEnabled = false;
            TargetExecutableText.Text = "无法计算新位置";
            ExecutableHintText.Text = "数据根目录的上级目录无效，本次只会迁移数据目录。";
            return;
        }

        TargetExecutableText.Text = _targetExecutable;

        if (AppPaths.PathsEqual(_targetExecutable, AppPaths.ExecutablePath))
        {
            // 程序已经和数据在同一目录，不显示一个没有意义的勾选项。
            MoveExecutableCheckBox.IsChecked = false;
            MoveExecutableCheckBox.IsEnabled = false;
            ExecutableHintText.Text = "MyEnv.exe 已经与新的 MyEnvHome 位于同一目录，无需移动。";
            return;
        }

        MoveExecutableCheckBox.IsChecked = true;
        ExecutableHintText.Text =
            "退出应用后自动移动 MyEnv.exe 并重新启动。目标位置不能已经存在同名文件。";
    }

    private void MoveExecutableCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        // InitializeComponent 期间控件可能还没创建，直接忽略。
        if (ExecutablePanel is null)
        {
            return;
        }

        // StackPanel 不是 Control，没有 IsEnabled；用透明度表示该区域当前是否生效。
        // 0.75 既能明显区分禁用状态，又保证文字仍然可读。
        ExecutablePanel.Opacity = MoveExecutableCheckBox.IsChecked == true ? 1 : 0.75;
        HideError();
    }

    private void Dialog_PrimaryButtonClick(
        ContentDialog sender,
        ContentDialogButtonClickEventArgs args)
    {
        if (!MoveExecutable)
        {
            HideError();
            return;
        }

        // 这里只做只读检查：目标目录是否可写、目标 exe 是否已存在等。
        // 真正移动发生在应用退出后，无法回头修改，所以必须在迁移数据前把小问题拦下来。
        var validation = AppRelocationService.ValidateTarget(_targetDataRoot);
        if (validation.Success)
        {
            HideError();
            return;
        }

        args.Cancel = true;
        ShowError(validation.Message);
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
