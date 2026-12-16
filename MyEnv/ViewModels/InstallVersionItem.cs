using CommunityToolkit.Mvvm.ComponentModel;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.ViewModels;

/// <summary>
/// 安装页版本列表中的一项。
/// 除了“是否已安装”，还保存这一行的安装进度，让进度条直接显示在对应版本下方。
/// 版本信息来自在线清单快照；任务对应但清单已下架的版本也会用任务冻结的版本信息补一行。
/// </summary>
public sealed partial class InstallVersionItem : ObservableObject
{
    public InstallVersionItem(SupportedVersion version)
    {
        Version = version;

        VersionSettingsSummary = string.Empty;
        DownloadHostText = string.Empty;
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

    /// <summary>清单中的版本定义，用于展示版本号、npm 版本和下载地址。</summary>
    public SupportedVersion Version { get; }

    public string VersionNumber => Version.Version;

    /// <summary>随版本一起安装的 npm 版本；没有这个概念（例如 Java）时为空。</summary>
    public string NpmVersionText => string.IsNullOrWhiteSpace(Version.NpmVersion)
        ? string.Empty
        : $"npm {Version.NpmVersion}";

    public bool HasNpmVersion => !string.IsNullOrWhiteSpace(Version.NpmVersion);

    /// <summary>安装包下载主机，使用了代理时显示“主机 · 代理名”。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDownloadHostText))]
    public partial string DownloadHostText { get; set; }

    public bool HasDownloadHostText => !string.IsNullOrWhiteSpace(DownloadHostText);

    public string ButtonText => IsInstalled
        ? "已安装"
        : IsPaused
            ? "已暂停"
            : IsBusy
                ? "安装中"
                : "安装";

    public bool CanInstall => !IsInstalled && !IsBusy && !IsPaused;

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

    // ------------------------------------------------------------ 按版本设置（MySQL / PostgreSQL）

    /// <summary>是否显示该版本的“设置”按钮和设置摘要；不支持按版本设置的组件始终为 false。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditVersionSettings))]
    public partial bool ShowVersionSettings { get; set; }

    /// <summary>一行设置摘要，例如“端口 3306 · 仅本机 · root 密码已保存”。</summary>
    [ObservableProperty]
    public partial string VersionSettingsSummary { get; set; }

    public bool CanEditVersionSettings =>
        ShowVersionSettings && !IsInstalled && !IsBusy && !IsPaused;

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

        var portText = BuildPortText(draft.Port, installedPort, isInstalled);
        var scopeText = draft.RootAccessScope == MySqlRootAccessScope.AnyHost
            ? "允许任意主机"
            : "仅本机";
        var passwordText = draft.HasPassword ? "root 密码已保存" : "root 密码安装时生成";
        var prefix = isInstalled ? "已安装" : "已保存";
        ShowSettingsSummary($"{prefix}：{portText} · {scopeText} · {passwordText}");
    }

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

    public void HideProgress()
    {
        ShowProgress = false;
        IsPaused = false;
    }
}
