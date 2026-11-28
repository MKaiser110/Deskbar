using Deskbar.Platform.Windows;
using Deskbar.Diagnostics;
using Deskbar.Core;
using Deskbar.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Xml;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.ViewManagement;
using WinRT.Interop;
using Deskbar.UI.Theme;

namespace Deskbar;

public sealed partial class IslandWindow : Window
{
    private readonly MediaSessionService _media;
    private readonly AppSettings _settings;
    private readonly CalDavDayLoader _calendarLoader;
    private string? _monitorDeviceName;
    private string _themePreference = "midnight";
    private readonly SystemMetricsService _metrics = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DispatcherTimer _peekTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly UISettings _uiSettings = new();
    private readonly BatteryChangeDetector _batteryChanges = new();
    private readonly IslandPeekQueue _peeks = new();
    private readonly ObservableCollection<IStorageItem> _shelfItems = [];
    private readonly CountdownTimer _countdown = new();
    private bool _closed;
    private bool _expanded;
    private bool _fullscreenSuppressed;
    private MediaSnapshot _mediaSnapshot = MediaSnapshot.Empty;
    private int _panelTransitionVersion;
    private CancellationTokenSource? _calendarLoadCancellation;

    public IslandWindow(MediaSessionService media, AppSettings settings, string? monitorDeviceName, string themePreference)
    {
        InitializeComponent();
        ShelfList.ItemsSource = _shelfItems;
        SystemBackdrop = new MicaBackdrop();
        _media = media;
        _settings = settings;
        var credentials = new CalDavCredentialStore();
        var query = new CalDavDayQuery((id, collection) =>
            CalDavCalendarClient.CreateForAccount(id, collection, credentials));
        _calendarLoader = new CalDavDayLoader(query.QueryAsync);
        _monitorDeviceName = monitorDeviceName;
        _themePreference = themePreference;
        ApplyTheme();
        _timer.Tick += Timer_Tick;
        _hoverTimer.Tick += HoverTimer_Tick;
        _peekTimer.Tick += PeekTimer_Tick;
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
            _mediaSnapshot = MediaSnapshot.Empty with
            {
                Title = "Medien nicht verfügbar",
                Artist = "Windows Media Session nicht erreichbar"
            };
            UpdateMediaText();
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
        _closed = true;
        CancelCalendarLoad();
        _timer.Stop();
        _hoverTimer.Stop();
        _peekTimer.Stop();
        _media.SnapshotChanged -= Media_SnapshotChanged;
    }

    public void SetFullscreenSuppressed(bool suppressed)
    {
        var wasSuppressed = _fullscreenSuppressed;
        _fullscreenSuppressed = suppressed;
        if (suppressed)
        {
            _peekTimer.Stop();
            if (_peeks.DismissVolume())
            {
                UpdateMediaText();
            }
            if (_peeks.DismissNotification())
            {
                UpdateMediaText();
            }
            if (_peeks.DismissBrightness())
            {
                UpdateMediaText();
            }
        }
        else if (wasSuppressed && _peeks.Current is not null)
        {
            _peekTimer.Start();
        }

        UpdateTimerLoop();
    }

    public void SetMonitor(string? monitorDeviceName)
    {
        _monitorDeviceName = monitorDeviceName;
        RefreshPlacement();
    }

    public void RefreshPlacement() =>
        WindowPlacement.PlaceIsland(this, _expanded, _monitorDeviceName, CalendarControls.Visibility == Visibility.Visible);

    public void ShowNotification(string title, string detail)
    {
        if (_peeks.ShowNotification(title, detail))
        {
            RefreshPeek();
        }
        else
        {
            UpdateMediaText();
        }
    }

    public void SetThemePreference(string preference)
    {
        _themePreference = preference;
        ApplyTheme();
    }

    public void RefreshTheme() => ApplyTheme();

    private void ApplyTheme()
    {
        var resolved = ThemePreference.Resolve(_themePreference);
        var dark = resolved != "white";
        IslandShell.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
    }

    public void RefreshBrightness()
    {
        try
        {
            BrightnessText.Text = BrightnessStatus.Read() is { } brightness
                ? $"Helligkeit: {brightness.Describe()}"
                : "Helligkeit: nicht verfügbar";
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Brightness query failed: {exception}");
            FileLog.Write("ERROR", "Island brightness query failed.", exception);
            BrightnessText.Text = "Helligkeit: nicht verfügbar";
        }
    }

    public void RefreshAfterResume()
    {
        if (_countdown.State == CountdownState.Running)
        {
            RefreshTimerAndStats();
            if (_countdown.State == CountdownState.Running)
            {
                UpdateTimerLoop();
            }
        }
    }

    public void SetNetworkStatus(string text) => NetworkText.Text = $"Netzwerk: {text}";

    public void SetVolumeStatus(AudioVolumeStatus? status, bool changed)
    {
        var text = status?.Describe() ?? "nicht verfügbar";
        VolumeText.Text = $"Lautstärke: {text}";
        if ((!changed || status is null) && _peeks.DismissVolume())
        {
            RefreshPeek();
        }
        else if (changed && status is not null && !_fullscreenSuppressed && _peeks.ShowVolume(text))
        {
            RefreshPeek();
        }
    }

    public void SetBrightnessStatus(BrightnessStatus? status, bool changed)
    {
        if (status is not { } known)
        {
            BrightnessText.Text = "Helligkeit: nicht verfügbar";
            if (_peeks.DismissBrightness())
            {
                RefreshPeek();
            }
            return;
        }

        var text = known.Describe();
        BrightnessText.Text = $"Helligkeit: {text}";
        if (changed && !_fullscreenSuppressed && _peeks.ShowBrightness(text))
        {
            RefreshPeek();
        }
    }

    public void SetBatteryStatus(string text, BatteryStatus? status)
    {
        BatteryText.Text = $"Akku: {text}";
        var knownBattery = status is { Flags: not 255 } battery && (battery.Flags & 128) == 0;
        if (_peeks.UpdateBattery(knownBattery ? text : null))
        {
            if (!knownBattery)
            {
                RefreshPeek();
            }
            else
            {
                UpdateMediaText();
            }
        }

        var change = _batteryChanges.Observe(status);
        if (change is not null && _peeks.ShowBattery(change))
        {
            RefreshPeek();
        }
    }

    private void Media_SnapshotChanged(object? sender, MediaSnapshot snapshot)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            _mediaSnapshot = snapshot;
            UpdateMediaText();
            PlaybackButton.Content = snapshot.IsPlaying ? "Ⅱ" : "▶";
            AutomationProperties.SetName(PlaybackButton, snapshot.IsPlaying ? "Wiedergabe pausieren" : "Wiedergabe starten");
            PlaybackButton.IsEnabled = snapshot.CanTogglePlayback;
            PreviousTrackButton.IsEnabled = snapshot.CanSkipPrevious;
            NextTrackButton.IsEnabled = snapshot.CanSkipNext;
        });
    }

    private void UpdateMediaText()
    {
        MediaTitle.Text = _peeks.Current is { } peek
            ? peek.Title
            : string.IsNullOrWhiteSpace(_mediaSnapshot.Title) ? "Nothing playing" : _mediaSnapshot.Title;
        MediaArtist.Text = _peeks.Current?.Detail ?? _mediaSnapshot.Artist;
    }

    private void ShowTimerPeek()
    {
        _peeks.ShowTimer();
        RefreshPeek();
    }

    private void RefreshPeek()
    {
        _peekTimer.Stop();
        UpdateMediaText();
        if (!_fullscreenSuppressed && _peeks.Current is not null)
        {
            _peekTimer.Start();
        }
    }

    private void PeekTimer_Tick(object? sender, object args)
    {
        _peekTimer.Stop();
        if (!_fullscreenSuppressed)
        {
            _peeks.Advance();
            RefreshPeek();
        }
    }

    private async void Playback_Click(object sender, RoutedEventArgs args) =>
        await ExecuteMediaCommandAsync(_media.TogglePlaybackAsync);

    private async void PreviousTrack_Click(object sender, RoutedEventArgs args) =>
        await ExecuteMediaCommandAsync(_media.SkipPreviousAsync);

    private async void NextTrack_Click(object sender, RoutedEventArgs args) =>
        await ExecuteMediaCommandAsync(_media.SkipNextAsync);

    private async Task ExecuteMediaCommandAsync(Func<Task> command)
    {
        try
        {
            await command();
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Media playback command failed: {exception}");
            FileLog.Write("ERROR", "Media playback command failed.", exception);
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
        if (_countdown.State == CountdownState.Idle &&
            ShelfControls.Visibility != Visibility.Visible &&
            CalendarControls.Visibility != Visibility.Visible)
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
        if (!expanded)
        {
            InvalidateCalendarResults();
        }
        var transitionVersion = ++_panelTransitionVersion;
        var visual = ElementCompositionPreview.GetElementVisual(ExpandedPanel);
        if (!_uiSettings.AnimationsEnabled)
        {
            visual.StopAnimation(nameof(visual.Opacity));
            visual.Opacity = expanded ? 1 : 0;
            ExpandedPanel.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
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
        }
        RefreshPlacement();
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
        if (_countdown.State != CountdownState.Idle)
        {
            _countdown.Stop();
            TimerButton.Content = "Timer starten";
            TimerPauseButton.Content = "Pausieren";
            TimerPauseButton.IsEnabled = false;
            IslandStatus.Text = "Timer gestoppt.";
            UpdateTimerLoop();
            return;
        }

        if (!CountdownTiming.TryParseDuration(TimerMinutes.Text, TimerSeconds.Text, out var duration))
        {
            IslandStatus.Text = "Dauer: 1 Sek. bis 24 Std.; Sekunden: 0–59.";
            return;
        }

        if (_peeks.DismissTimer())
        {
            RefreshPeek();
        }
        _countdown.Start(duration, Stopwatch.GetTimestamp());
        TimerButton.Content = "Timer stoppen";
        TimerPauseButton.Content = "Pausieren";
        TimerPauseButton.IsEnabled = true;
        IslandStatus.Text = $"Timer: {CountdownTiming.FormatRemaining(duration)}";
        UpdateTimerLoop();
    }

    private void TimerPause_Click(object sender, RoutedEventArgs args)
    {
        var timestamp = Stopwatch.GetTimestamp();
        if (_countdown.State == CountdownState.Running)
        {
            if (!_countdown.TryPause(timestamp))
            {
                RefreshTimerAndStats();
                UpdateTimerLoop();
                return;
            }

            TimerPauseButton.Content = "Fortsetzen";
            IslandStatus.Text = $"Timer pausiert: {CountdownTiming.FormatRemaining(_countdown.Remaining(timestamp))}";
        }
        else if (_countdown.TryResume(timestamp))
        {
            TimerPauseButton.Content = "Pausieren";
            IslandStatus.Text = $"Timer: {CountdownTiming.FormatRemaining(_countdown.Remaining(timestamp))}";
        }

        UpdateTimerLoop();
    }

    private void Timer_Tick(object? sender, object args)
    {
        RefreshTimerAndStats();
        UpdateTimerLoop();
    }

    private void RefreshTimerAndStats()
    {
        if (_countdown.State == CountdownState.Running)
        {
            var remaining = _countdown.Remaining(Stopwatch.GetTimestamp());
            if (remaining <= TimeSpan.Zero)
            {
                _countdown.Stop();
                TimerButton.Content = "Timer starten";
                TimerPauseButton.Content = "Pausieren";
                TimerPauseButton.IsEnabled = false;
                IslandStatus.Text = "Timer beendet.";
                ShowTimerPeek();
                if (!MessageBeep(0x00000040))
                {
                    FileLog.Write("ERROR", "Could not play the timer completion sound.");
                }
                UpdateTimerLoop();
            }
            else if (TimerControls.Visibility == Visibility.Visible)
            {
                IslandStatus.Text = $"Timer: {CountdownTiming.FormatRemaining(remaining)}";
            }
        }

        if (_expanded && StatsControls.Visibility == Visibility.Visible)
        {
            var snapshot = _metrics.ReadSnapshot(includeCpu: true, includeMemory: true);
            if (snapshot.Cpu.Error is { } cpuError)
            {
                FileLog.Write("ERROR", "Island CPU query failed.", cpuError);
                CpuText.Text = "CPU: nicht verfügbar";
            }
            else
            {
                CpuText.Text = snapshot.Cpu.Percent is { } percent ? $"CPU: {percent:F0}%" : "CPU: wird ermittelt";
            }

            if (snapshot.Memory.Error is { } memoryError)
            {
                FileLog.Write("ERROR", "Island memory query failed.", memoryError);
                MemoryText.Text = "RAM: nicht verfügbar";
            }
            else
            {
                var percent = snapshot.Memory.Percent ?? throw new InvalidOperationException("Memory reading has no value or error.");
                MemoryText.Text = $"RAM: {percent:F0}%";
            }
        }
    }

    private void MediaTab_Click(object sender, RoutedEventArgs args)
    {
        MediaControls.Visibility = Visibility.Visible;
        TimerControls.Visibility = Visibility.Collapsed;
        StatsControls.Visibility = Visibility.Collapsed;
        ShelfControls.Visibility = Visibility.Collapsed;
        HideCalendar();
        IslandStatus.Text = "Mediensteuerung";
        UpdateTimerLoop();
    }

    private void TimerTab_Click(object sender, RoutedEventArgs args)
    {
        MediaControls.Visibility = Visibility.Collapsed;
        TimerControls.Visibility = Visibility.Visible;
        StatsControls.Visibility = Visibility.Collapsed;
        ShelfControls.Visibility = Visibility.Collapsed;
        HideCalendar();
        IslandStatus.Text = _countdown.State switch
        {
            CountdownState.Running => $"Timer: {CountdownTiming.FormatRemaining(_countdown.Remaining(Stopwatch.GetTimestamp()))}",
            CountdownState.Paused => $"Timer pausiert: {CountdownTiming.FormatRemaining(_countdown.Remaining(Stopwatch.GetTimestamp()))}",
            _ => "Timer bereit"
        };
        UpdateTimerLoop();
    }

    private void StatsTab_Click(object sender, RoutedEventArgs args)
    {
        MediaControls.Visibility = Visibility.Collapsed;
        TimerControls.Visibility = Visibility.Collapsed;
        StatsControls.Visibility = Visibility.Visible;
        ShelfControls.Visibility = Visibility.Collapsed;
        HideCalendar();
        IslandStatus.Text = "Systemstatus";
        RefreshBrightness();
        UpdateTimerLoop();
    }

    private void ShelfTab_Click(object sender, RoutedEventArgs args)
    {
        MediaControls.Visibility = Visibility.Collapsed;
        TimerControls.Visibility = Visibility.Collapsed;
        StatsControls.Visibility = Visibility.Collapsed;
        ShelfControls.Visibility = Visibility.Visible;
        HideCalendar();
        IslandStatus.Text = "Temporäre Dateiablage";
        UpdateTimerLoop();
    }

    private void CalendarTab_Click(object sender, RoutedEventArgs args)
    {
        MediaControls.Visibility = Visibility.Collapsed;
        TimerControls.Visibility = Visibility.Collapsed;
        StatsControls.Visibility = Visibility.Collapsed;
        ShelfControls.Visibility = Visibility.Collapsed;
        if (MonthCalendarHost.Content is not CalendarView calendar)
        {
            calendar = new CalendarView
            {
                Height = 280,
                SelectionMode = CalendarViewSelectionMode.Single
            };
            AutomationProperties.SetName(calendar, "Monatskalender");
            calendar.SelectedDatesChanged += Calendar_SelectedDatesChanged;
            calendar.SelectedDates.Add(DateTimeOffset.Now);
            MonthCalendarHost.Content = calendar;
        }
        CalendarControls.Visibility = Visibility.Visible;
        UpdateSelectedCalendarDate(calendar);
        IslandStatus.Text = "Lokaler Kalender";
        RefreshPlacement();
        UpdateTimerLoop();
    }

    private void Calendar_SelectedDatesChanged(CalendarView sender, CalendarViewSelectedDatesChangedEventArgs args)
    {
        InvalidateCalendarResults();
        UpdateSelectedCalendarDate(sender);
    }

    private void UpdateSelectedCalendarDate(CalendarView calendar)
    {
        var date = calendar.SelectedDates.Count == 0 ? (DateTimeOffset?)null : calendar.SelectedDates[0];
        CalendarDateText.Text = CalendarService.FormatSelectedDate(date);
    }

    private void HideCalendar()
    {
        if (CalendarControls.Visibility == Visibility.Visible)
        {
            InvalidateCalendarResults();
            CalendarControls.Visibility = Visibility.Collapsed;
            RefreshPlacement();
        }
    }

    public void InvalidateCalendarResults()
    {
        CancelCalendarLoad();
        if (!_closed)
        {
            CalendarEvents.ItemsSource = null;
            CalendarLoadStatus.Text = "Termine noch nicht geladen.";
            CalendarLoadButton.Content = "Termine laden";
        }
    }

    private void CancelCalendarLoad()
    {
        var cancellation = _calendarLoadCancellation;
        _calendarLoadCancellation = null;
        cancellation?.Cancel();
    }

    private async void CalendarLoad_Click(object sender, RoutedEventArgs args)
    {
        if (_calendarLoadCancellation is not null)
        {
            InvalidateCalendarResults();
            CalendarLoadStatus.Text = "Laden abgebrochen.";
            return;
        }
        if (MonthCalendarHost.Content is not CalendarView calendar || calendar.SelectedDates.Count == 0)
        {
            CalendarEvents.ItemsSource = null;
            CalendarLoadStatus.Text = "Bitte zuerst einen Tag auswählen.";
            return;
        }
        var accounts = _settings.CalDavAccounts.Select(account => new CalDavAccount
        {
            Id = account.Id,
            Name = account.Name,
            CollectionUrl = account.CollectionUrl
        }).ToArray();
        if (accounts.Length == 0)
        {
            CalendarEvents.ItemsSource = null;
            CalendarLoadStatus.Text = "Kein CalDAV-Konto eingerichtet. Konten können im Dock-Menü hinzugefügt werden.";
            return;
        }

        var day = DateOnly.FromDateTime(calendar.SelectedDates[0].Date);
        var timeZone = TimeZoneInfo.Local;
        var cancellation = new CancellationTokenSource();
        _calendarLoadCancellation = cancellation;
        CalendarEvents.ItemsSource = null;
        CalendarLoadStatus.Text = "Termine werden geladen...";
        CalendarLoadButton.Content = "Abbrechen";
        try
        {
            var items = await _calendarLoader.LoadAsync(accounts, day, timeZone, cancellation.Token);
            if (!_closed && ReferenceEquals(_calendarLoadCancellation, cancellation))
            {
                CalendarEvents.ItemsSource = items;
                CalendarLoadStatus.Text = items.Count switch
                {
                    0 => "Keine Termine an diesem Tag.",
                    1 => "1 Termin geladen.",
                    _ => $"{items.Count} Termine geladen."
                };
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            var cause = exception is CalDavDayAccountException accountError ? accountError.InnerException! : exception;
            FileLog.Write("ERROR", $"CalDAV day query failed: {cause.GetType().Name}.");
            if (!_closed && ReferenceEquals(_calendarLoadCancellation, cancellation))
            {
                CalendarLoadStatus.Text = FormatCalendarLoadError(exception);
            }
        }
        finally
        {
            if (ReferenceEquals(_calendarLoadCancellation, cancellation))
            {
                _calendarLoadCancellation = null;
                if (!_closed)
                {
                    CalendarLoadButton.Content = "Termine laden";
                }
            }
            cancellation.Dispose();
        }
    }

    internal static string FormatCalendarLoadError(Exception exception)
    {
        var accountError = exception as CalDavDayAccountException;
        var cause = accountError?.InnerException ?? exception;
        var message = cause switch
        {
            NotSupportedException => "Der Kalender enthält noch nicht unterstützte Serien, Zeitzonen oder Kalenderdaten.",
            HttpRequestException { StatusCode: HttpStatusCode.Unauthorized } => "Der Server hat die Anmeldung abgelehnt.",
            HttpRequestException { StatusCode: HttpStatusCode.Forbidden } => "Der Server verweigert den Kalenderzugriff.",
            HttpRequestException { StatusCode: { } status } => $"Der Server hat die Kalenderabfrage mit HTTP {(int)status} abgelehnt.",
            HttpRequestException => "Die Verbindung zum Kalender konnte nicht hergestellt werden.",
            OperationCanceledException => "Die Kalenderabfrage hat das Zeitlimit überschritten.",
            CalDavCredentialMissingException => "Kalender-Zugangsdaten fehlen. Bitte das Konto erneut einrichten.",
            Win32Exception => "Die Windows-Zugangsdaten konnten nicht gelesen werden.",
            InvalidDataException or XmlException => "Kalenderdaten sind ungültig oder überschreiten die unterstützten Grenzen.",
            IOException => "Die Kalenderantwort konnte nicht gelesen werden.",
            _ => $"Termine konnten nicht geladen werden ({cause.GetType().Name})."
        };
        return accountError is null ? message : $"Konto {accountError.AccountNumber} („{accountError.AccountName}“): {message}";
    }

    private async void OpenCalendar_Click(object sender, RoutedEventArgs args)
    {
        try
        {
            if (!await CalendarService.OpenCalendarAsync())
            {
                throw new InvalidOperationException("Windows hat das Öffnen des Kalenders abgelehnt.");
            }
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not open the Windows Calendar app.", exception);
            IslandStatus.Text = "Der Windows-Kalender ist nicht verfügbar.";
        }
    }

    private void Shelf_DragOver(object sender, DragEventArgs args)
    {
        args.AcceptedOperation = args.DataView.Contains(StandardDataFormats.StorageItems)
            ? DataPackageOperation.Copy
            : DataPackageOperation.None;
        args.Handled = true;
    }

    private async void Shelf_Drop(object sender, DragEventArgs args)
    {
        if (!args.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        var deferral = args.GetDeferral();
        try
        {
            var items = await args.DataView.GetStorageItemsAsync();
            if (!_closed)
            {
                AddShelfItems(items);
            }
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not add dropped items to the Shelf.", exception);
            if (!_closed)
            {
                IslandStatus.Text = "Dateien konnten nicht abgelegt werden.";
            }
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async void ShelfAdd_Click(object sender, RoutedEventArgs args)
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var items = await picker.PickMultipleFilesAsync();
            if (!_closed)
            {
                AddShelfItems(items);
            }
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not select files for the Shelf.", exception);
            if (!_closed)
            {
                IslandStatus.Text = "Dateien konnten nicht ausgewählt werden.";
            }
        }
    }

    private async void ShelfAddFolder_Click(object sender, RoutedEventArgs args)
    {
        try
        {
            var picker = new FolderPicker();
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var folder = await picker.PickSingleFolderAsync();
            if (!_closed && folder is not null)
            {
                AddShelfItems([folder]);
            }
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not select a folder for the Shelf.", exception);
            if (!_closed)
            {
                IslandStatus.Text = "Der Ordner konnte nicht ausgewählt werden.";
            }
        }
    }

    private void AddShelfItems(IEnumerable<IStorageItem> items)
    {
        var added = AddUniqueShelfItems(_shelfItems, items);
        IslandStatus.Text = added == 0 ? "Keine neuen Elemente hinzugefügt." : $"{added} Element(e) hinzugefügt.";
    }

    internal static int AddUniqueShelfItems(ICollection<IStorageItem> shelfItems, IEnumerable<IStorageItem> items)
    {
        var added = 0;
        foreach (var item in items)
        {
            if (!string.IsNullOrEmpty(item.Path) && shelfItems.Any(existing =>
                    string.Equals(existing.Path, item.Path, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            shelfItems.Add(item);
            added++;
        }

        return added;
    }

    private async void ShelfOpen_Click(object sender, RoutedEventArgs args)
    {
        if (ShelfList.SelectedItem is not IStorageItem item)
        {
            IslandStatus.Text = "Bitte ein Element auswählen.";
            return;
        }

        try
        {
            var opened = item switch
            {
                StorageFile file => await Windows.System.Launcher.LaunchFileAsync(file),
                StorageFolder folder => await Windows.System.Launcher.LaunchFolderAsync(folder),
                _ => false
            };
            if (!opened)
            {
                IslandStatus.Text = "Das Element konnte nicht geöffnet werden.";
            }
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not open a Shelf item.", exception);
            IslandStatus.Text = "Das Element konnte nicht geöffnet werden.";
        }
    }

    private void ShelfRemove_Click(object sender, RoutedEventArgs args)
    {
        if (ShelfList.SelectedItem is IStorageItem item)
        {
            _shelfItems.Remove(item);
            IslandStatus.Text = "Aus der Ablage entfernt; die Datei bleibt erhalten.";
        }
        else
        {
            IslandStatus.Text = "Bitte ein Element auswählen.";
        }
    }

    private void Shelf_DragItemsStarting(object sender, DragItemsStartingEventArgs args)
    {
        var items = args.Items.OfType<IStorageItem>().ToArray();
        if (items.Length == 0)
        {
            args.Cancel = true;
            IslandStatus.Text = "Das Element konnte nicht gezogen werden.";
            return;
        }

        try
        {
            args.Data.SetStorageItems(items);
            args.Data.RequestedOperation = DataPackageOperation.Copy;
        }
        catch (Exception exception)
        {
            args.Cancel = true;
            FileLog.Write("ERROR", "Could not drag Shelf items.", exception);
            IslandStatus.Text = "Das Element konnte nicht gezogen werden.";
        }
    }

    private void UpdateTimerLoop()
    {
        var visible = _expanded && !_fullscreenSuppressed;
        var interval = _countdown.NextInterval(
            Stopwatch.GetTimestamp(),
            visible && TimerControls.Visibility == Visibility.Visible,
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
