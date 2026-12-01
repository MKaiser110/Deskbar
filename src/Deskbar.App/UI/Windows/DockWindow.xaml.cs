using Deskbar.Core;
using Deskbar.Diagnostics;
using Deskbar.Persistence;
using Deskbar.Platform.Windows;
using Deskbar.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;
using Deskbar.UI.Theme;

namespace Deskbar;

public sealed partial class DockWindow : Window
{
    private readonly AppSettings _settings;
    private readonly SettingsEditor _settingsEditor;
    private readonly CalDavAccountManager _calDavAccounts;
    private readonly CalDavConnectionTest _calDavConnectionTest;
    private readonly MediaSessionService _media;
    private readonly SystemMetricsService _metrics = new();
    private readonly RunningWindowsService _runningWindows = new();
    private RunningWindowsMonitor? _runningWindowsMonitor;
    private IReadOnlyList<RunningWindow> _runningWindowSnapshot = [];
    private readonly StartupService _startup = new();
    private readonly MenuFlyout _dockContextFlyout = new();
    private readonly MenuFlyoutItem _movePinnedLeftItem = new() { Text = "App nach links verschieben" };
    private readonly MenuFlyoutItem _movePinnedRightItem = new() { Text = "App nach rechts verschieben" };
    private readonly MenuFlyoutItem _removePinnedItem = new() { Text = "App aus Dock entfernen" };
    private readonly MenuFlyoutSeparator _pinnedSeparator = new();
    private readonly SemaphoreSlim _pinnedOperations = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly CancellationToken _lifetimeToken;
    private readonly DispatcherTimer _widgetTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Dictionary<string, TextBlock> _widgetValues = new(StringComparer.Ordinal);
    private IslandWindow? _island;
    private DialogWindow? _dialogWindow;
    private TaskCompletionSource<bool>? _dialogClosed;
    private PinnedApp? _contextPinnedApp;
    private bool _fullscreenSuppressed;
    private string _resolvedTheme = "midnight";
    private string _batteryStatus = "nicht verfügbar";
    private string _networkStatus = "nicht verfügbar";

    public DockWindow(AppSettings settings, SettingsStore settingsStore, MediaSessionService media)
    {
        _lifetimeToken = _lifetime.Token;
        InitializeComponent();
        DockRoot.AddHandler(
            UIElement.PointerPressedEvent,
            new PointerEventHandler(DockRoot_PointerPressed),
            handledEventsToo: true);
        _movePinnedLeftItem.Click += MovePinnedLeft_Click;
        _movePinnedRightItem.Click += MovePinnedRight_Click;
        _removePinnedItem.Click += RemovePinnedApp_Click;
        _dockContextFlyout.Items.Add(_movePinnedLeftItem);
        _dockContextFlyout.Items.Add(_movePinnedRightItem);
        _dockContextFlyout.Items.Add(_removePinnedItem);
        _dockContextFlyout.Items.Add(_pinnedSeparator);
        var widgetsMenuItem = new MenuFlyoutItem { Text = "Widgets anpassen..." };
        widgetsMenuItem.Click += Widgets_Click;
        _dockContextFlyout.Items.Add(widgetsMenuItem);
        var settingsMenuItem = new MenuFlyoutItem { Text = "Einstellungen..." };
        settingsMenuItem.Click += Settings_Click;
        _dockContextFlyout.Items.Add(settingsMenuItem);
        var calendarMenuItem = new MenuFlyoutItem { Text = "CalDAV-Konten..." };
        calendarMenuItem.Click += CalDavAccounts_Click;
        _dockContextFlyout.Items.Add(calendarMenuItem);
        var taskbarSettingsMenuItem = new MenuFlyoutItem { Text = "Windows-Taskleisteneinstellungen..." };
        taskbarSettingsMenuItem.Click += TaskbarSettings_Click;
        _dockContextFlyout.Items.Add(taskbarSettingsMenuItem);
        var diagnosticsMenuItem = new MenuFlyoutItem { Text = "Diagnose..." };
        diagnosticsMenuItem.Click += Diagnostics_Click;
        _dockContextFlyout.Items.Add(diagnosticsMenuItem);
        var aboutMenuItem = new MenuFlyoutItem { Text = "Über Deskbar..." };
        aboutMenuItem.Click += About_Click;
        _dockContextFlyout.Items.Add(aboutMenuItem);
        _dockContextFlyout.Items.Add(new MenuFlyoutSeparator());
        var quitMenuItem = new MenuFlyoutItem { Text = "Deskbar beenden" };
        quitMenuItem.Click += Quit_Click;
        _dockContextFlyout.Items.Add(quitMenuItem);
        _settings = settings;
        _settingsEditor = new SettingsEditor(settings, settingsStore.SaveAsync);
        var credentialStore = new CalDavCredentialStore();
        _calDavAccounts = new CalDavAccountManager(settings, _settingsEditor, credentialStore);
        _calDavConnectionTest = new CalDavConnectionTest(
            (id, collection) => CalDavCalendarClient.CreateForAccount(id, collection, credentialStore));
        _media = media;
        _media.SnapshotChanged += Media_SnapshotChanged;
        _widgetTimer.Tick += WidgetTimer_Tick;
        Closed += DockWindow_Closed;
        SystemBackdrop = new MicaBackdrop();
        ApplyAppearance();
        LoadPinnedApps();
        _runningWindowsMonitor = new RunningWindowsMonitor(DispatcherQueue, _runningWindows);
        _runningWindowsMonitor.WindowsChanged += RunningWindowsChanged;
        try
        {
            RunningWindowsChanged(_runningWindows.GetWindows());
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not load the initial running-window list.", exception);
        }
    }

    public void SetIsland(IslandWindow island) => _island = island;

    public void SetBatteryStatus(string text)
    {
        _batteryStatus = text;
        if (_widgetValues.TryGetValue("battery", out var value))
        {
            value.Text = text;
        }
    }

    public void SetNetworkStatus(string text)
    {
        _networkStatus = text;
        if (_widgetValues.TryGetValue("network", out var value))
        {
            value.Text = text;
        }
    }

    public void SetFullscreenSuppressed(bool suppressed)
    {
        if (_fullscreenSuppressed == suppressed)
        {
            return;
        }

        _fullscreenSuppressed = suppressed;
        UpdateWidgetTimer();
    }

    public void RefreshClock()
    {
        if (_widgetValues.ContainsKey("clock"))
        {
            TimeZoneInfo.ClearCachedData();
            if (!_fullscreenSuppressed)
            {
                UpdateWidgetTimer();
            }
        }
    }

    public void RefreshTheme()
    {
        ApplyAppearance();
    }

    public void ApplySettings()
    {
        ApplyAppearance();
        LoadPinnedApps();
        WindowPlacement.PlaceDock(this, _settings.Dock.Edge, _settings.Dock.MonitorDeviceName);
    }

    private double DensityScale => _settings.Dock.Size switch
    {
        "small" => 0.85,
        "large" => 1.15,
        _ => 1.0
    };

    private int DockHeight => DockDensityMetrics.Height(_settings.Dock.Size);

    private int DockControlHeight => DockDensityMetrics.ControlHeight(_settings.Dock.Size);

    private Thickness DockPadding => _settings.Dock.Size switch
    {
        "small" => new Thickness(8, 4, 8, 4),
        "large" => new Thickness(12, 8, 12, 8),
        _ => new Thickness(10, 6, 10, 6)
    };

    private void ApplyAppearance()
    {
        _resolvedTheme = ThemePreference.Resolve(_settings.Dock.Theme);
        var (surface, border, foreground) = _resolvedTheme switch
        {
            "black" => (
                Microsoft.UI.ColorHelper.FromArgb(245, 0, 0, 0),
                Microsoft.UI.ColorHelper.FromArgb(50, 255, 255, 255),
                Microsoft.UI.Colors.White),
            "white" => (
                Microsoft.UI.ColorHelper.FromArgb(245, 247, 248, 250),
                Microsoft.UI.ColorHelper.FromArgb(35, 21, 23, 26),
                Microsoft.UI.ColorHelper.FromArgb(255, 28, 29, 32)),
            "liquid-glass" => (
                Microsoft.UI.ColorHelper.FromArgb(210, 24, 28, 34),
                Microsoft.UI.ColorHelper.FromArgb(60, 255, 255, 255),
                Microsoft.UI.Colors.White),
            "ios-glass" => (
                Microsoft.UI.ColorHelper.FromArgb(220, 15, 17, 22),
                Microsoft.UI.ColorHelper.FromArgb(45, 255, 255, 255),
                Microsoft.UI.Colors.White),
            _ => (
                Microsoft.UI.ColorHelper.FromArgb(238, 17, 19, 24),
                Microsoft.UI.ColorHelper.FromArgb(42, 255, 255, 255),
                Microsoft.UI.Colors.White)
        };

        Shell.Background = new SolidColorBrush(surface);
        Shell.BorderBrush = new SolidColorBrush(border);
        Shell.RequestedTheme = _resolvedTheme == "white" ? ElementTheme.Light : ElementTheme.Dark;
        Shell.Padding = DockPadding;
        var controlBackground = GetThemeControlBackground();
        foreach (var button in DockItems.Children.OfType<Button>())
        {
            button.Height = DockControlHeight;
            button.Foreground = new SolidColorBrush(foreground);
            button.Background = new SolidColorBrush(controlBackground);
        }

        foreach (var button in FavoritesPanel.Children.OfType<Button>())
        {
            button.Foreground = new SolidColorBrush(foreground);
            button.Background = new SolidColorBrush(controlBackground);
        }

        foreach (var button in RunningAppsPanel.Children.OfType<Button>())
        {
            button.Foreground = new SolidColorBrush(foreground);
            button.Background = new SolidColorBrush(controlBackground);
        }

        foreach (var widget in WidgetsPanel.Children.OfType<Border>())
        {
            ApplyWidgetAppearance(widget);
        }

        var title = DockItems.Children.OfType<TextBlock>().FirstOrDefault();
        if (title is not null)
        {
            title.Foreground = new SolidColorBrush(foreground);
        }

        UpdatePinnedAppButtons();
    }

    private void LoadPinnedApps()
    {
        FavoritesPanel.Children.Clear();
        foreach (var app in _settings.PinnedApps)
        {
            var button = new Button
            {
                Content = app.Name,
                Height = DockControlHeight,
                MaxWidth = 140,
                Padding = new Thickness(12 * DensityScale, 0, 12 * DensityScale, 0),
                Background = new SolidColorBrush(GetThemeControlBackground()),
                Foreground = new SolidColorBrush(GetThemeForeground()),
                Tag = app
            };
            AutomationProperties.SetName(button, $"App starten oder aktivieren: {app.Name}");
            ToolTipService.SetToolTip(button, app.Name);
            button.Click += PinnedApp_Click;
            FavoritesPanel.Children.Add(button);
        }

        UpdatePinnedAppButtons();
        LoadRunningApps();
        LoadWidgets();
        ResizeDock();
    }

    private void ResizeDock() =>
        WindowPlacement.Resize(this, Math.Clamp(
            520 + (_settings.PinnedApps.Count + RunningAppsPanel.Children.Count) * 110 +
            _settings.EnabledWidgets.Count * 124,
            700,
            1500),
            DockHeight);

    public void RefreshPlacement()
    {
        ResizeDock();
        WindowPlacement.PlaceDock(this, _settings.Dock.Edge, _settings.Dock.MonitorDeviceName);
    }

    private Color GetThemeForeground() =>
        _resolvedTheme == "white"
            ? Microsoft.UI.ColorHelper.FromArgb(255, 28, 29, 32)
            : Microsoft.UI.Colors.White;

    private Color GetThemeControlBackground() =>
        _resolvedTheme == "white"
            ? Microsoft.UI.ColorHelper.FromArgb(255, 229, 231, 235)
            : Microsoft.UI.ColorHelper.FromArgb(255, 37, 41, 50);

    private Color GetThemeSecondaryForeground() =>
        _resolvedTheme == "white"
            ? Microsoft.UI.ColorHelper.FromArgb(255, 86, 91, 100)
            : Microsoft.UI.ColorHelper.FromArgb(255, 164, 167, 174);

    private void ApplyWidgetAppearance(Border widget)
    {
        widget.Background = new SolidColorBrush(GetThemeControlBackground());
        if (widget.Child is StackPanel { Children.Count: 2 } content &&
            content.Children[0] is TextBlock label && content.Children[1] is TextBlock value)
        {
            label.Foreground = new SolidColorBrush(GetThemeSecondaryForeground());
            value.Foreground = new SolidColorBrush(GetThemeForeground());
        }
    }

    private void LoadWidgets()
    {
        WidgetsPanel.Children.Clear();
        _widgetValues.Clear();
        foreach (var definition in WidgetCatalog.GetEnabledInOrder(_settings.EnabledWidgets))
        {
            var value = new TextBlock
            {
                Text = "—",
                FontSize = 12 * DensityScale,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(GetThemeForeground()),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 100
            };
            var content = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(new TextBlock
            {
                Text = definition.Name,
                FontSize = 10 * DensityScale,
                Foreground = new SolidColorBrush(GetThemeSecondaryForeground())
            });
            content.Children.Add(value);
            WidgetsPanel.Children.Add(new Border
            {
                Child = content,
                Padding = new Thickness(10 * DensityScale, 4 * DensityScale, 10 * DensityScale, 4 * DensityScale),
                Background = new SolidColorBrush(GetThemeControlBackground()),
                CornerRadius = new CornerRadius(12),
                MinWidth = 72,
                MaxWidth = 126
            });
            _widgetValues[definition.Id] = value;
        }

        UpdateWidgetTimer();

        SetBatteryStatus(_batteryStatus);
        SetNetworkStatus(_networkStatus);
        if (_widgetValues.ContainsKey("media"))
        {
            _ = RefreshMediaAsync();
        }
    }

    private async Task RefreshMediaAsync()
    {
        try
        {
            await _media.RefreshAsync();
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not refresh the dock media widget.", exception);
        }
    }

    private void WidgetTimer_Tick(object? sender, object args)
    {
        if (_fullscreenSuppressed)
        {
            return;
        }

        RefreshWidgets();
        ScheduleWidgetTimer();
    }

    private void RefreshWidgets()
    {
        if (_widgetValues.TryGetValue("clock", out var clock))
        {
            clock.Text = DateTime.Now.ToString("HH:mm  ddd, d MMM");
        }

        var includeCpu = _widgetValues.TryGetValue("cpu", out var cpu);
        var includeMemory = _widgetValues.TryGetValue("memory", out var memory);
        if (!includeCpu && !includeMemory)
        {
            return;
        }

        var snapshot = _metrics.ReadSnapshot(includeCpu, includeMemory);
        if (cpu is not null)
        {
            if (snapshot.Cpu.Error is { } error)
            {
                FileLog.Write("ERROR", "Dock CPU widget refresh failed.", error);
                cpu.Text = "nicht verfügbar";
            }
            else
            {
                cpu.Text = snapshot.Cpu.Percent is { } percent ? $"{percent:F0}%" : "wird ermittelt";
            }
        }

        if (memory is not null)
        {
            if (snapshot.Memory.Error is { } error)
            {
                FileLog.Write("ERROR", "Dock memory widget refresh failed.", error);
                memory.Text = "nicht verfügbar";
            }
            else
            {
                var percent = snapshot.Memory.Percent ?? throw new InvalidOperationException("Memory reading has no value or error.");
                memory.Text = $"{percent:F0}% belegt";
            }
        }
    }

    private void Media_SnapshotChanged(object? sender, MediaSnapshot snapshot)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_widgetValues.TryGetValue("media", out var media))
            {
                media.Text = string.IsNullOrWhiteSpace(snapshot.Title) ? "Nothing playing" : snapshot.Title;
            }
        });
    }

    private void DockWindow_Closed(object sender, WindowEventArgs args)
    {
        _lifetime.Cancel();
        if (_runningWindowsMonitor is { } runningWindowsMonitor)
        {
            runningWindowsMonitor.WindowsChanged -= RunningWindowsChanged;
            runningWindowsMonitor.Dispose();
        }
        _lifetime.Dispose();
        _widgetTimer.Stop();
        _media.SnapshotChanged -= Media_SnapshotChanged;
        _dialogWindow?.Dismiss();
    }

    private void UpdateWidgetTimer()
    {
        _widgetTimer.Stop();
        if (_fullscreenSuppressed)
        {
            return;
        }

        RefreshWidgets();
        ScheduleWidgetTimer();
    }

    private void ScheduleWidgetTimer()
    {
        _widgetTimer.Stop();
        var interval = WidgetRefreshSchedule.NextInterval(
            DateTime.Now,
            _widgetValues.ContainsKey("clock"),
            _widgetValues.ContainsKey("cpu") || _widgetValues.ContainsKey("memory"));
        if (interval is { } nextInterval && !_fullscreenSuppressed)
        {
            _widgetTimer.Interval = nextInterval;
            _widgetTimer.Start();
        }
    }

    private async void AddApp_Click(object sender, RoutedEventArgs args)
    {
        if (!await WaitForPinnedOperationsAsync(_pinnedOperations, _lifetimeToken))
        {
            return;
        }

        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            picker.FileTypeFilter.Add(".exe");
            picker.FileTypeFilter.Add(".lnk");
            picker.FileTypeFilter.Add(".url");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));

            var file = await picker.PickSingleFileAsync();
            if (file is null || _lifetimeToken.IsCancellationRequested)
            {
                return;
            }

            var name = Path.GetFileNameWithoutExtension(file.Name);
            if (_settings.PinnedApps.Any(app => string.Equals(app.Path, file.Path, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            var apps = new List<PinnedApp>(_settings.PinnedApps) { new() { Name = name, Path = file.Path } };
            await _settingsEditor.UpdateAsync(
                static (settings, value) => settings.PinnedApps = value,
                apps,
                _lifetimeToken);

            if (!_lifetimeToken.IsCancellationRequested)
            {
                LoadPinnedApps();
                WindowPlacement.PlaceDock(this, _settings.Dock.Edge, _settings.Dock.MonitorDeviceName);
            }
        }
        catch (OperationCanceledException) when (_lifetimeToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not add pinned app.", exception);
            if (!_lifetimeToken.IsCancellationRequested)
            {
                await ShowErrorAsync($"Deskbar konnte die App nicht hinzufügen.\n{exception.Message}");
            }
        }
        finally
        {
            _pinnedOperations.Release();
        }
    }

    private void PinnedApp_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: PinnedApp app })
        {
            return;
        }

        var runningWindows = FindPinnedAppWindows(app, _runningWindowSnapshot);
        if (runningWindows.Count > 0)
        {
            if (runningWindows.Count == 1)
            {
                ActivateRunningWindow(runningWindows[0]);
            }
            else
            {
                ShowRunningWindowsMenu((Button)sender, runningWindows);
            }
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(app.Path) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", $"Unable to launch pinned app '{app.Name}'.", exception);
            _ = ShowErrorAsync($"Deskbar konnte „{app.Name}“ nicht starten.\n{exception.Message}");
        }
    }

    private void LoadRunningApps()
    {
        RunningAppsPanel.Children.Clear();
        var groups = GetUnpinnedRunningApps(_runningWindowSnapshot, _settings.PinnedApps);
        RunningAppsPanel.Visibility = groups.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        foreach (var group in groups)
        {
            var button = new Button
            {
                Content = group.Windows.Count == 1
                    ? group.ProcessName
                    : $"{group.ProcessName} ({group.Windows.Count})",
                Height = DockControlHeight,
                MaxWidth = 160,
                Padding = new Thickness(12 * DensityScale, 0, 12 * DensityScale, 0),
                Background = new SolidColorBrush(GetThemeControlBackground()),
                Foreground = new SolidColorBrush(GetThemeForeground()),
                Tag = group
            };
            ToolTipService.SetToolTip(
                button,
                group.Windows.Count == 1
                    ? group.Windows[0].Title
                    : $"{group.ProcessName}: {group.Windows.Count} offene Fenster");
            AutomationProperties.SetName(
                button,
                group.Windows.Count == 1
                    ? $"Laufende App {group.ProcessName}"
                    : $"Laufende App {group.ProcessName}, {group.Windows.Count} Fenster");
            button.Click += RunningApp_Click;
            RunningAppsPanel.Children.Add(button);
        }
    }

    private void RunningWindowsChanged(IReadOnlyList<RunningWindow> windows)
    {
        if (_lifetimeToken.IsCancellationRequested)
        {
            return;
        }

        _runningWindowSnapshot = windows;
        var runningGroupCount = RunningAppsPanel.Children.Count;
        UpdatePinnedAppButtons();
        LoadRunningApps();
        if (runningGroupCount != RunningAppsPanel.Children.Count)
        {
            RefreshPlacement();
        }
    }

    private void UpdatePinnedAppButtons()
    {
        foreach (var button in FavoritesPanel.Children.OfType<Button>())
        {
            if (button.Tag is not PinnedApp app)
            {
                continue;
            }

            var runningWindowCount = FindPinnedAppWindows(app, _runningWindowSnapshot).Count;
            button.BorderBrush = new SolidColorBrush(GetThemeSecondaryForeground());
            button.BorderThickness = runningWindowCount > 0 ? new Thickness(1) : new Thickness(0);
            ToolTipService.SetToolTip(
                button,
                runningWindowCount == 0
                    ? app.Name
                    : $"{app.Name}: {runningWindowCount} offene Fenster");
            AutomationProperties.SetName(
                button,
                runningWindowCount == 0
                    ? $"App starten: {app.Name}"
                    : $"App aktivieren: {app.Name}, {runningWindowCount} offene Fenster");
        }
    }

    private void RunningApp_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: RunningAppGroup group } button)
        {
            return;
        }

        if (group.Windows.Count == 1)
        {
            ActivateRunningWindow(group.Windows[0]);
        }
        else
        {
            ShowRunningWindowsMenu(button, group.Windows);
        }
    }

    private void ShowRunningWindowsMenu(
        Button button, IReadOnlyList<RunningWindow> windows)
    {
        var flyout = new MenuFlyout();
        foreach (var window in windows)
        {
            var item = new MenuFlyoutItem
            {
                Text = window.Title,
                Tag = window
            };
            item.Click += (_, _) =>
            {
                if (item.Tag is RunningWindow selected)
                {
                    ActivateRunningWindow(selected);
                }
            };
            flyout.Items.Add(item);
        }
        flyout.ShowAt(button);
    }

    private void ActivateRunningWindow(RunningWindow window)
    {
        try
        {
            _runningWindows.Activate(window);
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", $"Could not activate running window '{window.Title}'.", exception);
            _ = ShowErrorAsync($"Deskbar konnte „{window.Title}“ nicht aktivieren.\n{exception.Message}");
        }
    }

    internal static IReadOnlyList<RunningWindow> FindPinnedAppWindows(
        PinnedApp app, IReadOnlyList<RunningWindow> windows)
    {
        var executableName = Path.GetFileNameWithoutExtension(app.Path);
        return windows
            .Where(window =>
                string.Equals(window.ProcessName, executableName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(window.ProcessName, app.Name, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    internal static IReadOnlyList<RunningAppGroup> GetUnpinnedRunningApps(
        IReadOnlyList<RunningWindow> windows, IReadOnlyList<PinnedApp> pinnedApps)
    {
        return RunningWindowsService.GroupByProcess(windows)
            .Where(group => !pinnedApps.Any(app =>
                string.Equals(group.ProcessName, Path.GetFileNameWithoutExtension(app.Path),
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(group.ProcessName, app.Name, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }

    private void ActivateIsland_Click(object sender, RoutedEventArgs args)
    {
        _island?.Activate();
        if (_island is not null)
        {
            WindowInterop.BringToFront(_island);
        }
    }

    private void DockRoot_PointerPressed(object sender, PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(DockRoot);
        if (point.Properties.IsRightButtonPressed)
        {
            _contextPinnedApp = null;
            var source = args.OriginalSource as DependencyObject;
            while (source is not null && source != DockRoot)
            {
                if (source is Button { Tag: PinnedApp app } && _settings.PinnedApps.Contains(app))
                {
                    _contextPinnedApp = app;
                    break;
                }

                source = VisualTreeHelper.GetParent(source);
            }

            var visibility = _contextPinnedApp is null ? Visibility.Collapsed : Visibility.Visible;
            _movePinnedLeftItem.Visibility = visibility;
            _movePinnedRightItem.Visibility = visibility;
            _removePinnedItem.Visibility = visibility;
            _pinnedSeparator.Visibility = visibility;
            var index = _contextPinnedApp is null ? -1 : _settings.PinnedApps.IndexOf(_contextPinnedApp);
            _movePinnedLeftItem.IsEnabled = index > 0;
            _movePinnedRightItem.IsEnabled = index >= 0 && index < _settings.PinnedApps.Count - 1;
            _dockContextFlyout.ShowAt(DockRoot, point.Position);
            args.Handled = true;
        }
    }

    private async void RemovePinnedApp_Click(object sender, RoutedEventArgs args)
    {
        var app = _contextPinnedApp;
        if (app is null)
        {
            return;
        }

        if (!await WaitForPinnedOperationsAsync(_pinnedOperations, _lifetimeToken))
        {
            return;
        }
        try
        {
            await RemovePinnedAppAsync(app);
        }
        finally
        {
            _pinnedOperations.Release();
        }
    }

    private async Task RemovePinnedAppAsync(PinnedApp app)
    {
        if (!_settings.PinnedApps.Contains(app))
        {
            return;
        }

        var dialog = new ContentDialog
        {
            Title = "App entfernen",
            Content = $"„{app.Name}“ aus dem Dock entfernen? Die App selbst bleibt installiert.",
            PrimaryButtonText = "Entfernen",
            CloseButtonText = "Abbrechen"
        };
        if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary || _lifetimeToken.IsCancellationRequested)
        {
            return;
        }

        var apps = _settings.PinnedApps.Where(item => item != app).ToList();
        try
        {
            await _settingsEditor.UpdateAsync(
                static (settings, value) => settings.PinnedApps = value,
                apps,
                _lifetimeToken);
        }
        catch (OperationCanceledException) when (_lifetimeToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not remove pinned app.", exception);
            if (!_lifetimeToken.IsCancellationRequested)
            {
                await ShowErrorAsync($"Deskbar konnte die App nicht aus dem Dock entfernen.\n{exception.Message}");
            }
            return;
        }

        if (!_lifetimeToken.IsCancellationRequested)
        {
            LoadPinnedApps();
            WindowPlacement.PlaceDock(this, _settings.Dock.Edge, _settings.Dock.MonitorDeviceName);
        }
    }

    private async void MovePinnedLeft_Click(object sender, RoutedEventArgs args) => await MovePinnedAppAsync(-1);

    private async void MovePinnedRight_Click(object sender, RoutedEventArgs args) => await MovePinnedAppAsync(1);

    private async Task MovePinnedAppAsync(int direction)
    {
        var app = _contextPinnedApp;
        if (app is null)
        {
            return;
        }

        if (!await WaitForPinnedOperationsAsync(_pinnedOperations, _lifetimeToken))
        {
            return;
        }

        var saved = false;
        try
        {
            var reordered = ReorderPinnedApps(_settings.PinnedApps, app, direction);
            if (reordered is null)
            {
                return;
            }

            await _settingsEditor.UpdateAsync(
                static (settings, value) => settings.PinnedApps = value,
                reordered,
                _lifetimeToken);
            saved = true;

            if (!_lifetimeToken.IsCancellationRequested)
            {
                LoadPinnedApps();
                WindowPlacement.PlaceDock(this, _settings.Dock.Edge, _settings.Dock.MonitorDeviceName);
            }
        }
        catch (OperationCanceledException) when (_lifetimeToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            var message = saved
                ? "Die Reihenfolge wurde gespeichert, aber das Dock konnte nicht aktualisiert werden."
                : "Deskbar konnte die Reihenfolge nicht speichern.";
            FileLog.Write("ERROR", saved ? "Could not update the Dock after reordering pinned apps." : "Could not save pinned app order.", exception);
            if (!_lifetimeToken.IsCancellationRequested)
            {
                await ShowErrorAsync($"{message}\n{exception.Message}");
            }
        }
        finally
        {
            _pinnedOperations.Release();
        }
    }

    internal static async Task<bool> WaitForPinnedOperationsAsync(SemaphoreSlim gate, CancellationToken cancellationToken)
    {
        try
        {
            await gate.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            gate.Release();
            return false;
        }

        return true;
    }

    internal static List<PinnedApp>? ReorderPinnedApps(List<PinnedApp> apps, PinnedApp app, int direction)
    {
        if (direction is not (-1 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(direction));
        }

        var index = apps.IndexOf(app);
        var target = index + direction;
        if (index < 0 || target < 0 || target >= apps.Count)
        {
            return null;
        }

        var result = new List<PinnedApp>(apps);
        (result[index], result[target]) = (result[target], result[index]);
        return result;
    }

    private async void TaskbarSettings_Click(object sender, RoutedEventArgs args)
    {
        try
        {
            if (!await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:taskbar")))
            {
                throw new InvalidOperationException("Windows hat das Öffnen der Taskleisteneinstellungen abgelehnt.");
            }

        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not open Windows taskbar settings.", exception);
            await ShowErrorAsync($"Die Windows-Taskleisteneinstellungen konnten nicht geöffnet werden.\n{exception.Message}");
        }
    }

    private async void Diagnostics_Click(object sender, RoutedEventArgs args)
    {
        var report = DiagnosticReport.Create();
        var text = new TextBlock
        {
            Text = report.Format(),
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas")
        };
        var dialog = new ContentDialog
        {
            Title = "Deskbar-Diagnose",
            Content = text,
            CloseButtonText = "Schließen"
        };
        await ShowDialogAsync(dialog);
    }

    private async void About_Click(object sender, RoutedEventArgs args)
    {
        var report = DiagnosticReport.Create();
        var text = new TextBlock
        {
            Text = $"Deskbar {report.Version}\nNative Windows-11-Dock und Dynamic-Island-Alternative.\n\nLizenz: MIT\n\nVerhaltensreferenzen:\nLumabar — proprietär\nAtoll — GPL-3.0-or-later\n\nKeine Quellcode-, Markenlogo-, Screenshot- oder Asset-Übernahme.",
            TextWrapping = TextWrapping.Wrap
        };
        var dialog = new ContentDialog
        {
            Title = "Über Deskbar",
            Content = text,
            CloseButtonText = "Schließen"
        };
        await ShowDialogAsync(dialog);
    }

    private async void Settings_Click(object sender, RoutedEventArgs args)
    {
        var originalDock = _settings.Dock;
        var edgePicker = new ComboBox
        {
            Width = 220,
            SelectedIndex = originalDock.Edge == "top" ? 0 : 1,
            Items =
            {
                new ComboBoxItem { Content = "Oben", Tag = "top" },
                new ComboBoxItem { Content = "Unten", Tag = "bottom" }
            }
        };
        var monitorPicker = new ComboBox { Width = 260 };
        monitorPicker.Items.Add(new ComboBoxItem { Content = "Primärdisplay", Tag = null });
        var monitors = WindowPlacement.GetMonitors();
        foreach (var monitor in monitors)
        {
            monitorPicker.Items.Add(new ComboBoxItem
            {
                Content = monitor.IsPrimary ? $"{monitor.DeviceName} (primär)" : monitor.DeviceName,
                Tag = monitor.DeviceName
            });
        }

        var selectedMonitorIndex = originalDock.MonitorDeviceName is null
            ? 0
            : monitors.ToList().FindIndex(
                monitor => string.Equals(
                    monitor.DeviceName,
                    originalDock.MonitorDeviceName,
                    StringComparison.OrdinalIgnoreCase)) + 1;
        monitorPicker.SelectedIndex = selectedMonitorIndex >= 0 && selectedMonitorIndex < monitorPicker.Items.Count
            ? selectedMonitorIndex
            : 0;

        var sizePicker = new ComboBox
        {
            Width = 220,
            SelectedIndex = originalDock.Size switch { "small" => 0, "large" => 2, _ => 1 },
            Items =
            {
                new ComboBoxItem { Content = "Klein", Tag = "small" },
                new ComboBoxItem { Content = "Mittel", Tag = "medium" },
                new ComboBoxItem { Content = "Groß", Tag = "large" }
            }
        };
        var themePicker = new ComboBox
        {
            Width = 220,
            SelectedIndex = originalDock.Theme switch
            {
                "system" => 0,
                "black" => 1,
                "white" => 2,
                "liquid-glass" => 3,
                "ios-glass" => 4,
                _ => 5
            },
            Items =
            {
                new ComboBoxItem { Content = "System", Tag = "system" },
                new ComboBoxItem { Content = "Black", Tag = "black" },
                new ComboBoxItem { Content = "White", Tag = "white" },
                new ComboBoxItem { Content = "Liquid Glass", Tag = "liquid-glass" },
                new ComboBoxItem { Content = "iOS Glass", Tag = "ios-glass" },
                new ComboBoxItem { Content = "Midnight", Tag = "midnight" }
            }
        };

        StartupStatus? startupStatus = null;
        string startupDescription;
        try
        {
            startupStatus = await _startup.GetStatusAsync();
            startupDescription = StartupDescription(startupStatus.Value);
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not read the Windows startup setting.", exception);
            startupDescription = "Autostart ist nicht verfügbar. Details stehen im Deskbar-Protokoll.";
        }

        if (_lifetimeToken.IsCancellationRequested)
        {
            return;
        }

        var startupPicker = new CheckBox
        {
            Content = "Deskbar bei der Anmeldung starten",
            IsChecked = startupStatus is StartupStatus.Enabled or StartupStatus.EnabledByPolicy,
            IsEnabled = startupStatus is StartupStatus.Disabled or StartupStatus.Enabled or StartupStatus.OtherInstallation
        };
        var trayPicker = new CheckBox
        {
            Content = "Benachrichtigungsbereich-Symbol anzeigen",
            IsChecked = originalDock.TrayEnabled
        };
        var hotkeyPicker = new CheckBox
        {
            Content = "Globalen Shortcut Win+Shift+I verwenden",
            IsChecked = originalDock.HotkeyEnabled
        };

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = "Position des Docks" });
        panel.Children.Add(edgePicker);
        panel.Children.Add(new TextBlock { Text = "Größe" });
        panel.Children.Add(sizePicker);
        panel.Children.Add(new TextBlock { Text = "Design" });
        panel.Children.Add(themePicker);
        panel.Children.Add(new TextBlock { Text = "Monitor" });
        panel.Children.Add(monitorPicker);
        panel.Children.Add(trayPicker);
        panel.Children.Add(hotkeyPicker);
        panel.Children.Add(startupPicker);
        panel.Children.Add(new TextBlock
        {
            Text = startupDescription,
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Tray-Symbol und globaler Shortcut werden beim nächsten Start angewendet.",
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Deskbar verändert die Windows-Taskleiste nicht. Automatisches Ausblenden kann in den Windows-Taskleisteneinstellungen aktiviert werden; diese sind über das Dock-Rechtsklickmenü erreichbar.",
            TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap
        });

        var dialog = new ContentDialog
        {
            Title = "Deskbar-Einstellungen",
            Content = panel,
            PrimaryButtonText = "Speichern",
            CloseButtonText = "Abbrechen"
        };

        if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary ||
            _lifetimeToken.IsCancellationRequested ||
            edgePicker.SelectedItem is not ComboBoxItem { Tag: string edge } ||
            sizePicker.SelectedItem is not ComboBoxItem { Tag: string size } ||
            themePicker.SelectedItem is not ComboBoxItem { Tag: string theme })
        {
            return;
        }

        var dock = new DockSettings
        {
            Edge = edge,
            Size = size,
            Theme = theme,
            MonitorDeviceName = (monitorPicker.SelectedItem as ComboBoxItem)?.Tag as string,
            TrayEnabled = trayPicker.IsChecked == true,
            HotkeyEnabled = hotkeyPicker.IsChecked == true
        };
        try
        {
            var updated = await _settingsEditor.TryUpdateAsync(
                static settings => settings.Dock,
                originalDock,
                static (settings, value) => settings.Dock = value,
                dock,
                _lifetimeToken);
            if (!updated)
            {
                FileLog.Write("INFO", "Rejected stale Dock settings edit.");
                if (!_lifetimeToken.IsCancellationRequested)
                {
                    await ShowErrorAsync("Die Dock-Einstellungen wurden zwischenzeitlich geändert. Bitte öffne die Einstellungen erneut und überprüfe deine Änderungen.");
                }
                return;
            }
        }
        catch (OperationCanceledException) when (_lifetimeToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not save Dock settings.", exception);
            if (!_lifetimeToken.IsCancellationRequested)
            {
                await ShowErrorAsync($"Deskbar konnte die Einstellungen nicht speichern.\n{exception.Message}");
            }
            return;
        }

        if (_lifetimeToken.IsCancellationRequested)
        {
            return;
        }

        ApplyAppearance();
        LoadPinnedApps();
        WindowPlacement.PlaceDock(this, _settings.Dock.Edge, _settings.Dock.MonitorDeviceName);
        if (_island is not null)
        {
            _island.SetMonitor(_settings.Dock.MonitorDeviceName);
            _island.SetThemePreference(_settings.Dock.Theme);
        }

        var wasEnabled = startupStatus is StartupStatus.Enabled or StartupStatus.EnabledByPolicy;
        var enableStartup = startupPicker.IsChecked == true;
        if (startupPicker.IsEnabled && startupStatus is { } initialStatus && enableStartup != wasEnabled)
        {
            try
            {
                var result = await _startup.SetEnabledAsync(enableStartup, initialStatus);
                var isEnabled = result is StartupStatus.Enabled or StartupStatus.EnabledByPolicy;
                if (isEnabled != enableStartup && !_lifetimeToken.IsCancellationRequested)
                {
                    await ShowErrorAsync($"Die Dock-Einstellungen wurden gespeichert, aber der Autostart wurde nicht geändert. {StartupDescription(result)}");
                }
            }
            catch (Exception exception)
            {
                FileLog.Write("ERROR", "Could not change the Windows startup setting.", exception);
                if (!_lifetimeToken.IsCancellationRequested)
                {
                    await ShowErrorAsync($"Die Dock-Einstellungen wurden gespeichert, aber der Autostart konnte nicht geändert werden.\n{exception.Message}");
                }
            }
        }
    }

    private static string StartupDescription(StartupStatus status) => status switch
    {
        StartupStatus.OtherInstallation => "Der Autostart verweist auf eine andere Deskbar-Installation. Aktivieren ersetzt diesen Eintrag.",
        StartupStatus.DisabledByUser => "Autostart wurde in Windows deaktiviert. Zum Aktivieren die Windows-Autostarteinstellungen verwenden.",
        StartupStatus.DisabledByPolicy => "Autostart ist durch Windows oder eine Richtlinie deaktiviert.",
        StartupStatus.EnabledByPolicy => "Autostart ist durch eine Windows-Richtlinie aktiviert.",
        _ => "Windows kann den Autostart in den Systemeinstellungen oder durch Richtlinien deaktivieren."
    };

    private async void CalDavAccounts_Click(object sender, RoutedEventArgs args)
    {
        while (!_lifetimeToken.IsCancellationRequested)
        {
            var list = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 260 };
            foreach (var account in _settings.CalDavAccounts)
            {
                list.Items.Add(new ListViewItem { Content = $"{account.Name}\n{account.CollectionUrl}", Tag = account.Id });
            }
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(new TextBlock
            {
                Text = "Konten werden lokal gespeichert. Unterstützte Termine können im Island-Kalender geladen werden; Synchronisierung ist noch nicht verfügbar.",
                TextWrapping = TextWrapping.Wrap
            });
            if (list.Items.Count == 0)
            {
                panel.Children.Add(new TextBlock { Text = "Keine CalDAV-Konten eingerichtet." });
            }
            panel.Children.Add(list);
            var testButton = new Button { Content = "Verbindung testen", IsEnabled = false };
            var testStatus = new TextBlock { TextWrapping = TextWrapping.Wrap };
            panel.Children.Add(testButton);
            panel.Children.Add(new TextBlock
            {
                Text = "Der Test sendet Zugangsdaten und eine Kalenderabfrage für den aktuellen Monat an den gewählten Server.",
                TextWrapping = TextWrapping.Wrap
            });
            panel.Children.Add(testStatus);
            var dialog = new ContentDialog
            {
                Title = "CalDAV-Konten",
                Content = panel,
                PrimaryButtonText = "Hinzufügen",
                SecondaryButtonText = "Entfernen",
                CloseButtonText = "Schließen",
                IsSecondaryButtonEnabled = false
            };
            using var testCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeToken);
            Task testTask = Task.CompletedTask;
            var testRunning = false;
            list.SelectionChanged += (_, _) =>
            {
                var selected = list.SelectedItem is not null;
                dialog.IsSecondaryButtonEnabled = selected && !testRunning;
                testButton.IsEnabled = selected && !testRunning;
                testStatus.Text = string.Empty;
            };
            testButton.Click += (_, _) =>
            {
                if (!testRunning && list.SelectedItem is ListViewItem { Tag: Guid selectedId })
                {
                    var account = _settings.CalDavAccounts.SingleOrDefault(item => item.Id == selectedId);
                    if (account is null)
                    {
                        testStatus.Text = "Das Kalenderkonto existiert nicht mehr.";
                        return;
                    }
                    testTask = TestSelectedAccountAsync(account);
                }
            };

            async Task TestSelectedAccountAsync(CalDavAccount account)
            {
                testRunning = true;
                list.IsEnabled = false;
                testButton.IsEnabled = false;
                dialog.IsPrimaryButtonEnabled = false;
                dialog.IsSecondaryButtonEnabled = false;
                testStatus.Text = "Verbindung und Kalenderabfrage werden geprüft...";
                try
                {
                    await _calDavConnectionTest.CheckAsync(account, DateOnly.FromDateTime(DateTime.Now),
                        TimeZoneInfo.Local, testCancellation.Token);
                    if (!testCancellation.IsCancellationRequested)
                    {
                        testStatus.Text = "Die Kalenderabfrage war erfolgreich. Termine können im Island-Kalender geladen werden.";
                    }
                }
                catch (OperationCanceledException) when (testCancellation.IsCancellationRequested)
                {
                }
                catch (Exception exception)
                {
                    FileLog.Write("ERROR", $"CalDAV connection test failed: {exception.GetType().Name}.");
                    if (!testCancellation.IsCancellationRequested)
                    {
                        testStatus.Text = exception switch
                        {
                            HttpRequestException { StatusCode: HttpStatusCode.Unauthorized } => "Der Server hat die Anmeldung abgelehnt.",
                            HttpRequestException { StatusCode: HttpStatusCode.Forbidden } => "Der Server verweigert den Zugriff auf diesen Kalender.",
                            HttpRequestException { StatusCode: { } status } => $"Der Server hat die Kalenderabfrage mit HTTP {(int)status} abgelehnt.",
                            HttpRequestException => "Die Verbindung zum Server konnte nicht hergestellt werden.",
                            OperationCanceledException => "Die Kalenderabfrage hat das Zeitlimit überschritten.",
                            InvalidDataException => "Die Serverantwort ist ungültig oder wird noch nicht unterstützt.",
                            Win32Exception => "Die Windows-Zugangsdaten konnten nicht gelesen werden.",
                            CalDavCredentialMissingException => "Die Zugangsdaten fehlen. Bitte das Konto entfernen und erneut hinzufügen.",
                            _ => $"Die Kalenderabfrage ist fehlgeschlagen ({exception.GetType().Name})."
                        };
                    }
                }
                finally
                {
                    testRunning = false;
                    if (!testCancellation.IsCancellationRequested)
                    {
                        list.IsEnabled = true;
                        testButton.IsEnabled = list.SelectedItem is not null;
                        dialog.IsPrimaryButtonEnabled = true;
                        dialog.IsSecondaryButtonEnabled = list.SelectedItem is not null;
                    }
                }
            }

            ContentDialogResult result;
            try
            {
                result = await ShowDialogAsync(dialog);
            }
            finally
            {
                testCancellation.Cancel();
                await testTask;
            }
            if (_lifetimeToken.IsCancellationRequested || result == ContentDialogResult.None)
            {
                return;
            }
            if (result == ContentDialogResult.Primary)
            {
                await AddCalDavAccountAsync();
            }
            else if (list.SelectedItem is ListViewItem { Tag: Guid id })
            {
                await RemoveCalDavAccountAsync(id);
            }
        }
    }

    private async Task AddCalDavAccountAsync()
    {
        var name = new TextBox { Header = "Name", MaxLength = 128 };
        var url = new TextBox { Header = "HTTPS-Kalenderadresse (Collection)", MaxLength = 2048 };
        var user = new TextBox { Header = "Benutzername", MaxLength = 513 };
        var password = new PasswordBox { Header = "Passwort oder App-Passwort", MaxLength = 1280 };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(name);
        panel.Children.Add(url);
        panel.Children.Add(user);
        panel.Children.Add(password);
        panel.Children.Add(new TextBlock
        {
            Text = "Die Kalenderadresse muss bekannt sein und darf keine Zugangsdaten enthalten. Das Passwort wird im Windows-Anmeldeinformationsmanager gespeichert; die Verbindung wird noch nicht geprüft.",
            TextWrapping = TextWrapping.Wrap
        });
        var dialog = new ContentDialog
        {
            Title = "CalDAV-Konto hinzufügen",
            Content = panel,
            PrimaryButtonText = "Speichern",
            CloseButtonText = "Abbrechen"
        };
        try
        {
            if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary || _lifetimeToken.IsCancellationRequested)
            {
                return;
            }
            var credential = new NetworkCredential(user.Text, password.Password);
            password.Password = string.Empty;
            _island?.InvalidateCalendarResults();
            await _calDavAccounts.AddAsync(name.Text.Trim(), url.Text.Trim(), credential, _lifetimeToken);
        }
        catch (OperationCanceledException) when (_lifetimeToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not add the CalDAV account.", exception);
            if (!_lifetimeToken.IsCancellationRequested)
            {
                await ShowErrorAsync($"Das CalDAV-Konto konnte nicht hinzugefügt werden.\n{exception.Message}");
            }
        }
        finally
        {
            _island?.InvalidateCalendarResults();
            password.Password = string.Empty;
        }
    }

    private async Task RemoveCalDavAccountAsync(Guid id)
    {
        var dialog = new ContentDialog
        {
            Title = "CalDAV-Konto entfernen?",
            Content = "Die lokalen Kontoeinstellungen und Zugangsdaten werden entfernt. Der Kalender auf dem Server bleibt unverändert.",
            PrimaryButtonText = "Entfernen",
            CloseButtonText = "Abbrechen"
        };
        if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary || _lifetimeToken.IsCancellationRequested)
        {
            return;
        }
        try
        {
            _island?.InvalidateCalendarResults();
            await _calDavAccounts.RemoveAsync(id, _lifetimeToken);
        }
        catch (OperationCanceledException) when (_lifetimeToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not remove the CalDAV account.", exception);
            if (!_lifetimeToken.IsCancellationRequested)
            {
                await ShowErrorAsync($"Das CalDAV-Konto konnte nicht entfernt werden.\n{exception.Message}");
            }
        }
        finally
        {
            _island?.InvalidateCalendarResults();
        }
    }

    private async void Widgets_Click(object sender, RoutedEventArgs args)
    {
        var originalWidgets = _settings.EnabledWidgets;
        var content = new WidgetPicker(originalWidgets);

        var dialog = new ContentDialog
        {
            Title = "Dock-Widgets",
            Content = content,
            PrimaryButtonText = "Speichern",
            CloseButtonText = "Abbrechen"
        };
        if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary || _lifetimeToken.IsCancellationRequested)
        {
            return;
        }

        var widgets = content.GetEnabledIds();
        try
        {
            var updated = await _settingsEditor.TryUpdateAsync(
                static settings => settings.EnabledWidgets,
                originalWidgets,
                static (settings, value) => settings.EnabledWidgets = value,
                widgets,
                _lifetimeToken);
            if (!updated)
            {
                FileLog.Write("INFO", "Rejected stale widget settings edit.");
                if (!_lifetimeToken.IsCancellationRequested)
                {
                    await ShowErrorAsync("Die Widget-Einstellungen wurden zwischenzeitlich geändert. Bitte öffne die Widget-Auswahl erneut und überprüfe deine Änderungen.");
                }
                return;
            }
        }
        catch (OperationCanceledException) when (_lifetimeToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not save widget settings.", exception);
            if (!_lifetimeToken.IsCancellationRequested)
            {
                await ShowErrorAsync($"Deskbar konnte die Widgets nicht speichern.\n{exception.Message}");
            }
            return;
        }

        if (_lifetimeToken.IsCancellationRequested)
        {
            return;
        }

        LoadPinnedApps();
        WindowPlacement.PlaceDock(this, _settings.Dock.Edge, _settings.Dock.MonitorDeviceName);
    }

    private async void RunningWindows_Click(object sender, RoutedEventArgs args)
    {
        try
        {
            var windows = _runningWindows.GetWindows();
            if (windows.Count == 0)
            {
                await ShowErrorAsync("Es wurden keine aktivierbaren Fenster gefunden.");
                return;
            }

            var list = new ListView { SelectionMode = ListViewSelectionMode.Single };
            foreach (var window in windows)
            {
                list.Items.Add(new ListViewItem
                {
                    Content = $"{window.Title}  ·  {window.ProcessName}",
                    Tag = window
                });
            }

            var dialog = new ContentDialog
            {
                Title = "Offene Fenster",
                Content = list,
                PrimaryButtonText = "Aktivieren",
                CloseButtonText = "Schließen"
            };
            if (await ShowDialogAsync(dialog) == ContentDialogResult.Primary &&
                list.SelectedItem is ListViewItem { Tag: RunningWindow selected })
            {
                _runningWindows.Activate(selected);
            }
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not list or activate running windows.", exception);
            await ShowErrorAsync($"Deskbar konnte die offenen Fenster nicht anzeigen.\n{exception.Message}");
        }
    }

    private async Task ShowErrorAsync(string message)
    {
        while (_dialogClosed is { } closed && !_lifetimeToken.IsCancellationRequested)
        {
            await closed.Task;
        }

        if (_lifetimeToken.IsCancellationRequested)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            Title = "Deskbar-Fehler",
            Content = message,
            CloseButtonText = "Schließen"
        };
        await ShowDialogAsync(dialog);
    }

    private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        if (_dialogWindow is not null)
        {
            _dialogWindow.Activate();
            return ContentDialogResult.None;
        }

        _dialogWindow = new DialogWindow(dialog);
        var closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _dialogClosed = closed;
        try
        {
            return await _dialogWindow.ShowAsync(this);
        }
        finally
        {
            _dialogWindow = null;
            _dialogClosed = null;
            closed.TrySetResult(true);
        }
    }

    private void Quit_Click(object sender, RoutedEventArgs args) => Close();
}
