using System.Security.Principal;

namespace TransBook.Platform;

/// <summary>
/// 单实例互斥；第二个实例启动时不弹窗，而是通过命名事件把已有窗口唤到前台。
/// </summary>
internal sealed class SingleInstanceService : IDisposable
{
    private Mutex? _mutex;
    private EventWaitHandle? _activateEvent;
    private RegisteredWaitHandle? _registeredWait;
    private bool _ownsMutex;

    /// <summary>第二个实例请求激活已有窗口。回调在线程池线程触发，订阅方需自行切回 UI 线程。</summary>
    internal event EventHandler? ActivationRequested;

    internal bool TryAcquire()
    {
        var userId = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        _mutex = new Mutex(true, $@"Local\TransBook_{userId}", out var createdNew);
        _ownsMutex = createdNew;

        if (!createdNew)
        {
            _mutex.Dispose();
            _mutex = null;
            SignalExistingInstance(userId);
            return false;
        }

        _activateEvent = new EventWaitHandle(
            false,
            EventResetMode.AutoReset,
            $@"Local\TransBook_Activate_{userId}");
        _registeredWait = ThreadPool.RegisterWaitForSingleObject(
            _activateEvent,
            (_, _) => ActivationRequested?.Invoke(this, EventArgs.Empty),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        return true;
    }

    private static void SignalExistingInstance(string userId)
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting($@"Local\TransBook_Activate_{userId}", out var handle))
            {
                using (handle)
                {
                    handle.Set();
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            // 通知失败不影响「第二个实例直接退出」的既有行为。
        }
    }

    public void Dispose()
    {
        _registeredWait?.Unregister(null);
        _registeredWait = null;
        _activateEvent?.Dispose();
        _activateEvent = null;

        if (_mutex is null)
        {
            return;
        }

        if (_ownsMutex)
        {
            _mutex.ReleaseMutex();
            _ownsMutex = false;
        }

        _mutex.Dispose();
        _mutex = null;
    }
}
