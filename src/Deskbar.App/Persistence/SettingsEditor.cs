using Deskbar.Core;

namespace Deskbar.Persistence;

internal sealed class SettingsEditor(AppSettings settings, Func<AppSettings, CancellationToken, Task> save)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task UpdateAsync<T>(
        Action<AppSettings, T> set,
        T value,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidate = new AppSettings
            {
                SchemaVersion = settings.SchemaVersion,
                Dock = settings.Dock,
                PinnedApps = settings.PinnedApps,
                EnabledWidgets = settings.EnabledWidgets
            };
            // The setter replaces a top-level value; unchanged values are shared until the save completes.
            set(candidate, value);
            await save(candidate, cancellationToken);
            set(settings, value);
        }
        finally
        {
            _gate.Release();
        }
    }
}
