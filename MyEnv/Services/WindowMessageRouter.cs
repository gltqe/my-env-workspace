using System.Runtime.InteropServices;
using MyEnv.Core;
using MyEnv.Interop;

namespace MyEnv.Services;

/// <summary>窗口消息事件参数。订阅者可以把 Handled 设为 true 阻止消息继续传递。</summary>
public sealed class WindowMessageEventArgs : EventArgs
{
    public WindowMessageEventArgs(uint message, IntPtr wParam, IntPtr lParam)
    {
        Message = message;
        WParam = wParam;
        LParam = lParam;
    }

    public uint Message { get; }

    public IntPtr WParam { get; }

    public IntPtr LParam { get; }

    /// <summary>是否已经处理。设为 true 后不再交给系统默认窗口过程。</summary>
    public bool Handled { get; set; }

    /// <summary>处理消息后返回给系统的结果。</summary>
    public IntPtr Result { get; set; }
}

/// <summary>
/// 主窗口的消息路由。一个窗口只能有一个自定义窗口过程，
/// 因此快捷键、单实例唤醒等需要监听窗口消息的功能统一走这里，
/// 避免多个 SetWindowLongPtr 互相覆盖。
/// </summary>
public sealed class WindowMessageRouter : IDisposable
{
    private readonly NativeMethods.WindowProc _windowProc;
    private IntPtr _windowHandle;
    private IntPtr _originalWindowProc;
    private bool _isHooked;

    public WindowMessageRouter()
    {
        // 必须保存委托引用，否则窗口过程被垃圾回收后应用会崩溃。
        _windowProc = WndProc;
    }

    public IntPtr WindowHandle => _windowHandle;

    public event EventHandler<WindowMessageEventArgs>? MessageReceived;

    /// <summary>接管主窗口的消息过程。只需要调用一次。</summary>
    public bool Initialize(IntPtr windowHandle)
    {
        if (_isHooked)
        {
            return true;
        }

        if (windowHandle == IntPtr.Zero)
        {
            return false;
        }

        _windowHandle = windowHandle;
        _originalWindowProc = NativeMethods.SetWindowLongPtr(
            windowHandle,
            NativeMethods.GwlWndProc,
            Marshal.GetFunctionPointerForDelegate(_windowProc));

        if (_originalWindowProc == IntPtr.Zero)
        {
            AppLog.Error("接管主窗口消息过程失败", new InvalidOperationException("SetWindowLongPtr 返回 0。"));
            _windowHandle = IntPtr.Zero;
            return false;
        }

        _isHooked = true;
        return true;
    }

    public void Dispose()
    {
        if (!_isHooked)
        {
            return;
        }

        NativeMethods.SetWindowLongPtr(_windowHandle, NativeMethods.GwlWndProc, _originalWindowProc);
        _isHooked = false;
        _windowHandle = IntPtr.Zero;
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (MessageReceived is { } handlers)
        {
            var args = new WindowMessageEventArgs(msg, wParam, lParam);
            foreach (EventHandler<WindowMessageEventArgs> handler in handlers.GetInvocationList())
            {
                handler(this, args);
                if (args.Handled)
                {
                    return args.Result;
                }
            }
        }

        return NativeMethods.CallWindowProc(_originalWindowProc, hWnd, msg, wParam, lParam);
    }
}
