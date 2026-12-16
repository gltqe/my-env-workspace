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
