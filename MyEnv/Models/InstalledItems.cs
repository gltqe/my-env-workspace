using MyEnv.Core;

namespace MyEnv.Models;

/// <summary>已安装的一个服务版本。一个版本实例拥有独立端口和安装目录。</summary>
public sealed class InstalledService
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string ServiceId { get; set; } = string.Empty;

    public string Version { get; set; } = string.Empty;

    public string InstallPath { get; set; } = string.Empty;

    /// <summary>
    /// 主程序文件名（例如 nginx.exe）。默认值兼容旧数据；用户重命名后在这里持久化，
    /// 之后启动、停止、进程匹配都使用这个名称。
    /// </summary>
    public string ExecutableFileName { get; set; } = AppConstants.NginxExecutableFileName;

    public int Port { get; set; }

    public DateTimeOffset InstalledAt { get; set; } = DateTimeOffset.Now;

    public string SourceName { get; set; } = string.Empty;

    /// <summary>本地导入时是否直接使用原目录。为 true 时卸载只移除记录，不删除文件。</summary>
    public bool IsInPlace { get; set; }
}

/// <summary>已安装的一个语言环境版本。</summary>
public sealed class InstalledLanguage
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string LanguageId { get; set; } = string.Empty;

    public string Version { get; set; } = string.Empty;

    public string InstallPath { get; set; } = string.Empty;

    public DateTimeOffset InstalledAt { get; set; } = DateTimeOffset.Now;

    public string SourceName { get; set; } = string.Empty;

    /// <summary>本地导入时是否直接使用原目录。为 true 时卸载只移除记录，不删除文件。</summary>
    public bool IsInPlace { get; set; }
}
