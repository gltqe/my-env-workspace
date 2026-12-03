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

    /// <summary>
    /// 下载缓存的保留时间。每次启动时后台检查一次；默认保留 30 天，
    /// 避免旧版本用户升级后缓存被立即全部清空。
    /// </summary>
    public ArchiveRetentionPolicy ArchiveRetention { get; set; } = ArchiveRetentionPolicy.Keep30Days;

    public HotkeySetting? ToggleWindowHotkey { get; set; } = HotkeySetting.CreateDefault();

    // 首次运行时默认勾选所有“已经支持”的组件；Python / Rust 仍标记为即将支持，
    // 不进入默认菜单，等真正可用后再由清单自动带出来。
    public List<string> EnabledServiceIds { get; set; } =
        ComponentCatalog.Services
            .Where(item => item.IsAvailable)
            .Select(item => item.Id)
            .ToList();

    /// <summary>
    /// 组件菜单清单的版本。旧版本保存的设置里没有这个字段，反序列化后为 0；
    /// AppRepository 会据此做一次性迁移，把后来新增的服务（例如 Redis）加入菜单。
    /// </summary>
    public int MenuCatalogVersion { get; set; }

    public List<string> EnabledLanguageIds { get; set; } =
        ComponentCatalog.Languages
            .Where(item => item.IsAvailable)
            .Select(item => item.Id)
            .ToList();

    public List<string> ServiceOrder { get; set; } =
        [
            ComponentCatalog.NginxId,
            ComponentCatalog.MysqlId,
            ComponentCatalog.PostgreSqlId,
            ComponentCatalog.RedisId
        ];

    public List<string> LanguageOrder { get; set; } =
        [
            ComponentCatalog.JavaId,
            ComponentCatalog.JavaScriptId,
            ComponentCatalog.PythonId,
            ComponentCatalog.RustId
        ];
}
