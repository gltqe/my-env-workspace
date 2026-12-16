using MyEnv.Models;
using MyEnv.Services;

namespace MyEnv.Modules;

/// <summary>Java 语言模块：包装现有的 JavaEnvironmentService，三个 JDK 来源分别注册一个模块。</summary>
public sealed class JavaLanguageModule : ILanguageModule
{
    private readonly JavaEnvironmentService _service;

    public JavaLanguageModule(string languageId, JavaEnvironmentService service)
    {
        LanguageId = languageId;
        _service = service;
    }

    public string LanguageId { get; }

    public bool IsActive(InstalledLanguage language) => _service.IsActive(language);

    public Task<OperationResult> ActivateAsync(
        InstalledLanguage language,
        CancellationToken cancellationToken = default) =>
        _service.ActivateAsync(language, cancellationToken);

    public Task<string?> RemoveFromEnvironmentAsync(
        InstalledLanguage language,
        CancellationToken cancellationToken = default) =>
        _service.RemoveFromEnvironmentAsync(language, cancellationToken);
}
