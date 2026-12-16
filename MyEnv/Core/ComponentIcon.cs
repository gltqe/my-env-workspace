using System.Collections.Concurrent;
using System.IO;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using MyEnv.Models;

namespace MyEnv.Core;

/// <summary>
/// 组件图标的统一入口。
/// 每个组件在 Assets 下有一份官网 favicon（随程序打包），优先显示图片；
/// 图片缺失时退回 Segoe Fluent Icons 字形，保证任何情况下都不会出现空白图标。
/// </summary>
public static class ComponentIcon
{
    /// <summary>
    /// 图标文件是否存在的结果缓存。资源目录在运行期间不会变化，
    /// 菜单重建、页面切换反复调用时无需每次都做磁盘检查。
    /// </summary>
    private static readonly ConcurrentDictionary<string, bool> AssetExistsCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>判断 Assets 下的图标文件是否真的存在（兼容调试输出目录和单文件解压目录）。</summary>
    public static bool HasAsset(string? assetPath)
    {
        if (string.IsNullOrWhiteSpace(assetPath))
        {
            return false;
        }

        return AssetExistsCache.GetOrAdd(assetPath, static path => CheckAssetExists(path));
    }

    private static bool CheckAssetExists(string assetPath)
    {
        var relative = assetPath.Replace('/', Path.DirectorySeparatorChar);
        var baseDirectory = AppContext.BaseDirectory;
        if (File.Exists(Path.Combine(baseDirectory, relative)))
        {
            return true;
        }

        // 单文件发布时资源可能被解压到单独目录，这里再用 exe 所在目录兜底检查一次。
        var executableDirectory = Path.GetDirectoryName(Environment.ProcessPath);
        return !string.IsNullOrWhiteSpace(executableDirectory) &&
               File.Exists(Path.Combine(executableDirectory, relative));
    }

    /// <summary>把 Assets 相对路径转成 ImageSource；文件不存在时返回 null。</summary>
    public static ImageSource? CreateImageSource(string? assetPath)
    {
        if (!HasAsset(assetPath))
        {
            return null;
        }

        var uri = new Uri($"ms-appx:///{assetPath!.TrimStart('/')}");
        return string.Equals(Path.GetExtension(assetPath), ".svg", StringComparison.OrdinalIgnoreCase)
            ? new SvgImageSource(uri)
            : new BitmapImage(uri);
    }

    /// <summary>
    /// 生成 NavigationView 的菜单图标：有图片用图片，否则用组件字形。
    /// </summary>
    public static IconElement CreateNavigationIcon(ComponentDefinition definition) =>
        CreateNavigationIcon(definition.IconSource, definition.Glyph);

    /// <summary>
    /// 按图标相对路径和兜底字形生成 NavigationView 菜单图标。
    /// 语言菜单单元（如 Java）自身也使用图标时调用这个重载。
    /// </summary>
    public static IconElement CreateNavigationIcon(string? iconSource, string glyph)
    {
        var image = CreateImageSource(iconSource);
        return image is null
            ? new FontIcon { Glyph = glyph }
            : new ImageIcon { Source = image };
    }
}
