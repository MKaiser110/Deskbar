using Deskbar.Platform.Windows;
using Deskbar.Diagnostics;
using Deskbar.Core;
using Deskbar.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Deskbar;

public sealed partial class IslandWindow : Window
{
    private readonly MediaSessionService _media;
    private string? _monitorDeviceName;
    private readonly SystemMetricsService _metrics = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private long? _timerStartedAt;
    private TimeSpan _timerDuration;
    private bool _expanded;
    private bool _fullscreenSuppressed;
    private int _panelTransitionVersion;

    public IslandWindow(MediaSessionService media, string? monitorDeviceName)
    {
        InitializeComponent();
        SystemBackdrop = new MicaBackdrop();
        _media = media;
        _monitorDeviceName = monitorDeviceName;
        _timer.Tick += Timer_Tick;
        _hoverTimer.Tick += HoverTimer_Tick;
        _media.SnapshotChanged += Media_SnapshotChanged;
        Activated += IslandWindow_Activated;
        Closed += IslandWindow_Closed;
        _ = StartMediaAsync();
    }

    private async Task StartMediaAsync()
    {
        try
        {
            await _media.StartAsync();
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Media session access is unavailable: {exception}");
            FileLog.Write("ERROR", "Media session access is unavailable.", exception);
            MediaTitle.Text = "Medien nicht verfügbar";
            MediaArtist.Text = "Windows Media Session nicht erreichbar";
        }
    }

    private void IslandWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        Activated -= IslandWindow_Activated;
        WindowInterop.ConfigureOverlay(this);
        WindowPlacement.PlaceIsland(this, expanded: false, _monitorDeviceName);
    }

    private void IslandWindow_Closed(object sender, WindowEventArgs args)
    {
        _timer.Stop();
        _hoverTimer.Stop();
        _media.SnapshotChanged -= Media_SnapshotChanged;
    }

    public void SetFullscreenSuppressed(bool suppressed)
    {
        _fullscreenSuppressed = suppressed;
        UpdateTimerLoop();
    }

    public void SetMonitor(string? monitorDeviceName)
    {
        _monitorDeviceName = monitorDeviceName;
        WindowPlacement.PlaceIsland(this, _expanded, _monitorDeviceName);
    }

    public void RefreshPlacement() => WindowPlacement.PlaceIsland(this, _expanded, _monitorDeviceName);

    private void Media_SnapshotChanged(object? sender, MediaSnapshot snapshot)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            MediaTitle.Text = string.IsNullOrWhiteSpace(snapshot.Title) ? "Nothing playing" : snapshot.Title;
            MediaArtist.Text = snapshot.Artist;
            PlaybackButton.Content = snapshot.IsPlaying ? "Ⅱ" : "▶";
        });
    }

    private async void Playback_Click(object sender, RoutedEventArgs args)
    {
        try
        {
            await _media.TogglePlaybackAsync();
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Media playback command failed: {exception}");
            IslandStatus.Text = "Der Player konnte den Befehl nicht ausführen.";
            SetExpanded(true);
        }
    }

    private void Expand_Click(object sender, RoutedEventArgs args) => SetExpanded(!_expanded);

    private void Root_PointerEntered(object sender, PointerRoutedEventArgs args)
    {
        _hoverTimer.Stop();
        _hoverTimer.Start();
    }

    private void Root_PointerExited(object sender, PointerRoutedEventArgs args)
    {
        _hoverTimer.Stop();
        if (_timerStartedAt is null)
        {
            SetExpanded(false);
        }
    }

    private void HoverTimer_Tick(object? sender, object args)
    {
        _hoverTimer.Stop();
        SetExpanded(true);
    }

    private void SetExpanded(bool expanded)
    {
        if (_expanded == expanded)
        {
            UpdateTimerLoop();
            return;
        }

        _expanded = expanded;
        var transitionVersion = ++_panelTransitionVersion;
        var visual = ElementCompositionPreview.GetElementVisual(ExpandedPanel);
        var animation = visual.Compositor.CreateScalarKeyFrameAnimation();
        animation.Duration = TimeSpan.FromMilliseconds(180);
        var easing = visual.Compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.2f, 0f),
            new Vector2(0f, 1f));
        animation.InsertKeyFrame(1f, expanded ? 1f : 0f, easing);

        if (expanded)
        {
            ExpandedPanel.Visibility = Visibility.Visible;
            visual.Opacity = 0;
        }
        else
        {
            visual.Opacity = 1;
            _ = CollapsePanelAfterFadeAsync(transitionVersion);
        }

        visual.StartAnimation(nameof(visual.Opacity), animation);
        WindowPlacement.PlaceIslandExpanded(this, expanded, _monitorDeviceName);
        UpdateTimerLoop();
    }

    private async Task CollapsePanelAfterFadeAsync(int transitionVersion)
    {
        await Task.Delay(200);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (transitionVersion == _panelTransitionVersion && !_expanded)
            {
                ExpandedPanel.Visibility = Visibility.Collapsed;
            }
        });
    }

    private void Timer_Click(object sender, RoutedEventArgs args)
    {
        if (_timerStartedAt is not null)
        {
            _timerStartedAt = null;
            TimerButton.Content = "Timer starten";
            IslandStatus.Text = "Timer gestoppt.";
            UpdateTimerLoop();
            return;
        }

        if (!int.TryParse(TimerMinutes.Text, out var minutes) || minutes is < 1 or > 1440)
        {
            IslandStatus.Text = "Bitte eine Dauer von 1 bis 1440 Minuten eingeben.";
            return;
        }

        _timerDuration = TimeSpan.FromMinutes(minutes);
        _timerStartedAt = Stopwatch.GetTimestamp();
        TimerButton.Content = "Timer stoppen";
        IslandStatus.Text = $"Timer: {CountdownTiming.FormatRemaining(_timerDuration)}";
        UpdateTimerLoop();
    }

    private void Timer_Tick(object? sender, object args)
    {
        if (_timerStartedAt is { } startedAt)
        {
            var remaining = _timerDuration - Stopwatch.GetElapsedTime(startedAt);
            if (remaining <= TimeSpan.Zero)
            {
                _timerStartedAt = null;
                TimerButton.Content = "Timer starten";
                IslandStatus.Text = "Timer beendet.";
                if (!MessageBeep(0x00000040))
                {
                    FileLog.Write("ERROR", "Could not play the timer completion sound.");
                }
                UpdateTimerLoop();
            }
            else
            {
                IslandStatus.Text = $"Timer: {CountdownTiming.FormatRemaining(remaining)}";
            }
        }

        if (_expanded && StatsControls.Visibility == Visibility.Visible)
        {
            try
            {
                CpuText.Text = $"CPU: {_metrics.GetCpuUsagePercent():F0}%";
                MemoryText.Text = $"RAM: {SystemMetricsService.GetMemoryUsagePercent():F0}%";
            }
            catch (Exception exception)
            {
                Debug.WriteLine($"System metrics query failed: {exception}");
                FileLog.Write("ERROR", "Island system metrics query failed.", exception);
                CpuText.Text = "CPU: nicht verfügbar";
                MemoryText.Text = "RAM: nicht verfügbar";
            }
        }
    }

    private void MediaTab_Click(object sender, RoutedEventArgs args)
    {
        TimerControls.Visibility = Visibility.Collapsed;
        StatsControls.Visibility = Visibility.Collapsed;
        IslandStatus.Text = "Mediensteuerung";
        UpdateTimerLoop();
    }

    private void TimerTab_Click(object sender, RoutedEventArgs args)
    {
        TimerControls.Visibility = Visibility.Visible;
        StatsControls.Visibility = Visibility.Collapsed;
        IslandStatus.Text = _timerStartedAt is null ? "Timer bereit" : IslandStatus.Text;
        UpdateTimerLoop();
    }

    private void StatsTab_Click(object sender, RoutedEventArgs args)
    {
        TimerControls.Visibility = Visibility.Collapsed;
        StatsControls.Visibility = Visibility.Visible;
        IslandStatus.Text = "Systemstatus";
        UpdateTimerLoop();
    }

    private void UpdateTimerLoop()
    {
        var visible = _expanded && !_fullscreenSuppressed;
        var remaining = _timerStartedAt is { } startedAt
            ? _timerDuration - Stopwatch.GetElapsedTime(startedAt)
            : (TimeSpan?)null;
        var interval = CountdownTiming.NextInterval(
            remaining,
            visible,
            visible && StatsControls.Visibility == Visibility.Visible);
        _timer.Stop();
        if (interval is { } nextInterval)
        {
            _timer.Interval = nextInterval;
            _timer.Start();
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MessageBeep(uint type);
}
