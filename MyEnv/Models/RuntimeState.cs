namespace MyEnv.Models;

/// <summary>需要跨启动保留的运行时状态，例如最近一次 Java 环境切换信息。</summary>
public sealed class RuntimeState
{
    public string? ActiveJavaVersion { get; set; }

    public string? ActiveJavaPath { get; set; }

    /// <summary>
    /// 我们上次写入用户 PATH 的 Java bin 目录。
    /// 切换环境时只删除这一项，避免误伤用户手工添加的其他 Java 路径。
    /// </summary>
    public string? LastJavaBinPathInUserPath { get; set; }

    /// <summary>
    /// 是否已经保存过系统 JAVA_HOME 的原值。
    /// 用单独的布尔值区分“原值本来就不存在”和“还没保存过”。
    /// </summary>
    public bool HasMachineJavaHomeBackup { get; set; }

    /// <summary>第一次同步系统 JAVA_HOME 之前的值；为空表示原本没有设置。</summary>
    public string? MachineJavaHomeBackup { get; set; }

    /// <summary>我们最后一次同步到系统 JAVA_HOME 的 Java 安装目录。</summary>
    public string? MachineJavaHomeManagedPath { get; set; }
}
