using System.Text;

namespace MyEnv.Models;

/// <summary>快捷键中的修饰键。使用 Flags，因为可能同时按下多个修饰键。</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Win = 8
}

/// <summary>
/// 一条全局快捷键设置。VirtualKey 使用 Windows.System.VirtualKey 的数值，
/// 这样不需要依赖 UI 类型也能持久化到 JSON。
/// </summary>
public sealed class HotkeySetting
{
    public HotkeyModifiers Modifiers { get; set; }

    public int VirtualKey { get; set; }

    public bool IsValid => Modifiers != HotkeyModifiers.None && VirtualKey > 0;

    public static HotkeySetting CreateDefault() => new()
    {
        Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt,
        VirtualKey = 0x4D // M
    };

    public string ToDisplayString() => HotkeyDisplayHelper.Format(Modifiers, VirtualKey);
}

/// <summary>把快捷键转换成用户可读的文本。</summary>
public static class HotkeyDisplayHelper
{
    public static string Format(HotkeyModifiers modifiers, int virtualKey)
    {
        if (modifiers == HotkeyModifiers.None && virtualKey == 0)
        {
            return "未设置";
        }

        var builder = new StringBuilder();
        AppendModifier(builder, modifiers, HotkeyModifiers.Control, "Ctrl");
        AppendModifier(builder, modifiers, HotkeyModifiers.Alt, "Alt");
        AppendModifier(builder, modifiers, HotkeyModifiers.Shift, "Shift");
        AppendModifier(builder, modifiers, HotkeyModifiers.Win, "Win");

        if (virtualKey > 0)
        {
            if (builder.Length > 0)
            {
                builder.Append(" + ");
            }

            builder.Append(GetKeyName(virtualKey));
        }

        return builder.ToString();
    }

    public static string Format(HotkeySetting? setting) =>
        setting is null ? "未设置" : Format(setting.Modifiers, setting.VirtualKey);

    private static void AppendModifier(StringBuilder builder, HotkeyModifiers current, HotkeyModifiers flag, string name)
    {
        if (!current.HasFlag(flag))
        {
            return;
        }

        if (builder.Length > 0)
        {
            builder.Append(" + ");
        }

        builder.Append(name);
    }

    private static string GetKeyName(int virtualKey)
    {
        // 常用按键给出可读名称，其余退回 VirtualKey 的枚举名。
        if (virtualKey is >= 0x41 and <= 0x5A)
        {
            return ((char)virtualKey).ToString();
        }

        if (virtualKey is >= 0x30 and <= 0x39)
        {
            return ((char)virtualKey).ToString();
        }

        if (virtualKey is >= 0x60 and <= 0x69)
        {
            return $"Num{virtualKey - 0x60}";
        }

        if (virtualKey is >= 0x70 and <= 0x87)
        {
            return $"F{virtualKey - 0x6F}";
        }

        return virtualKey switch
        {
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0D => "Enter",
            0x1B => "Esc",
            0x20 => "Space",
            0x21 => "PageUp",
            0x22 => "PageDown",
            0x23 => "End",
            0x24 => "Home",
            0x25 => "←",
            0x26 => "↑",
            0x27 => "→",
            0x28 => "↓",
            0x2D => "Insert",
            0x2E => "Delete",
            0xBA => ";",
            0xBB => "=",
            0xBC => ",",
            0xBD => "-",
            0xBE => ".",
            0xBF => "/",
            0xC0 => "`",
            0xDB => "[",
            0xDC => "\\",
            0xDD => "]",
            0xDE => "'",
            _ => $"Key{virtualKey}"
        };
    }
}
