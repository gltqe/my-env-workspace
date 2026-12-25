using MyEnv.Core;

namespace MyEnv.Models;

/// <summary>
/// 用户设置。保存在 settings.json 中。
/// 数据根目录不在这里，而是由 exe 同级的 data-root.json 指针决定（见 AppRepository）。
/// </summary>
public sealed class AppSettings
{
    public string AppName { get; set; } = AppConstants.DefaultAppName;

    public CloseBehavior CloseBehavior { get; set; } = CloseBehavior.MinimizeToTray;

    /// <summary>
    /// 退出应用时是否先停止所有正在运行的服务。默认关闭：
    /// 服务会继续在后台运行，下次打开应用可以直接接管。
    /// </summary>
    public bool StopServicesOnExit { get; set; }

    // 数据根目录不写在这里：它的位置由 exe 同级的 data-root.json 指针决定，
    // 否则会出现“要找到 settings.json 才能知道数据根目录”的循环依赖。
    // UI 上只暴露这一个目录，config/cache/logs/services/languages 都由它派生。

    public AppThemeMode Theme { get; set; } = AppThemeMode.System;

    public BackdropKind Backdrop { get; set; } = BackdropKind.Mica;

    /// <summary>下载缓存的保留时间。每次启动时后台检查一次；默认保留 30 天。</summary>
    public ArchiveRetentionPolicy ArchiveRetention { get; set; } = ArchiveRetentionPolicy.Keep30Days;

    public HotkeySetting? ToggleWindowHotkey { get; set; } = HotkeySetting.CreateDefault();

    // 首次运行时默认勾选所有“已经支持”的组件；Python / Rust 仍标记为即将支持，
    // 不进入默认菜单，等真正可用后再由清单自动带出来。
    public List<string> EnabledServiceIds { get; set; } =
        ComponentCatalog.Services
            .Where(item => item.IsAvailable)
            .Select(item => item.Id)
            .ToList();

    /// <summary>启用显示的语言菜单单元 ID（例如 java 代表整个 Java 目录）。</summary>
    public List<string> EnabledLanguageIds { get; set; } =
        LanguageMenuUnits.All
            .Where(item => item.IsAvailable)
            .Select(item => item.Id)
            .ToList();

    public List<string> ServiceOrder { get; set; } =
        [
            ComponentCatalog.MysqlId,
            ComponentCatalog.PostgreSqlId,
            ComponentCatalog.RedisId,
            ComponentCatalog.NginxId,
            ComponentCatalog.FtpId,
            ComponentCatalog.WebDavId
        ];

    /// <summary>
    /// 菜单目录版本：用于在老版本设置中自动补入新增的组件（当前为 FTP / WebDAV）。
    /// 默认值就是当前版本，全新安装无需迁移。
    /// </summary>
    public int MenuCatalogVersion { get; set; } = AppConstants.CurrentMenuCatalogVersion;

    /// <summary>语言菜单顶层单元的显示顺序；Java 目录作为一个整体参与排序。</summary>
    public List<string> LanguageOrder { get; set; } =
        [
            LanguageMenuUnits.JavaId,
            LanguageMenuUnits.JavaScriptId,
            LanguageMenuUnits.PythonId,
            LanguageMenuUnits.RustId
        ];

    /// <summary>在线版本清单来源，默认使用 GitHub。</summary>
    public CatalogSourceKind CatalogSource { get; set; } = CatalogSourceKind.GitHub;

    /// <summary>自定义清单位置：http/https 在线地址或本地 JSON 文件的绝对路径。</summary>
    public string CustomCatalogLocation { get; set; } = string.Empty;

    /// <summary>是否对 GitHub 地址启用下载代理（安装包和 GitHub 清单共用）。默认开启。</summary>
    public bool UseGitHubDownloadProxy { get; set; } = true;

    /// <summary>
    /// 选中的 GitHub 代理线路 ID（gh-proxy.org 及其 v4 / v6 / cdn 线路），默认第一条主线。
    /// 详情见 <see cref="DownloadProxyCatalog"/>。
    /// </summary>
    public string GitHubProxyId { get; set; } = DownloadProxyCatalog.GhProxyId;

    /// <summary>本地数据格式版本；旧设置缺少该字段时默认为 0，用于触发一次性安全清理。</summary>
    public int DataSchemaVersion { get; set; }

    /// <summary>
    /// 概览页“快捷启动”固定的已安装服务记录 Id 列表（对应 InstalledService.Id）。
    /// 服务被卸载后残留的 Id 会在刷新时自动忽略。
    /// </summary>
    public List<string> QuickLaunchServiceIds { get; set; } = [];
}
