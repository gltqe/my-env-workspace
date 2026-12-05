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

    /// <summary>
    /// 订阅者关心的消息号。WndProc 会收到窗口的每一条消息（鼠标、键盘、重绘等），
    /// 不在白名单里的消息直接透传，避免为无关消息分配事件参数。
    /// </summary>
    private readonly HashSet<uint> _watchedMessages = [];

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

    /// <summary>声明需要监听的消息号。订阅者初始化时调用。</summary>
    public void WatchMessage(uint message) => _watchedMessages.Add(message);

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
        // 白名单过滤：绝大多数消息无人关心，直接交给系统默认过程。
        if (MessageReceived is { } handlers && _watchedMessages.Contains(msg))
        {
            var args = new WindowMessageEventArgs(msg, wParam, lParam);
            handlers(this, args);
            if (args.Handled)
            {
                return args.Result;
            }
        }

        return NativeMethods.CallWindowProc(_originalWindowProc, hWnd, msg, wParam, lParam);
    }
}
