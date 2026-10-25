namespace MyEnv.Core;

/// <summary>
/// 简单的运行日志，默认写到 MyEnvHome/logs/app.log。
/// 日志只用于排查问题，写入失败不会影响主流程。
/// </summary>
public static class AppLog
{
    private static readonly object SyncRoot = new();
    private static string _logDirectory = AppPaths.DefaultLogDirectory;

    public static string LogDirectory
    {
        get => _logDirectory;
        set
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                _logDirectory = value;
            }
        }
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? exception = null)
    {
        var detail = exception is null ? message : $"{message}{Environment.NewLine}{exception}";
        Write("ERROR", detail);
    }

    private static void Write(string level, string message)
    {
        try
        {
            lock (SyncRoot)
            {
                Directory.CreateDirectory(_logDirectory);
                var filePath = Path.Combine(_logDirectory, "app.log");
                var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(filePath, line);
            }
        }
        catch
        {
            // 日志永远不能影响应用本身。
        }
    }
}
