using Deskbar.Activation;
using Deskbar.Core;
using Deskbar.Diagnostics;
using Deskbar.Persistence;
using Deskbar.Platform.Windows;
using Deskbar.Services;
using Microsoft.UI.Xaml;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Deskbar;

public partial class App : Application
{
    private readonly CancellationTokenSource _lifetime = new();
    private SingleInstance? _singleInstance;
    private DockWindow? _dockWindow;
    private IslandWindow? _islandWindow;
    private MediaSessionService? _mediaSession;
    private FullscreenMonitor? _fullscreenMonitor;
    private bool _isShuttingDown;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        FileLog.Write("INFO", "Deskbar startup.");
        _singleInstance = new SingleInstance();
        if (!await _singleInstance.TryStartAsync(_lifetime.Token))
        {
            Exit();
            return;
        }

        var settingsStore = new SettingsStore();
        AppSettings settings;
        try
        {
            settings = await settingsStore.LoadAsync(_lifetime.Token);
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Settings could not be loaded: {exception}");
            FileLog.Write("ERROR", "Settings could not be loaded. The file was left unchanged.", exception);
            MessageBoxW(nint.Zero, "Die Deskbar-Einstellungen konnten nicht geladen werden. Die App wird beendet, damit die beschädigte Datei nicht überschrieben wird.", "Deskbar", 0x10);
            Exit();
            return;
        }

        _mediaSession = new MediaSessionService();
        _dockWindow = new DockWindow(settings, settingsStore, _mediaSession);
        _islandWindow = new IslandWindow(_mediaSession, settings.Dock.MonitorDeviceName);
        _dockWindow.SetIsland(_islandWindow);
        _singleInstance.ActivateRequested += ActivateWindows;
        _singleInstance.StartActivationListener(_lifetime.Token);

        _dockWindow.Closed += OnDockClosed;
        _islandWindow.Closed += OnIslandClosed;
        _dockWindow.Activate();
        WindowInterop.ConfigureOverlay(_dockWindow);
        _islandWindow.Activate();

        WindowPlacement.PlaceDock(_dockWindow, settings.Dock.Edge, settings.Dock.MonitorDeviceName);
        WindowPlacement.PlaceIsland(_islandWindow, expanded: false, settings.Dock.MonitorDeviceName);
        _fullscreenMonitor = new FullscreenMonitor();
        _fullscreenMonitor.FullscreenChanged += OnFullscreenChanged;
    }

    private void ActivateWindows()
    {
        _dockWindow?.DispatcherQueue.TryEnqueue(() =>
        {
            _dockWindow.Activate();
            _islandWindow?.Activate();
        });
    }

    private void OnDockClosed(object sender, WindowEventArgs args)
    {
        if (_isShuttingDown)
        {
            return;
        }

        _isShuttingDown = true;
        _lifetime.Cancel();
        if (_fullscreenMonitor is not null)
        {
            _fullscreenMonitor.FullscreenChanged -= OnFullscreenChanged;
            _fullscreenMonitor.Dispose();
            _fullscreenMonitor = null;
        }
        _islandWindow?.Close();
        _mediaSession?.Dispose();
        _mediaSession = null;
        _singleInstance?.Dispose();
        FileLog.Write("INFO", "Deskbar shutdown.");
    }

    private void OnIslandClosed(object sender, WindowEventArgs args)
    {
        if (!_isShuttingDown)
        {
            _dockWindow?.Close();
        }
    }

    private void OnFullscreenChanged(nint monitor, bool fullscreen)
    {
        if (_dockWindow is null || _islandWindow is null)
        {
            return;
        }

        _dockWindow.DispatcherQueue.TryEnqueue(() =>
        {
            var hideDock = fullscreen && WindowPlacement.GetMonitorHandle(_dockWindow) == monitor;
            var hideIsland = fullscreen && WindowPlacement.GetMonitorHandle(_islandWindow) == monitor;
            _dockWindow.SetFullscreenSuppressed(hideDock);
            _islandWindow.SetFullscreenSuppressed(hideIsland);
            WindowPlacement.SetVisible(_dockWindow, !hideDock);
            WindowPlacement.SetVisible(_islandWindow, !hideIsland);
        });
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs args)
    {
        Debug.WriteLine($"Unhandled UI exception: {args.Exception}");
        FileLog.Write("FATAL", "Unhandled UI exception.", args.Exception);
        MessageBoxW(nint.Zero, $"Deskbar encountered an unexpected error. Details: {FileLog.CurrentLogPath}", "Deskbar", 0x10);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(nint hwnd, string text, string caption, uint type);
}
