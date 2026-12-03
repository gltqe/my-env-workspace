using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using MyEnv.Services.ConfigEditing;

namespace MyEnv.ViewModels;

/// <summary>配置编辑器左侧文件列表中的一项。</summary>
public sealed partial class ConfigFileItem : ObservableObject
{
    public ConfigFileItem(ConfigFileEntry entry)
    {
        FilePath = entry.FilePath;
        DisplayPath = entry.DisplayPath;
        IsMain = entry.IsMain;
        IsLoaded = entry.IsLoaded;
    }

    public string FilePath { get; }

    public string FileName => Path.GetFileName(FilePath);

    /// <summary>相对安装目录的路径；文件在安装目录外时是绝对路径。</summary>
    public string DisplayPath { get; }

    public bool IsMain { get; }

    /// <summary>Nginx 当前是否会读取这个文件（主配置和 include 引用到的文件为 true）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoadedIconVisibility))]
    [NotifyPropertyChangedFor(nameof(UnloadedIconVisibility))]
    [NotifyPropertyChangedFor(nameof(UnloadedBadgeVisibility))]
    public partial bool IsLoaded { get; set; }

    /// <summary>Window 的 XAML 里不能使用转换器资源，这里直接给出各种徽标 / 图标的可见性。</summary>
    public Visibility MainBadgeVisibility =>
        IsMain ? Visibility.Visible : Visibility.Collapsed;

    public Visibility LoadedIconVisibility =>
        IsLoaded ? Visibility.Visible : Visibility.Collapsed;

    public Visibility UnloadedIconVisibility =>
        IsLoaded ? Visibility.Collapsed : Visibility.Visible;

    public Visibility UnloadedBadgeVisibility =>
        IsLoaded ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>是否存在未保存的修改；为 true 时列表里显示彩色圆点。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DirtyDotVisibility))]
    public partial bool IsDirty { get; set; }

    public Visibility DirtyDotVisibility =>
        IsDirty ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// 刷新扫描结果时原地更新列表项，避免清空重建成新对象导致整列闪烁、选中项丢失。
    /// 目前只有“是否被 include 加载”会随配置变化。
    /// </summary>
    public void UpdateFrom(ConfigFileEntry entry) => IsLoaded = entry.IsLoaded;
}
