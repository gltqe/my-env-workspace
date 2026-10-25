using CommunityToolkit.Mvvm.ComponentModel;
using MyEnv.Models;

namespace MyEnv.ViewModels;

/// <summary>设置页“菜单”分类中的一行：控制某个服务 / 语言是否显示以及排序。</summary>
public sealed partial class MenuSettingItem : ObservableObject
{
    public MenuSettingItem(ComponentDefinition definition, bool isEnabled)
    {
        Definition = definition;
        _isEnabled = isEnabled;
    }

    public ComponentDefinition Definition { get; }

    public string Id => Definition.Id;

    public string DisplayName => Definition.DisplayName;

    public string Description => Definition.Description;

    public string Glyph => Definition.Glyph;

    public bool IsAvailable => Definition.IsAvailable;

    public string AvailabilityText => IsAvailable ? string.Empty : "即将支持";

    [ObservableProperty]
    private bool _isEnabled;
}
