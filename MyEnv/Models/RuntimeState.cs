namespace MyEnv.Models;

/// <summary>需要跨启动保留的运行时状态，例如最近一次 Java / Node.js 环境切换信息。</summary>
public sealed class RuntimeState
{
    public string? ActiveJavaVersion { get; set; }

    public string? ActiveJavaPath { get; set; }

    // ---------------- JavaScript ----------------
    // Node.js 的安装根目录本身就在 PATH 中（node.exe 在根目录，不在 bin 子目录）。

    public string? ActiveJavaScriptVersion { get; set; }

    public string? ActiveJavaScriptPath { get; set; }

    /// <summary>我们上次写入用户 PATH 的 Node.js 安装目录，切换版本时只删除这一项。</summary>
    public string? LastJavaScriptPathInUserPath { get; set; }

    /// <summary>
    /// 我们上次写入用户 PATH 的 Java bin 目录。
    /// 切换环境时只删除这一项，避免误伤用户手工添加的其他 Java 路径。
    /// </summary>
    public string? LastJavaBinPathInUserPath { get; set; }
}
