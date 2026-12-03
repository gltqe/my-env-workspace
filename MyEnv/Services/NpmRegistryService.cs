using System.Text;
using System.Text.RegularExpressions;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>
/// npm 安装源（registry）管理。
/// npm 会读取用户目录下的 .npmrc，切换安装源就是修改其中的 registry 一行；
/// 这里直接编辑该文件，因此不需要先安装某个 Node.js 版本，也不会影响项目自己的 .npmrc。
/// </summary>
public sealed class NpmRegistryService
{
    // npm 的 .npmrc 是 INI 风格：registry=https://...，同一个键出现多次时最后一行生效。
    private static readonly Regex RegistryLinePattern = new(
        @"^\s*registry\s*=\s*(?<url>.+?)\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>当前用户的 .npmrc 完整路径。</summary>
    public string UserConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        AppConstants.NpmUserConfigFileName);

    /// <summary>
    /// 读取用户级 .npmrc 中生效的 registry。
    /// 没有配置文件或没有写 registry 时返回 null，表示使用 npm 官方默认源。
    /// </summary>
    public string? ReadUserRegistry()
    {
        try
        {
            if (!File.Exists(UserConfigPath))
            {
                return null;
            }

            string? result = null;
            foreach (var line in File.ReadLines(UserConfigPath))
            {
                var match = RegistryLinePattern.Match(line);
                if (match.Success)
                {
                    result = Unquote(match.Groups["url"].Value);
                }
            }

            return string.IsNullOrWhiteSpace(result) ? null : result;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"读取 npm 安装源失败：{UserConfigPath}，{ex.Message}");
            return null;
        }
    }

    /// <summary>把用户级 .npmrc 的 registry 改成指定地址，保留文件中的其他配置。</summary>
    public OperationResult SetUserRegistry(string registryUrl)
    {
        var url = (registryUrl ?? string.Empty).Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return OperationResult.Fail("安装源地址必须是 http:// 或 https:// 开头的完整地址。");
        }

        try
        {
            var lines = File.Exists(UserConfigPath)
                ? File.ReadAllLines(UserConfigPath).ToList()
                : [];

            // 同一个键有多行时 npm 以最后一行为准，因此写入前先清掉旧的 registry 行。
            lines.RemoveAll(line => RegistryLinePattern.IsMatch(line));
            lines.Add($"{AppConstants.NpmRegistryConfigKey}={url}");

            var directory = Path.GetDirectoryName(UserConfigPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // npm 按 UTF-8 读取配置；使用不带 BOM 的编码，避免个别工具把 BOM 当成键名的一部分。
            File.WriteAllLines(UserConfigPath, lines, new UTF8Encoding(false));
            return OperationResult.Ok($"npm 安装源已切换为 {url}。");
        }
        catch (Exception ex)
        {
            AppLog.Error($"写入 npm 安装源失败：{UserConfigPath}", ex);
            return OperationResult.Fail($"写入 npm 安装源失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 查询某个已安装 Node.js 版本自带的 npm 版本。
    /// 用户可能手动升级过 npm，因此以实际执行的 npm-cli.js 输出为准。
    /// </summary>
    public static Task<string?> GetNpmVersionAsync(
        InstalledLanguage language,
        CancellationToken cancellationToken = default) =>
        JavaScriptEnvironmentService.QueryNpmVersionAsync(
            Path.Combine(language.InstallPath, AppConstants.JavaScriptExecutableFileName),
            cancellationToken);

    /// <summary>生成用于界面展示的安装源文字，例如“淘宝镜像（https://registry.npmmirror.com/）”。</summary>
    public static string DescribeRegistry(string? registry)
    {
        if (string.IsNullOrWhiteSpace(registry))
        {
            var officialName = NpmRegistryCatalog.All
                .FirstOrDefault(item => item.Id == NpmRegistryCatalog.OfficialId)?.Name
                ?? "npm 官方源";
            return $"{officialName}（未在 .npmrc 中设置）";
        }

        var preset = NpmRegistryCatalog.FindByUrl(registry);
        return preset is null
            ? registry
            : $"{preset.Name}（{registry}）";
    }

    private static string Unquote(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length >= 2 &&
            (trimmed[0] == '"' && trimmed[^1] == '"' || trimmed[0] == '\'' && trimmed[^1] == '\''))
        {
            return trimmed[1..^1];
        }

        return trimmed;
    }
}