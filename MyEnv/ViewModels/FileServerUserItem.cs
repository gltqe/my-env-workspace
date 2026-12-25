using Microsoft.UI.Xaml;
using MyEnv.Models;
using MyEnv.Services.FileServers;

namespace MyEnv.ViewModels;

/// <summary>
/// 文件服务器用户管理对话框左侧列表的一项。
/// 只负责把用户模型转换为界面显示文案，不直接修改模型。
/// </summary>
public sealed class FileServerUserItem
{
    public FileServerUserItem(FileServerUser model)
    {
        Model = model;
    }

    public FileServerUser Model { get; }

    public string Username => Model.Username;

    /// <summary>是否内置管理员账号（不允许改名和删除）。</summary>
    public bool IsAdmin => FileServerUtils.IsProtectedAdmin(Model.Username);

    public Visibility AdminBadgeVisibility => IsAdmin ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>列表项副标题：根目录、读写权限、启用状态一览。</summary>
    public string SummaryText =>
        $"根目录 {Model.RootDirectory} · {(Model.CanWrite ? "读写" : "只读")} · {(Model.Enabled ? "启用" : "停用")}";

    /// <summary>停用账号在列表里显示为次要色，便于和启用账号区分。</summary>
    public double ItemOpacity => Model.Enabled ? 1.0 : 0.62;
}
