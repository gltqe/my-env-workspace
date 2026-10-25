using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace MyEnv.Core;

/// <summary>
/// 可视化树查找工具。控件模板内部的元素（例如 TextBox / RichEditBox 自带的 ScrollViewer）
/// 没有公开属性可以直接拿到，只能沿可视化树向下查找。
/// </summary>
public static class VisualTreeUtilities
{
    /// <summary>递归查找第一个指定类型的后代元素；找不到时返回 null。</summary>
    public static T? FindDescendant<T>(DependencyObject root)
        where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                return match;
            }

            if (FindDescendant<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }
}
