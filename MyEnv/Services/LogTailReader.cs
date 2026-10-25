using System.Text;
using MyEnv.Core;

namespace MyEnv.Services;

/// <summary>读取文件末尾若干行，用于实现类似 tail 的日志查看。</summary>
public static class LogTailReader
{
    public static async Task<string> ReadLastLinesAsync(
        string filePath,
        int maxLines,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(filePath) || maxLines <= 0)
        {
            return string.Empty;
        }

        maxLines = Math.Clamp(maxLines, 1, AppConstants.LogLineOptions.Max());

        await using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            AppConstants.TailReadChunkSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        if (stream.Length == 0)
        {
            return string.Empty;
        }

        var chunks = new List<byte[]>();
        var position = stream.Length;
        var newlineCount = 0;

        // 从文件尾部向前读，避免把几百 MB 的日志一次性读进内存。
        while (position > 0 && newlineCount <= maxLines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bytesToRead = (int)Math.Min(AppConstants.TailReadChunkSize, position);
            position -= bytesToRead;

            var chunk = new byte[bytesToRead];
            stream.Position = position;

            var readTotal = 0;
            while (readTotal < bytesToRead)
            {
                var read = await stream.ReadAsync(
                    chunk.AsMemory(readTotal, bytesToRead - readTotal),
                    cancellationToken);
                if (read <= 0)
                {
                    break;
                }

                readTotal += read;
            }

            if (readTotal < bytesToRead)
            {
                Array.Resize(ref chunk, readTotal);
            }

            chunks.Add(chunk);

            foreach (var value in chunk)
            {
                if (value == (byte)'\n')
                {
                    newlineCount++;
                }
            }
        }

        var totalLength = chunks.Sum(chunk => chunk.Length);
        var buffer = new byte[totalLength];
        var offset = 0;
        for (var index = chunks.Count - 1; index >= 0; index--)
        {
            var chunk = chunks[index];
            Buffer.BlockCopy(chunk, 0, buffer, offset, chunk.Length);
            offset += chunk.Length;
        }

        var text = Encoding.UTF8.GetString(buffer).Replace("\r\n", "\n", StringComparison.Ordinal);
        var lines = text.Split('\n');

        // 文件通常以换行结尾，最后一项是空字符串，需要去掉。
        var lastIndex = lines.Length;
        if (lastIndex > 0 && lines[^1].Length == 0)
        {
            lastIndex--;
        }

        var start = Math.Max(0, lastIndex - maxLines);
        return string.Join(Environment.NewLine, lines[start..lastIndex]);
    }
}
