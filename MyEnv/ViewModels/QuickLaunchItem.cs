using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.ViewModels;

/// <summary>
/// 概览页“快捷启动”中的一项：展示一个已固定的服务实例，并支持一键启动 / 停止。
/// 运行状态、资源占用由概览页定时刷新。
/// </summary>
public sealed partial class QuickLaunchItem : ObservableObject
{
    public QuickLaunchItem(InstalledService model)
    {
        Model = model;
    }

    public InstalledService Model { get; }

    public string DisplayName => ComponentCatalog.Find(Model.ServiceId)?.DisplayName ?? Model.ServiceId;

    public string Version => Model.Version;

    public string Glyph => ComponentCatalog.Find(Model.ServiceId)?.Glyph ?? "\uE9F9";

    public string IconSource => ComponentCatalog.Find(Model.ServiceId)?.IconSource ?? string.Empty;

    public Visibility IconImageVisibility =>
        ComponentIcon.HasAsset(IconSource) ? Visibility.Visible : Visibility.Collapsed;

    public Visibility IconGlyphVisibility =>
        ComponentIcon.HasAsset(IconSource) ? Visibility.Collapsed : Visibility.Visible;

    public string PortText => $"端口 {Model.Port}";

    public string StatusText => IsRunning ? "运行中" : "已停止";

    public string ActionText => IsRunning ? "停止" : "启动";

    public bool IsNotBusy => !IsBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(ActionText))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    public partial bool IsBusy { get; set; }

    /// <summary>运行中时显示 CPU / 内存占用，停止时显示“未运行”。</summary>
    [ObservableProperty]
    public partial string UsageText { get; set; } = "未运行";

    /// <summary>根据最新采样结果刷新资源占用文本。</summary>
    public void UpdateUsage(ServiceResourceUsage usage)
    {
        UsageText = IsRunning
            ? $"CPU {usage.CpuPercent:0.0}% · 内存 {FormatHelper.FormatBytes(usage.MemoryBytes)}"
            : "未运行";
    }
}
