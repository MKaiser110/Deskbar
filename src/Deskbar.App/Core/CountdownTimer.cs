namespace Deskbar.Core;

internal enum CountdownState
{
    Idle,
    Running,
    Paused
}

internal sealed class CountdownTimer
{
    private TimeSpan _duration;
    private long _startedAt;

    public CountdownState State { get; private set; }

    public void Start(TimeSpan duration, long timestamp)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        _duration = duration;
        _startedAt = timestamp;
        State = CountdownState.Running;
    }

    public TimeSpan Remaining(long timestamp) => State switch
    {
        CountdownState.Running => CountdownTiming.Remaining(_duration, _startedAt, timestamp),
        CountdownState.Paused => _duration,
        _ => throw new InvalidOperationException("The countdown is not active.")
    };

    public bool TryPause(long timestamp)
    {
        if (State != CountdownState.Running)
        {
            return false;
        }

        var remaining = Remaining(timestamp);
        if (remaining <= TimeSpan.Zero)
        {
            return false;
        }

        _duration = remaining;
        State = CountdownState.Paused;
        return true;
    }

    public bool TryResume(long timestamp)
    {
        if (State != CountdownState.Paused)
        {
            return false;
        }

        _startedAt = timestamp;
        State = CountdownState.Running;
        return true;
    }

    public TimeSpan? NextInterval(long timestamp, bool showCountdown, bool showStats) =>
        CountdownTiming.NextInterval(
            State == CountdownState.Running ? Remaining(timestamp) : null,
            showCountdown,
            showStats);

    public void Stop() => State = CountdownState.Idle;
}
