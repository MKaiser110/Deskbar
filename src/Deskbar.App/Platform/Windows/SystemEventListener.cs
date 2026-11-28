using System.ComponentModel;
using System.Runtime.InteropServices;
using Deskbar.Diagnostics;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace Deskbar.Platform.Windows;

internal enum SystemEventScope
{
    All,
    DpiOnly
}

public sealed class SystemEventListener : IDisposable
{
    private const uint WmDisplayChange = 0x007E;
    private const uint WmSettingChange = 0x001A;
    private const uint WmTimeChange = 0x001E;
    private const uint WmDpiChanged = 0x02E0;
    private const uint WmNcDestroy = 0x0082;
    private const uint WmPowerBroadcast = 0x0218;
    private const nuint PbtPowerStatusChange = 0x000A;
    private const nuint PbtResumeSuspend = 0x0007;
    private const nuint PbtResumeAutomatic = 0x0012;
    private const nuint SpiSetWorkArea = 0x002F;
    private const uint WmHotkey = 0x0312;
    private const int HotkeyId = 1;
    private const uint ModWin = 0x0008;
    private const uint ModShift = 0x0004;
    private const uint VkI = 0x0049;
    private readonly SubclassProc _callback;
    private readonly SystemEventScope _scope;
    private nint _window;
    private nint _hotkeyWindow;
    private bool _hotkeyRegistered;

    public event Action? Changed;
    public event Action? PowerStatusChanged;
    public event Action? ClockChanged;
    public event Action? Resumed;
    public event Action? HotkeyPressed;

    public SystemEventListener(Window window, bool registerHotkey = false)
        : this(WindowNative.GetWindowHandle(window), SystemEventScope.All, registerHotkey)
    {
    }

    public static SystemEventListener ForWindowDpi(Window window) =>
        new(WindowNative.GetWindowHandle(window), SystemEventScope.DpiOnly);

    internal SystemEventListener(nint window, SystemEventScope scope, bool registerHotkey = false)
    {
        _window = window;
        _scope = scope;
        _callback = OnWindowMessage;
        if (!SetWindowSubclass(_window, _callback, 1, 0))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not register system notifications.");
        }

        if (registerHotkey)
        {
            _hotkeyRegistered = RegisterHotKey(_window, HotkeyId, ModWin | ModShift, VkI);
            if (_hotkeyRegistered)
            {
                _hotkeyWindow = _window;
            }
            if (!_hotkeyRegistered)
            {
                var error = Marshal.GetLastWin32Error();
                FileLog.Write("ERROR", "Could not register the global hotkey Win+Shift+I.", new Win32Exception(error));
            }
        }
    }

    private nint OnWindowMessage(nint hwnd, uint message, nuint wParam, nint lParam, nuint subclassId, nuint referenceData)
    {
        if (message == WmNcDestroy)
        {
            ReleaseHotkey();
        }

        var result = DefSubclassProc(hwnd, message, wParam, lParam);
        if (message == WmNcDestroy)
        {
            _window = nint.Zero;
        }
        else if (_scope == SystemEventScope.DpiOnly && message != WmDpiChanged)
        {
            return result;
        }
        else if (message is WmDisplayChange or WmDpiChanged ||
                 (message == WmSettingChange && wParam == SpiSetWorkArea))
        {
            try
            {
                Changed?.Invoke();
            }
            catch (Exception exception)
            {
                FileLog.Write("ERROR", "Could not schedule display update.", exception);
            }
        }
        else if (message == WmPowerBroadcast && wParam == PbtPowerStatusChange)
        {
            try
            {
                PowerStatusChanged?.Invoke();
            }
            catch (Exception exception)
            {
                FileLog.Write("ERROR", "Could not schedule power status update.", exception);
            }
        }
        else if (message == WmPowerBroadcast && wParam is PbtResumeSuspend or PbtResumeAutomatic)
        {
            try
            {
                Resumed?.Invoke();
            }
            catch (Exception exception)
            {
                FileLog.Write("ERROR", "Could not schedule resume handling.", exception);
            }
        }
        else if (message == WmHotkey && wParam == HotkeyId)
        {
            try
            {
                HotkeyPressed?.Invoke();
            }
            catch (Exception exception)
            {
                FileLog.Write("ERROR", "Could not activate Deskbar from the global hotkey.", exception);
            }
        }

        if (message is WmTimeChange or WmSettingChange)
        {
            try
            {
                ClockChanged?.Invoke();
            }
            catch (Exception exception)
            {
                FileLog.Write("ERROR", "Could not update the clock after a Windows setting change.", exception);
            }
        }

        return result;
    }

    public void Dispose()
    {
        ReleaseHotkey();

        if (_window != nint.Zero)
        {
            if (!RemoveWindowSubclass(_window, _callback, 1))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not unregister system notifications.");
            }

            _window = nint.Zero;
        }
    }

    private void ReleaseHotkey()
    {
        if (_hotkeyRegistered)
        {
            if (!UnregisterHotKey(_hotkeyWindow, HotkeyId))
            {
                var error = Marshal.GetLastWin32Error();
                FileLog.Write("ERROR", "Could not unregister the global hotkey during shutdown.", new Win32Exception(error));
            }
            _hotkeyRegistered = false;
            _hotkeyWindow = nint.Zero;
        }
    }

    private delegate nint SubclassProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint subclassId, nuint referenceData);

    [DllImport("comctl32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(nint hwnd, SubclassProc callback, nuint subclassId, nuint referenceData);

    [DllImport("comctl32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc callback, nuint subclassId);

    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
}
