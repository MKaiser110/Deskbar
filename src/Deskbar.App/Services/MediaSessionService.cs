using Windows.Media.Control;
using Deskbar.Diagnostics;

namespace Deskbar.Services;

public sealed class MediaSessionService : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _activeSession;
    private bool _disposed;

    public event EventHandler<MediaSnapshot>? SnapshotChanged;

    public async Task StartAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_manager is not null)
        {
            return;
        }

        _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        _manager.CurrentSessionChanged += OnCurrentSessionChanged;
        await RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        var session = _manager?.GetCurrentSession();
        if (session is null)
        {
            SetActiveSession(null);
            SnapshotChanged?.Invoke(this, MediaSnapshot.Empty);
            return;
        }

        SetActiveSession(session);
        var properties = await session.TryGetMediaPropertiesAsync();
        var playback = session.GetPlaybackInfo();
        SnapshotChanged?.Invoke(this, new MediaSnapshot(
            properties.Title ?? string.Empty,
            properties.Artist ?? string.Empty,
            playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing));
    }

    public async Task TogglePlaybackAsync()
    {
        var session = _manager?.GetCurrentSession();
        if (session is null)
        {
            return;
        }

        var info = session.GetPlaybackInfo();
        if (info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
        {
            await session.TryPauseAsync();
        }
        else
        {
            await session.TryPlayAsync();
        }

        await RefreshAsync();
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
        if (_manager is not null)
        {
            _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
        }

        SetActiveSession(null);
    }
}

public sealed record MediaSnapshot(string Title, string Artist, bool IsPlaying)
{
    public static MediaSnapshot Empty { get; } = new("Nothing playing", string.Empty, false);
}
