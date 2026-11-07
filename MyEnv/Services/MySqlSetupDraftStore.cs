using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>
/// MySQL 初始化设置的按版本草稿存储。
/// 文件放在数据根目录的 config 下，每个版本一条记录；root 密码用 DPAPI 加密后再写入 JSON，
/// 因此切换页面、重启应用都能恢复，同时不会在配置文件里留下明文密码。
/// </summary>
public sealed class MySqlSetupDraftStore
{
    private readonly AppRepository _repository;
    private readonly object _gate = new();

    public MySqlSetupDraftStore(AppRepository repository)
    {
        _repository = repository;
    }

    /// <summary>草稿文件路径。数据根目录切换后会随 ConfigDirectory 一起变化，所以每次都重新计算。</summary>
    private string FilePath =>
        Path.Combine(_repository.ConfigDirectory, AppConstants.MySqlSetupDraftsFileName);

    /// <summary>读取指定版本的草稿；没有草稿时返回默认值（无端口、仅本机、无密码、Exists=false）。</summary>
    public MySqlSetupDraftSnapshot Load(string version)
    {
        lock (_gate)
        {
            var file = LoadFile();
            var draft = FindDraft(file, version);
            if (draft is null)
            {
                return new MySqlSetupDraftSnapshot(
                    false,
                    null,
                    MySqlRootAccessScope.LocalOnly,
                    string.Empty);
            }

            var password = ProtectedSecretStore.TryUnprotectFromBase64(draft.ProtectedPassword)
                           ?? string.Empty;

            var scope = draft.RootAccessScope == MySqlRootAccessScope.AnyHost
                ? MySqlRootAccessScope.AnyHost
                : MySqlRootAccessScope.LocalOnly;

            return new MySqlSetupDraftSnapshot(
                true,
                draft.Port,
                scope,
                password,
                draft.UpdatedAt);
        }
    }

    /// <summary>保存草稿。密码为空会清掉旧密码；加密失败时同样不保存明文。</summary>
    public void Save(
        string version,
        int? port,
        MySqlRootAccessScope rootAccessScope,
        string? rootPassword)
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
                draft = new MySqlSetupDraft { Version = normalizedVersion };
                file.Drafts.Add(draft);
            }

            draft.Port = port is >= AppConstants.MinTcpPort and <= AppConstants.MaxTcpPort
                ? port
                : null;
            draft.RootAccessScope = rootAccessScope == MySqlRootAccessScope.AnyHost
                ? MySqlRootAccessScope.AnyHost
                : MySqlRootAccessScope.LocalOnly;
            draft.UpdatedAt = DateTimeOffset.Now;

            if (string.IsNullOrEmpty(rootPassword))
            {
                draft.ProtectedPassword = string.Empty;
            }
            else
            {
                var protectedPassword = ProtectedSecretStore.ProtectToBase64(rootPassword);
                if (protectedPassword is null)
                {
                    AppLog.Warn($"MySQL {normalizedVersion} 的 root 密码加密失败，草稿中不会保存该密码。");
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
                AppLog.Warn($"保存 MySQL 初始化设置草稿失败：{FilePath}，{ex.Message}");
            }
        }
    }

    /// <summary>
    /// 删除指定版本的草稿（连同加密保存的 root 密码）。
    /// 卸载 MySQL 后调用：下次重新安装应当重新收集设置，旧密码不应继续留在配置目录里。
    /// 返回是否真的删除了一条记录；没有任何记录时返回 false。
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
                AppLog.Warn($"删除 MySQL 初始化设置草稿失败：{FilePath}，{ex.Message}");
                return false;
            }
        }
    }

    private MySqlSetupDraftFile LoadFile() =>
        JsonFile.Load<MySqlSetupDraftFile>(FilePath) ?? new MySqlSetupDraftFile();

    private static MySqlSetupDraft? FindDraft(MySqlSetupDraftFile file, string version) =>
        file.Drafts.FirstOrDefault(item =>
            string.Equals(item.Version, version, StringComparison.OrdinalIgnoreCase));
}
