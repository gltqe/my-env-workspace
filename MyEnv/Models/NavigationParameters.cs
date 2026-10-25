namespace MyEnv.Models;

/// <summary>服务 / 语言环境详情页的导航参数。</summary>
public sealed record ComponentPageParameter(string ComponentId);

/// <summary>安装页的导航参数。</summary>
public sealed record InstallPageParameter(string ComponentId);

/// <summary>设置页左侧分类。</summary>
public enum SettingsSection
{
    General,
    Directories,
    Appearance,
    Hotkey,
    Menus
}
