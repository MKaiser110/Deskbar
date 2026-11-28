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

    private readonly string _settingsPath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public SettingsStore(string? directory = null)
    {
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
                await SaveCoreAsync(defaults, cancellationToken);
                return defaults;
            }

            await using var stream = new FileStream(
                _settingsPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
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

            if (settings.SchemaVersion != 1)
            {
                throw new InvalidDataException($"Unsupported settings schema version: {settings.SchemaVersion}.");
            }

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
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await SaveCoreAsync(settings, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task SaveCoreAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        var temporaryPath = _settingsPath + ".tmp";
        try
        {
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, settings, JsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, _settingsPath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
            catch (Exception cleanupException)
            {
                throw new AggregateException("Settings save failed and the temporary file could not be removed.", cleanupException);
            }

            throw;
        }
    }

    private static void Validate(AppSettings settings)
    {
        if (settings.Dock is null || settings.PinnedApps is null || settings.EnabledWidgets is null)
        {
            throw new InvalidDataException("Settings are missing a required object or collection.");
        }

        if (settings.SchemaVersion != 1)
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
    }
}
