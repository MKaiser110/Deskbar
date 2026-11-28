using System.Text.Json;
using Deskbar.Core;

namespace Deskbar.Persistence;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private readonly SemaphoreSlim _gate;
    private readonly string _settingsPath;

    public SettingsStore(string? directory = null) : this(directory, Gate)
    {
    }

    internal SettingsStore(string? directory, SemaphoreSlim gate)
    {
        _gate = gate;
        var root = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Deskbar");
        Directory.CreateDirectory(root);
        _settingsPath = Path.Combine(root, "settings.json");
    }

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(_settingsPath))
            {
                var defaults = AppSettings.CreateDefault();
                if (await SaveCoreAsync(defaults, cancellationToken, overwrite: false))
                {
                    return defaults;
                }
            }

            await using var stream = new FileStream(
                _settingsPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                4096,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            AppSettings? settings;
            try
            {
                settings = await JsonSerializer.DeserializeAsync<AppSettings>(stream, JsonOptions, cancellationToken);
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException("Settings file contains invalid JSON.", exception);
            }

            if (settings is null)
            {
                throw new InvalidDataException("Settings file contains an empty JSON document.");
            }

            if (settings.SchemaVersion is not (1 or AppSettings.CurrentSchemaVersion))
            {
                throw new InvalidDataException($"Unsupported settings schema version: {settings.SchemaVersion}.");
            }

            settings.SchemaVersion = AppSettings.CurrentSchemaVersion;
            Validate(settings);
            return settings;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Validate(settings);
        var snapshot = new AppSettings
        {
            SchemaVersion = settings.SchemaVersion,
            Dock = new DockSettings
            {
                Edge = settings.Dock.Edge,
                Size = settings.Dock.Size,
                Theme = settings.Dock.Theme,
                MonitorDeviceName = settings.Dock.MonitorDeviceName,
                TrayEnabled = settings.Dock.TrayEnabled,
                HotkeyEnabled = settings.Dock.HotkeyEnabled
            },
            PinnedApps = settings.PinnedApps.Select(app => new PinnedApp { Name = app.Name, Path = app.Path }).ToList(),
            EnabledWidgets = [.. settings.EnabledWidgets],
            CalDavAccounts = settings.CalDavAccounts.Select(account => new CalDavAccount
            {
                Id = account.Id,
                Name = account.Name,
                CollectionUrl = account.CollectionUrl
            }).ToList()
        };
        Validate(snapshot);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await SaveCoreAsync(snapshot, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<bool> SaveCoreAsync(AppSettings settings, CancellationToken cancellationToken, bool overwrite = true)
    {
        var temporaryPath = $"{_settingsPath}.{Guid.NewGuid():N}.tmp";
        var temporaryCreated = false;
        var moved = false;
        Exception? saveError = null;
        try
        {
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                temporaryCreated = true;
                await JsonSerializer.SerializeAsync(stream, settings, JsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }

            try
            {
                File.Move(temporaryPath, _settingsPath, overwrite);
            }
            catch (IOException) when (!overwrite && File.Exists(_settingsPath))
            {
                return false;
            }
            moved = true;
            return true;
        }
        catch (Exception exception)
        {
            saveError = exception;
            throw;
        }
        finally
        {
            if (temporaryCreated && !moved)
            {
                DeleteTemporaryFile(temporaryPath, saveError);
            }
        }
    }

    internal static void DeleteTemporaryFile(string path, Exception? saveError)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception cleanupException)
        {
            if (saveError is not null)
            {
                throw new AggregateException("Settings save failed and the temporary file could not be removed.", saveError, cleanupException);
            }
            throw new IOException("The temporary settings file could not be removed.", cleanupException);
        }
    }

    private static void Validate(AppSettings settings)
    {
        if (settings.Dock is null || settings.PinnedApps is null || settings.EnabledWidgets is null || settings.CalDavAccounts is null)
        {
            throw new InvalidDataException("Settings are missing a required object or collection.");
        }

        if (settings.SchemaVersion != AppSettings.CurrentSchemaVersion)
        {
            throw new InvalidDataException($"Unsupported settings schema version: {settings.SchemaVersion}.");
        }

        if (settings.Dock.Edge is not ("top" or "bottom"))
        {
            throw new InvalidDataException("Dock edge must be 'top' or 'bottom'.");
        }

        if (settings.Dock.Size is not ("small" or "medium" or "large"))
        {
            throw new InvalidDataException("Dock size must be 'small', 'medium' or 'large'.");
        }

        if (settings.Dock.Theme is not ("system" or "black" or "white" or "liquid-glass" or "ios-glass" or "midnight"))
        {
            throw new InvalidDataException("Dock theme must be a supported theme identifier.");
        }

        if (settings.Dock.MonitorDeviceName?.Length > 128)
        {
            throw new InvalidDataException("Monitor device name is too long.");
        }

        if (settings.PinnedApps.Any(app =>
                app is null ||
                string.IsNullOrWhiteSpace(app.Name) ||
                app.Name.Length > 128 ||
                string.IsNullOrWhiteSpace(app.Path) ||
                app.Path.Length > 2048))
        {
            throw new InvalidDataException("Pinned apps must have a valid name and path.");
        }

        if (settings.EnabledWidgets.Count > 20 ||
            settings.EnabledWidgets.Any(widget => string.IsNullOrWhiteSpace(widget) || widget.Length > 40) ||
            settings.EnabledWidgets.Distinct(StringComparer.Ordinal).Count() != settings.EnabledWidgets.Count)
        {
            throw new InvalidDataException("Enabled widgets must be unique non-empty identifiers.");
        }

        ValidateCalDavAccounts(settings.CalDavAccounts);
    }

    internal static void ValidateCalDavAccounts(IReadOnlyCollection<CalDavAccount> accounts)
    {
        if (accounts.Count > 20 ||
            accounts.Any(account => account is null || account.Id == Guid.Empty ||
                string.IsNullOrWhiteSpace(account.Name) || account.Name.Length > 128 ||
                string.IsNullOrWhiteSpace(account.CollectionUrl) || account.CollectionUrl.Length > 2048 ||
                !IsCalDavCollection(account.CollectionUrl)) ||
            accounts.Select(account => account.Id).Distinct().Count() != accounts.Count)
        {
            throw new InvalidDataException("CalDAV accounts must have unique IDs, valid names and valid HTTPS collection URLs.");
        }
    }

    private static bool IsCalDavCollection(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var collection))
        {
            return false;
        }
        try
        {
            CalDavCollectionUri.Validate(collection);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
