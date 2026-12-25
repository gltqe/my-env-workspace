using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services.FileServers;
using MyEnv.ViewModels;

namespace MyEnv.Dialogs;

/// <summary>
/// 文件服务器用户管理对话框（FTP / WebDAV 共用）：
/// 左侧是账号列表，右侧编辑用户名、密码、用户根目录、读写权限与启用状态。
/// 打开时默认选中第一个账号并立即加载到右侧编辑区；保存 / 删除直接写入配置文件，
/// 服务端每次登录都会重新读取配置，因此新登录会话即时生效。
/// </summary>
public sealed partial class FileServerUsersDialog : ContentDialog
{
    private readonly IFileServerService _service;

    private string? _editingOriginalUsername;
    private string? _previousUsernameBeforeNew;
    private bool _isNewMode;
    private bool _suppressSelectionChanged;

    /// <summary>左侧账号列表数据源。</summary>
    public ObservableCollection<FileServerUserItem> Users { get; } = [];

    public FileServerUsersDialog(IFileServerService service)
    {
        InitializeComponent();

        _service = service;
        Title = $"{service.ProtocolName} 用户管理";
        IntroText.Text =
            $"管理 {service.ProtocolName} 的登录账号与权限，账号改动会保存到 {service.ConfigPath}。";

        // 打开后直接选中并加载第一个账号（默认是 admin），右侧密码等信息立即可见。
        ReloadUsers(selectUsername: null);
    }

    /// <summary>
    /// 重新加载左侧列表，并选中指定账号（不存在时退回第一个账号）。
    /// 选中后立即把账号加载到右侧编辑区，避免出现“列表选中了但编辑区为空”的状态。
    /// </summary>
    private void ReloadUsers(string? selectUsername)
    {
        _suppressSelectionChanged = true;
        Users.Clear();
        foreach (var user in _service.GetUsers())
        {
            Users.Add(new FileServerUserItem(user));
        }

        FileServerUserItem? target = null;
        if (!string.IsNullOrWhiteSpace(selectUsername))
        {
            target = Users.FirstOrDefault(item =>
                item.Username.Equals(selectUsername, StringComparison.OrdinalIgnoreCase));
        }

        target ??= Users.FirstOrDefault();
        _suppressSelectionChanged = false;

        if (target is not null)
        {
            UsersList.SelectedItem = target;
            LoadEditor(target.Model);
        }
        else
        {
            UsersList.SelectedItem = null;
            EnterNewUserMode(showStatus: false);
        }
    }

    private void UsersList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionChanged)
        {
            return;
        }

        if (UsersList.SelectedItem is FileServerUserItem item)
        {
            LoadEditor(item.Model);
        }
        else if (!_isNewMode)
        {
            EnterNewUserMode(showStatus: false);
        }
    }

    /// <summary>把已有账号加载到右侧编辑区。</summary>
    private void LoadEditor(FileServerUser user)
    {
        _isNewMode = false;
        _editingOriginalUsername = user.Username;

        var isAdmin = FileServerUtils.IsProtectedAdmin(user.Username);
        EditorTitleText.Text = "编辑账号";
        EditorSubtitleText.Text = isAdmin
            ? "内置管理员账号：不允许改名和删除。"
            : "修改账号信息后点击“保存账号”，新登录会话即时生效。";

        UsernameTextBox.Text = user.Username;
        // 内置管理员不允许改名，避免启用改名后绕过“禁止删除 admin”的保护。
        UsernameTextBox.IsEnabled = !isAdmin;
        PasswordTextBox.Text = user.Password;
        UserRootTextBox.Text = user.RootDirectory;
        CanWriteCheckBox.IsChecked = user.CanWrite;
        EnabledCheckBox.IsChecked = user.Enabled;

        SaveUserButton.Content = "保存更改";
        DeleteUserButton.IsEnabled = !isAdmin;
        CancelNewButton.Visibility = Visibility.Collapsed;
    }

    /// <summary>切换到“新增账号”模式：清空编辑区、取消列表选中。</summary>
    private void EnterNewUserMode(bool showStatus)
    {
        _isNewMode = true;
        _editingOriginalUsername = null;

        _suppressSelectionChanged = true;
        UsersList.SelectedItem = null;
        _suppressSelectionChanged = false;

        EditorTitleText.Text = "新增账号";
        EditorSubtitleText.Text = "填写账号信息后点击“保存账号”。";

        UsernameTextBox.Text = string.Empty;
        UsernameTextBox.IsEnabled = true;
        PasswordTextBox.Text = string.Empty;
        UserRootTextBox.Text = FileServerDefaults.DefaultUserRootDirectory;
        CanWriteCheckBox.IsChecked = true;
        EnabledCheckBox.IsChecked = true;

        SaveUserButton.Content = "保存账号";
        DeleteUserButton.IsEnabled = false;
        CancelNewButton.Visibility = Visibility.Visible;

        if (showStatus)
        {
            ShowStatus("正在新增账号，填写后点击“保存账号”。", isError: false);
            UsernameTextBox.Focus(FocusState.Programmatic);
        }
    }

    private void NewUserButton_Click(object sender, RoutedEventArgs e)
    {
        _previousUsernameBeforeNew = _editingOriginalUsername;
        EnterNewUserMode(showStatus: true);
    }

    private void CancelNewButton_Click(object sender, RoutedEventArgs e)
    {
        ReloadUsers(_previousUsernameBeforeNew);
        ShowStatus("已取消新增账号。", isError: false);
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
            if (_isNewMode || _editingOriginalUsername is null)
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
            // 保存失败时保留当前输入，方便用户直接修正。
            ShowStatus(ex.Message, isError: true);
        }
    }

    private void DeleteUserButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isNewMode || _editingOriginalUsername is null)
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
