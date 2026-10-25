using Windows.UI;

namespace MyEnv.Services.ConfigHighlighting;

/// <summary>
/// 语法高亮配色。浅色与深色主题分别取色，保证在两种背景上都有足够的对比度。
/// 颜色参考常见代码编辑器的配色方案。
/// </summary>
public static class ConfigSyntaxPalette
{
    /// <summary>根据语义类型和当前主题取色。</summary>
    public static Color GetColor(ConfigSyntaxToken token, bool isDark)
    {
        var (light, dark) = Resolve(token);
        return isDark ? dark : light;
    }

    private static (Color Light, Color Dark) Resolve(ConfigSyntaxToken token) => token switch
    {
        ConfigSyntaxToken.Comment => (Rgb(0x00, 0x80, 0x00), Rgb(0x6A, 0x99, 0x55)),
        ConfigSyntaxToken.Directive => (Rgb(0x04, 0x51, 0xA5), Rgb(0x56, 0x9C, 0xD6)),
        ConfigSyntaxToken.Value => (Rgb(0x79, 0x5E, 0x26), Rgb(0xDC, 0xDC, 0xAA)),
        ConfigSyntaxToken.String => (Rgb(0xA3, 0x15, 0x15), Rgb(0xCE, 0x91, 0x78)),
        ConfigSyntaxToken.Number => (Rgb(0x09, 0x86, 0x58), Rgb(0xB5, 0xCE, 0xA8)),
        ConfigSyntaxToken.Section => (Rgb(0x80, 0x00, 0x00), Rgb(0x4E, 0xC9, 0xB0)),
        _ => (Rgb(0x00, 0x10, 0x80), Rgb(0x9C, 0xDC, 0xFE))
    };

    private static Color Rgb(byte red, byte green, byte blue) =>
        Color.FromArgb(0xFF, red, green, blue);
}
