using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using MyEnv.Core;

namespace MyEnv.Controls;

/// <summary>
/// 窗口顶部的浮动提示。类似 ElementUI 的 Message：
/// 出现后自动消失、不阻塞操作，也不占页面布局。
/// </summary>
public sealed partial class ToastHost : UserControl
{
    private readonly List<ToastEntry> _toasts = [];

    public ToastHost()
    {
        InitializeComponent();
    }

    /// <summary>显示一条浮动提示。success 使用绿色、warning 使用黄色、error 使用红色。</summary>
    public void Show(string message, InfoBarSeverity severity = InfoBarSeverity.Success)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        // 最多同时显示几条，超出时移除最早的一条，避免提示堆满窗口。
        while (_toasts.Count >= AppConstants.ToastMaxVisible)
        {
            RemoveImmediately(_toasts[0]);
        }

        var infoBar = new InfoBar
        {
            Message = message,
            Severity = severity,
            IsOpen = true,
            IsClosable = false,
            MinWidth = 320,
            HorizontalAlignment = HorizontalAlignment.Center,
            Opacity = 0,
            RenderTransform = new TranslateTransform { Y = -12 }
        };

        // 使用原生 ThemeShadow，让提示浮在页面上方；Translation.Z 决定阴影高度。
        infoBar.Shadow = new ThemeShadow();
        infoBar.Translation = new Vector3(0, 0, 32);

        ToastPanel.Children.Add(infoBar);

        var entry = new ToastEntry(infoBar, GetDuration(severity));
        _toasts.Add(entry);

        AnimateIn(infoBar);

        entry.Timer.Tick += (_, _) => Dismiss(entry);
        entry.Timer.Start();
    }

    /// <summary>错误和警告停留更久，但仍然会自动消失；成功 / 普通提示保持原来的短时间。</summary>
    private static int GetDuration(InfoBarSeverity severity) => severity switch
    {
        InfoBarSeverity.Error => AppConstants.ToastErrorDurationMilliseconds,
        InfoBarSeverity.Warning => AppConstants.ToastWarningDurationMilliseconds,
        _ => AppConstants.ToastDurationMilliseconds
    };

    private static void AnimateIn(InfoBar infoBar)
    {
        var storyboard = new Storyboard();

        var fade = new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = new Duration(TimeSpan.FromMilliseconds(AppConstants.ToastFadeMilliseconds))
        };
        Storyboard.SetTarget(fade, infoBar);
        Storyboard.SetTargetProperty(fade, "Opacity");
        storyboard.Children.Add(fade);

        if (infoBar.RenderTransform is TranslateTransform transform)
        {
            var slide = new DoubleAnimation
            {
                From = -12,
                To = 0,
                Duration = new Duration(TimeSpan.FromMilliseconds(AppConstants.ToastFadeMilliseconds)),
                EnableDependentAnimation = true
            };
            Storyboard.SetTarget(slide, transform);
            Storyboard.SetTargetProperty(slide, "Y");
            storyboard.Children.Add(slide);
        }

        storyboard.Begin();
    }

    private void Dismiss(ToastEntry entry)
    {
        if (entry.IsClosing)
        {
            return;
        }

        entry.IsClosing = true;
        entry.Timer.Stop();

        var storyboard = new Storyboard();
        var fade = new DoubleAnimation
        {
            To = 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(AppConstants.ToastFadeMilliseconds))
        };
        Storyboard.SetTarget(fade, entry.Control);
        Storyboard.SetTargetProperty(fade, "Opacity");

        storyboard.Children.Add(fade);
        storyboard.Completed += (_, _) =>
        {
            ToastPanel.Children.Remove(entry.Control);
            _toasts.Remove(entry);
        };
        storyboard.Begin();
    }

    private void RemoveImmediately(ToastEntry entry)
    {
        entry.Timer.Stop();
        ToastPanel.Children.Remove(entry.Control);
        _toasts.Remove(entry);
    }

    private sealed class ToastEntry
    {
        public ToastEntry(InfoBar control, int durationMilliseconds)
        {
            Control = control;
            Timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(durationMilliseconds)
            };
        }

        public InfoBar Control { get; }

        public DispatcherTimer Timer { get; }

        public bool IsClosing { get; set; }
    }
}
