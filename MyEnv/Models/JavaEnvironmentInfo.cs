namespace MyEnv.Models;

/// <summary>
/// 当前系统里与 Java 有关的环境信息，仅用于界面展示。
/// 用户级环境变量优先于系统级，因此 EffectiveJavaHome 会先取用户级。
/// </summary>
public sealed record JavaEnvironmentInfo(
    string? UserJavaHome,
    string? MachineJavaHome,
    string? EffectiveJavaHome,
    string? PathJavaExecutable,
    string? PathJavaVersion)
{
    /// <summary>当前 PATH 里是否至少能找到 java.exe。</summary>
    public bool HasJavaOnPath => !string.IsNullOrWhiteSpace(PathJavaExecutable);
}
