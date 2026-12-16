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

    /// <summary>语言菜单按顶层单元管理：Java 目录作为一个整体开关和排序。</summary>
    public MenuSettingItem(LanguageMenuUnit unit, bool isEnabled)
    {
        Unit = unit;
        IsEnabled = isEnabled;
    }

    public ComponentDefinition? Definition { get; }

    public LanguageMenuUnit? Unit { get; }

    public string Id => Definition?.Id ?? Unit?.Id ?? string.Empty;

    public string DisplayName => Definition?.DisplayName ?? Unit?.DisplayName ?? string.Empty;

    public string Description => Definition?.Description ?? Unit?.Description ?? string.Empty;

    public string Glyph => Definition?.Glyph ?? Unit?.Glyph ?? string.Empty;

    public string IconSource => Definition?.IconSource ?? Unit?.IconSource ?? string.Empty;

    public Visibility IconImageVisibility =>
        ComponentIcon.HasAsset(IconSource) ? Visibility.Visible : Visibility.Collapsed;

    public Visibility IconGlyphVisibility =>
        ComponentIcon.HasAsset(IconSource) ? Visibility.Collapsed : Visibility.Visible;

    public bool IsAvailable => Definition?.IsAvailable ?? Unit?.IsAvailable ?? false;

    public string AvailabilityText => IsAvailable ? string.Empty : "即将支持";

    [ObservableProperty]
    public partial bool IsEnabled { get; set; }
}
