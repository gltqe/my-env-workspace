using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services;

namespace MyEnv.Dialogs;

/// <summary>
/// 某一个 MySQL 版本专属的初始化设置对话框。
/// 两种用法共用同一套输入：
/// 1. 版本行内的“设置”按钮：只保存设置，主按钮显示“保存设置”；
/// 2. 首次安装（该版本还没有保存设置）：主按钮显示“开始安装”，确认后立即安装。
/// 任务开始后选项会被安装任务捕获，之后再修改其他版本不会影响正在下载的安装。
/// </summary>
public sealed partial class MySqlInstallSettingsDialog : ContentDialog
{
    private readonly bool _requiresInitialization;

    /// <param name="settingsOnly">true 表示只保存设置，不立即开始安装。</param>
    /// <param name="portWarning">端口冲突等提示；为空时不显示。</param>
    public MySqlInstallSettingsDialog(
        string displayName,
        string version,
        bool requiresInitialization,
        MySqlSetupDraftSnapshot draft,
        int? suggestedPort,
        bool settingsOnly = false,
        string? portWarning = null)
    {
        InitializeComponent();

        _requiresInitialization = requiresInitialization;
        PrimaryButtonText = settingsOnly ? "保存设置" : "开始安装";

        VersionText.Text = $"{displayName} {version}";
        IntroText.Text = settingsOnly
            ? "这些设置只用于 MySQL " + version + "，会按版本单独保存；点击安装时直接使用，不再重复询问。"
            : requiresInitialization
                ? "这些设置只用于 MySQL " + version + "，并按版本单独保存，不会影响其他版本。"
                : "检测到该目录已有 data 数据目录，root 密码和连接范围会沿用原实例，这里只需要确认端口。";

        PortWarningText.Text = portWarning ?? string.Empty;
        PortWarningText.Visibility = string.IsNullOrWhiteSpace(portWarning)
            ? Visibility.Collapsed
            : Visibility.Visible;

        // 该版本保存过设置时，把保存时间和摘要直接写在对话框顶部。
        // 这样重开设置时能一眼确认“内容还在”，而不是只靠输入框里的值去猜。
        if (draft.Exists)
        {
            SavedHintText.Text = BuildSavedHint(draft);
            SavedHintText.Visibility = Visibility.Visible;
        }

        // 端口优先使用该版本草稿里保存的值；页面已在草稿端口被占用时换成新的空闲端口。
        PortNumberBox.Value = suggestedPort is int port ? port : double.NaN;
        PortHintText.Text = suggestedPort is int
            ? draft.Exists && draft.Port == suggestedPort
                ? $"这是该版本保存的端口 {suggestedPort}，可以修改；清空后安装时会自动分配。"
                : $"已为 MySQL {version} 预选端口 {suggestedPort}，可以修改；清空后安装时会自动分配。"
            : "清空或留空时，安装会从 3306 开始自动寻找空闲端口。";

        if (requiresInitialization)
        {
            PasswordBox.Password = draft.RootPassword;
            ConfirmPasswordBox.Password = draft.RootPassword;
            ScopeRadioButtons.SelectedIndex =
                draft.RootAccessScope == MySqlRootAccessScope.AnyHost ? 1 : 0;
        }
        else
        {
            CredentialPanel.Visibility = Visibility.Collapsed;
            ScopePanel.Visibility = Visibility.Collapsed;
        }

        // 已有 data 时密码和连接范围不会生效，但草稿里保存的值需要原样带回，
        // 否则确认端口会把该版本之前保存的密码和远程访问设置清掉。
        Password = draft.RootPassword;
        RootAccessScope = requiresInitialization
            ? (draft.RootAccessScope == MySqlRootAccessScope.AnyHost
                ? MySqlRootAccessScope.AnyHost
                : MySqlRootAccessScope.LocalOnly)
            : draft.RootAccessScope;
    }

    /// <summary>把草稿内容拼成一行摘要，显示在对话框顶部。</summary>
    private static string BuildSavedHint(MySqlSetupDraftSnapshot draft)
    {
        var savedAt = draft.UpdatedAt is DateTimeOffset time
            ? $"保存于 {time.ToLocalTime():yyyy-MM-dd HH:mm}"
            : "已保存";
        var port = draft.Port is int value ? $"端口 {value}" : "端口自动分配";
        var scope = draft.RootAccessScope == MySqlRootAccessScope.AnyHost
            ? "允许任意主机"
            : "仅本机";
        var password = draft.HasPassword ? "root 密码已保存" : "未保存 root 密码";
        return $"已载入设置：{port} · {scope} · {password}（{savedAt}）。";
    }

    /// <summary>确认后的端口；null 表示由安装器自动分配。</summary>
    public int? Port { get; private set; }

    /// <summary>确认后的 root 密码；为空表示需要在安装流程中生成默认密码。</summary>
    public string Password { get; private set; } = string.Empty;

    /// <summary>确认后的连接来源范围。</summary>
    public MySqlRootAccessScope RootAccessScope { get; private set; } = MySqlRootAccessScope.LocalOnly;

    private void Dialog_PrimaryButtonClick(
        ContentDialog sender,
        ContentDialogButtonClickEventArgs args)
    {
        if (!TryReadPort(out var port, out var error))
        {
            args.Cancel = true;
            ShowError(error);
            return;
        }

        if (_requiresInitialization)
        {
            var password = PasswordBox.Password;
            var confirmation = ConfirmPasswordBox.Password;

            // 两个框都留空表示自动生成；只填一个通常是输到一半，明确提示用户。
            if (string.IsNullOrEmpty(password) && !string.IsNullOrEmpty(confirmation))
            {
                args.Cancel = true;
                ShowError("root 密码为空，但确认密码不为空。请清空确认密码以自动生成密码。");
                return;
            }

            if (!string.IsNullOrEmpty(password) &&
                !string.Equals(password, confirmation, StringComparison.Ordinal))
            {
                args.Cancel = true;
                ShowError("两次输入的 root 密码不一致。");
                return;
            }

            if (!string.IsNullOrEmpty(password))
            {
                var validationError = MySqlService.ValidatePassword(password);
                if (validationError is not null)
                {
                    args.Cancel = true;
                    ShowError(validationError);
                    return;
                }
            }

            Password = password;
            RootAccessScope = ScopeRadioButtons.SelectedIndex == 1
                ? MySqlRootAccessScope.AnyHost
                : MySqlRootAccessScope.LocalOnly;
        }

        Port = port;
        HideError();
    }

    /// <summary>读取端口输入；留空返回 null，非整数或超出范围时返回错误。</summary>
    private bool TryReadPort(out int? port, out string error)
    {
        port = null;
        error = string.Empty;

        var value = PortNumberBox.Value;
        if (double.IsNaN(value))
        {
            return true;
        }

        if (value != Math.Floor(value))
        {
            error = "端口必须是整数。";
            return false;
        }

        var rounded = Math.Round(value);
        if (rounded is < AppConstants.MinTcpPort or > AppConstants.MaxTcpPort)
        {
            error = $"端口必须在 {AppConstants.MinTcpPort} 到 {AppConstants.MaxTcpPort} 之间。";
            return false;
        }

        port = (int)rounded;
        return true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;

        // 顶部虽然是默认可见区域，但用户可能已经向下滚动到密码输入框；
        // 主动把错误提示滚入视野，保证提示完整显示而不是只露出一部分。
        ErrorText.StartBringIntoView();
    }

    private void HideError()
    {
        ErrorText.Text = string.Empty;
        ErrorText.Visibility = Visibility.Collapsed;
    }
}
