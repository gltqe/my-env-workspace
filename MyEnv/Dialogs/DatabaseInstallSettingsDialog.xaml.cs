using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyEnv.Core;

namespace MyEnv.Dialogs;

/// <summary>
/// 数据库安装设置对话框的上下文。
/// MySQL 和 PostgreSQL 的初始化选项结构几乎一样（端口、管理员密码、连接范围），
/// 把差异（账号名、默认端口、范围说明、密码校验）放在这里，界面本身只维护一份。
/// </summary>
public sealed record DatabaseInstallDialogContext(
    string DisplayName,
    string Version,
    bool RequiresInitialization,
    int? SavedPort,
    string SavedPassword,
    bool SavedAllowsAnyHost,
    string? SavedHint,
    int? SuggestedPort,
    bool SettingsOnly,
    string? PortWarning,
    int DefaultPort,
    string AccountLabel,
    string AnyHostDescription,
    string AnyHostHint,
    bool ShowSuperUserNameEditor = false,
    string SuperUserName = "",
    Func<string?, string?>? ValidateSuperUserName = null);

/// <summary>
/// 数据库某个版本专属的初始化设置对话框（MySQL / PostgreSQL 共用）。
/// 两种用法：
/// 1. 版本行内的“设置”按钮：只保存设置，主按钮显示“保存设置”；
/// 2. 首次安装（该版本还没有保存设置）：主按钮显示“开始安装”，确认后立即安装。
/// 任务开始后选项会被安装任务捕获，之后再修改其他版本不会影响正在下载的安装。
/// </summary>
public sealed partial class DatabaseInstallSettingsDialog : ContentDialog
{
    /// <summary>
    /// 对话框标题、按钮区和窗口上下边距预留的高度（像素）。
    /// 内容区最大高度 = 窗口高度 - 该值，保证整个对话框不会被窗口裁掉。
    /// </summary>
    private const double DialogChromeReservedHeight = 240;

    /// <summary>内容区允许的最小高度，窗口极矮时也不至于把输入区压到完全不可用。</summary>
    private const double DialogContentMinHeight = 160;

    private readonly DatabaseInstallDialogContext _context;
    private readonly Func<string?, string?> _validatePassword;

    /// <summary>对话框所在的 XamlRoot，用来监听窗口尺寸变化；关闭时据此解除订阅。</summary>
    private XamlRoot? _xamlRoot;

    /// <param name="context">组件差异和已保存设置。</param>
    /// <param name="validatePassword">密码校验委托；返回 null 表示通过。</param>
    public DatabaseInstallSettingsDialog(
        DatabaseInstallDialogContext context,
        Func<string?, string?> validatePassword)
    {
        InitializeComponent();

        _context = context;
        _validatePassword = validatePassword;

        // 窗口高度变化时要同步调整内容区高度，让内容出现滚动条而不是被裁掉。
        Loaded += Dialog_Loaded;
        Closed += Dialog_Closed;

        Title = $"{context.DisplayName} 初始化设置";
        PrimaryButtonText = context.SettingsOnly ? "保存设置" : "开始安装";

        VersionText.Text = $"{context.DisplayName} {context.Version}";
        IntroText.Text = context.SettingsOnly
            ? $"这些设置只用于 {context.DisplayName} {context.Version}，会按版本单独保存；"
              + "点击安装时直接使用，不再重复询问。"
            : context.RequiresInitialization
                ? $"这些设置只用于 {context.DisplayName} {context.Version}，并按版本单独保存，不会影响其他版本。"
                : $"检测到该目录已有 data 数据目录，{context.AccountLabel}密码和连接范围会沿用原实例，"
                  + "这里只需要确认端口和超级用户名。";

        PortWarningText.Text = context.PortWarning ?? string.Empty;
        PortWarningText.Visibility = string.IsNullOrWhiteSpace(context.PortWarning)
            ? Visibility.Collapsed
            : Visibility.Visible;

        // 该版本保存过设置时，把保存时间和摘要直接写在对话框顶部。
        // 这样重开设置时能一眼确认“内容还在”，而不是只靠输入框里的值去猜。
        if (!string.IsNullOrWhiteSpace(context.SavedHint))
        {
            SavedHintText.Text = context.SavedHint;
            SavedHintText.Visibility = Visibility.Visible;
        }

        // 端口优先使用该版本草稿里保存的值；页面已在草稿端口被占用时换成新的空闲端口。
        PortNumberBox.Value = context.SuggestedPort is int port ? port : double.NaN;
        PortHintText.Text = context.SuggestedPort is int
            ? context.SavedPort == context.SuggestedPort
                ? $"这是该版本保存的端口 {context.SuggestedPort}，可以修改；清空后安装时会自动分配。"
                : $"已为 {context.DisplayName} {context.Version} 预选端口 {context.SuggestedPort}，"
                  + "可以修改；清空后安装时会自动分配。"
            : $"清空或留空时，安装会从 {context.DefaultPort} 开始自动寻找空闲端口。";

        PasswordBox.Header = $"{context.AccountLabel} 密码（可选）";
        ConfirmPasswordBox.Header = "确认密码";
        PasswordHintText.Text =
            $"留空时会在安装前生成 16 位随机密码并弹窗显示；密码使用 Windows DPAPI 加密保存在安装目录内，"
            + $"安装后可在服务页点击“{context.AccountLabel} 密码”查看或修改。"
            + "密码从未保存过时，忘记后只能重新初始化数据目录。";

        ScopeAnyHostRadioButton.Content =
            $"任意主机（{context.AnyHostDescription}）";
        ScopeHintText.Text = context.AnyHostHint;

        // PostgreSQL 的超级用户名可以自定义；MySQL 固定使用 root，不显示这个区域。
        if (context.ShowSuperUserNameEditor)
        {
            SuperUserNamePanel.Visibility = Visibility.Visible;
            SuperUserNameTextBox.Text = context.SuperUserName;
            SuperUserNameHintText.Text = context.RequiresInitialization
                ? "首次初始化时创建的管理员账号名，默认 postgres。"
                  + "只能使用小写字母、数字和下划线，且不能以数字开头。"
                : "已有 data 目录不会重新初始化；请填写该实例实际使用的超级用户名，默认 postgres。"
                  + "填写错误会导致密码等管理操作无法连接数据库。";
        }
        else
        {
            SuperUserNamePanel.Visibility = Visibility.Collapsed;
        }

        if (context.RequiresInitialization)
        {
            PasswordBox.Password = context.SavedPassword;
            ConfirmPasswordBox.Password = context.SavedPassword;
            ScopeRadioButtons.SelectedIndex = context.SavedAllowsAnyHost ? 1 : 0;
        }
        else
        {
            CredentialPanel.Visibility = Visibility.Collapsed;
            ScopePanel.Visibility = Visibility.Collapsed;
        }

        // 已有 data 时密码和连接范围不会生效，但草稿里保存的值需要原样带回，
        // 否则确认端口会把该版本之前保存的密码和远程访问设置清掉。
        Password = context.SavedPassword;
        AllowAnyHost = context.SavedAllowsAnyHost;
    }

    /// <summary>确认后的端口；null 表示由安装器自动分配。</summary>
    public int? Port { get; private set; }

    /// <summary>
    /// 确认后的超级用户名。只在 PostgreSQL 对话框中显示；留空时由服务层
    /// 规范成默认的 postgres。MySQL 始终为空。
    /// </summary>
    public string SuperUserName { get; private set; } = string.Empty;

    /// <summary>确认后的管理员密码；为空表示需要在安装流程中生成默认密码。</summary>
    public string Password { get; private set; } = string.Empty;

    /// <summary>确认后是否允许任意主机连接。</summary>
    public bool AllowAnyHost { get; private set; }

    /// <summary>
    /// 对话框加载完成后限制内容区高度。
    /// ContentDialog 默认模板的内容滚动是禁用的，内容比窗口高时底部会被直接裁掉，
    /// 限制高度后由 XAML 里的 ScrollViewer 负责滚动。
    /// </summary>
    private void Dialog_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateContentMaxHeight();

        // 对话框显示期间窗口可能被缩放，内容区高度需要跟着窗口一起变化。
        // 先减后加，避免 Loaded 多次触发时重复订阅。
        _xamlRoot = XamlRoot;
        if (_xamlRoot is not null)
        {
            _xamlRoot.Changed -= XamlRoot_Changed;
            _xamlRoot.Changed += XamlRoot_Changed;
        }
    }

    private void Dialog_Closed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        // 对话框关闭后解除订阅，避免 XamlRoot 继续持有已关闭对话框的引用。
        if (_xamlRoot is not null)
        {
            _xamlRoot.Changed -= XamlRoot_Changed;
            _xamlRoot = null;
        }
    }

    private void XamlRoot_Changed(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        UpdateContentMaxHeight();
    }

    /// <summary>按窗口高度计算内容区最大高度，超出部分交给 ScrollViewer 滚动。</summary>
    private void UpdateContentMaxHeight()
    {
        var windowHeight = XamlRoot?.Size.Height ?? 0;
        if (windowHeight <= 0)
        {
            // 拿不到窗口尺寸时不额外限制，保持默认行为。
            DialogContentScrollViewer.ClearValue(FrameworkElement.MaxHeightProperty);
            return;
        }

        DialogContentScrollViewer.MaxHeight = Math.Max(
            DialogContentMinHeight,
            windowHeight - DialogChromeReservedHeight);
    }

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

        if (_context.ShowSuperUserNameEditor)
        {
            var superUserName = SuperUserNameTextBox.Text.Trim();
            if (_context.ValidateSuperUserName?.Invoke(superUserName) is string userNameError)
            {
                args.Cancel = true;
                ShowError(userNameError);
                return;
            }

            SuperUserName = superUserName;
        }

        if (_context.RequiresInitialization)
        {
            var password = PasswordBox.Password;
            var confirmation = ConfirmPasswordBox.Password;

            // 两个框都留空表示自动生成；只填一个通常是输到一半，明确提示用户。
            if (string.IsNullOrEmpty(password) && !string.IsNullOrEmpty(confirmation))
            {
                args.Cancel = true;
                ShowError($"{_context.AccountLabel} 密码为空，但确认密码不为空。"
                          + "请清空确认密码以自动生成密码。");
                return;
            }

            if (!string.IsNullOrEmpty(password) &&
                !string.Equals(password, confirmation, StringComparison.Ordinal))
            {
                args.Cancel = true;
                ShowError($"两次输入的 {_context.AccountLabel} 密码不一致。");
                return;
            }

            if (!string.IsNullOrEmpty(password))
            {
                var validationError = _validatePassword(password);
                if (validationError is not null)
                {
                    args.Cancel = true;
                    ShowError(validationError);
                    return;
                }
            }

            Password = password;
            AllowAnyHost = ScopeRadioButtons.SelectedIndex == 1;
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