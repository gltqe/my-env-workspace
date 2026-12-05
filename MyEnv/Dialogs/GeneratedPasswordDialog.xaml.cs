using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyEnv.Core;
using Windows.ApplicationModel.DataTransfer;

namespace MyEnv.Dialogs;

/// <summary>
/// 自动生成数据库管理员密码后的确认框。
/// 安装前必须把密码明确展示给用户：主按钮会先复制密码再继续，复制失败时保持弹窗打开，
/// 避免用户既没有复制成功、又看不到密码。
/// </summary>
public sealed partial class GeneratedPasswordDialog : ContentDialog
{
    /// <param name="productName">组件显示名，例如 MySQL、PostgreSQL。</param>
    /// <param name="accountLabel">账号标签，例如 root、postgres。</param>
    public GeneratedPasswordDialog(
        string productName,
        string version,
        string password,
        string accountLabel = "root")
    {
        InitializeComponent();

        Password = password;
        Title = $"{productName} {accountLabel} 密码已生成";
        HeadlineText.Text = $"{productName} {version} 将使用下面的 {accountLabel} 密码";
        PasswordTextBox.Text = password;
        SavedHintText.Text =
            $"密码会加密保存在安装目录内，下次安装同一版本时自动恢复；"
            + $"忘记后只能重新初始化数据目录，请妥善保存。";
    }

    public string Password { get; }

    private void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (TryCopyPassword(out var error))
        {
            ShowStatus("已复制到剪贴板。", isError: false);
        }
        else
        {
            ShowStatus(error, isError: true);
        }
    }

    private void GeneratedPasswordDialog_PrimaryButtonClick(
        ContentDialog sender,
        ContentDialogButtonClickEventArgs args)
    {
        if (TryCopyPassword(out var error))
        {
            return;
        }

        args.Cancel = true;
        ShowStatus(error, isError: true);
        PasswordTextBox.SelectAll();
        PasswordTextBox.Focus(FocusState.Programmatic);
    }

    /// <summary>把密码以纯文本写入剪贴板，并让系统立即接管内容。</summary>
    private bool TryCopyPassword(out string error)
    {
        error = string.Empty;
        try
        {
            var package = new DataPackage();
            package.SetText(Password);
            Clipboard.SetContent(package);
            Clipboard.Flush();
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"复制数据库密码失败：{ex.Message}");
            error = "复制失败，请手动选中密码后按 Ctrl+C。";
            return false;
        }
    }

    /// <summary>显示复制结果：成功用绿色，失败用错误色，一眼区分两种状态。</summary>
    private void ShowStatus(string message, bool isError)
    {
        StatusText.Text = message;
        StatusText.Foreground = ThemeBrushes.Resolve(
            StatusText,
            isError ? ThemeBrushes.StatusCriticalBrush : ThemeBrushes.StatusSuccessBrush);
        StatusText.Visibility = Visibility.Visible;
    }
}
