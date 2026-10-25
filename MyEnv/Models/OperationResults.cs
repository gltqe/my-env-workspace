namespace MyEnv.Models;

/// <summary>业务操作的统一结果，避免用抛异常表达可预期的失败。</summary>
public sealed record OperationResult(
    bool Success,
    string Message,
    OperationSeverity Severity = OperationSeverity.Success)
{
    public static OperationResult Ok(string message = "") => new(true, message);

    /// <summary>操作成功，但结果有需要提醒用户的地方（例如仍被系统 PATH 抢占）。</summary>
    public static OperationResult Warning(string message) =>
        new(true, message, OperationSeverity.Warning);

    public static OperationResult Fail(string message) =>
        new(false, message, OperationSeverity.Error);
}

/// <summary>操作结果对应的提示级别，页面据此选择 InfoBar 的严重程度。</summary>
public enum OperationSeverity
{
    Success,
    Warning,
    Error
}

/// <summary>端口占用者信息。</summary>
public sealed record PortOwnerInfo(int ProcessId, string ProcessName, string? ExecutablePath);

/// <summary>下载进度。</summary>
public sealed record DownloadProgressInfo(long ReceivedBytes, long? TotalBytes, double BytesPerSecond)
{
    public double? Percentage => TotalBytes is > 0
        ? Math.Clamp(ReceivedBytes * 100d / TotalBytes.Value, 0, 100)
        : null;
}

/// <summary>安装流程进度，下载阶段会带上网络统计。</summary>
public sealed record InstallProgressInfo(
    InstallPhase Phase,
    string Message,
    long? ReceivedBytes = null,
    long? TotalBytes = null,
    double BytesPerSecond = 0)
{
    public double? Percentage => TotalBytes is > 0 && ReceivedBytes is not null
        ? Math.Clamp(ReceivedBytes.Value * 100d / TotalBytes.Value, 0, 100)
        : null;
}

/// <summary>
/// 一次安装来源选择结果。
/// 下载源时 Location 是安装包下载地址，本地导入时是用户选择的目录。
/// SourceId 用于把后台安装任务和用户当前选择的来源对应起来（本地导入为空）。
/// LocalImportMode 决定本地导入是复制文件还是直接使用原目录。
/// </summary>
public sealed record InstallSourceSelection(
    InstallSourceKind Kind,
    string DisplayName,
    string Location,
    LocalImportMode LocalImportMode = LocalImportMode.CopyToInstallDirectory,
    string? SourceId = null)
{
    /// <summary>是否直接使用用户选择的目录（没有复制文件）。</summary>
    public bool IsInPlace => Kind == InstallSourceKind.Local
                            && LocalImportMode == LocalImportMode.UseSourceDirectory;
}
