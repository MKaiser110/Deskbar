namespace Deskbar.Core;

public enum IslandPeekKind { Timer, Battery, Volume }

public sealed record IslandPeek(string Title, string Detail, IslandPeekKind Kind);

public sealed class IslandPeekQueue
{
    private IslandPeek? _pendingBattery;
    private IslandPeek? _pendingVolume;

    public IslandPeek? Current { get; private set; }

    public void ShowTimer()
    {
        if (Current is { Kind: IslandPeekKind.Battery })
        {
            _pendingBattery = Current;
        }
        else if (Current is { Kind: IslandPeekKind.Volume })
        {
            _pendingVolume = Current;
        }

        Current = new IslandPeek("Timer beendet", "Countdown", IslandPeekKind.Timer);
    }

    public bool ShowBattery(string detail)
    {
        var peek = new IslandPeek("Akku", detail, IslandPeekKind.Battery);
        if (Current is { Kind: IslandPeekKind.Timer })
        {
            _pendingBattery = peek;
            return false;
        }

        if (Current is { Kind: IslandPeekKind.Volume })
        {
            _pendingVolume = Current;
        }

        Current = peek;
        return true;
    }

    public bool ShowVolume(string detail)
    {
        var peek = new IslandPeek("Lautstärke", detail, IslandPeekKind.Volume);
        if (Current is { Kind: IslandPeekKind.Timer or IslandPeekKind.Battery })
        {
            _pendingVolume = peek;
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

        if (Current is not { Kind: IslandPeekKind.Battery } battery)
        {
            return false;
        }

        if (detail is null)
        {
            Advance();
        }
        else
        {
            Current = battery with { Detail = detail };
        }
        return true;
    }

    public void Advance()
    {
        if (_pendingBattery is not null)
        {
            Current = _pendingBattery;
            _pendingBattery = null;
        }
        else
        {
            Current = _pendingVolume;
            _pendingVolume = null;
        }
    }

    public bool DismissTimer()
    {
        if (Current is not { Kind: IslandPeekKind.Timer })
        {
            return false;
        }

        Advance();
        return true;
    }

    public bool DismissVolume()
    {
        _pendingVolume = null;
        if (Current is not { Kind: IslandPeekKind.Volume })
        {
            return false;
        }

        Advance();
        return true;
    }
}
