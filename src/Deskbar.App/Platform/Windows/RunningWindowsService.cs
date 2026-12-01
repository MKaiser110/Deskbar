using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Deskbar.Platform.Windows;

public sealed record RunningWindow(nint Handle, string Title, string ProcessName);

public sealed record RunningAppGroup(string ProcessName, IReadOnlyList<RunningWindow> Windows);

public sealed class RunningWindowsService
{
    private const int SwRestore = 9;
    private const int GwlExStyle = -20;
    private const uint GwOwner = 4;
    private const long WsExToolWindow = 0x00000080;

    public IReadOnlyList<RunningWindow> GetWindows()
    {
        var windows = new List<RunningWindow>();
        Exception? enumerationError = null;
        EnumWindowsProc callback = (hwnd, _) =>
        {
            try
            {
                if (!IsWindowVisible(hwnd) || GetWindow(hwnd, GwOwner) != nint.Zero)
                {
                    return true;
                }

                var style = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
                if ((style & WsExToolWindow) != 0)
                {
                    return true;
                }

                GetWindowThreadProcessId(hwnd, out var processId);
                if (processId == 0 || processId == Environment.ProcessId)
                {
                    return true;
                }

                var length = GetWindowTextLength(hwnd);
                if (length <= 0)
                {
                    return true;
                }

                var title = new StringBuilder(length + 1);
                if (GetWindowText(hwnd, title, title.Capacity) == 0)
                {
                    return true;
                }

                string processName;
                try
                {
                    using var process = Process.GetProcessById((int)processId);
                    processName = process.ProcessName;
                }
                catch (ArgumentException)
                {
                    return true;
                }
                catch (Win32Exception)
                {
                    return true;
                }

                windows.Add(new RunningWindow(hwnd, title.ToString(), processName));
                return true;
            }
            catch (Exception exception)
            {
                enumerationError = exception;
                return false;
            }
        };

        var succeeded = EnumWindows(callback, nint.Zero);
        GC.KeepAlive(callback);
        if (enumerationError is not null)
        {
            throw new InvalidOperationException("Could not enumerate running windows.", enumerationError);
        }

        if (!succeeded)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not enumerate running windows.");
        }

        return windows.OrderBy(window => window.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal static IReadOnlyList<RunningAppGroup> GroupByProcess(IReadOnlyList<RunningWindow> windows) =>
        windows
            .GroupBy(window => window.ProcessName, StringComparer.OrdinalIgnoreCase)
            .Select(group => new RunningAppGroup(group.Key, group.ToArray()))
            .OrderBy(group => group.ProcessName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

    public void Activate(RunningWindow window) =>
        Activate(window, IsIconic, hwnd => ShowWindow(hwnd, SwRestore), SetForegroundWindow);

    internal static void Activate(
        RunningWindow window,
        Func<nint, bool> isMinimized,
        Action<nint> restore,
        Func<nint, bool> setForeground)
    {
        if (window.Handle == nint.Zero)
        {
            throw new ArgumentException("Window handle is invalid.", nameof(window));
        }

        if (isMinimized(window.Handle))
        {
            restore(window.Handle);
        }

        if (!setForeground(window.Handle))
        {
            throw new InvalidOperationException(
                $"Windows denied foreground activation for '{window.Title}'.");
        }
    }

    private delegate bool EnumWindowsProc(nint hwnd, nint data);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, nint data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint hwnd, uint command);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern nint GetWindowLongPtr(nint hwnd, int index);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint hwnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextLengthW")]
    private static extern int GetWindowTextLength(nint hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint hwnd, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hwnd);
}
