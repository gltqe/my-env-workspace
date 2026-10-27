namespace MyEnv.Models;

/// <summary>
/// 安装一个组件时由界面传给安装器的通用选项。
/// 不同组件可以在此基础上扩展自己的专用设置，例如 MySQL 的 root 密码。
/// </summary>
public class ComponentInstallOptions
{
    /// <summary>
    /// 用户指定的端口；null 表示由程序从推荐的起始端口开始自动寻找空闲端口。
    /// </summary>
    public int? Port { get; init; }

    /// <summary>
    /// 用户指定的安装目录；null 表示使用数据根目录下的默认安装路径。
    /// 只对“复制 / 下载安装”生效，本地“直接使用原目录”导入时会被忽略。
    /// </summary>
    public string? InstallDirectory { get; init; }
}
