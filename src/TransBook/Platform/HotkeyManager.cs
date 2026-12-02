using System.ComponentModel;
using System.Runtime.InteropServices;

namespace TransBook.Platform;

internal sealed class HotkeyManager : IDisposable
{
    private const int HotkeyId = 0x5451;
    private readonly IntPtr _windowHandle;
    private bool _isRegistered;

    internal HotkeyManager(IntPtr windowHandle)
    {
        _windowHandle = windowHandle;
    }

    internal event EventHandler? HotkeyPressed;

    internal bool TryRegister(out string errorMessage)
    {
        if (_isRegistered)
        {
            errorMessage = string.Empty;
            return true;
        }

        if (!NativeMethods.RegisterHotKey(
                _windowHandle,
                HotkeyId,
                NativeMethods.ModControl | NativeMethods.ModNoRepeat,
                0x51))
        {
            var error = new Win32Exception(Marshal.GetLastWin32Error());
            errorMessage = $"Ctrl+Q 注册失败，可能被其他程序占用。\n{error.Message}";
            return false;
        }

        _isRegistered = true;
        errorMessage = string.Empty;
        return true;
    }

    internal void HandleMessage(int message, IntPtr wParam)
    {
        if (message == NativeMethods.WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            HotkeyPressed?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose()
    {
        if (_isRegistered)
        {
            NativeMethods.UnregisterHotKey(_windowHandle, HotkeyId);
            _isRegistered = false;
        }
    }
}
