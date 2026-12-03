using CommunityToolkit.Mvvm.ComponentModel;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.ViewModels;

/// <summary>
/// 安装页版本列表中的一项。
/// 除了“是否已安装”，还保存这一行的安装进度，让进度条直接显示在对应版本下方。
/// </summary>
public sealed partial class InstallVersionItem : ObservableObject
{
    public InstallVersionItem(SupportedVersion version)
    {
        Version = version;

        // partial property 不能带字段初始值，原来写在字段上的默认值改到这里
        VersionSettingsSummary = string.Empty;
        ProgressTitle = string.Empty;
        ProgressMessage = string.Empty;
        ProgressDetail = string.Empty;
        ProgressPercent = string.Empty;
        IsProgressIndeterminate = true;
        PauseResumeText = "暂停";
        CanPauseResume = true;
        CancelButtonText = "取消";
        CanCancel = true;
    }

    /// <summary>版本合集里的定义，用于展示版本号和“推荐”标记。</summary>
    public SupportedVersion Version { get; }

    public string VersionNumber => Version.Version;

    public bool IsRecommended => Version.IsRecommended;

    /// <summary>随版本一起安装的 npm 版本；没有这个概念（例如 Java）时为空。</summary>
    public string NpmVersionText => string.IsNullOrWhiteSpace(Version.NpmVersion)
        ? string.Empty
        : $"npm {Version.NpmVersion}";

    public bool HasNpmVersion => !string.IsNullOrWhiteSpace(Version.NpmVersion);

    /// <summary>当前下载源中这个版本的下载信息；该来源没有这个版本时为 null。</summary>
    public SupportedVersion? Download { get; private set; }

    public bool IsAvailableInSource => Download is not null;

    public string ButtonText => IsInstalled
        ? "已安装"
        : IsPaused
            ? "已暂停"
            : IsBusy
                ? "安装中"
                : !IsAvailableInSource
                    ? "该源暂无"
                    : "安装";

    public bool CanInstall => !IsInstalled && !IsBusy && !IsPaused && IsAvailableInSource;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText))]
    [NotifyPropertyChangedFor(nameof(CanInstall))]
    [NotifyPropertyChangedFor(nameof(CanEditVersionSettings))]
    public partial bool IsInstalled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText))]
    [NotifyPropertyChangedFor(nameof(CanInstall))]
    [NotifyPropertyChangedFor(nameof(CanEditVersionSettings))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText))]
    [NotifyPropertyChangedFor(nameof(CanInstall))]
    [NotifyPropertyChangedFor(nameof(CanEditVersionSettings))]
    public partial bool IsPaused { get; set; }

    /// <summary>切换下载源后更新这一行对应的下载信息。</summary>
    public void SetDownload(SupportedVersion? download)
    {
        if (ReferenceEquals(Download, download))
        {
            return;
        }

        Download = download;
        OnPropertyChanged(nameof(IsAvailableInSource));
        OnPropertyChanged(nameof(ButtonText));
        OnPropertyChanged(nameof(CanInstall));
    }

    // ------------------------------------------------------------ 按版本设置（MySQL / PostgreSQL）

    /// <summary>是否显示该版本的“设置”按钮和设置摘要；不支持按版本设置的组件始终为 false。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditVersionSettings))]
    public partial bool ShowVersionSettings { get; set; }

    /// <summary>一行设置摘要，例如“端口 3306 · 仅本机 · root 密码已保存”。</summary>
    [ObservableProperty]
    public partial string VersionSettingsSummary { get; set; }

    /// <summary>
    /// 安装中 / 暂停 / 已安装时不允许修改该版本的设置：
    /// 安装任务的选项在启动时已经捕获，此时修改只会让人误以为会影响当前任务。
    /// </summary>
    public bool CanEditVersionSettings =>
        ShowVersionSettings && !IsInstalled && !IsBusy && !IsPaused;

    /// <summary>
    /// 按照 MySQL 该版本保存的设置刷新摘要。
    /// draft 为 null 表示当前组件不是 MySQL，直接隐藏设置入口。
    /// installedPort 不为 null 表示该版本已经安装，摘要显示真实分配的端口，
    /// 而不是设置草稿里“端口自动分配”的描述。
    /// </summary>
    public void UpdateMySqlSettings(MySqlSetupDraftSnapshot? draft, int? installedPort = null)
    {
        if (draft is null)
        {
            HideVersionSettings();
            return;
        }

        var isInstalled = IsInstalledPort(installedPort);
        if (!draft.Exists)
        {
            ShowSettingsSummary(isInstalled
                ? $"已安装：端口 {installedPort} · 连接范围沿用原实例"
                : "未设置：首次安装前会先确认端口和 root 密码");
            return;
        }

        // 安装时留空端口会由安装器自动寻找空闲端口；安装完成后必须以安装记录里的
        // 实际端口为准，否则界面会一直显示“端口自动分配”。
        var portText = BuildPortText(draft.Port, installedPort, isInstalled);
        var scopeText = draft.RootAccessScope == MySqlRootAccessScope.AnyHost
            ? "允许任意主机"
            : "仅本机";
        var passwordText = draft.HasPassword ? "root 密码已保存" : "root 密码安装时生成";
        var prefix = isInstalled ? "已安装" : "已保存";
        ShowSettingsSummary($"{prefix}：{portText} · {scopeText} · {passwordText}");
    }

    /// <summary>按照 PostgreSQL 该版本保存的初始化设置刷新摘要。</summary>
    public void UpdatePostgreSqlSettings(
        PostgreSqlSetupDraftSnapshot? draft,
        int? installedPort = null,
        string? installedSuperUserName = null)
    {
        if (draft is null)
        {
            HideVersionSettings();
            return;
        }

        var isInstalled = IsInstalledPort(installedPort);

        // 已安装实例的账号名以安装记录为准；常用配置里改名后摘要也能同步更新。
        var accountName = isInstalled && !string.IsNullOrWhiteSpace(installedSuperUserName)
            ? installedSuperUserName
            : draft.SuperUserName;

        if (!draft.Exists)
        {
            ShowSettingsSummary(isInstalled
                ? $"已安装：超级用户 {accountName} · 端口 {installedPort} · 连接范围沿用原实例"
                : "未设置：首次安装前会先确认端口、超级用户名和密码");
            return;
        }

        var portText = BuildPortText(draft.Port, installedPort, isInstalled);
        var scopeText = draft.AccessScope == PostgreSqlAccessScope.AnyHost
            ? "允许任意主机"
            : "仅本机";
        var passwordText = draft.HasPassword ? "密码已保存" : "密码安装时生成";
        var prefix = isInstalled ? "已安装" : "已保存";
        ShowSettingsSummary(
            $"{prefix}：超级用户 {accountName} · {portText} · {scopeText} · {passwordText}");
    }

    private static bool IsInstalledPort(int? installedPort) =>
        installedPort is >= AppConstants.MinTcpPort and <= AppConstants.MaxTcpPort;

    private static string BuildPortText(int? draftPort, int? installedPort, bool isInstalled) =>
        isInstalled
            ? draftPort is null
                ? $"端口 {installedPort}（自动分配）"
                : $"端口 {installedPort}"
            : draftPort is int port
                ? $"端口 {port}"
                : "端口自动分配";

    private void ShowSettingsSummary(string summary)
    {
        ShowVersionSettings = true;
        VersionSettingsSummary = summary;
    }

    private void HideVersionSettings()
    {
        ShowVersionSettings = false;
        VersionSettingsSummary = string.Empty;
    }

    // ------------------------------------------------------------ 安装进度
    // 这些属性只在“这一行正在安装或刚安装完”时有意义，显示状态由 ShowProgress 控制。

    [ObservableProperty]
    public partial bool ShowProgress { get; set; }

    [ObservableProperty]
    public partial string ProgressTitle { get; set; }

    [ObservableProperty]
    public partial string ProgressMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgressDetail))]
    public partial string ProgressDetail { get; set; }

    public bool HasProgressDetail => !string.IsNullOrWhiteSpace(ProgressDetail);

    [ObservableProperty]
    public partial string ProgressPercent { get; set; }

    [ObservableProperty]
    public partial double ProgressValue { get; set; }

    [ObservableProperty]
    public partial bool IsProgressIndeterminate { get; set; }

    [ObservableProperty]
    public partial bool IsProgressRingActive { get; set; }

    [ObservableProperty]
    public partial bool ShowPauseResume { get; set; }

    [ObservableProperty]
    public partial string PauseResumeText { get; set; }

    [ObservableProperty]
    public partial bool CanPauseResume { get; set; }

    [ObservableProperty]
    public partial string CancelButtonText { get; set; }

    [ObservableProperty]
    public partial bool CanCancel { get; set; }

    /// <summary>开始一次新的安装：清空上一轮进度并显示“正在安装”。</summary>
    public void BeginProgress(string title)
    {
        ShowProgress = true;
        ProgressTitle = title;
        ProgressMessage = "正在准备…";
        ProgressDetail = string.Empty;
        ProgressPercent = string.Empty;
        ProgressValue = 0;
        IsProgressIndeterminate = true;
        IsProgressRingActive = true;
        ShowPauseResume = false;
        PauseResumeText = "暂停";
        CanPauseResume = true;
        CancelButtonText = "取消";
        CanCancel = true;
        IsPaused = false;
    }

    /// <summary>关闭这一行的进度区域，回到普通的版本行。</summary>
    public void HideProgress()
    {
        ShowProgress = false;
        IsPaused = false;
    }
}
