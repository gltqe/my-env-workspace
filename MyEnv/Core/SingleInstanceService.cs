using System.Diagnostics;
using MyEnv.Interop;

namespace MyEnv.Core;

/// <summary>
/// 单实例控制。通过命名互斥量判断是否已有实例在运行；
/// 如果已有实例，则先等待它完成窗口初始化，再广播一个注册窗口消息，
/// 让已运行的实例把主窗口显示出来。这样重复双击 exe 不会产生第二个进程。
/// 提权重启时新进程会在获取互斥量前先等待旧进程自然退出，避免竞态。
/// </summary>
public static class SingleInstanceService
{
    private static Mutex? _instanceMutex;
    private static EventWaitHandle? _readyEvent;

    /// <summary>
    /// 等待指定进程退出，最多等待 timeoutMilliseconds 毫秒。
    /// 进程已经不存在时直接返回 true；超时仍在运行返回 false。
    /// </summary>
    public static bool WaitForProcessExit(int processId, int timeoutMilliseconds)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.WaitForExit(timeoutMilliseconds);
        }
        catch (ArgumentException)
        {
            // 进程已经退出，GetProcessById 会抛出 ArgumentException。
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"等待旧进程退出失败：{ex.Message}");
            return false;
        }
    }

    /// <summary>尝试获取单实例所有权。返回 false 表示已经有实例在运行。</summary>
    public static bool TryAcquire()
    {
        _instanceMutex = new Mutex(
            initiallyOwned: true,
            AppConstants.SingleInstanceMutexName,
            out var createdNew);

        if (!createdNew)
        {
            _instanceMutex.Dispose();
            _instanceMutex = null;
            return false;
        }

        // 就绪事件由第一个实例创建；第二个实例只打开它，不会覆盖状态。
        try
        {
            _readyEvent = new EventWaitHandle(
                initialState: false,
                EventResetMode.ManualReset,
                AppConstants.SingleInstanceReadyEventName);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"创建单实例就绪事件失败：{ex.Message}");
        }

        return true;
    }

    /// <summary>主窗口与消息钩子准备好后调用，通知后续启动的实例可以广播唤醒消息了。</summary>
    public static void MarkReady()
    {
        try
        {
            _readyEvent?.Set();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"标记单实例就绪失败：{ex.Message}");
        }
    }

    /// <summary>通知已经运行的实例显示主窗口。等待超时后会尽力广播一次。</summary>
    public static void NotifyExistingInstance()
    {
        try
        {
            using var ready = EventWaitHandle.OpenExisting(AppConstants.SingleInstanceReadyEventName);
            ready.WaitOne(AppConstants.SingleInstanceReadyTimeoutMilliseconds);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"等待已运行实例就绪失败：{ex.Message}");

            // 旧实例可能尚未来得及创建事件，短暂等待后再广播，避免这次点击完全丢失。
            Thread.Sleep(300);
        }

        var message = NativeMethods.RegisterWindowMessage(AppConstants.SingleInstanceShowMessageName);
        if (message != 0)
        {
            NativeMethods.PostMessage(NativeMethods.HwndBroadcast, message, IntPtr.Zero, IntPtr.Zero);
        }
    }
}
