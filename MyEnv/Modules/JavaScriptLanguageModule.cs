using MyEnv.Models;
using MyEnv.Services;

namespace MyEnv.Modules;

/// <summary>Node.js 语言模块：把 PATH 切换 / 清理交给 JavaScriptEnvironmentService。</summary>
public sealed class JavaScriptLanguageModule : ILanguageModule
{
    private readonly JavaScriptEnvironmentService _service;

    public JavaScriptLanguageModule(JavaScriptEnvironmentService service)
    {
        _service = service;
    }

    public string LanguageId => ComponentCatalog.JavaScriptId;

    public bool IsActive(InstalledLanguage language) => _service.IsActive(language);

    public IReadOnlyList<SystemPathConflict> GetSystemPathConflicts(InstalledLanguage language) =>
        _service.FindSystemPathConflicts(language);

    public Task<OperationResult> ActivateAsync(
        InstalledLanguage language,
        CancellationToken cancellationToken = default) =>
        _service.ActivateAsync(language, cancellationToken);

    public Task<string?> RemoveFromEnvironmentAsync(
        InstalledLanguage language,
        CancellationToken cancellationToken = default) =>
        _service.RemoveFromEnvironmentAsync(language, cancellationToken);
}