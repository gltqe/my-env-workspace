using System.Collections.Concurrent;
using System.IO;
using System.Text;

namespace MyEnv.Core;

/// <summary>
/// 简单的运行日志，默认写到 MyEnvHome/logs/app.log。
/// 日志只用于排查问题，写入失败不会影响主流程。
///
/// 写入采用“入队 + 后台线程批量落盘”的方式：
/// 调用线程（可能正是 UI 线程）只做一次入队，磁盘 IO 交给线程池，
/// 避免启动、停止服务等高频日志场景在界面上卡顿。
/// </summary>
public static class AppLog
{
    /// <summary>单次批量写入的最大字符数，超过后拆成多次追加，避免一次占用过多内存。</summary>
    private const int MaxBatchLength = 64 * 1024;

    private static readonly ConcurrentQueue<string> PendingLines = new();

    /// <summary>0 表示当前没有后台写线程，1 表示已有写线程在消费队列。</summary>
    private static int _flushing;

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
            var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {message}{Environment.NewLine}";
            PendingLines.Enqueue(line);
            EnsureFlusher();
        }
        catch
        {
            // 日志永远不能影响应用本身。
        }
    }

    /// <summary>
    /// 确保只有一个后台线程在消费队列。
    /// CompareExchange 保证并发调用 Write 时不会启动多个写线程。
    /// </summary>
    private static void EnsureFlusher()
    {
        if (Interlocked.CompareExchange(ref _flushing, 1, 0) == 0)
        {
            _ = Task.Run(FlushLoopAsync);
        }
    }

    private static async Task FlushLoopAsync()
    {
        try
        {
            while (true)
            {
                if (PendingLines.IsEmpty)
                {
                    Interlocked.Exchange(ref _flushing, 0);

                    // 释放写线程标记后，可能有新日志刚好入队却没抢到标记，
                    // 再检查一次并重新启动，防止日志滞留在队列里。
                    if (!PendingLines.IsEmpty)
                    {
                        EnsureFlusher();
                    }

                    return;
                }

                Directory.CreateDirectory(_logDirectory);
                var filePath = Path.Combine(_logDirectory, "app.log");

                var builder = new StringBuilder();
                while (builder.Length < MaxBatchLength && PendingLines.TryDequeue(out var line))
                {
                    builder.Append(line);
                }

                if (builder.Length > 0)
                {
                    await File.AppendAllTextAsync(filePath, builder.ToString()).ConfigureAwait(false);
                }
            }
        }
        catch
        {
            // 写盘失败（磁盘满、权限不足等）只放弃本批日志并允许下次重试。
            Interlocked.Exchange(ref _flushing, 0);
        }
    }
}
