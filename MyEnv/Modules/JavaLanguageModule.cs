using MyEnv.Models;
using MyEnv.Services;

namespace MyEnv.Modules;

/// <summary>Java 语言模块：包装现有的 JavaEnvironmentService。</summary>
public sealed class JavaLanguageModule : ILanguageModule
{
    private readonly JavaEnvironmentService _service;

    public JavaLanguageModule(JavaEnvironmentService service)
    {
        _service = service;
    }

    public string LanguageId => ComponentCatalog.JavaId;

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
