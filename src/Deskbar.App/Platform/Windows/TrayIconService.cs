using System.ComponentModel;
using System.Runtime.InteropServices;
using Deskbar.Diagnostics;

namespace Deskbar.Platform.Windows;

public sealed class TrayIconService : IDisposable
{
    private const uint WmAppTray = 0x8001;
    private const uint WmLbuttonDblclk = 0x0203;
    private const uint WmRbuttonUp = 0x0205;
    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NimAdd = 0x00000000;
    private const uint NimDelete = 0x00000002;
    private const uint MfString = 0x00000000;
    private const uint MfSeparator = 0x00000800;
    private const uint TpmRightbutton = 0x00000002;
    private const uint TpmReturnCmd = 0x00000100;
    internal const uint ActivateCommand = 1001;
    internal const uint QuitCommand = 1002;
    private readonly WndProc _wndProc;
    private readonly Action _activate;
    private readonly Action _quit;
    private nint _window;
    private nint _icon;
    private nint _module;
    private ushort _classAtom;
    private readonly uint _taskbarCreated;
    private bool _disposed;

    public TrayIconService(Action activate, Action quit)
    {
        _activate = activate;
        _quit = quit;
        _wndProc = OnWindowMessage;
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        if (_taskbarCreated == 0)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not register the taskbar restart message.");
        }

        var module = GetModuleHandle(nint.Zero);
        if (module == nint.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not obtain the Deskbar module handle.");
        }
        _module = module;
        _icon = LoadIcon(nint.Zero, new nint(32512));
        if (_icon == nint.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not load the Deskbar tray icon.");
        }

        var className = $"DeskbarTray_{Environment.ProcessId}";
        var wndClass = new WndClassEx
        {
            Size = (uint)Marshal.SizeOf<WndClassEx>(),
            WindowProc = _wndProc,
            Instance = module,
            Icon = nint.Zero,
            Cursor = nint.Zero,
            Background = nint.Zero,
            MenuName = nint.Zero,
            ClassName = className,
            IconSm = nint.Zero
        };

        _classAtom = RegisterClassEx(ref wndClass);
        if (_classAtom == 0)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not register the Deskbar tray window.");
        }

        _window = CreateWindowEx(
            0,
            className,
            "Deskbar",
            0,
            0,
            0,
            0,
            0,
            nint.Zero,
            nint.Zero,
            module,
            nint.Zero);
        if (_window == nint.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            UnregisterClass(className, module);
            throw new Win32Exception(error, "Could not create the Deskbar tray window.");
        }

        if (!AddIcon())
        {
            Dispose();
            throw new InvalidOperationException("Could not create the Deskbar tray icon.");
        }
    }

    private nint OnWindowMessage(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        try
        {
            if (message == _taskbarCreated)
            {
                if (!_disposed && !AddIcon())
                {
                    FileLog.Write("ERROR", "Could not restore the Deskbar tray icon after the taskbar restarted.");
                }
                return nint.Zero;
            }
            if (message == WmAppTray)
            {
                var notification = (uint)(lParam.ToInt64() & 0xffff);
                if (notification == WmLbuttonDblclk)
                {
                    _activate();
                }
                else if (notification == WmRbuttonUp)
                {
                    ShowContextMenu();
                }
                return nint.Zero;
            }
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not handle a Deskbar tray event.", exception);
        }

        return DefWindowProc(hwnd, message, wParam, lParam);
    }

    private bool AddIcon()
    {
        var data = CreateIconData();
        return Shell_NotifyIcon(NimAdd, ref data);
    }

    private NotifyIconData CreateIconData() => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyIconData>(),
        Window = _window,
        Id = 1,
        Flags = NifMessage | NifIcon | NifTip,
        CallbackMessage = WmAppTray,
        Icon = _icon,
        Tip = "Deskbar",
        Info = string.Empty,
        InfoTitle = string.Empty
    };

    private void ShowContextMenu()
    {
        var menu = CreatePopupMenu();
        if (menu == nint.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not create the tray menu.");
        }

        uint command;
        try
        {
            if (!AppendMenuString(menu, MfString, ActivateCommand, "Deskbar öffnen") ||
                !AppendMenuString(menu, MfSeparator, 0, string.Empty) ||
                !AppendMenuString(menu, MfString, QuitCommand, "Deskbar beenden"))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not populate the tray menu.");
            }
            if (!GetCursorPos(out var point))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not position the tray menu.");
            }
            if (!SetForegroundWindow(_window))
            {
                FileLog.Write("WARN", "Windows did not grant foreground activation to the tray menu.");
            }
            SetLastError(0);
            command = TrackPopupMenu(menu, TpmRightbutton | TpmReturnCmd, point.X, point.Y, 0, _window, nint.Zero);
            var menuError = Marshal.GetLastWin32Error();
            if (!PostMessage(_window, 0, nuint.Zero, nint.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not dismiss the tray menu.");
            }
            if (command == 0 && menuError != 0)
            {
                throw new Win32Exception(menuError, "Could not display the tray menu.");
            }
        }
        finally
        {
            if (!DestroyMenu(menu))
            {
                FileLog.Write("ERROR", "Could not destroy the tray menu.", new Win32Exception(Marshal.GetLastWin32Error()));
            }
        }

        DispatchMenuCommand(command, _activate, _quit);
    }

    internal static void DispatchMenuCommand(uint command, Action activate, Action quit)
    {
        switch (command)
        {
            case ActivateCommand:
                activate();
                break;
            case QuitCommand:
                quit();
                break;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_window != nint.Zero)
        {
            var data = CreateIconData();
            if (!Shell_NotifyIcon(NimDelete, ref data))
            {
                FileLog.Write("WARN", "Could not remove the Deskbar tray icon; it may already be absent.");
            }
            if (!DestroyWindow(_window))
            {
                FileLog.Write("ERROR", "Could not destroy the Deskbar tray window.", new Win32Exception(Marshal.GetLastWin32Error()));
            }
            _window = nint.Zero;
            if (_classAtom != 0)
            {
                if (!UnregisterClass($"DeskbarTray_{Environment.ProcessId}", _module))
                {
                    FileLog.Write("ERROR", "Could not unregister the Deskbar tray window class.", new Win32Exception(Marshal.GetLastWin32Error()));
                }
                _classAtom = 0;
            }
        }
    }

    private delegate nint WndProc(nint hwnd, uint message, nuint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Info;
        public uint TimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string InfoTitle;
        public uint InfoFlags;
        public Guid ItemGuid;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint Size;
        public uint Style;
        public WndProc WindowProc;
        public int ClassExtra;
        public int WindowExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        public nint MenuName;
        [MarshalAs(UnmanagedType.LPWStr)] public string ClassName;
        public nint IconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint GetModuleHandle(nint moduleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadIcon(nint instance, nint iconName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WndClassEx classInfo);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterClass(string className, nint instance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(
        uint extendedStyle,
        string className,
        string windowName,
        uint style,
        int x,
        int y,
        int width,
        int height,
        nint parent,
        nint menu,
        nint instance,
        nint param);

    [DllImport("user32.dll")]
    private static extern nint DefWindowProc(nint hwnd, uint message, nuint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint CreatePopupMenu();

    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenuString(nint menu, uint flags, nuint idOrMenu, string content);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(nint menu);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint window, nint rect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint hwnd, uint message, nuint wParam, nint lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("kernel32.dll")]
    private static extern void SetLastError(uint errorCode);
}
