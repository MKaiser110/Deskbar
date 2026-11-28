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
    private NetworkStatusService? _networkStatus;
    private AudioVolumeService? _audioVolume;
    private FullscreenMonitor? _fullscreenMonitor;
    private TrayIconService? _trayIcon;
    private BrightnessStatusService? _brightnessStatus;
    private SystemEventListener? _dockSystemListener;
    private SystemEventListener? _islandDpiListener;
    private bool _displayRefreshPending;
    private bool _powerRefreshPending;
    private bool _resumeRefreshPending;
    private int _networkRefreshPending;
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
            _singleInstance.Dispose();
            _singleInstance = null;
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
        _islandWindow = new IslandWindow(_mediaSession, settings, settings.Dock.MonitorDeviceName, settings.Dock.Theme);
        _dockWindow.SetIsland(_islandWindow);
        _singleInstance.ActivateRequested += ActivateWindows;
        _singleInstance.StartActivationListener(_lifetime.Token);

        _dockWindow.Closed += OnDockClosed;
        _islandWindow.Closed += OnIslandClosed;
        _dockWindow.Activate();
        WindowInterop.ConfigureOverlay(_dockWindow);
        _islandWindow.Activate();
        if (settings.Dock.TrayEnabled)
        {
            _trayIcon = new TrayIconService(
                ActivateWindows,
                () => _dockWindow?.DispatcherQueue.TryEnqueue(() => _dockWindow?.Close()));
        }

        _dockSystemListener = new SystemEventListener(_dockWindow, registerHotkey: settings.Dock.HotkeyEnabled);
        _dockSystemListener.Changed += OnDisplayChanged;
        _dockSystemListener.PowerStatusChanged += OnPowerStatusChanged;
        _dockSystemListener.ClockChanged += OnClockChanged;
        _dockSystemListener.Resumed += OnResumed;
        _dockSystemListener.HotkeyPressed += ActivateWindows;
        _islandDpiListener = SystemEventListener.ForWindowDpi(_islandWindow);
        _islandDpiListener.Changed += OnDisplayChanged;
        RefreshPowerStatus();
        StartNetworkStatus();
        StartAudioVolume();
        StartBrightnessStatus();
        WindowPlacement.PlaceDock(_dockWindow, settings.Dock.Edge, settings.Dock.MonitorDeviceName);
        WindowPlacement.PlaceIsland(_islandWindow, expanded: false, settings.Dock.MonitorDeviceName);
        _fullscreenMonitor = new FullscreenMonitor(_dockWindow.DispatcherQueue);
        _fullscreenMonitor.FullscreenChanged += OnFullscreenChanged;
        _fullscreenMonitor.RefreshState(force: true);
    }

    private void ActivateWindows()
    {
        _dockWindow?.DispatcherQueue.TryEnqueue(() =>
        {
            if (_isShuttingDown || _dockWindow is null || _islandWindow is null)
            {
                return;
            }

            try
            {
                var (hideDock, hideIsland) = ApplyCurrentFullscreenState();
                _islandWindow.ShowNotification("Deskbar", "Aktiviert");
                ActivateUnsuppressedOverlays(hideDock, hideIsland, () =>
                {
                    _dockWindow.Activate();
                    WindowInterop.BringToFront(_dockWindow);
                }, () =>
                {
                    _islandWindow.Activate();
                    WindowInterop.BringToFront(_islandWindow);
                });
            }
            catch (Exception exception)
            {
                FileLog.Write("ERROR", "Could not activate Deskbar overlays.", exception);
            }
        });
    }

    internal static void ActivateUnsuppressedOverlays(bool hideDock, bool hideIsland, Action activateDock, Action activateIsland)
    {
        if (!hideDock)
        {
            activateDock();
        }
        if (!hideIsland)
        {
            activateIsland();
        }
    }

    private void OnDockClosed(object sender, WindowEventArgs args)
    {
        if (_isShuttingDown)
        {
            return;
        }

        _isShuttingDown = true;
        _lifetime.Cancel();
        _trayIcon?.Dispose();
        _trayIcon = null;
        _networkStatus?.Dispose();
        _networkStatus = null;
        _audioVolume?.Dispose();
        _audioVolume = null;
        _brightnessStatus?.Dispose();
        _brightnessStatus = null;
        _dockSystemListener?.Dispose();
        _dockSystemListener = null;
        _islandDpiListener?.Dispose();
        _islandDpiListener = null;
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

    private void OnDisplayChanged()
    {
        if (_isShuttingDown || _displayRefreshPending || _dockWindow is null)
        {
            return;
        }

        _displayRefreshPending = true;
        if (!_dockWindow.DispatcherQueue.TryEnqueue(() =>
        {
            _displayRefreshPending = false;
            if (_isShuttingDown)
            {
                return;
            }

            try
            {
                _dockWindow.RefreshPlacement();
                _islandWindow?.RefreshPlacement();
                _fullscreenMonitor?.RefreshState(force: true);
            }
            catch (Exception exception)
            {
                FileLog.Write("ERROR", "Could not update overlay positions after a display change.", exception);
                MessageBoxW(nint.Zero, "Deskbar konnte die Fenster nach einer Anzeigeänderung nicht neu positionieren. Details stehen im Protokoll.", "Deskbar", 0x10);
            }
        }))
        {
            _displayRefreshPending = false;
            FileLog.Write("ERROR", "Could not dispatch display update.");
        }
    }

    private void OnPowerStatusChanged()
    {
        if (_isShuttingDown || _powerRefreshPending || _dockWindow is null)
        {
            return;
        }

        _powerRefreshPending = true;
        if (!_dockWindow.DispatcherQueue.TryEnqueue(() =>
        {
            _powerRefreshPending = false;
            if (!_isShuttingDown)
            {
                RefreshPowerStatus();
            }
        }))
        {
            _powerRefreshPending = false;
            FileLog.Write("ERROR", "Could not dispatch power status update.");
        }
    }

    private void OnClockChanged()
    {
        if (!_isShuttingDown)
        {
            TimeZoneInfo.ClearCachedData();
            _dockWindow?.RefreshClock();
            _dockWindow?.RefreshTheme();
            _islandWindow?.RefreshTheme();
            _islandWindow?.InvalidateCalendarResults();
        }
    }

    private void OnResumed()
    {
        if (_isShuttingDown || _resumeRefreshPending || _dockWindow is null)
        {
            return;
        }

        _resumeRefreshPending = true;
        if (!_dockWindow.DispatcherQueue.TryEnqueue(async () =>
        {
            _resumeRefreshPending = false;
            if (!_isShuttingDown)
            {
                TimeZoneInfo.ClearCachedData();
                _islandWindow?.InvalidateCalendarResults();
                _islandWindow?.RefreshAfterResume();
                RefreshPowerStatus();
                RefreshNetworkStatus();
                try
                {
                    _audioVolume?.Refresh();
                }
                catch (Exception exception)
                {
                    FileLog.Write("ERROR", "Could not refresh audio status after system resume.", exception);
                    _islandWindow?.SetVolumeStatus(null, false);
                }

                try
                {
                    var brightness = BrightnessStatus.Read();
                    _islandWindow?.SetBrightnessStatus(brightness, false);
                }
                catch (Exception exception)
                {
                    FileLog.Write("ERROR", "Could not refresh brightness after system resume.", exception);
                    _islandWindow?.RefreshBrightness();
                }

                if (_mediaSession is not null)
                {
                    try
                    {
                        await _mediaSession.RefreshAsync();
                    }
                    catch (Exception exception)
                    {
                        FileLog.Write("ERROR", "Could not refresh media status after system resume.", exception);
                    }
                }
            }
        }))
        {
            _resumeRefreshPending = false;
            FileLog.Write("ERROR", "Could not dispatch resume handling.");
        }
    }

    private void RefreshPowerStatus()
    {
        string text;
        BatteryStatus? status = null;
        try
        {
            status = BatteryStatus.Read();
            text = status.Value.Describe();
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not read power status.", exception);
            text = "nicht verfügbar";
        }

        _dockWindow?.SetBatteryStatus(text);
        _islandWindow?.SetBatteryStatus(text, status);
    }

    private void StartNetworkStatus()
    {
        try
        {
            _networkStatus = new NetworkStatusService();
            _networkStatus.Changed += OnNetworkStatusChanged;
            RefreshNetworkStatus();
        }

        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not initialize Windows network status notifications.", exception);
            _networkStatus?.Dispose();
            _networkStatus = null;
            _dockWindow?.SetNetworkStatus("nicht verfügbar");
            _islandWindow?.SetNetworkStatus("nicht verfügbar");
        }
    }

    private void StartAudioVolume()
    {
        try
        {
            _audioVolume = new AudioVolumeService(
                _dockWindow!.DispatcherQueue,
                (status, changed) => _islandWindow?.SetVolumeStatus(status, changed));
        }

        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not initialize audio volume notifications.", exception);
            _islandWindow?.SetVolumeStatus(null, false);
        }
    }

    private void StartBrightnessStatus()
    {
        try
        {
            _brightnessStatus = new BrightnessStatusService(status =>
            {
                _dockWindow?.DispatcherQueue.TryEnqueue(() =>
                {
                    if (!_isShuttingDown)
                    {
                        _islandWindow?.SetBrightnessStatus(status, true);
                    }
                });
            });
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not initialize Windows brightness notifications.", exception);
            _brightnessStatus?.Dispose();
            _brightnessStatus = null;
        }
    }

    private void OnNetworkStatusChanged()
    {
        if (Volatile.Read(ref _isShuttingDown) || Interlocked.Exchange(ref _networkRefreshPending, 1) != 0)
        {
            return;
        }

        if (_dockWindow is null || !_dockWindow.DispatcherQueue.TryEnqueue(() =>
        {
            Interlocked.Exchange(ref _networkRefreshPending, 0);
            if (!_isShuttingDown)
            {
                RefreshNetworkStatus();
            }
        }))
        {
            Interlocked.Exchange(ref _networkRefreshPending, 0);
            FileLog.Write("ERROR", "Could not dispatch network status update.");
        }
    }

    private void RefreshNetworkStatus()
    {
        string text;
        try
        {
            text = NetworkStatusService.Read();
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not read Windows network status.", exception);
            text = "nicht verfügbar";
        }

        _dockWindow?.SetNetworkStatus(text);
        _islandWindow?.SetNetworkStatus(text);
    }

    private void OnFullscreenChanged(nint monitor, bool fullscreen)
    {
        if (_dockWindow is null || _islandWindow is null)
        {
            return;
        }

        _dockWindow.DispatcherQueue.TryEnqueue(() =>
        {
            if (_isShuttingDown)
            {
                return;
            }

            try
            {
                ApplyCurrentFullscreenState();
            }
            catch (Exception exception)
            {
                FileLog.Write("ERROR", "Could not update fullscreen overlay visibility.", exception);
            }
        });
    }

    private (bool HideDock, bool HideIsland) ApplyCurrentFullscreenState()
    {
        var dock = _dockWindow ?? throw new InvalidOperationException("The Dock window is unavailable.");
        var island = _islandWindow ?? throw new InvalidOperationException("The Island window is unavailable.");
        var (monitor, fullscreen) = FullscreenMonitor.GetCurrentState();
        var hideDock = FullscreenMonitor.ShouldSuppress(WindowPlacement.GetMonitorHandle(dock), monitor, fullscreen);
        var hideIsland = FullscreenMonitor.ShouldSuppress(WindowPlacement.GetMonitorHandle(island), monitor, fullscreen);
        dock.SetFullscreenSuppressed(hideDock);
        island.SetFullscreenSuppressed(hideIsland);
        WindowPlacement.SetVisible(dock, !hideDock);
        WindowPlacement.SetVisible(island, !hideIsland);
        return (hideDock, hideIsland);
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
