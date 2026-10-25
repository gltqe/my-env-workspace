using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace MyEnv.Converters;

/// <summary>把 bool 转成 Visibility。把 Invert 设为 true 可以反向使用。</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var flag = value is bool boolean && boolean;
        if (Invert)
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>
/// 把 Assets 下的相对路径转成 ImageSource。
/// 直接绑定字符串到 Image.Source 时，空字符串会让 x:Bind 抛“无法转换为 ImageSource”；
/// 这里对空值返回 null，并按扩展名区分 SVG（SvgImageSource）和普通位图（BitmapImage）。
/// </summary>
public sealed class AssetPathToImageSourceConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not string path || string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var uri = new Uri($"ms-appx:///{path.TrimStart('/')}");
        return string.Equals(Path.GetExtension(path), ".svg", StringComparison.OrdinalIgnoreCase)
            ? new SvgImageSource(uri)
            : new BitmapImage(uri);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>
/// 根据状态返回主题画刷：激活状态使用成功色或强调色，未激活使用次要文字色。
/// 用于运行状态圆点、“当前使用”等小标识。
/// </summary>
public sealed class StatusBrushConverter : IValueConverter
{
    /// <summary>激活时是否使用强调色（否则使用绿色成功色）。</summary>
    public bool UseAccentWhenActive { get; set; }

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var isActive = value is bool boolean && boolean;
        var resourceKey = isActive
            ? (UseAccentWhenActive ? "AccentFillColorDefaultBrush" : "SystemFillColorSuccessBrush")
            : "TextFillColorTertiaryBrush";

        if (Application.Current.Resources.TryGetValue(resourceKey, out var resource) &&
            resource is Brush brush)
        {
            return brush;
        }

        return new SolidColorBrush(isActive ? Color.FromArgb(255, 46, 160, 67) : Color.FromArgb(255, 138, 138, 138));
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
