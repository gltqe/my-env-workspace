using System.Globalization;
using MyEnv.Core;

namespace MyEnv.Models;

/// <summary>
/// 一条 RDB 快照规则，对应 redis.conf 中的一行 <c>save &lt;秒数&gt; &lt;修改键数&gt;</c>。
/// 含义：在指定秒数内至少有指定数量的键发生变化时，Redis 自动保存一次 RDB 快照。
/// </summary>
public sealed class RedisRdbSaveRule
{
    /// <summary>统计的时间窗口（秒），必须大于 0。</summary>
    public int Seconds { get; set; }

    /// <summary>窗口内至少发生变化的键数量，必须大于 0。</summary>
    public int Changes { get; set; }

    public RedisRdbSaveRule Clone() => new()
    {
        Seconds = Seconds,
        Changes = Changes
    };
}

/// <summary>
/// Redis 常用配置表单的数据模型。
/// 保存时由 RedisService 转换成 redis.conf 中的指令。
/// </summary>
public sealed class RedisCommonSettings
{
    /// <summary>服务监听端口（port）。修改后需要重启 Redis 才能生效。</summary>
    public int Port { get; set; }

    /// <summary>最大内存（maxmemory），例如 512mb、1gb；0 表示不限制。</summary>
    public string MaxMemory { get; set; } = AppConstants.RedisDefaultMaxMemory;

    /// <summary>达到最大内存后使用的淘汰策略（maxmemory-policy）。</summary>
    public RedisMaxMemoryPolicy MaxMemoryPolicy { get; set; } = RedisMaxMemoryPolicy.NoEviction;

    /// <summary>是否开启 AOF 持久化（appendonly）。</summary>
    public bool AppendOnly { get; set; }

    /// <summary>
    /// RDB 快照规则（save）。每条规则单独占一行 save，可逐条新增和删除。
    /// 列表为空表示写入 <c>save ""</c>，即关闭 RDB 快照。
    /// </summary>
    public List<RedisRdbSaveRule> RdbSaveRules { get; set; } =
        RedisConfigValues.CreateDefaultSaveRules();

    /// <summary>数据库数量（databases）。</summary>
    public int Databases { get; set; } = AppConstants.RedisDefaultDatabases;

    /// <summary>客户端空闲多少秒后断开（timeout）；0 表示不断开。</summary>
    public int TimeoutSeconds { get; set; }

    /// <summary>最大客户端连接数（maxclients）。</summary>
    public int MaxClients { get; set; } = AppConstants.RedisDefaultMaxClients;

    /// <summary>日志级别（loglevel）。</summary>
    public RedisLogLevel LogLevel { get; set; } = RedisLogLevel.Notice;

    /// <summary>
    /// 访问密码。界面上是明文输入框：
    /// 读取时填入旧密码；留空表示清除密码（requirepass 为空时 Redis 允许无密码访问）。
    /// </summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>创建一份内容相同、互不影响的副本，便于保存失败时回滚。</summary>
    public RedisCommonSettings Clone()
    {
        var clone = (RedisCommonSettings)MemberwiseClone();

        // List 是引用类型，MemberwiseClone 只会复制引用；必须逐条复制，
        // 否则修改副本里的规则会同时改到原对象。
        clone.RdbSaveRules = RedisConfigValues.CloneSaveRules(RdbSaveRules);
        return clone;
    }
}

/// <summary>
/// Redis 枚举值与配置文本之间的转换。
/// 把这些映射集中在一处，避免界面、服务和配置解析各写一份字符串而出错。
/// </summary>
public static class RedisConfigValues
{
    public static string ToConfigValue(this RedisMaxMemoryPolicy policy) => policy switch
    {
        RedisMaxMemoryPolicy.NoEviction => "noeviction",
        RedisMaxMemoryPolicy.AllKeysLru => "allkeys-lru",
        RedisMaxMemoryPolicy.AllKeysLfu => "allkeys-lfu",
        RedisMaxMemoryPolicy.AllKeysRandom => "allkeys-random",
        RedisMaxMemoryPolicy.VolatileLru => "volatile-lru",
        RedisMaxMemoryPolicy.VolatileLfu => "volatile-lfu",
        RedisMaxMemoryPolicy.VolatileRandom => "volatile-random",
        RedisMaxMemoryPolicy.VolatileTtl => "volatile-ttl",
        _ => "noeviction"
    };

    /// <summary>把 redis.conf 中的策略文本转换成枚举；无法识别时返回 false，调用方保留默认值。</summary>
    public static bool TryParsePolicy(string? value, out RedisMaxMemoryPolicy policy)
    {
        foreach (var candidate in Enum.GetValues<RedisMaxMemoryPolicy>())
        {
            if (string.Equals(candidate.ToConfigValue(), value?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                policy = candidate;
                return true;
            }
        }

        policy = RedisMaxMemoryPolicy.NoEviction;
        return false;
    }

    public static string ToConfigValue(this RedisLogLevel level) => level switch
    {
        RedisLogLevel.Debug => "debug",
        RedisLogLevel.Verbose => "verbose",
        RedisLogLevel.Notice => "notice",
        RedisLogLevel.Warning => "warning",
        _ => "notice"
    };

    public static bool TryParseLogLevel(string? value, out RedisLogLevel level)
    {
        foreach (var candidate in Enum.GetValues<RedisLogLevel>())
        {
            if (string.Equals(candidate.ToConfigValue(), value?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                level = candidate;
                return true;
            }
        }

        level = RedisLogLevel.Notice;
        return false;
    }

    /// <summary>
    /// Redis 编译时的默认 RDB 快照规则。
    /// MyEnv 生成的 redis.conf 不写 save 行，因此刚安装完实际生效的就是这三条规则，
    /// 界面需要把它们展示出来，而不是显示空列表。
    /// </summary>
    public static List<RedisRdbSaveRule> CreateDefaultSaveRules() =>
    [
        new() { Seconds = 3600, Changes = 1 },
        new() { Seconds = 300, Changes = 100 },
        new() { Seconds = 60, Changes = 10000 }
    ];

    /// <summary>逐条复制规则，避免两个表单对象共享同一个 List 或规则实例。</summary>
    public static List<RedisRdbSaveRule> CloneSaveRules(IEnumerable<RedisRdbSaveRule> rules) =>
        rules
            .Where(rule => rule is not null)
            .Select(rule => rule.Clone())
            .ToList();

    /// <summary>
    /// 把 redis.conf 中所有 save 行的值解析成规则列表。
    /// <para>
    /// 兼容两种写法：一行一对（<c>save 3600 1</c>）和一行多对（<c>save 3600 1 300 100</c>）；
    /// <c>save ""</c> 表示关闭快照，解析结果为空列表。
    /// </para>
    /// <para>
    /// 配置里完全没有 save 行时返回 Redis 的编译时默认规则，保证刚安装完也能看到实际生效的规则。
    /// </para>
    /// </summary>
    public static List<RedisRdbSaveRule> ParseSaveRules(IReadOnlyList<string> saveValues)
    {
        if (saveValues.Count == 0)
        {
            return CreateDefaultSaveRules();
        }

        var rules = new List<RedisRdbSaveRule>();
        foreach (var saveValue in saveValues)
        {
            var tokens = saveValue.Split(
                [' ', '\t'],
                StringSplitOptions.RemoveEmptyEntries);

            if (tokens.Length == 0)
            {
                // save "" 会清空之前的规则，即关闭 RDB 快照；
                // 如果后面又出现有效的 save 行，再继续添加。
                rules.Clear();
                continue;
            }

            for (var index = 0; index + 1 < tokens.Length; index += 2)
            {
                if (int.TryParse(
                        tokens[index],
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out var seconds) &&
                    int.TryParse(
                        tokens[index + 1],
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out var changes) &&
                    seconds > 0 &&
                    changes > 0)
                {
                    rules.Add(new RedisRdbSaveRule
                    {
                        Seconds = seconds,
                        Changes = changes
                    });
                }
            }
        }

        return rules;
    }

    /// <summary>把规则转换成 save 指令的参数文本；每条规则对应一行。</summary>
    public static List<string> ToSaveConfigLines(IReadOnlyList<RedisRdbSaveRule> rules) =>
        rules.Count == 0
            ? [string.Empty]
            : rules
                .Select(rule => $"{rule.Seconds.ToString(CultureInfo.InvariantCulture)} " +
                                $"{rule.Changes.ToString(CultureInfo.InvariantCulture)}")
                .ToList();

    /// <summary>
    /// 比较两组快照规则是否等价。
    /// Redis 的多条 save 规则之间没有顺序语义，因此排序后再比较，
    /// 避免用户只是调整了行的顺序就被判定为“配置已改动”。
    /// </summary>
    public static bool SaveRulesEqual(
        IReadOnlyList<RedisRdbSaveRule> left,
        IReadOnlyList<RedisRdbSaveRule> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        var leftSorted = left
            .OrderBy(rule => rule.Seconds)
            .ThenBy(rule => rule.Changes)
            .ToList();
        var rightSorted = right
            .OrderBy(rule => rule.Seconds)
            .ThenBy(rule => rule.Changes)
            .ToList();

        for (var index = 0; index < leftSorted.Count; index++)
        {
            if (leftSorted[index].Seconds != rightSorted[index].Seconds ||
                leftSorted[index].Changes != rightSorted[index].Changes)
            {
                return false;
            }
        }

        return true;
    }
}
