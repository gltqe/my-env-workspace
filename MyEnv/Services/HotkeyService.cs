using System.Runtime.InteropServices;
using MyEnv.Core;
using MyEnv.Interop;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>
/// 全局快捷键管理。通过 RegisterHotKey 注册系统级快捷键，
/// 并通过共享的 WindowMessageRouter 接收 WM_HOTKEY。
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private WindowMessageRouter? _messageRouter;
    private IntPtr _windowHandle;
    private bool _isRegistered;

    /// <summary>按下已注册的全局快捷键时触发。</summary>
    public event EventHandler? Pressed;

    /// <summary>绑定主窗口消息路由。只需要在窗口创建后调用一次。</summary>
    public void Initialize(WindowMessageRouter messageRouter)
    {
        if (_messageRouter is not null || messageRouter.WindowHandle == IntPtr.Zero)
        {
            return;
        }

        _messageRouter = messageRouter;
        _windowHandle = messageRouter.WindowHandle;
        // 只监听 WM_HOTKEY，其余窗口消息不进入事件分发。
        _messageRouter.WatchMessage(NativeMethods.WmHotkey);
        _messageRouter.MessageReceived += OnWindowMessage;
    }

    /// <summary>
    /// 应用一条快捷键设置。传入 null 或无效设置表示取消快捷键。
    /// 注册失败通常是因为组合键已被其他程序占用。
    /// </summary>
    public OperationResult Apply(HotkeySetting? setting)
    {
        Unregister();

        if (setting is null || !setting.IsValid)
        {
            return OperationResult.Ok("快捷键已清除。");
        }

        if (_messageRouter is null)
        {
            return OperationResult.Fail("窗口尚未准备好，无法注册全局快捷键。");
        }

        var modifiers = ToNativeModifiers(setting.Modifiers) | NativeMethods.ModNoRepeat;
        if (!NativeMethods.RegisterHotKey(
                _windowHandle,
                AppConstants.HotkeyId,
                modifiers,
                (uint)setting.VirtualKey))
        {
            var errorCode = Marshal.GetLastWin32Error();
            AppLog.Warn($"注册全局快捷键失败，错误码：{errorCode}");
            return OperationResult.Fail(
                errorCode == 1409
                    ? "这个快捷键已经被其他程序占用了，请换一个组合键。"
                    : $"注册快捷键失败（错误码 {errorCode}），请换一个组合键试试。");
        }

        _isRegistered = true;
        return OperationResult.Ok(
            $"快捷键 {HotkeyDisplayHelper.Format(setting)} 已生效。");
    }

    public void Dispose()
    {
        Unregister();

        if (_messageRouter is not null)
        {
            _messageRouter.MessageReceived -= OnWindowMessage;
            _messageRouter = null;
        }
    }

    private void Unregister()
    {
        if (!_isRegistered)
        {
            return;
        }

        NativeMethods.UnregisterHotKey(_windowHandle, AppConstants.HotkeyId);
        _isRegistered = false;
    }

    private void OnWindowMessage(object? sender, WindowMessageEventArgs args)
    {
        if (args.Message == NativeMethods.WmHotkey && args.WParam.ToInt32() == AppConstants.HotkeyId)
        {
            args.Handled = true;
            Pressed?.Invoke(this, EventArgs.Empty);
        }
    }

    private static uint ToNativeModifiers(HotkeyModifiers modifiers)
    {
        var result = 0u;
        if (modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            result |= NativeMethods.ModAlt;
        }

        if (modifiers.HasFlag(HotkeyModifiers.Control))
        {
            result |= NativeMethods.ModControl;
        }

        if (modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            result |= NativeMethods.ModShift;
        }

        if (modifiers.HasFlag(HotkeyModifiers.Win))
        {
            result |= NativeMethods.ModWin;
        }

        return result;
    }
}
