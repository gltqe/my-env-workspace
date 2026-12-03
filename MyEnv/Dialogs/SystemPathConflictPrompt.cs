using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyEnv.Services;

namespace MyEnv.Dialogs;

/// <summary>
/// 语言版本切换前的系统 PATH 抢占检查。
/// Windows 中系统 PATH 永远排在用户 PATH 前面，系统目录里只要有 node.exe / java.exe，
/// 用户级的切换就不会生效。本对话框列出冲突条目和手动删除步骤，
/// 用户删除后点「已删除，重新检测」重新扫描，直到干净或用户取消。
/// 本程序不修改任何系统级环境变量。
/// </summary>
public static class SystemPathConflictPrompt
{
    /// <summary>
    /// 反复检测直到没有冲突（返回 true）或用户取消（返回 false）。
    /// </summary>
    /// <param name="xamlRoot">当前页面的 XamlRoot，对话框依附其中。</param>
    /// <param name="displayName">语言显示名，例如“Java”“Node.js”。</param>
    /// <param name="detectConflicts">检测委托，每次点击重新检测时调用。</param>
    public static async Task<bool> EnsureResolvedAsync(
        XamlRoot xamlRoot,
        string displayName,
        Func<IReadOnlyList<SystemPathConflict>> detectConflicts)
    {
        while (true)
        {
            var conflicts = detectConflicts();
            if (conflicts.Count == 0)
            {
                return true;
            }

            var panel = new StackPanel { Spacing = 8 };

            panel.Children.Add(new TextBlock
            {
                Text = $"检测到系统 PATH 中存在会优先生效的 {displayName} 路径。"
                       + "Windows 会先读取系统级 PATH，所以现在切换不会生效，需要先删除以下条目：",
                TextWrapping = TextWrapping.Wrap
            });

            foreach (var conflict in conflicts)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = "• " + conflict.Entry,
                    IsTextSelectionEnabled = true,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            panel.Children.Add(new TextBlock
            {
                Text = "处理步骤：" + Environment.NewLine
                       + "1. 按 Win + R，输入 sysdm.cpl 回车；" + Environment.NewLine
                       + "2. 打开「高级」→「环境变量」；" + Environment.NewLine
                       + "3. 在「系统变量」中选中 Path → 编辑 → 删除上面列出的条目；" + Environment.NewLine
                       + "4. 回到这里点「已删除，重新检测」。",
                TextWrapping = TextWrapping.Wrap
            });

            panel.Children.Add(new TextBlock
            {
                Text = "提示：修改系统变量需要管理员权限；本程序不会替你修改系统级环境变量。",
                FontSize = 12,
                Opacity = 0.7,
                TextWrapping = TextWrapping.Wrap
            });

            var dialog = new ContentDialog
            {
                Title = "系统 PATH 中存在冲突",
                Content = panel,
                PrimaryButtonText = "已删除，重新检测",
                CloseButtonText = "取消切换",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = xamlRoot
            };

            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return false;
            }
        }
    }
}
