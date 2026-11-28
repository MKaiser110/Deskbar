using Deskbar.Core;

namespace Deskbar.Persistence;

internal sealed class SettingsEditor(AppSettings settings, Func<AppSettings, CancellationToken, Task> save)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public Task UpdateAsync<T>(
        Action<AppSettings, T> set,
        T value,
        CancellationToken cancellationToken) where T : class =>
        UpdateCoreAsync(set, value, cancellationToken, null, null);

    public Task<bool> TryUpdateAsync<T>(
        Func<AppSettings, T> get,
        T expected,
        Action<AppSettings, T> set,
        T value,
        CancellationToken cancellationToken) where T : class =>
        UpdateCoreAsync(set, value, cancellationToken, get, expected);

    private async Task<bool> UpdateCoreAsync<T>(
        Action<AppSettings, T> set,
        T value,
        CancellationToken cancellationToken,
        Func<AppSettings, T>? get,
        T? expected) where T : class
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (get is not null && !ReferenceEquals(get(settings), expected))
            {
                return false;
            }

            var candidate = new AppSettings
            {
                SchemaVersion = settings.SchemaVersion,
                Dock = settings.Dock,
                PinnedApps = settings.PinnedApps,
                EnabledWidgets = settings.EnabledWidgets,
                CalDavAccounts = settings.CalDavAccounts
            };
            // The setter replaces a top-level value; unchanged values are shared until the save completes.
            set(candidate, value);
            await save(candidate, cancellationToken);
            set(settings, value);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }
}
