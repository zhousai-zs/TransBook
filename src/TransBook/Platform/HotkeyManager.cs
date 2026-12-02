using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Input;
using TransBook.Platform;

namespace TransBook.Platform;

internal sealed class HotkeyManager : IDisposable
{
    private const int FirstHotkeyId = 0x5451;
    private const int SecondHotkeyId = 0x5452;
    private readonly IntPtr _windowHandle;
    private int _currentId = FirstHotkeyId;
    private int _nextId = SecondHotkeyId;
    private string _hotkey = string.Empty;
    private bool _isRegistered;

    internal HotkeyManager(IntPtr windowHandle)
    {
        _windowHandle = windowHandle;
    }

    internal event EventHandler? HotkeyPressed;

    internal bool TryRegister(string hotkey, out string errorMessage)
    {
        hotkey = hotkey.Trim();
        if (_isRegistered && string.Equals(_hotkey, hotkey, StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = string.Empty;
            return true;
        }

        if (!TryParse(hotkey, out var modifiers, out var virtualKey))
        {
            errorMessage = "热键格式无效，请使用 Ctrl+Q、Alt+T 或 Shift+F1 等组合。";
            return false;
        }

        var newId = _isRegistered ? _nextId : FirstHotkeyId;
        if (!NativeMethods.RegisterHotKey(
                _windowHandle,
                newId,
                modifiers | NativeMethods.ModNoRepeat,
                virtualKey))
        {
            var error = new Win32Exception(Marshal.GetLastWin32Error());
            errorMessage = $"{hotkey} 注册失败，可能被其他程序占用。\n{error.Message}";
            return false;
        }

        var oldId = _currentId;
        var wasRegistered = _isRegistered;
        _currentId = newId;
        _nextId = wasRegistered ? oldId : SecondHotkeyId;
        _hotkey = hotkey;
        _isRegistered = true;

        if (wasRegistered)
        {
            NativeMethods.UnregisterHotKey(_windowHandle, oldId);
        }

        errorMessage = string.Empty;
        return true;
    }

    internal void HandleMessage(int message, IntPtr wParam)
    {
        if (message == NativeMethods.WmHotkey && wParam.ToInt32() == _currentId)
        {
            HotkeyPressed?.Invoke(this, EventArgs.Empty);
        }
    }

    internal static bool TryParse(
        string hotkey,
        out uint modifiers,
        out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        var parts = hotkey.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            return false;
        }

        var keyCount = 0;
        foreach (var part in parts)
        {
            switch (part.ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= NativeMethods.ModControl;
                    continue;
                case "ALT":
                    modifiers |= NativeMethods.ModAlt;
                    continue;
                case "SHIFT":
                    modifiers |= NativeMethods.ModShift;
                    continue;
                case "WIN":
                    modifiers |= NativeMethods.ModWin;
                    continue;
            }

            if (keyCount > 0)
            {
                return false;
            }

            var keyName = part.Length == 1 && char.IsDigit(part[0]) ? "D" + part : part;
            if (!Enum.TryParse<Key>(keyName, true, out var key) ||
                key == Key.None ||
                IsModifierKey(key))
            {
                return false;
            }

            virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
            keyCount++;
        }

        return modifiers != 0 && keyCount == 1 && virtualKey != 0;
    }

    private static bool IsModifierKey(Key key)
    {
        return key is Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin;
    }

    public void Dispose()
    {
        if (_isRegistered)
        {
            NativeMethods.UnregisterHotKey(_windowHandle, _currentId);
            _isRegistered = false;
        }
    }
}
