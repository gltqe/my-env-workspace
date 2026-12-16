namespace MyEnv.Models;

/// <summary>服务 / 语言环境详情页的导航参数。</summary>
public sealed record ComponentPageParameter(string ComponentId);

/// <summary>安装页的导航参数。</summary>
public sealed record InstallPageParameter(string ComponentId);

/// <summary>设置页侧栏分类，顺序与设置页第二侧栏一致。</summary>
public enum SettingsSection
{
    General,
    Directories,
    Cache,
    Download,
    Appearance,
    Hotkey,
    Menu
}

/// <summary>设置页的导航参数，用于直接定位到某个设置分类。</summary>
public sealed record SettingsPageParameter(SettingsSection Section);
