using System.Globalization;

namespace MyEnv.Core;

/// <summary>
/// 把 “64M”“512 MB”“1048576” 这样的容量写法换算成字节数。
/// MySQL 和 PostgreSQL 的配置都接受 K / M / G 后缀，因此这里共用一套解析规则，
/// 避免两个服务各写一份、对边界情况的处理不一致。
/// </summary>
public static class ByteSizeParser
{
    /// <summary>解析容量文本；成功返回 true。支持 K / M / G 后缀（可带 B），不区分大小写。</summary>
    public static bool TryParse(string? text, out long bytes)
    {
        bytes = 0;
        var value = text?.Trim() ?? string.Empty;
        if (value.Length == 0)
        {
            return false;
        }

        var multiplier = 1L;
        if (value.EndsWith("KB", StringComparison.OrdinalIgnoreCase))
        {
            multiplier = 1024L;
            value = value[..^2].TrimEnd();
        }
        else if (value.EndsWith("MB", StringComparison.OrdinalIgnoreCase))
        {
            multiplier = 1024L * 1024;
            value = value[..^2].TrimEnd();
        }
        else if (value.EndsWith("GB", StringComparison.OrdinalIgnoreCase))
        {
            multiplier = 1024L * 1024 * 1024;
            value = value[..^2].TrimEnd();
        }
        else if (value.EndsWith("TB", StringComparison.OrdinalIgnoreCase))
        {
            multiplier = 1024L * 1024 * 1024 * 1024;
            value = value[..^2].TrimEnd();
        }
        else
        {
            var suffix = char.ToUpperInvariant(value[^1]);
            if (suffix is 'K' or 'M' or 'G' or 'T')
            {
                multiplier = suffix switch
                {
                    'K' => 1024L,
                    'M' => 1024L * 1024,
                    'G' => 1024L * 1024 * 1024,
                    _ => 1024L * 1024 * 1024 * 1024
                };
                value = value[..^1].TrimEnd();
            }
            else if (suffix == 'B')
            {
                value = value[..^1].TrimEnd();
            }
        }

        if (!decimal.TryParse(
                value,
                NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out var number) ||
            number <= 0)
        {
            return false;
        }

        try
        {
            bytes = checked((long)(number * multiplier));
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }
}