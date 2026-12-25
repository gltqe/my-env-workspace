using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.ViewModels;

/// <summary>快捷启动管理对话框中的一个已安装服务选项。</summary>
public sealed partial class QuickLaunchOptionItem : ObservableObject
{
    public QuickLaunchOptionItem(InstalledService model, bool isSelected)
    {
        Model = model;
        IsSelected = isSelected;
    }

    public InstalledService Model { get; }

    public string DisplayName => ComponentCatalog.Find(Model.ServiceId)?.DisplayName ?? Model.ServiceId;

    public string Subtitle => $"{Model.Version} · 端口 {Model.Port}";

    public string Glyph => ComponentCatalog.Find(Model.ServiceId)?.Glyph ?? "\uE9F9";

    public string IconSource => ComponentCatalog.Find(Model.ServiceId)?.IconSource ?? string.Empty;

    public Visibility IconImageVisibility =>
        ComponentIcon.HasAsset(IconSource) ? Visibility.Visible : Visibility.Collapsed;

    public Visibility IconGlyphVisibility =>
        ComponentIcon.HasAsset(IconSource) ? Visibility.Collapsed : Visibility.Visible;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}
