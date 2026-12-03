using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.ViewModels;

/// <summary>设置页“菜单”分类中的一行：控制某个服务 / 语言是否显示以及排序。</summary>
public sealed partial class MenuSettingItem : ObservableObject
{
    public MenuSettingItem(ComponentDefinition definition, bool isEnabled)
    {
        Definition = definition;
        IsEnabled = isEnabled;
    }

    public ComponentDefinition Definition { get; }

    public string Id => Definition.Id;

    public string DisplayName => Definition.DisplayName;

    public string Description => Definition.Description;

    public string Glyph => Definition.Glyph;

    public string IconSource => Definition.IconSource;

    public Visibility IconImageVisibility =>
        ComponentIcon.HasAsset(IconSource) ? Visibility.Visible : Visibility.Collapsed;

    public Visibility IconGlyphVisibility =>
        ComponentIcon.HasAsset(IconSource) ? Visibility.Collapsed : Visibility.Visible;

    public bool IsAvailable => Definition.IsAvailable;

    public string AvailabilityText => IsAvailable ? string.Empty : "即将支持";

    [ObservableProperty]
    public partial bool IsEnabled { get; set; }
}
