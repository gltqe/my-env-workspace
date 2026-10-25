using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace MyEnv.Controls;

/// <summary>
/// 小问号图标。鼠标悬停或键盘聚焦时显示说明文字，
/// 用来替代页面上大段常驻的提示文本。
/// </summary>
public sealed partial class HintIcon : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(HintIcon),
        new PropertyMetadata(string.Empty, OnTextChanged));

    private ToolTip? _toolTip;

    public HintIcon()
    {
        InitializeComponent();

        // ToolTipService 自带的悬停延迟大约 1 秒，体感偏慢。
        // 这里自己控制 ToolTip 的 IsOpen，在指针进入或获得键盘焦点时立即显示。
        PointerEntered += (_, _) => OpenToolTip();
        PointerExited += (_, _) => CloseToolTip();
        GotFocus += (_, _) => OpenToolTip();
        LostFocus += (_, _) => CloseToolTip();
        Unloaded += (_, _) => CloseToolTip();
    }

    /// <summary>悬停时显示的说明文字。</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (HintIcon)d;
        control.ApplyText(e.NewValue as string ?? string.Empty);
    }

    private void ApplyText(string text)
    {
        CloseToolTip();
        AutomationProperties.SetName(this, text);

        if (string.IsNullOrWhiteSpace(text))
        {
            ToolTipService.SetToolTip(this, null);
            _toolTip = null;
            return;
        }

        // 用 ToolTip 对象而不是字符串，才能通过 IsOpen 立即显示。
        _toolTip = new ToolTip
        {
            Content = text,
            Placement = PlacementMode.Top,
            PlacementTarget = this
        };
        ToolTipService.SetToolTip(this, _toolTip);
    }

    private void OpenToolTip()
    {
        if (_toolTip is not null)
        {
            _toolTip.IsOpen = true;
        }
    }

    private void CloseToolTip()
    {
        if (_toolTip is not null)
        {
            _toolTip.IsOpen = false;
        }
    }
}
