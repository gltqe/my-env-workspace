using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace MyEnv.Core;

/// <summary>
/// 按元素的实际主题解析画笔。
/// 本应用把浅色 / 深色切换应用在窗口根元素上，而 Application.Current.Resources
/// 的主题字典按应用级主题取值，可能在用户手动切换主题后取到另一套颜色；
/// 这里统一按 element.ActualTheme 从 App.xaml 的主题字典中查。
/// </summary>
public static class ThemeBrushes
{
    /// <summary>成功状态色（例如“运行中”圆点和文字）。</summary>
    public const string StatusSuccessBrush = "StatusSuccessBrush";

    /// <summary>错误状态色（例如“与安装记录不一致”的提示）。</summary>
    public const string StatusCriticalBrush = "StatusCriticalBrush";

    /// <summary>正文主色，用于把动态改过颜色的文字恢复为默认颜色。</summary>
    public const string StatusPrimaryTextBrush = "StatusPrimaryTextBrush";

    /// <summary>次要文字色，用于“已停止”等非活动状态。</summary>
    public const string StatusSecondaryTextBrush = "StatusSecondaryTextBrush";

    /// <summary>三级文字色，用于“读取中…”等占位提示。</summary>
    public const string StatusTertiaryTextBrush = "StatusTertiaryTextBrush";

    public static Brush Resolve(FrameworkElement element, string resourceKey)
    {
        var themeKey = element.ActualTheme == ElementTheme.Dark ? "Dark" : "Light";
        if (Application.Current.Resources.ThemeDictionaries.TryGetValue(themeKey, out var themeObject) &&
            themeObject is ResourceDictionary themeDictionary &&
            themeDictionary.TryGetValue(resourceKey, out var value) &&
            value is Brush brush)
        {
            return brush;
        }

        // 主题字典缺失属于打包错误；返回透明画笔比崩溃更温和，也不引入硬编码颜色。
        return new SolidColorBrush(Colors.Transparent);
    }
}
