using Microsoft.UI.Xaml.Controls;

namespace MyEnv.Dialogs;

/// <summary>
/// 配置表单对话框共用的输入读取工具。
/// 两个常用配置对话框都需要把 NumberBox 的 double 值转成整数，
/// 这里集中处理空值、小数和越界，避免两个对话框各写一份容易不一致的校验。
/// </summary>
internal static class ConfigDialogInput
{
    /// <summary>读取 NumberBox 中的整数；空值、小数和越界时返回 false 并给出中文提示。</summary>
    public static bool TryReadInteger(
        NumberBox box,
        string label,
        int minimum,
        int maximum,
        out int value,
        out string error)
    {
        value = 0;
        error = string.Empty;

        if (double.IsNaN(box.Value))
        {
            error = $"请填写{label}。";
            return false;
        }

        if (box.Value != Math.Floor(box.Value))
        {
            error = $"{label}必须是整数。";
            return false;
        }

        if (box.Value < minimum || box.Value > maximum)
        {
            error = $"{label}必须在 {minimum} 到 {maximum} 之间。";
            return false;
        }

        value = (int)box.Value;
        return true;
    }
}
