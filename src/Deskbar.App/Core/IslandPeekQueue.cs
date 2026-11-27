namespace Deskbar.Core;

public sealed record IslandPeek(string Title, string Detail, bool IsTimer);

public sealed class IslandPeekQueue
{
    private IslandPeek? _pendingBattery;

    public IslandPeek? Current { get; private set; }

    public void ShowTimer()
    {
        if (Current is { IsTimer: false })
        {
            _pendingBattery = Current;
        }

        Current = new IslandPeek("Timer beendet", "Countdown", true);
    }

    public bool ShowBattery(string detail)
    {
        var peek = new IslandPeek("Akku", detail, false);
        if (Current is { IsTimer: true })
        {
            _pendingBattery = peek;
            return false;
        }

        Current = peek;
        return true;
    }

    public bool UpdateBattery(string? detail)
    {
        if (_pendingBattery is not null)
        {
            _pendingBattery = detail is null ? null : _pendingBattery with { Detail = detail };
        }

        if (Current is not { IsTimer: false } battery)
        {
            return false;
        }

        Current = detail is null ? null : battery with { Detail = detail };
        return true;
    }

    public void Advance()
    {
        Current = _pendingBattery;
        _pendingBattery = null;
    }

    public bool DismissTimer()
    {
        if (Current is not { IsTimer: true })
        {
            return false;
        }

        Advance();
        return true;
    }
}
