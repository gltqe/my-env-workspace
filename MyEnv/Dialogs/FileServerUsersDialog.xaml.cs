using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services.FileServers;

namespace MyEnv.Dialogs;

/// <summary>
/// 文件服务器用户管理对话框（FTP / WebDAV 共用）：
/// 左侧账号列表，右侧编辑用户名、密码、用户根目录、读写权限与启用状态。
/// 保存 / 删除会直接写入配置文件；服务端每次登录都会重新读取当前配置，因此新登录立即生效。
/// </summary>
public sealed partial class FileServerUsersDialog : ContentDialog
{
    private readonly IFileServerService _service;

    /// <summary>当前正在编辑的原用户名；null 表示正在新增账号。</summary>
    private string? _editingOriginalUsername;

    public FileServerUsersDialog(IFileServerService service)
    {
        InitializeComponent();

        _service = service;
        Title = $"{service.ProtocolName} 用户管理";
        IntroText.Text =
            $"管理 {service.ProtocolName} 的登录账号与权限。密码以明文保存在配置文件 {service.ConfigPath} 中"
            + "（FTP / HTTP Basic 认证需要明文校验），请不要把配置文件分享给他人。";

        ReloadUsers(selectUsername: null);
        ClearEditor();
    }

    private void ReloadUsers(string? selectUsername)
    {
        var users = _service.GetUsers();
        UsersList.Items.Clear();
        ListViewItem? target = null;
        foreach (var user in users)
        {
            var mode = user.CanWrite ? "读写" : "只读";
            var state = user.Enabled ? "启用" : "停用";
            var item = new ListViewItem
            {
                Content = $"{user.Username}  ·  根目录 {user.RootDirectory}  ·  {mode}  ·  {state}",
                Tag = user
            };
            UsersList.Items.Add(item);
            if (selectUsername is not null &&
                user.Username.Equals(selectUsername, StringComparison.OrdinalIgnoreCase))
            {
                target = item;
            }
        }

        UsersList.SelectedItem = target ?? UsersList.Items.FirstOrDefault();
    }

    private void UsersList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (UsersList.SelectedItem is ListViewItem { Tag: FileServerUser user })
        {
            LoadEditor(user);
        }
        else
        {
            ClearEditor();
        }
    }

    private void LoadEditor(FileServerUser user)
    {
        _editingOriginalUsername = user.Username;
        UsernameTextBox.Text = user.Username;
        PasswordTextBox.Text = user.Password;
        UserRootTextBox.Text = user.RootDirectory;
        CanWriteCheckBox.IsChecked = user.CanWrite;
        EnabledCheckBox.IsChecked = user.Enabled;

        // 内置管理员不允许改名，避免启用改名后绕过“禁止删除 admin”的保护。
        UsernameTextBox.IsEnabled = !FileServerUtils.IsProtectedAdmin(user.Username);
        DeleteUserButton_Known.IsEnabled = !FileServerUtils.IsProtectedAdmin(user.Username);
    }

    private void ClearEditor()
    {
        _editingOriginalUsername = null;
        UsernameTextBox.Text = string.Empty;
        UsernameTextBox.IsEnabled = true;
        PasswordTextBox.Text = string.Empty;
        UserRootTextBox.Text = FileServerDefaults.DefaultUserRootDirectory;
        CanWriteCheckBox.IsChecked = true;
        EnabledCheckBox.IsChecked = true;
        DeleteUserButton_Known.IsEnabled = false;
    }

    private void NewUserButton_Click(object sender, RoutedEventArgs e)
    {
        UsersList.SelectedItem = null;
        ClearEditor();
        UsernameTextBox.Focus(FocusState.Programmatic);
        ShowStatus("正在新增账号，填写后点击“保存账号”。", isError: false);
    }

    private void SaveUserButton_Click(object sender, RoutedEventArgs e)
    {
        var user = new FileServerUser
        {
            Username = UsernameTextBox.Text,
            Password = PasswordTextBox.Text,
            RootDirectory = UserRootTextBox.Text,
            CanWrite = CanWriteCheckBox.IsChecked == true,
            Enabled = EnabledCheckBox.IsChecked == true
        };

        try
        {
            if (_editingOriginalUsername is null)
            {
                _service.AddUser(user);
                ReloadUsers(user.Username.Trim());
                ShowStatus($"已新增账号 {user.Username.Trim()}。", isError: false);
            }
            else
            {
                var original = _editingOriginalUsername;
                if (FileServerUtils.IsProtectedAdmin(original))
                {
                    user.Username = FileServerDefaults.DefaultUsername;
                }

                _service.UpdateUser(original, user);
                ReloadUsers(user.Username.Trim());
                ShowStatus($"已保存账号 {user.Username.Trim()}。", isError: false);
            }
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, isError: true);
        }
    }

    private void DeleteUserButton_Click(object sender, RoutedEventArgs e)
    {
        if (_editingOriginalUsername is null)
        {
            ShowStatus("请先在左侧选择一个账号。", isError: true);
            return;
        }

        var username = _editingOriginalUsername;
        try
        {
            _service.RemoveUser(username);
            ReloadUsers(selectUsername: null);
            ShowStatus($"已删除账号 {username}。", isError: false);
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, isError: true);
        }
    }

    private void ShowStatus(string message, bool isError)
    {
        StatusText.Text = message;
        StatusText.Foreground = ThemeBrushes.Resolve(
            StatusText,
            isError ? ThemeBrushes.StatusCriticalBrush : ThemeBrushes.StatusSuccessBrush);
        StatusText.Visibility = Visibility.Visible;
    }
}
