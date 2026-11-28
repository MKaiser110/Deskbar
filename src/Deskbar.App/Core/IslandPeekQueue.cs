namespace Deskbar.Core;

public enum IslandPeekKind { Timer, Battery, Volume, Brightness, Notification }

public sealed record IslandPeek(string Title, string Detail, IslandPeekKind Kind);

public sealed class IslandPeekQueue
{
    private IslandPeek? _pendingBattery;
    private IslandPeek? _pendingVolume;
    private IslandPeek? _pendingNotification;
    private IslandPeek? _pendingBrightness;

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
        else if (Current is { Kind: IslandPeekKind.Notification })
        {
            _pendingNotification = Current;
        }
        else if (Current is { Kind: IslandPeekKind.Brightness })
        {
            _pendingBrightness = Current;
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
        else if (Current is { Kind: IslandPeekKind.Notification })
        {
            _pendingNotification = Current;
        }
        else if (Current is { Kind: IslandPeekKind.Brightness })
        {
            _pendingBrightness = Current;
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

        if (Current is { Kind: IslandPeekKind.Brightness })
        {
            _pendingBrightness = Current;
        }
        else if (Current is { Kind: IslandPeekKind.Notification })
        {
            _pendingNotification = Current;
        }

        Current = peek;
        return true;
    }

    public bool ShowNotification(string title, string detail)
    {
        var peek = new IslandPeek(title, detail, IslandPeekKind.Notification);
        if (Current is not null and not { Kind: IslandPeekKind.Notification })
        {
            _pendingNotification = peek;
            return false;
        }

        Current = peek;
        return true;
    }

    public bool ShowBrightness(string detail)
    {
        var peek = new IslandPeek("Helligkeit", detail, IslandPeekKind.Brightness);
        if (Current is { Kind: IslandPeekKind.Timer or IslandPeekKind.Battery or IslandPeekKind.Volume })
        {
            _pendingBrightness = peek;
            return false;
        }

        if (Current is { Kind: IslandPeekKind.Notification })
        {
            _pendingNotification = Current;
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
            if (_pendingVolume is not null)
            {
                Current = _pendingVolume;
                _pendingVolume = null;
            }
            else
            {
                if (_pendingBrightness is not null)
                {
                    Current = _pendingBrightness;
                    _pendingBrightness = null;
                }
                else
                {
                    Current = _pendingNotification;
                    _pendingNotification = null;
                }
            }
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

    public bool DismissNotification()
    {
        _pendingNotification = null;
        if (Current is not { Kind: IslandPeekKind.Notification })
        {
            return false;
        }

        Advance();
        return true;
    }

    public bool DismissBrightness()
    {
        _pendingBrightness = null;
        if (Current is not { Kind: IslandPeekKind.Brightness })
        {
            return false;
        }

        Advance();
        return true;
    }
}
