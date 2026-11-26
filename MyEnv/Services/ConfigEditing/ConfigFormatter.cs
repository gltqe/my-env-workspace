using System.Text;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services.ConfigEditing;

/// <summary>
/// 一种服务的配置格式化策略。不同软件的缩进规则不同，
/// 因此格式化和高亮一样按服务拆分，编辑器只依赖这个接口。
/// </summary>
public interface IConfigFormatter
{
    /// <summary>策略名称，仅用于调试和展示。</summary>
    string DisplayName { get; }

    /// <summary>返回格式化后的文本；无法安全格式化时应原样返回。</summary>
    string Format(string content);
}

/// <summary>按组件 Id 选择格式化策略。</summary>
public static class ConfigFormatterRegistry
{
    private static readonly IConfigFormatter Nginx = new NginxConfigFormatter();

    private static readonly IConfigFormatter MySql = new MySqlConfigFormatter();

    private static readonly IConfigFormatter PostgreSql = new PostgreSqlConfigFormatter();

    private static readonly IConfigFormatter Redis = new RedisConfigFormatter();

    private static readonly IConfigFormatter PlainText = new PlainTextConfigFormatter();

    public static IConfigFormatter Resolve(string? componentId) =>
        componentId?.ToLowerInvariant() switch
        {
            ComponentCatalog.NginxId => Nginx,
            ComponentCatalog.MysqlId => MySql,
            ComponentCatalog.PostgreSqlId => PostgreSql,
            ComponentCatalog.RedisId => Redis,
            _ => PlainText
        };
}

/// <summary>
/// Nginx 配置格式化：按花括号层级统一缩进，并规范行内空白。
/// 引号内的内容和 # 注释保持原样，指令顺序不做任何调整；
/// 连续空行会压缩成一行，避免粘贴后出现大段空白。
/// 花括号出现在引号或 # 注释中时不会被计入层级。
/// </summary>
public sealed class NginxConfigFormatter : IConfigFormatter
{
    public string DisplayName => "Nginx";

    public string Format(string content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return content;
        }

        var normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var formattedLines = new List<string>(lines.Length);
        var level = 0;
        var previousBlank = false;

        foreach (var rawLine in lines)
        {
            // 行首缩进由层级决定；行内多余的空格 / 制表符统一成一个空格。
            var line = NormalizeSpacing(rawLine);
            if (line.Length == 0)
            {
                // 去掉开头空行，并把连续空行压缩成一行。
                if (formattedLines.Count == 0 || previousBlank)
                {
                    continue;
                }

                formattedLines.Add(string.Empty);
                previousBlank = true;
                continue;
            }

            previousBlank = false;

            var braces = AnalyzeLine(line);

            // 以 } 开头的行先按“外层”缩进，这样结束括号才会和对应的起始行对齐。
            var indentLevel = Math.Max(0, level - braces.LeadingCloses);
            formattedLines.Add(
                new string(' ', indentLevel * AppConstants.ConfigIndentSize) + line);

            level = Math.Max(0, level + braces.Opens - braces.Closes);
        }

        return string.Join('\n', formattedLines);
    }

    /// <summary>
    /// 去掉行首行尾空白，并把行内连续空白压缩成一个空格。
    /// 引号内的内容（包括空格）和 # 之后的注释保持原样，避免破坏配置语义。
    /// </summary>
    private static string NormalizeSpacing(string rawLine)
    {
        var builder = new StringBuilder(rawLine.Length);
        var quote = '\0';
        var inComment = false;
        var pendingSpace = false;

        for (var index = 0; index < rawLine.Length; index++)
        {
            var character = rawLine[index];

            if (inComment)
            {
                builder.Append(character);
                continue;
            }

            if (quote != '\0')
            {
                builder.Append(character);
                if (character == '\\' && index + 1 < rawLine.Length)
                {
                    // 转义字符连同下一个字符原样保留。
                    builder.Append(rawLine[++index]);
                }
                else if (character == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            if (char.IsWhiteSpace(character))
            {
                // 行首空白直接丢弃；行内空白先记下来，等下一个非空白字符出现时再补一个空格。
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            if (character is '"' or '\'')
            {
                quote = character;
            }
            else if (character == '#')
            {
                inComment = true;
            }

            builder.Append(character);
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>
    /// 统计一行中真正参与层级的花括号数量。
    /// LeadingCloses 表示行首连续右括号的数量，用于让结束括号提前减小缩进。
    /// </summary>
    private static BraceInfo AnalyzeLine(string line)
    {
        var opens = 0;
        var closes = 0;
        var leadingCloses = 0;
        var isLeading = true;
        var quote = '\0';

        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];

            if (quote != '\0')
            {
                if (character == '\\' && index + 1 < line.Length)
                {
                    index++;
                    continue;
                }

                if (character == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            if (character is '"' or '\'')
            {
                quote = character;
                isLeading = false;
                continue;
            }

            if (character == '#')
            {
                // # 之后都是注释，花括号不参与层级计算。
                break;
            }

            if (character == '{')
            {
                opens++;
                isLeading = false;
            }
            else if (character == '}')
            {
                closes++;
                if (isLeading)
                {
                    leadingCloses++;
                }
            }
            else if (!char.IsWhiteSpace(character))
            {
                isLeading = false;
            }
        }

        return new BraceInfo(opens, closes, leadingCloses);
    }

    private readonly record struct BraceInfo(int Opens, int Closes, int LeadingCloses);
}

/// <summary>
/// MySQL 配置（my.ini / my.cnf）格式化：
/// 节名独占一行不缩进，键值统一为 key=value，注释保留原内容；
/// 去掉行尾空白并压缩连续空行，不调整任何选项顺序。
/// </summary>
public sealed class MySqlConfigFormatter : IConfigFormatter
{
    public string DisplayName => "MySQL";

    public string Format(string content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return content;
        }

        var normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var formattedLines = new List<string>(lines.Length);
        var previousBlank = false;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                if (formattedLines.Count == 0 || previousBlank)
                {
                    continue;
                }

                formattedLines.Add(string.Empty);
                previousBlank = true;
                continue;
            }

            previousBlank = false;

            // 注释和节名保持原样，只去掉首尾空白。
            if (line.StartsWith('#') || line.StartsWith(';') || IsSectionHeader(line))
            {
                formattedLines.Add(line);
                continue;
            }

            var separator = line.IndexOf('=');
            if (separator > 0)
            {
                var key = line[..separator].Trim();
                var value = line[(separator + 1)..].Trim();
                formattedLines.Add($"{key}={value}");
            }
            else
            {
                // 少数多行值的续行保持缩进外的原始内容，避免误改语义。
                formattedLines.Add(line);
            }
        }

        return string.Join('\n', formattedLines);
    }

    private static bool IsSectionHeader(string line) =>
        line.Length >= 2 && line[0] == '[' && line[^1] == ']';
}

/// <summary>
/// PostgreSQL 配置格式化：
/// 参数行统一为 key = value（保留值里的引号和行内 # 注释），
/// 注释和空行只去掉行尾空白，不调整参数顺序，也不改写引号内的内容。
/// </summary>
public sealed class PostgreSqlConfigFormatter : IConfigFormatter
{
    public string DisplayName => "PostgreSQL";

    public string Format(string content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return content;
        }

        var normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var formattedLines = new List<string>(lines.Length);
        var previousBlank = false;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                if (formattedLines.Count == 0 || previousBlank)
                {
                    continue;
                }

                formattedLines.Add(string.Empty);
                previousBlank = true;
                continue;
            }

            previousBlank = false;

            if (line.StartsWith('#'))
            {
                formattedLines.Add(line);
                continue;
            }

            var separator = line.IndexOf('=');
            if (separator > 0)
            {
                var key = line[..separator].Trim();
                var value = line[(separator + 1)..].Trim();
                formattedLines.Add($"{key} = {value}");
            }
            else
            {
                // 极少数不带等号的行（例如 include_dir 的旧写法）保持原样，避免误改语义。
                formattedLines.Add(line);
            }
        }

        return string.Join('\n', formattedLines);
    }
}

/// <summary>
/// Redis 配置（redis.conf）格式化：
/// 每一行是“指令 + 空格 + 参数”，没有层级结构，因此只做安全整理：
/// 去掉行首行尾空白、压缩连续空行，注释和指令顺序保持原样。
/// </summary>
public sealed class RedisConfigFormatter : IConfigFormatter
{
    public string DisplayName => "Redis";

    public string Format(string content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return content;
        }

        var normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var formattedLines = new List<string>(lines.Length);
        var previousBlank = false;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                if (formattedLines.Count == 0 || previousBlank)
                {
                    continue;
                }

                formattedLines.Add(string.Empty);
                previousBlank = true;
                continue;
            }

            previousBlank = false;
            formattedLines.Add(line);
        }

        return string.Join('\n', formattedLines);
    }
}

/// <summary>没有专用规则时原样返回，避免改坏未知格式的配置。</summary>
public sealed class PlainTextConfigFormatter : IConfigFormatter
{
    public string DisplayName => "纯文本";

    public string Format(string content) => content;
}
