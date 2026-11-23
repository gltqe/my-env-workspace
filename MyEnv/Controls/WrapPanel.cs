using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace MyEnv.Controls;

/// <summary>
/// 按行自动换行的横向布局面板。
///
/// WinUI 3 没有现成的 WrapPanel，而管理操作按钮在窗口变窄时会被横向
/// StackPanel 裁掉。这里实现一个最小可用的 WrapPanel：
/// 子元素从左到右排列，本行放不下时自动换到下一行。
/// </summary>
public sealed class WrapPanel : Panel
{
    public static readonly DependencyProperty HorizontalSpacingProperty = DependencyProperty.Register(
        nameof(HorizontalSpacing),
        typeof(double),
        typeof(WrapPanel),
        new PropertyMetadata(8.0, OnSpacingChanged));

    public static readonly DependencyProperty VerticalSpacingProperty = DependencyProperty.Register(
        nameof(VerticalSpacing),
        typeof(double),
        typeof(WrapPanel),
        new PropertyMetadata(8.0, OnSpacingChanged));

    /// <summary>同一行相邻子元素之间的水平间距。</summary>
    public double HorizontalSpacing
    {
        get => (double)GetValue(HorizontalSpacingProperty);
        set => SetValue(HorizontalSpacingProperty, value);
    }

    /// <summary>相邻两行之间的垂直间距。</summary>
    public double VerticalSpacing
    {
        get => (double)GetValue(VerticalSpacingProperty);
        set => SetValue(VerticalSpacingProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var maxWidth = double.IsInfinity(availableSize.Width)
            ? double.PositiveInfinity
            : availableSize.Width;
        var rowWidth = 0.0;
        var rowHeight = 0.0;
        var totalHeight = 0.0;
        var desiredWidth = 0.0;
        var hasChildInRow = false;

        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed)
            {
                continue;
            }

            // 宽度交给子元素按内容测量；高度沿用外部可用高度，避免按钮被压扁。
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            var childSize = child.DesiredSize;

            if (hasChildInRow &&
                !double.IsInfinity(maxWidth) &&
                rowWidth + HorizontalSpacing + childSize.Width > maxWidth)
            {
                // 当前行放不下：结束这一行，从下一行重新开始。
                desiredWidth = Math.Max(desiredWidth, rowWidth);
                totalHeight += rowHeight + VerticalSpacing;
                rowWidth = 0;
                rowHeight = 0;
                hasChildInRow = false;
            }

            if (hasChildInRow)
            {
                rowWidth += HorizontalSpacing;
            }

            rowWidth += childSize.Width;
            rowHeight = Math.Max(rowHeight, childSize.Height);
            hasChildInRow = true;
        }

        desiredWidth = Math.Max(desiredWidth, rowWidth);
        totalHeight += rowHeight;

        return new Size(desiredWidth, totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var rowWidth = 0.0;
        var rowHeight = 0.0;
        var y = 0.0;
        var hasChildInRow = false;

        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed)
            {
                continue;
            }

            var childSize = child.DesiredSize;
            if (hasChildInRow &&
                !double.IsInfinity(finalSize.Width) &&
                rowWidth + HorizontalSpacing + childSize.Width > finalSize.Width)
            {
                rowWidth = 0;
                y += rowHeight + VerticalSpacing;
                rowHeight = 0;
                hasChildInRow = false;
            }

            if (hasChildInRow)
            {
                rowWidth += HorizontalSpacing;
            }

            child.Arrange(new Rect(rowWidth, y, childSize.Width, childSize.Height));
            rowWidth += childSize.Width;
            rowHeight = Math.Max(rowHeight, childSize.Height);
            hasChildInRow = true;
        }

        return finalSize;
    }

    private static void OnSpacingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((WrapPanel)d).InvalidateMeasure();
    }
}
