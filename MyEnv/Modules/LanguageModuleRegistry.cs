using MyEnv.Models;

namespace MyEnv.Modules;

/// <summary>语言模块注册表：按语言 Id 查找，LanguageManager 不再直接判断 Java。</summary>
public sealed class LanguageModuleRegistry
{
    private readonly IReadOnlyList<ILanguageModule> _modules;

    public LanguageModuleRegistry(IEnumerable<ILanguageModule> modules)
    {
        _modules = modules.ToList();
    }

    public ILanguageModule? Find(string? languageId) =>
        string.IsNullOrWhiteSpace(languageId)
            ? null
            : _modules.FirstOrDefault(module =>
                string.Equals(module.LanguageId, languageId, StringComparison.OrdinalIgnoreCase));

    public ILanguageModule? Find(InstalledLanguage language) => Find(language.LanguageId);

    public string SupportedDisplayNames =>
        string.Join(
            "、",
            _modules.Select(module =>
                ComponentCatalog.Find(module.LanguageId)?.DisplayName ?? module.LanguageId));
}
