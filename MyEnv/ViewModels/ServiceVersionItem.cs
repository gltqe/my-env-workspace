using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.ViewModels;

/// <summary>服务页左侧版本列表中的一项，运行状态由页面定时刷新。</summary>
public sealed partial class ServiceVersionItem : ObservableObject
{
    public ServiceVersionItem(InstalledService model)
    {
        Model = model;
    }

    public InstalledService Model { get; }

    public string Version => Model.Version;

    public string DisplayName => ComponentCatalog.Find(Model.ServiceId)?.DisplayName ?? Model.ServiceId;

    public string Glyph => ComponentCatalog.Find(Model.ServiceId)?.Glyph ?? "\uE9F9";

    public string IconSource => ComponentCatalog.Find(Model.ServiceId)?.IconSource ?? string.Empty;

    /// <summary>有官方图标时显示图片，否则退回字体图标。</summary>
    public Visibility IconImageVisibility =>
        ComponentIcon.HasAsset(IconSource) ? Visibility.Visible : Visibility.Collapsed;

    public Visibility IconGlyphVisibility =>
        ComponentIcon.HasAsset(IconSource) ? Visibility.Collapsed : Visibility.Visible;

    public string InstallPath => Model.InstallPath;

    public string PortText => $"端口 {Model.Port}";

    public string StatusText => IsRunning ? "运行中" : "已停止";

    public string PrimaryActionText => IsRunning ? "停止" : "启动";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(PrimaryActionText))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>运行中服务的资源占用文本（CPU / 内存），由概览页定时刷新。</summary>
    [ObservableProperty]
    public partial string UsageText { get; set; } = string.Empty;

    /// <summary>端口被修改后调用，刷新列表上的端口文本。</summary>
    public void NotifyPortChanged() => OnPropertyChanged(nameof(PortText));
}
