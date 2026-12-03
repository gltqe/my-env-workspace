using CommunityToolkit.Mvvm.ComponentModel;
using MyEnv.Models;

namespace MyEnv.ViewModels;

/// <summary>语言环境页左侧版本列表中的一项。</summary>
public sealed partial class LanguageVersionItem : ObservableObject
{
    public LanguageVersionItem(InstalledLanguage model)
    {
        Model = model;
    }

    public InstalledLanguage Model { get; }

    public string Version => Model.Version;

    public string StatusText => IsActive ? "当前使用" : "已安装";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool IsActive { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }
}
