using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using MyEnv.Core;
using MyEnv.Models;
using Windows.UI;

namespace MyEnv.Services;

/// <summary>
/// 负责应用外观：主题（浅色 / 深色 / 跟随系统）、窗口材质（Mica / Acrylic）
/// 以及标题栏按钮的配色。整个应用只操作一个主窗口，因此这里简单持有窗口引用。
/// </summary>
public sealed class ThemeService
{
    private Window? _window;
    private FrameworkElement? _rootElement;
    private BackdropKind? _appliedBackdrop;

    public void Initialize(Window window)
    {
        _window = window;
        _rootElement = window.Content as FrameworkElement;
        if (_rootElement is not null)
        {
            // 系统主题变化或控件主题切换后，系统标题栏按钮的前景色需要重新设置。
            _rootElement.ActualThemeChanged += (_, _) => ApplyTitleBarColors();
        }
    }

    /// <summary>把设置里的主题与材质应用到窗口。</summary>
    public void Apply(AppSettings settings)
    {
        if (_window is null || _rootElement is null)
        {
            return;
        }

        // 材质切换时先清空旧 Backdrop 再设置新的。
        // 直接给 SystemBackdrop 赋一个新对象在部分 Windows 版本上不会触发重绘，
        // 表现为“设置里换了材质但窗口没变化”；清空可以强制系统重新创建材质控制器。
        if (_appliedBackdrop != settings.Backdrop)
        {
            _window.SystemBackdrop = null;
            _window.SystemBackdrop = settings.Backdrop == BackdropKind.Acrylic
                ? new DesktopAcrylicBackdrop()
                : new MicaBackdrop { Kind = MicaKind.Base };
            _appliedBackdrop = settings.Backdrop;
        }

        _rootElement.RequestedTheme = settings.Theme switch
        {
            AppThemeMode.Light => ElementTheme.Light,
            AppThemeMode.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default
        };

        ApplyTitleBarColors();

        AppLog.Info(
            $"已应用外观：主题={settings.Theme}，材质={settings.Backdrop}，"
            + $"Mica 支持={MicaController.IsSupported()}，Acrylic 支持={DesktopAcrylicController.IsSupported()}");
    }

    /// <summary>查询当前系统是否支持指定材质。远程桌面或虚拟机中通常都返回 false。</summary>
    public static bool IsBackdropSupported(BackdropKind kind) =>
        kind == BackdropKind.Acrylic
            ? DesktopAcrylicController.IsSupported()
            : MicaController.IsSupported();

    /// <summary>
    /// 标题栏按钮由系统绘制，扩展标题栏后需要手动把背景设为透明，
    /// 并根据当前明暗主题设置前景色，避免按钮在材质背景上看不见。
    /// </summary>
    private void ApplyTitleBarColors()
    {
        if (_window is null || _rootElement is null)
        {
            return;
        }

        var titleBar = _window.AppWindow.TitleBar;
        var isDark = _rootElement.ActualTheme == ElementTheme.Dark
                     || (_rootElement.ActualTheme == ElementTheme.Default
                         && Application.Current.RequestedTheme == ApplicationTheme.Dark);

        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        titleBar.ButtonForegroundColor = isDark ? Colors.White : Color.FromArgb(255, 32, 32, 32);
        titleBar.ButtonInactiveForegroundColor = isDark
            ? Color.FromArgb(255, 160, 160, 160)
            : Color.FromArgb(255, 120, 120, 120);
        titleBar.ButtonHoverBackgroundColor = isDark
            ? Color.FromArgb(40, 255, 255, 255)
            : Color.FromArgb(24, 0, 0, 0);
        titleBar.ButtonHoverForegroundColor = titleBar.ButtonForegroundColor;
        titleBar.ButtonPressedBackgroundColor = isDark
            ? Color.FromArgb(70, 255, 255, 255)
            : Color.FromArgb(40, 0, 0, 0);
        titleBar.ButtonPressedForegroundColor = titleBar.ButtonForegroundColor;
    }
}
