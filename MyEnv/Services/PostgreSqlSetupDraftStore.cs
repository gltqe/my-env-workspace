using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>
/// PostgreSQL 初始化设置的按版本草稿存储。
/// 文件放在数据根目录的 config 下，每个版本一条记录；超级用户密码用 DPAPI 加密后再写入 JSON，
/// 因此切换页面、重启应用都能恢复，同时不会在配置文件里留下明文密码。
/// </summary>
public sealed class PostgreSqlSetupDraftStore
{
    private readonly AppRepository _repository;
    private readonly object _gate = new();

    public PostgreSqlSetupDraftStore(AppRepository repository)
    {
        _repository = repository;
    }

    /// <summary>草稿文件路径。数据根目录切换后会随 ConfigDirectory 一起变化，所以每次都重新计算。</summary>
    private string FilePath =>
        Path.Combine(_repository.ConfigDirectory, AppConstants.PostgreSqlSetupDraftsFileName);

    /// <summary>读取指定版本的草稿；没有草稿时返回默认值（无端口、仅本机、无密码、Exists=false）。</summary>
    public PostgreSqlSetupDraftSnapshot Load(string version)
    {
        lock (_gate)
        {
            var file = LoadFile();
            var draft = FindDraft(file, version);
            if (draft is null)
            {
                return new PostgreSqlSetupDraftSnapshot(
                    false,
                    null,
                    PostgreSqlAccessScope.LocalOnly,
                    string.Empty);
            }

            var password = ProtectedSecretStore.TryUnprotectFromBase64(draft.ProtectedPassword)
                           ?? string.Empty;

            var scope = draft.AccessScope == PostgreSqlAccessScope.AnyHost
                ? PostgreSqlAccessScope.AnyHost
                : PostgreSqlAccessScope.LocalOnly;

            return new PostgreSqlSetupDraftSnapshot(
                true,
                draft.Port,
                scope,
                password,
                PostgreSqlService.NormalizeSuperUserName(draft.SuperUserName),
                draft.UpdatedAt);
        }
    }

    /// <summary>保存草稿。密码为空会清掉旧密码；加密失败时同样不保存明文。</summary>
    public void Save(
        string version,
        string? superUserName,
        int? port,
        PostgreSqlAccessScope accessScope,
        string? postgresPassword)
    {
        var normalizedVersion = version.Trim();
        if (normalizedVersion.Length == 0)
        {
            return;
        }

        lock (_gate)
        {
            var file = LoadFile();
            var draft = FindDraft(file, normalizedVersion);
            if (draft is null)
            {
                draft = new PostgreSqlSetupDraft { Version = normalizedVersion };
                file.Drafts.Add(draft);
            }

            draft.SuperUserName = PostgreSqlService.NormalizeSuperUserName(superUserName);
            draft.Port = port is >= AppConstants.MinTcpPort and <= AppConstants.MaxTcpPort
                ? port
                : null;
            draft.AccessScope = accessScope == PostgreSqlAccessScope.AnyHost
                ? PostgreSqlAccessScope.AnyHost
                : PostgreSqlAccessScope.LocalOnly;
            draft.UpdatedAt = DateTimeOffset.Now;

            if (string.IsNullOrEmpty(postgresPassword))
            {
                draft.ProtectedPassword = string.Empty;
            }
            else
            {
                var protectedPassword = ProtectedSecretStore.ProtectToBase64(postgresPassword);
                if (protectedPassword is null)
                {
                    AppLog.Warn(
                        $"PostgreSQL {normalizedVersion} 的超级用户密码加密失败，草稿中不会保存该密码。");
                    draft.ProtectedPassword = string.Empty;
                }
                else
                {
                    draft.ProtectedPassword = protectedPassword;
                }
            }

            try
            {
                JsonFile.Save(FilePath, file);
            }
            catch (Exception ex)
            {
                AppLog.Warn($"保存 PostgreSQL 初始化设置草稿失败：{FilePath}，{ex.Message}");
            }
        }
    }

    /// <summary>
    /// 删除指定版本的草稿（连同加密保存的超级用户密码）。
    /// 卸载 PostgreSQL 后调用：下次重新安装应当重新收集设置。
    /// </summary>
    public bool Remove(string version)
    {
        var normalizedVersion = version.Trim();
        if (normalizedVersion.Length == 0)
        {
            return false;
        }

        lock (_gate)
        {
            var file = LoadFile();
            var removed = file.Drafts.RemoveAll(item =>
                string.Equals(item.Version, normalizedVersion, StringComparison.OrdinalIgnoreCase));
            if (removed == 0)
            {
                return false;
            }

            try
            {
                JsonFile.Save(FilePath, file);
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Warn($"删除 PostgreSQL 初始化设置草稿失败：{FilePath}，{ex.Message}");
                return false;
            }
        }
    }

    private PostgreSqlSetupDraftFile LoadFile() =>
        JsonFile.Load<PostgreSqlSetupDraftFile>(FilePath) ?? new PostgreSqlSetupDraftFile();

    private static PostgreSqlSetupDraft? FindDraft(PostgreSqlSetupDraftFile file, string version) =>
        file.Drafts.FirstOrDefault(item =>
            string.Equals(item.Version, version, StringComparison.OrdinalIgnoreCase));
}