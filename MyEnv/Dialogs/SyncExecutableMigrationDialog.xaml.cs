using Microsoft.UI.Xaml.Controls;
using MyEnv.Core;

namespace MyEnv.Dialogs;

/// <summary>二次确认对话框的使用场景，决定需要说明的迁移时机。</summary>
public enum SyncExecutableMigrationScenario
{
    /// <summary>MySQL 安装前的数据根目录迁移：等本次安装结束后再自动重启。</summary>
    Install,

    /// <summary>设置页单独迁移数据根目录：迁移完成后由用户选择何时重启。</summary>
    DataRoot
}

/// <summary>
/// 勾选“将MyEnv.exe同步迁移到此文件夹下”后的二次确认对话框。
/// 复选框默认勾选，容易被忽略；这里明确展示 exe 的新位置和迁移时机，
/// 并允许改为只迁移数据或取消本次操作。
/// </summary>
public sealed partial class SyncExecutableMigrationDialog : ContentDialog
{
    public SyncExecutableMigrationDialog(
        string targetDataRoot,
        SyncExecutableMigrationScenario scenario)
    {
        InitializeComponent();

        ScenarioHintText.Text = scenario == SyncExecutableMigrationScenario.Install
            ? "数据目录会立即迁移。MyEnv.exe 不能在运行中移动，因此会等本次安装完成后再自动退出、移动并重新启动应用。"
            : "数据目录会立即迁移。迁移完成后可以立即重启应用，由辅助进程移动 MyEnv.exe 并重新启动；如果选择稍后，exe 会在下次退出应用时移动。";

        try
        {
            TargetExecutableText.Text =
                AppRelocationService.GetTargetExecutablePath(targetDataRoot);
        }
        catch (Exception ex)
        {
            // 目标位置无法计算时，不能只让用户看到一个错误路径还继续迁移 exe。
            // 禁用“同步迁移”，用户仍然可以选择“只迁移数据”。
            TargetExecutableText.Text = $"无法计算新位置：{ex.Message}";
            IsPrimaryButtonEnabled = false;
        }
    }
}
