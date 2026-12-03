using System.Text.RegularExpressions;

namespace MyEnv.Core;

/// <summary>
/// 版本号比较工具。
/// 组件的版本命令输出经常带前缀或后缀，例如 “nginx/1.30.6”“Ver 8.4.13 for Win64”，
/// 不能直接用字符串相等判断，否则会把同一个版本误判成不一致。
/// </summary>
public static class VersionText
{
    // 只提取开头一段纯数字版本号，后面的 “+13”“-beta” 等构建信息不参与比较。
    private static readonly Regex NumericVersionPattern = new(
        @"\d+(?:\.\d+){0,3}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>把任意版本文本规范化为 “1.30.6” 这样的数字形式；无法识别时返回 null。</summary>
    public static string? Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var match = NumericVersionPattern.Match(text);
        return match.Success ? match.Value : null;
    }

    /// <summary>
    /// 判断两个版本文本是否表示同一个版本。
    /// 按数字分段比较，1.2 与 1.2.0 视为相同；无法解析时退回不区分大小写的字符串比较。
    /// </summary>
    public static bool Matches(string? left, string? right)
    {
        var normalizedLeft = Normalize(left);
        var normalizedRight = Normalize(right);

        if (normalizedLeft is null || normalizedRight is null)
        {
            return string.Equals(left?.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        if (!Version.TryParse(normalizedLeft, out var leftVersion) ||
            !Version.TryParse(normalizedRight, out var rightVersion))
        {
            return string.Equals(normalizedLeft, normalizedRight, StringComparison.OrdinalIgnoreCase);
        }

        // Version 的 Revision 在缺少分段时是 -1，为空的段按 0 处理再比较。
        return leftVersion.Major == rightVersion.Major
               && leftVersion.Minor == rightVersion.Minor
               && Math.Max(leftVersion.Build, 0) == Math.Max(rightVersion.Build, 0)
               && Math.Max(leftVersion.Revision, 0) == Math.Max(rightVersion.Revision, 0);
    }

    /// <summary>
    /// 按数字分段比较两个版本；无法解析时退回不区分大小写的字符串比较。
    /// 用于安装页把版本列表按“新版本在前”排序。
    /// </summary>
    public static int Compare(string? left, string? right)
    {
        var normalizedLeft = Normalize(left);
        var normalizedRight = Normalize(right);

        if (Version.TryParse(normalizedLeft, out var leftVersion) &&
            Version.TryParse(normalizedRight, out var rightVersion))
        {
            var result = leftVersion.Major.CompareTo(rightVersion.Major);
            if (result != 0)
            {
                return result;
            }

            result = leftVersion.Minor.CompareTo(rightVersion.Minor);
            if (result != 0)
            {
                return result;
            }

            result = Math.Max(leftVersion.Build, 0).CompareTo(Math.Max(rightVersion.Build, 0));
            if (result != 0)
            {
                return result;
            }

            return Math.Max(leftVersion.Revision, 0).CompareTo(Math.Max(rightVersion.Revision, 0));
        }

        return string.Compare(
            normalizedLeft ?? left ?? string.Empty,
            normalizedRight ?? right ?? string.Empty,
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>版本号升序比较器；配合 OrderByDescending 即可得到“新版本在前”。</summary>
    public static IComparer<string> VersionComparer { get; } =
        Comparer<string>.Create(Compare);
}
