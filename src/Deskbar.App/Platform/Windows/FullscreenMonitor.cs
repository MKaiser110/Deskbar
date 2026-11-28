using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Deskbar.Diagnostics;
using Microsoft.UI.Dispatching;

namespace Deskbar.Platform.Windows;

public sealed class FullscreenMonitor : IDisposable
{
    private const uint EventSystemForeground = 0x0003;
    private const uint EventObjectLocationChange = 0x800B;
    private const uint WineventOutOfContext = 0x0000;
    private const uint ObjIdWindow = 0;
    private const uint DwmwaExtendedFrameBounds = 9;
    private const uint MonitorDefaultToNearest = 2;
    private const long WsMaximize = 0x01000000;
    private readonly WinEventProc _callback;
    private readonly nint _foregroundHook;
    private readonly nint _locationHook;
    private readonly DispatcherQueueTimer _locationTimer;
    private readonly DispatcherQueue _dispatcherQueue;
    private nint _lastMonitor;
    private bool? _lastFullscreen;
    private int _disposed;

    public event Action<nint, bool>? FullscreenChanged;

    public FullscreenMonitor(DispatcherQueue dispatcher)
    {
        _dispatcherQueue = dispatcher;
        _locationTimer = dispatcher.CreateTimer();
        _locationTimer.Interval = TimeSpan.FromMilliseconds(60);
        _locationTimer.IsRepeating = false;
        _locationTimer.Tick += OnLocationTimerTick;
        _callback = OnWinEvent;
        _foregroundHook = SetWinEventHook(
            EventSystemForeground,
            EventSystemForeground,
            nint.Zero,
            _callback,
            0,
            0,
            WineventOutOfContext);
        if (_foregroundHook == nint.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not register the foreground-window listener.");
        }

        _locationHook = SetWinEventHook(
            EventObjectLocationChange,
            EventObjectLocationChange,
            nint.Zero,
            _callback,
            0,
            0,
            WineventOutOfContext);
        if (_locationHook == nint.Zero)
        {
            UnhookWinEvent(_foregroundHook);
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not register the window-position listener.");
        }

        RefreshState();
    }

    private void OnWinEvent(
        nint hook,
        uint eventType,
        nint eventWindow,
        int objectId,
        int childId,
        uint eventThread,
        uint eventTime)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (eventType == EventObjectLocationChange)
        {
            if (!IsForegroundLocationEvent(eventWindow, GetForegroundWindow(), objectId, childId))
            {
                return;
            }

            if (!_dispatcherQueue.TryEnqueue(() =>
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    return;
                }

                try
                {
                    if (!_locationTimer.IsRunning)
                    {
                        _locationTimer.Start();
                    }
                }
                catch (Exception exception)
                {
                    FileLog.Write("ERROR", "Could not schedule fullscreen detection.", exception);
                }
            }))
            {
                FileLog.Write("ERROR", "Could not dispatch foreground location fullscreen detection.");
            }

            return;
        }

        RefreshAndLogErrors();
    }

    internal static bool IsForegroundLocationEvent(nint eventWindow, nint foreground, int objectId, int childId) =>
        eventWindow != nint.Zero && eventWindow == foreground && objectId == ObjIdWindow && childId == 0;

    private void OnLocationTimerTick(DispatcherQueueTimer sender, object args)
    {
        if (Volatile.Read(ref _disposed) == 0)
        {
            RefreshAndLogErrors();
        }
    }

    private void RefreshAndLogErrors()
    {
        try
        {
            RefreshState();
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Fullscreen detection failed.", exception);
        }
    }

    public void RefreshState(bool force = false)
    {
        var (monitor, fullscreen) = GetCurrentState();
        PublishIfChanged(monitor, fullscreen, force);
    }

    internal static (nint Monitor, bool Fullscreen) GetCurrentState()
    {
        var foreground = GetForegroundWindow();
        if (foreground == nint.Zero)
        {
            return (nint.Zero, false);
        }

        if (GetWindowThreadProcessId(foreground, out var processId) == 0)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not identify the foreground window.");
        }
        if (processId == Environment.ProcessId)
        {
            return (nint.Zero, false);
        }

        var monitor = MonitorFromWindow(foreground, MonitorDefaultToNearest);
        if (monitor == nint.Zero)
        {
            throw new InvalidOperationException("Could not identify the foreground window's monitor.");
        }
        return (monitor, IsFullscreen(foreground, monitor));
    }

    internal static bool ShouldSuppress(nint windowMonitor, nint fullscreenMonitor, bool fullscreen) =>
        fullscreen && fullscreenMonitor != nint.Zero && windowMonitor == fullscreenMonitor;

    private void PublishIfChanged(nint monitor, bool fullscreen, bool force)
    {
        if (!force && _lastFullscreen == fullscreen && _lastMonitor == monitor)
        {
            return;
        }

        _lastFullscreen = fullscreen;
        _lastMonitor = monitor;
        FullscreenChanged?.Invoke(monitor, fullscreen);
    }

    private static bool IsFullscreen(nint hwnd, nint monitor)
    {
        if (monitor == nint.Zero)
        {
            return false;
        }

        var style = GetWindowLongPtr(hwnd, -16).ToInt64();
        if ((style & WsMaximize) != 0)
        {
            return false;
        }

        var bounds = default(Rect);
        var result = DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out bounds, Marshal.SizeOf<Rect>());
        if (result != 0 && !GetWindowRect(hwnd, out bounds))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not read the foreground window bounds.");
        }

        var monitorInfo = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref monitorInfo))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not read monitor bounds.");
        }

        var monitorBounds = monitorInfo.Monitor;
        var monitorWidth = monitorBounds.Right - monitorBounds.Left;
        var monitorHeight = monitorBounds.Bottom - monitorBounds.Top;
        if (monitorWidth <= 0 || monitorHeight <= 0)
        {
            return false;
        }

        var margin = Math.Max(4, Math.Min(monitorWidth, monitorHeight) / 100);
        var coversMonitor = bounds.Left <= monitorBounds.Left + margin
            && bounds.Top <= monitorBounds.Top + margin
            && bounds.Right >= monitorBounds.Right - margin
            && bounds.Bottom >= monitorBounds.Bottom - margin;
        var areaRatio = (double)(bounds.Right - bounds.Left) * (bounds.Bottom - bounds.Top)
            / ((double)monitorWidth * monitorHeight);
        return coversMonitor && areaRatio >= 0.94;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _locationTimer.Stop();
        _locationTimer.Tick -= OnLocationTimerTick;
        UnhookWinEvent(_foregroundHook);
        UnhookWinEvent(_locationHook);
        GC.KeepAlive(_callback);
    }

    private delegate void WinEventProc(
        nint hook,
        uint eventType,
        nint hwnd,
        int idObject,
        int idChild,
        uint eventThread,
        uint eventTime);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public uint Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWinEventHook(
        uint eventMin,
        uint eventMax,
        nint eventHookModule,
        WinEventProc eventProc,
        uint processId,
        uint threadId,
        uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(nint eventHook);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint MonitorFromWindow(nint hwnd, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hwnd, out Rect bounds);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern nint GetWindowLongPtr(nint hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, uint attribute, out Rect value, int size);
}
