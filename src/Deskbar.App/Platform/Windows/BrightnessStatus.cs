using System.Management;

namespace Deskbar.Platform.Windows;

public readonly record struct BrightnessStatus(int Percent)
{
    public static int Normalize(int percent) => Math.Clamp(percent, 0, 100);

    public static BrightnessStatus? Read()
    {
        using var searcher = new ManagementObjectSearcher(
            @"root\WMI",
            "SELECT CurrentBrightness FROM WmiMonitorBrightness");
        using var results = searcher.Get();
        foreach (var item in results)
        {
            using (item)
            {
                var value = item["CurrentBrightness"];
                if (value is not null)
                {
                    return new BrightnessStatus(Normalize(Convert.ToInt32(value)));
                }
            }
        }

        return null;
    }

    public string Describe() => $"{Percent}%";
}

public sealed class BrightnessStatusService : IDisposable
{
    private readonly ManagementEventWatcher _watcher;
    private readonly Action<BrightnessStatus> _changed;
    private bool _disposed;

    public BrightnessStatusService(Action<BrightnessStatus> changed)
    {
        _changed = changed;
        _watcher = new ManagementEventWatcher(
            @"root\WMI",
            "SELECT * FROM WmiMonitorBrightnessEvent");
        _watcher.EventArrived += OnEventArrived;
        _watcher.Start();
    }

    private void OnEventArrived(object sender, EventArrivedEventArgs args)
    {
        try
        {
            var value = args.NewEvent["Brightness"];
            if (value is not null)
            {
                var percent = Math.Clamp(Convert.ToInt32(value), 0, 100);
                _changed(new BrightnessStatus(percent));
            }
        }
        catch (Exception exception)
        {
            Deskbar.Diagnostics.FileLog.Write("ERROR", "Could not process a Windows brightness event.", exception);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _watcher.EventArrived -= OnEventArrived;
        _watcher.Stop();
        _watcher.Dispose();
    }
}
