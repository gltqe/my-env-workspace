using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyEnv.Models;
using MyEnv.ViewModels;

namespace MyEnv.Dialogs;

/// <summary>
/// 快捷启动管理对话框：列出所有已安装的服务实例，勾选需要固定在概览页“快捷启动”中的项。
/// 保存后由调用方写入设置并刷新概览页。
/// </summary>
public sealed partial class QuickLaunchDialog : ContentDialog
{
    public ObservableCollection<QuickLaunchOptionItem> Options { get; } = [];

    public QuickLaunchDialog(IReadOnlyList<InstalledService> services, IReadOnlyCollection<string> selectedIds)
    {
        InitializeComponent();

        var selected = new HashSet<string>(selectedIds, StringComparer.OrdinalIgnoreCase);
        foreach (var service in services)
        {
            Options.Add(new QuickLaunchOptionItem(service, selected.Contains(service.Id)));
        }

        var hasServices = Options.Count > 0;
        EmptyText.Visibility = hasServices ? Visibility.Collapsed : Visibility.Visible;
        OptionsScroll.Visibility = hasServices ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>按当前勾选状态返回要保存的服务记录 Id 列表。</summary>
    public IReadOnlyList<string> GetSelectedServiceIds() =>
        Options.Where(option => option.IsSelected).Select(option => option.Model.Id).ToList();
}
