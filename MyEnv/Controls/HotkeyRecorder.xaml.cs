using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using MyEnv.Interop;
using MyEnv.Models;
using Windows.System;

namespace MyEnv.Controls;

/// <summary>
/// 快捷键录制框。获得焦点后直接按下组合键即可录制；
/// 至少需要 Ctrl / Alt / Win 中的一个修饰键，避免抢占普通的字母输入。
/// </summary>
public sealed partial class HotkeyRecorder : UserControl
{
    private const string RecordingHint = "请按下快捷键…";
    private const string ModifierHint = "请同时按下 Ctrl、Alt 或 Win";

    private HotkeySetting? _setting;
    private HotkeySetting? _settingBeforeRecording;
    private bool _isRecording;
    private bool _hasCaptured;

    public HotkeyRecorder()
    {
        InitializeComponent();
        UpdateDisplay();
    }

    /// <summary>当前录制到的快捷键。null 表示未设置。</summary>
    public HotkeySetting? Setting => _setting;

    /// <summary>从设置中加载已有的快捷键。</summary>
    public void SetSetting(HotkeySetting? setting)
    {
        _setting = Clone(setting);
        _settingBeforeRecording = Clone(setting);
        if (!_isRecording)
        {
            UpdateDisplay();
        }
    }

    /// <summary>清除快捷键。</summary>
    public void Clear()
    {
        _setting = null;
        _settingBeforeRecording = null;
        _hasCaptured = true;
        UpdateDisplay();
    }

    private void RecorderTextBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (_isRecording)
        {
            return;
        }

        _isRecording = true;
        _hasCaptured = false;
        _settingBeforeRecording = Clone(_setting);
        RecorderTextBox.Text = RecordingHint;
    }

    private void RecorderTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        _isRecording = false;

        // 没有成功按下组合键就离开焦点时，恢复成原来的设置。
        if (!_hasCaptured)
        {
            _setting = Clone(_settingBeforeRecording);
        }

        UpdateDisplay();
    }

    private void RecorderTextBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!_isRecording)
        {
            return;
        }

        var modifiers = GetPressedModifiers();

        // Tab 用于键盘导航：没有 Ctrl / Alt / Win 时不拦截，正常切换焦点。
        if (e.Key == VirtualKey.Tab &&
            (modifiers & (HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Win)) == 0)
        {
            return;
        }

        e.Handled = true;

        if (e.Key == VirtualKey.Escape)
        {
            _setting = Clone(_settingBeforeRecording);
            _hasCaptured = false;
            RecorderTextBox.Text = RecordingHint;
            return;
        }

        if (IsModifierKey(e.Key))
        {
            RecorderTextBox.Text = modifiers == HotkeyModifiers.None
                ? RecordingHint
                : HotkeyDisplayHelper.Format(modifiers, 0);
            return;
        }

        if ((modifiers & (HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Win)) == 0)
        {
            RecorderTextBox.Text = ModifierHint;
            return;
        }

        _setting = new HotkeySetting
        {
            Modifiers = modifiers,
            VirtualKey = (int)e.Key
        };
        _hasCaptured = true;
        _settingBeforeRecording = Clone(_setting);
        UpdateDisplay();
    }

    private void UpdateDisplay()
    {
        RecorderTextBox.Text = HotkeyDisplayHelper.Format(_setting);
    }

    private static bool IsModifierKey(VirtualKey key) =>
        key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl
            or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu
            or VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift
            or VirtualKey.LeftWindows or VirtualKey.RightWindows;

    private static HotkeyModifiers GetPressedModifiers()
    {
        var result = HotkeyModifiers.None;

        if (IsPressed(VirtualKey.Control) || IsPressed(VirtualKey.LeftControl) || IsPressed(VirtualKey.RightControl))
        {
            result |= HotkeyModifiers.Control;
        }

        if (IsPressed(VirtualKey.Menu) || IsPressed(VirtualKey.LeftMenu) || IsPressed(VirtualKey.RightMenu))
        {
            result |= HotkeyModifiers.Alt;
        }

        if (IsPressed(VirtualKey.Shift) || IsPressed(VirtualKey.LeftShift) || IsPressed(VirtualKey.RightShift))
        {
            result |= HotkeyModifiers.Shift;
        }

        if (IsPressed(VirtualKey.LeftWindows) || IsPressed(VirtualKey.RightWindows))
        {
            result |= HotkeyModifiers.Win;
        }

        return result;
    }

    private static bool IsPressed(VirtualKey key) =>
        (NativeMethods.GetKeyState((int)key) & NativeMethods.KeyPressedMask) != 0;

    private static HotkeySetting? Clone(HotkeySetting? setting) =>
        setting is null
            ? null
            : new HotkeySetting
            {
                Modifiers = setting.Modifiers,
                VirtualKey = setting.VirtualKey
            };
}
