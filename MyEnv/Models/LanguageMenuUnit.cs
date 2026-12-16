using Microsoft.UI.Xaml;
using MyEnv.Core;

namespace MyEnv.Models;

/// <summary>
/// 左侧语言菜单中的顶层单元。Java 目录整体是一个单元，包含三个固定顺序的 JDK 来源；
/// 其余语言各自是一个只含单个组件的单元。设置中的启停和排序都针对这个顶层单元。
/// </summary>
public sealed class LanguageMenuUnit
{
    public string Id { get; init; } = string.Empty;

    public string DisplayName { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public string Glyph { get; init; } = string.Empty;

    public string IconSource { get; init; } = string.Empty;

    public IReadOnlyList<string> ComponentIds { get; init; } = [];

    public bool IsAvailable { get; init; } = true;

    public Visibility IconImageVisibility =>
        ComponentIcon.HasAsset(IconSource) ? Visibility.Visible : Visibility.Collapsed;

    public Visibility IconGlyphVisibility =>
        ComponentIcon.HasAsset(IconSource) ? Visibility.Collapsed : Visibility.Visible;
}

/// <summary>语言菜单单元的固定定义。单元 ID 继续使用旧设置里的语言键，已有配置无需迁移。</summary>
public static class LanguageMenuUnits
{
    public const string JavaId = "java";
    public const string JavaScriptId = ComponentCatalog.JavaScriptId;
    public const string PythonId = ComponentCatalog.PythonId;
    public const string RustId = ComponentCatalog.RustId;

    public static readonly LanguageMenuUnit Java = new()
    {
        Id = JavaId,
        DisplayName = "Java",
        Description = "OpenJDK、OracleJDK、ZuluJDK 三个来源",
        Glyph = "\uE943",
        // Java 单元使用通用 Java 图标，不再复用 OpenJDK 的图标。
        IconSource = "Assets/java.ico",
        ComponentIds = ComponentCatalog.JavaFamilyIds,
        IsAvailable = true
    };

    public static readonly LanguageMenuUnit JavaScript = new()
    {
        Id = JavaScriptId,
        DisplayName = ComponentCatalog.JavaScript.DisplayName,
        Description = ComponentCatalog.JavaScript.Description,
        Glyph = ComponentCatalog.JavaScript.Glyph,
        IconSource = ComponentCatalog.JavaScript.IconSource,
        ComponentIds = [ComponentCatalog.JavaScriptId],
        IsAvailable = ComponentCatalog.JavaScript.IsAvailable
    };

    public static readonly LanguageMenuUnit Python = new()
    {
        Id = PythonId,
        DisplayName = ComponentCatalog.Python.DisplayName,
        Description = ComponentCatalog.Python.Description,
        Glyph = ComponentCatalog.Python.Glyph,
        IconSource = ComponentCatalog.Python.IconSource,
        ComponentIds = [ComponentCatalog.PythonId],
        IsAvailable = ComponentCatalog.Python.IsAvailable
    };

    public static readonly LanguageMenuUnit Rust = new()
    {
        Id = RustId,
        DisplayName = ComponentCatalog.Rust.DisplayName,
        Description = ComponentCatalog.Rust.Description,
        Glyph = ComponentCatalog.Rust.Glyph,
        IconSource = ComponentCatalog.Rust.IconSource,
        ComponentIds = [ComponentCatalog.RustId],
        IsAvailable = ComponentCatalog.Rust.IsAvailable
    };

    public static IReadOnlyList<LanguageMenuUnit> All { get; } = [Java, JavaScript, Python, Rust];

    public static LanguageMenuUnit? Find(string? id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : All.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<ComponentDefinition> GetComponents(LanguageMenuUnit unit) =>
        unit.ComponentIds
            .Select(ComponentCatalog.Find)
            .Where(item => item is not null)
            .Cast<ComponentDefinition>()
            .ToList();
}
