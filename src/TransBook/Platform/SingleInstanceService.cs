using System.Security.Principal;

namespace TransBook.Platform;

internal sealed class SingleInstanceService : IDisposable
{
    private Mutex? _mutex;
    private bool _ownsMutex;

    internal bool TryAcquire()
    {
        var userId = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        _mutex = new Mutex(true, $@"Local\TransBook_{userId}", out var createdNew);
        _ownsMutex = createdNew;

        if (!createdNew)
        {
            _mutex.Dispose();
            _mutex = null;
        }

        return createdNew;
    }

    public void Dispose()
    {
        if (_mutex is null)
        {
            return;
        }

        if (_ownsMutex)
        {
            _mutex.ReleaseMutex();
        }

        _mutex.Dispose();
        _mutex = null;
    }
}
