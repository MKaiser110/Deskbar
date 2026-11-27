using System.Reflection;
using System.Runtime.InteropServices;
using Deskbar.Platform.Windows;
using Microsoft.UI.Dispatching;

var controller = DispatcherQueueController.CreateOnDedicatedThread();
var queue = controller.DispatcherQueue;
FullscreenMonitor? monitor = null;
var tick = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var refreshed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var count = 0;
try
{
    await Enqueue(() =>
    {
        monitor = new FullscreenMonitor(queue);
        var type = typeof(FullscreenMonitor);
        var timer = (DispatcherQueueTimer)type.GetField("_locationTimer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(monitor)!;
        var callback = type.GetMethod("OnWinEvent", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var foreground = GetForegroundWindow();
        if (foreground == nint.Zero) throw new InvalidOperationException("No foreground window.");
        void Send(nint window) => callback.Invoke(monitor, [nint.Zero, 0x800Bu, window, 0, 0, 0u, 0u]);
        timer.Tick += (_, _) => { Interlocked.Increment(ref count); tick.TrySetResult(); };
        Send(nint.Zero);
        Send(foreground + 1);
        if (timer.IsRunning) throw new InvalidOperationException("Unrelated event scheduled a timer.");
        type.GetField("_lastFullscreen", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(monitor, null);
        monitor.FullscreenChanged += (_, _) => refreshed.TrySetResult();
        Send(foreground);
        Send(foreground);
        if (!timer.IsRunning) throw new InvalidOperationException("Foreground event did not schedule a timer.");
    });
    await Task.WhenAll(tick.Task, refreshed.Task).WaitAsync(TimeSpan.FromSeconds(5));
    await Task.Delay(200);
    await Enqueue(() =>
    {
        if (count != 1) throw new InvalidOperationException($"Expected one timer tick, got {count}.");
        monitor!.Dispose();
        monitor = null;
    });
    Console.WriteLine("PASS foreground burst coalesced and unrelated events ignored");
}
finally
{
    if (monitor is not null) await Enqueue(() => monitor.Dispose());
    await controller.ShutdownQueueAsync();
}

Task Enqueue(Action action)
{
    var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    if (!queue.TryEnqueue(() =>
    {
        try { action(); completion.SetResult(); }
        catch (Exception exception) { completion.SetException(exception); }
    })) throw new InvalidOperationException("Dispatcher unavailable.");
    return completion.Task;
}

[DllImport("user32.dll")]
static extern nint GetForegroundWindow();
