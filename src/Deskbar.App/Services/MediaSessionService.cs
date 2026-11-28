using Windows.Media.Control;
using Deskbar.Diagnostics;

namespace Deskbar.Services;

public sealed class MediaSessionService : IDisposable
{
    private readonly Func<Task<GlobalSystemMediaTransportControlsSessionManager?>> _requestManager;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _activeSession;
    private volatile bool _disposed;
    private long _refreshVersion;

    public MediaSessionService() : this(RequestManagerAsync)
    {
    }

    internal MediaSessionService(Func<Task<GlobalSystemMediaTransportControlsSessionManager?>> requestManager)
    {
        _requestManager = requestManager;
    }

    private static async Task<GlobalSystemMediaTransportControlsSessionManager?> RequestManagerAsync() =>
        await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();

    public event EventHandler<MediaSnapshot>? SnapshotChanged;

    public async Task StartAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_manager is not null)
        {
            return;
        }

        var manager = await _requestManager();
        if (_disposed)
        {
            return;
        }

        _manager = manager ?? throw new InvalidOperationException("Windows returned no media session manager.");
        _manager.CurrentSessionChanged += OnCurrentSessionChanged;
        await RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var refreshVersion = Interlocked.Increment(ref _refreshVersion);
        var session = _manager?.GetCurrentSession();
        if (session is null)
        {
            SetActiveSession(null);
            SnapshotChanged?.Invoke(this, MediaSnapshot.Empty);
            return;
        }

        SetActiveSession(session);
        var properties = await session.TryGetMediaPropertiesAsync();
        if (_disposed || refreshVersion != Interlocked.Read(ref _refreshVersion))
        {
            return;
        }

        var playback = session.GetPlaybackInfo();
        var controls = playback.Controls;
        SnapshotChanged?.Invoke(this, new MediaSnapshot(
            properties.Title ?? string.Empty,
            properties.Artist ?? string.Empty,
            playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
            controls.IsPlayPauseToggleEnabled,
            controls.IsPlayEnabled,
            controls.IsPauseEnabled,
            controls.IsPreviousEnabled,
            controls.IsNextEnabled));
    }

    public async Task TogglePlaybackAsync()
    {
        var session = GetCurrentSession();
        var info = session.GetPlaybackInfo();
        var succeeded = info.Controls.IsPlayPauseToggleEnabled
            ? await session.TryTogglePlayPauseAsync()
            : info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                ? await session.TryPauseAsync()
                : await session.TryPlayAsync();
        if (!succeeded)
        {
            throw new InvalidOperationException("The media player rejected the play/pause command.");
        }

        await RefreshAsync();
    }

    public async Task SkipPreviousAsync()
    {
        if (!await GetCurrentSession().TrySkipPreviousAsync())
        {
            throw new InvalidOperationException("The media player rejected the previous-track command.");
        }

        await RefreshAsync();
    }

    public async Task SkipNextAsync()
    {
        if (!await GetCurrentSession().TrySkipNextAsync())
        {
            throw new InvalidOperationException("The media player rejected the next-track command.");
        }

        await RefreshAsync();
    }

    private GlobalSystemMediaTransportControlsSession GetCurrentSession()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _manager?.GetCurrentSession()
            ?? throw new InvalidOperationException("There is no active media session.");
    }

    private async void OnCurrentSessionChanged(
        GlobalSystemMediaTransportControlsSessionManager sender,
        object args)
    {
        await RefreshAndLogErrorsAsync();
    }

    private void SetActiveSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (ReferenceEquals(_activeSession, session))
        {
            return;
        }

        if (_activeSession is not null)
        {
            _activeSession.MediaPropertiesChanged -= OnMediaPropertiesChanged;
            _activeSession.PlaybackInfoChanged -= OnPlaybackInfoChanged;
        }

        _activeSession = session;
        if (_activeSession is not null)
        {
            _activeSession.MediaPropertiesChanged += OnMediaPropertiesChanged;
            _activeSession.PlaybackInfoChanged += OnPlaybackInfoChanged;
        }
    }

    private async void OnMediaPropertiesChanged(
        GlobalSystemMediaTransportControlsSession sender,
        MediaPropertiesChangedEventArgs args)
    {
        await RefreshAndLogErrorsAsync();
    }

    private async void OnPlaybackInfoChanged(
        GlobalSystemMediaTransportControlsSession sender,
        PlaybackInfoChangedEventArgs args)
    {
        await RefreshAndLogErrorsAsync();
    }

    private async Task RefreshAndLogErrorsAsync()
    {
        try
        {
            await RefreshAsync();
        }
        catch (ObjectDisposedException) when (_disposed)
        {
            // A queued Windows event can arrive during shutdown.
        }
        catch (Exception exception)
        {
            FileLog.Write("ERROR", "Could not refresh the current media session.", exception);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Interlocked.Increment(ref _refreshVersion);
        if (_manager is not null)
        {
            _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
        }

        SetActiveSession(null);
    }
}

public sealed record MediaSnapshot(
    string Title,
    string Artist,
    bool IsPlaying,
    bool CanToggle,
    bool CanPlay,
    bool CanPause,
    bool CanSkipPrevious,
    bool CanSkipNext)
{
    public bool CanTogglePlayback => CanToggle || (IsPlaying ? CanPause : CanPlay);
    public static MediaSnapshot Empty { get; } = new("Nothing playing", string.Empty, false, false, false, false, false, false);
}
