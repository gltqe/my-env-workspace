using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyEnv.Core;
using Windows.ApplicationModel.DataTransfer;

namespace MyEnv.Dialogs;

/// <summary>
/// 自动生成 MySQL root 密码后的确认框。
/// 安装前必须把密码明确展示给用户：主按钮会先复制密码再继续，复制失败时保持弹窗打开，
/// 避免用户既没有复制成功、又看不到密码。
/// </summary>
public sealed partial class GeneratedPasswordDialog : ContentDialog
{
    public GeneratedPasswordDialog(string version, string password)
    {
        InitializeComponent();

        Password = password;
        HeadlineText.Text = $"MySQL {version} 将使用下面的 root 密码";
        PasswordTextBox.Text = password;
    }

    public string Password { get; }

    private void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (TryCopyPassword(out var error))
        {
            ShowStatus("已复制到剪贴板。");
        }
        else
        {
            ShowStatus(error);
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
        ShowStatus(error);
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
            AppLog.Warn($"复制 MySQL root 密码失败：{ex.Message}");
            error = "复制失败，请手动选中密码后按 Ctrl+C。";
            return false;
        }
    }

    private void ShowStatus(string message)
    {
        StatusText.Text = message;
        StatusText.Visibility = Visibility.Visible;
    }
}
