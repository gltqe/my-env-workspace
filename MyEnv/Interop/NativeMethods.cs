using System.Runtime.InteropServices;

namespace MyEnv.Interop;

/// <summary>
/// Win32 API 的集中声明。通过 P/Invoke 调用系统功能，避免在业务代码里散落 DllImport。
/// 这个类使用 partial，后续窗口、托盘、快捷键相关的声明可以继续补充在这里。
/// </summary>
public static partial class NativeMethods
{
    /// <summary>广播消息时使用的特殊窗口句柄（HWND_BROADCAST）。</summary>
    public static readonly IntPtr HwndBroadcast = new(0xFFFF);

    /// <summary>系统环境变量或设置发生变化时的窗口消息。</summary>
    public const int WmSettingChange = 0x001A;

    /// <summary>SendMessageTimeout 的选项：目标无响应时立即返回，避免卡住当前线程。</summary>
    public const uint SmtoAbortIfHung = 0x0002;

    /// <summary>
    /// 向所有顶层窗口广播消息。
    /// 修改用户环境变量后调用它，资源管理器会刷新环境，新打开的终端才能拿到新的值。
    /// </summary>
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        int msg,
        IntPtr wParam,
        string lParam,
        uint flags,
        uint timeout,
        out IntPtr result);

    public const int WmHotkey = 0x0312;
    public const int GwlWndProc = -4;
    public const int SwRestore = 9;

    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;
    public const uint ModNoRepeat = 0x4000;

    /// <summary>窗口过程委托。必须由调用方保存引用，防止被垃圾回收。</summary>
    public delegate IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    /// <summary>注册一个全局快捷键，按键时系统会向窗口发送 WM_HOTKEY。</summary>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    /// <summary>替换窗口过程，用于接收 WM_HOTKEY 消息。</summary>
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
    public static extern IntPtr CallWindowProc(
        IntPtr lpPrevWndFunc,
        IntPtr hWnd,
        uint msg,
        IntPtr wParam,
        IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    /// <summary>GetKeyState 返回值中表示“当前按下”的位。</summary>
    public const int KeyPressedMask = 0x8000;

    /// <summary>
    /// 读取某个虚拟键当前是否按下。这里用于录制快捷键时识别 Ctrl / Alt / Shift / Win。
    /// </summary>
    [DllImport("user32.dll")]
    public static extern short GetKeyState(int virtualKey);

    /// <summary>
    /// 注册一个全局唯一的窗口消息号。同名消息在不同进程里返回同一个值，
    /// 单实例唤醒正是依赖这一特性：新进程广播，已经在运行的进程接收。
    /// </summary>
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern uint RegisterWindowMessage(string lpString);

    /// <summary>向指定窗口投递消息。配合 HwndBroadcast 可以通知所有顶层窗口。</summary>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    // ---------------- 原生消息框 ----------------
    // 主窗口尚未创建或无法创建时（例如启动前发现数据根目录不可写），
    // 无法使用 WinUI ContentDialog，只能使用系统自带的消息框进行询问和报错。
    public const uint MbOk = 0x00000000;
    public const uint MbYesNo = 0x00000004;
    public const uint MbIconError = 0x00000010;
    public const uint MbIconQuestion = 0x00000020;
    public const uint MbIconWarning = 0x00000030;
    public const uint MbIconInformation = 0x00000040;
    public const uint MbDefaultButton2 = 0x00000100;
    public const int DialogResultYes = 6;
    public const int DialogResultNo = 7;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
}

