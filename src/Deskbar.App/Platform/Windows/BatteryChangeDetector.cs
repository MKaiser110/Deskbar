namespace Deskbar.Platform.Windows;

public sealed class BatteryChangeDetector
{
    private BatteryStatus? _previous;

    public string? Observe(BatteryStatus? status)
    {
        if (status is not { } current || current.Flags == 255 || (current.Flags & 128) != 0)
        {
            _previous = null;
            return null;
        }

        var previous = _previous;
        _previous = current;
        if (previous is not { } old)
        {
            return null;
        }

        var chargingChanged = (old.Flags & 8) != (current.Flags & 8);
        var newLowOrCriticalFlag = (current.Flags & 6 & ~old.Flags) != 0;
        var crossedThreshold = old.Percent <= 100 && current.Percent <= 100 &&
            ((old.Percent > 20 && current.Percent <= 20) ||
             (old.Percent > 10 && current.Percent <= 10) ||
             (old.Percent > 5 && current.Percent <= 5));
        return chargingChanged || newLowOrCriticalFlag || crossedThreshold ? current.Describe() : null;
    }
}
