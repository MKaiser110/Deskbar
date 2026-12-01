using System.ComponentModel;
using System.Runtime.InteropServices;
using Deskbar.Diagnostics;
using Microsoft.UI.Dispatching;

namespace Deskbar.Platform.Windows;

public sealed class RunningWindowsMonitor : IDisposable
{
    private const uint EventObjectCreate = 0x8000;
    private const uint EventObjectHide = 0x8003;
    private const uint EventObjectNameChange = 0x800C;
    private const uint WineventOutOfContext = 0;
    private const int ObjIdWindow = 0;
    private readonly RunningWindowsService _windowsService;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _refreshTimer;
    private readonly WinEventProc _callback;
    private readonly nint _objectHook;
    private readonly nint _nameHook;
    private int _refreshQueued;
    private int _disposed;

    public event Action<IReadOnlyList<RunningWindow>>? WindowsChanged;

    public RunningWindowsMonitor(DispatcherQueue dispatcher, RunningWindowsService windowsService)
    {
        _dispatcher = dispatcher;
        _windowsService = windowsService;
        _callback = OnWinEvent;
        _objectHook = SetWinEventHook(
            EventObjectCreate, EventObjectHide, nint.Zero, _callback, 0, 0, WineventOutOfContext);
        if (_objectHook == nint.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not register the running-window listener.");
        }

        _nameHook = SetWinEventHook(
            EventObjectNameChange, EventObjectNameChange, nint.Zero, _callback, 0, 0, WineventOutOfContext);
        if (_nameHook == nint.Zero)
        {
            UnhookWinEvent(_objectHook);
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not register the window-title listener.");
        }

        _refreshTimer = dispatcher.CreateTimer();
        _refreshTimer.Interval = TimeSpan.FromMilliseconds(120);
        _refreshTimer.IsRepeating = false;
        _refreshTimer.Tick += OnRefreshTimerTick;
    }

    internal static bool ShouldRefreshWindowSnapshot(
        uint eventType, nint window, int objectId, int childId, uint processId, uint ownProcessId) =>
        IsRelevantWindowEvent(eventType, window, objectId, childId) &&
        processId != ownProcessId;

    private static bool IsRelevantWindowEvent(uint eventType, nint window, int objectId, int childId) =>
        window != nint.Zero &&
        objectId == ObjIdWindow &&
        childId == 0 &&
        (eventType is >= EventObjectCreate and <= EventObjectHide or EventObjectNameChange);

    private void OnWinEvent(
        nint hook,
        uint eventType,
        nint eventWindow,
        int objectId,
        int childId,
        uint eventThread,
        uint eventTime)
    {
        try
        {
            if (Volatile.Read(ref _disposed) != 0 ||
                !IsRelevantWindowEvent(eventType, eventWindow, objectId, childId))
            {
                return;
            }

            GetWindowThreadProcessId(eventWindow, out var processId);
            if (processId == Environment.ProcessId || Interlocked.Exchange(ref _refreshQueued, 1) != 0)
            {
                return;
            }

            if (!_dispatcher.TryEnqueue(QueueRefresh))
            {
                Interlocked.Exchange(ref _refreshQueued, 0);
                FileLog.Write("ERROR", "Could not dispatch the running-window refresh.");
            }
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not process a running-window notification.", exception);
        }
    }

    private void QueueRefresh()
    {
        Interlocked.Exchange(ref _refreshQueued, 0);
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        try
        {
            _refreshTimer.Stop();
            _refreshTimer.Start();
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not schedule the running-window refresh.", exception);
        }
    }

    private void OnRefreshTimerTick(DispatcherQueueTimer sender, object args)
    {
        if (Volatile.Read(ref _disposed) == 0)
        {
            try
            {
                WindowsChanged?.Invoke(_windowsService.GetWindows());
            }
            catch (Exception exception)
            {
                FileLog.Write("ERROR", "Could not refresh running windows.", exception);
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        UnhookWinEvent(_objectHook);
        UnhookWinEvent(_nameHook);
        _refreshTimer.Stop();
        _refreshTimer.Tick -= OnRefreshTimerTick;
        WindowsChanged = null;
    }

    private delegate void WinEventProc(
        nint hook, uint eventType, nint eventWindow, int objectId, int childId, uint eventThread, uint eventTime);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWinEventHook(
        uint eventMin, uint eventMax, nint eventHookModule, WinEventProc eventProc,
        uint processId, uint threadId, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(nint hook);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
}
