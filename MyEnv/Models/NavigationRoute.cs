namespace MyEnv.Models;

/// <summary>
/// 提权重启后要恢复的页面路由。
/// 只允许安装页、服务页、语言页和设置页，不恢复任何对话框或未保存的表单。
/// 格式固定为 install:&lt;componentId&gt;、service:&lt;componentId&gt;、language:&lt;componentId&gt;、settings。
/// </summary>
public sealed record NavigationRoute
{
    private const string InstallPrefix = "install:";
    private const string ServicePrefix = "service:";
    private const string LanguagePrefix = "language:";
    private const string SettingsValue = "settings";

    public NavigationRouteKind Kind { get; }

    public string? ComponentId { get; }

    private NavigationRoute(NavigationRouteKind kind, string? componentId)
    {
        Kind = kind;
        ComponentId = componentId;
    }

    public static NavigationRoute Overview { get; } = new(NavigationRouteKind.Overview, null);

    public static NavigationRoute Settings { get; } = new(NavigationRouteKind.Settings, null);

    public static NavigationRoute ForInstall(string componentId) =>
        new(NavigationRouteKind.Install, componentId);

    public static NavigationRoute ForService(string componentId) =>
        new(NavigationRouteKind.Service, componentId);

    public static NavigationRoute ForLanguage(string componentId) =>
        new(NavigationRouteKind.Language, componentId);

    /// <summary>解析命令行参数中的路由；任何无效值都退回总览页。</summary>
    public static NavigationRoute ParseOrDefault(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Overview;
        }

        var trimmed = value.Trim();
        if (string.Equals(trimmed, SettingsValue, StringComparison.OrdinalIgnoreCase))
        {
            return Settings;
        }

        if (TryParseComponent(trimmed, InstallPrefix, out var installId))
        {
            return ForInstall(installId);
        }

        if (TryParseComponent(trimmed, ServicePrefix, out var serviceId))
        {
            return ForService(serviceId);
        }

        if (TryParseComponent(trimmed, LanguagePrefix, out var languageId))
        {
            return ForLanguage(languageId);
        }

        return Overview;
    }

    public override string ToString() => Kind switch
    {
        NavigationRouteKind.Settings => SettingsValue,
        NavigationRouteKind.Install when ComponentId is not null => InstallPrefix + ComponentId,
        NavigationRouteKind.Service when ComponentId is not null => ServicePrefix + ComponentId,
        NavigationRouteKind.Language when ComponentId is not null => LanguagePrefix + ComponentId,
        _ => string.Empty
    };

    private static bool TryParseComponent(string value, string prefix, out string componentId)
    {
        componentId = string.Empty;
        if (!value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var id = value[prefix.Length..].Trim();
        var definition = ComponentCatalog.Find(id);
        var expectedKind = prefix == InstallPrefix
            ? (ComponentKind?)null
            : prefix == ServicePrefix
                ? ComponentKind.Service
                : ComponentKind.Language;
        if (definition is null || !definition.IsAvailable ||
            (expectedKind is not null && definition.Kind != expectedKind))
        {
            return false;
        }

        componentId = definition.Id;
        return true;
    }
}

public enum NavigationRouteKind
{
    Overview,
    Install,
    Service,
    Language,
    Settings
}
