using Deskbar.Core;
using Deskbar.Persistence;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class SettingsStoreTests
{
    [Fact]
    public async Task MissingSettingsFileCreatesUsableDefaults()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new SettingsStore(directory);
            var settings = await store.LoadAsync();

            Assert.Equal(1, settings.SchemaVersion);
            Assert.Equal("bottom", settings.Dock.Edge);
            Assert.True(settings.Dock.TrayEnabled);
            Assert.True(settings.Dock.HotkeyEnabled);
            Assert.True(File.Exists(Path.Combine(directory, "settings.json")));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SettingsRoundTripPreservesPinnedApps()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new SettingsStore(directory);
            var settings = AppSettings.CreateDefault();
            settings.Dock.Edge = "top";
            settings.Dock.MonitorDeviceName = @"\\.\DISPLAY2";
            settings.PinnedApps.Add(new PinnedApp { Name = "Editor", Path = @"C:\Apps\editor.exe" });

            await store.SaveAsync(settings);
            var loaded = await store.LoadAsync();

            Assert.Equal("top", loaded.Dock.Edge);
            Assert.Equal(@"\\.\DISPLAY2", loaded.Dock.MonitorDeviceName);
            Assert.Equal("Editor", Assert.Single(loaded.PinnedApps).Name);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task WaitingSavePersistsItsOwnValidatedSnapshot()
    {
        var directory = CreateTemporaryDirectory();
        using var gate = new SemaphoreSlim(0, 1);
        try
        {
            var store = new SettingsStore(directory, gate);
            var settings = AppSettings.CreateDefault();
            settings.Dock.Edge = "top";
            settings.PinnedApps.Add(new PinnedApp { Name = "Editor", Path = @"C:\Apps\editor.exe" });
            settings.EnabledWidgets = ["clock", "cpu"];

            var save = store.SaveAsync(settings);
            settings.Dock.Edge = "invalid";
            settings.PinnedApps[0].Name = "Changed";
            settings.PinnedApps.Add(new PinnedApp { Name = "Other", Path = @"C:\Apps\other.exe" });
            settings.EnabledWidgets.Add("clock");
            gate.Release();
            await save;
            var loaded = await store.LoadAsync();

            Assert.Equal("top", loaded.Dock.Edge);
            Assert.Equal("Editor", Assert.Single(loaded.PinnedApps).Name);
            Assert.Equal(["clock", "cpu"], loaded.EnabledWidgets);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ReorderedPinnedAppsKeepTheirOrderAfterReload()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new SettingsStore(directory);
            var settings = AppSettings.CreateDefault();
            settings.PinnedApps =
            [
                new PinnedApp { Name = "Editor", Path = @"C:\Apps\editor.exe" },
                new PinnedApp { Name = "Browser", Path = @"C:\Apps\browser.exe" }
            ];
            settings.PinnedApps = Assert.IsType<List<PinnedApp>>(
                DockWindow.ReorderPinnedApps(settings.PinnedApps, settings.PinnedApps[1], -1));

            await store.SaveAsync(settings);
            var loaded = await store.LoadAsync();

            Assert.Equal(["Browser", "Editor"], loaded.PinnedApps.Select(app => app.Name));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task CancelledPinnedAppSaveLeavesExistingOrderUnchanged()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new SettingsStore(directory);
            var settings = AppSettings.CreateDefault();
            settings.PinnedApps =
            [
                new PinnedApp { Name = "Editor", Path = @"C:\Apps\editor.exe" },
                new PinnedApp { Name = "Browser", Path = @"C:\Apps\browser.exe" }
            ];
            await store.SaveAsync(settings);
            settings.PinnedApps = Assert.IsType<List<PinnedApp>>(
                DockWindow.ReorderPinnedApps(settings.PinnedApps, settings.PinnedApps[1], -1));
            using var lifetime = new CancellationTokenSource();
            lifetime.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(settings, lifetime.Token));
            var loaded = await store.LoadAsync();

            Assert.Equal(["Editor", "Browser"], loaded.PinnedApps.Select(app => app.Name));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SettingsRoundTripPreservesWidgetOrder()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new SettingsStore(directory);
            var settings = AppSettings.CreateDefault();
            settings.EnabledWidgets = ["media", "clock", "cpu"];

            await store.SaveAsync(settings);
            var loaded = await store.LoadAsync();

            Assert.Equal(settings.EnabledWidgets, loaded.EnabledWidgets);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SettingsRoundTripPreservesTrayAndHotkeyChoices()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new SettingsStore(directory);
            var settings = AppSettings.CreateDefault();
            settings.Dock.TrayEnabled = false;
            settings.Dock.HotkeyEnabled = false;

            await store.SaveAsync(settings);
            var loaded = await store.LoadAsync();

            Assert.False(loaded.Dock.TrayEnabled);
            Assert.False(loaded.Dock.HotkeyEnabled);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task InvalidSettingsAreReportedAndNotSilentlyReplaced()
    {
        var directory = CreateTemporaryDirectory();
        var path = Path.Combine(directory, "settings.json");
        try
        {
            await File.WriteAllTextAsync(path, """{"schemaVersion":1,"dock":{"edge":"sideways"}}""");
            var store = new SettingsStore(directory);

            await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync());
            Assert.Contains("sideways", await File.ReadAllTextAsync(path));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task UnsupportedSchemaIsRejected()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(directory, "settings.json"),
                """{"schemaVersion":99,"dock":{"edge":"bottom","size":"medium","theme":"midnight"},"pinnedApps":[]}""");
            var store = new SettingsStore(directory);

            await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task DuplicateWidgetIdsAreRejected()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var settings = AppSettings.CreateDefault();
            settings.EnabledWidgets = ["clock", "clock"];
            var store = new SettingsStore(directory);

            await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(settings));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task UnsupportedThemeIsRejected()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var settings = AppSettings.CreateDefault();
            settings.Dock.Theme = "neon";
            var store = new SettingsStore(directory);

            await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(settings));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SystemThemeRoundTripsAsAValidPreference()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new SettingsStore(directory);
            var settings = AppSettings.CreateDefault();
            settings.Dock.Theme = "system";

            await store.SaveAsync(settings);
            var loaded = await store.LoadAsync();

            Assert.Equal("system", loaded.Dock.Theme);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task EmptyJsonDocumentIsRejectedWithoutReplacement()
    {
        var directory = CreateTemporaryDirectory();
        var path = Path.Combine(directory, "settings.json");
        try
        {
            await File.WriteAllTextAsync(path, string.Empty);
            var store = new SettingsStore(directory);

            await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync());
            Assert.Equal(string.Empty, await File.ReadAllTextAsync(path));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ConcurrentWritesLeaveAValidCompleteSettingsDocument()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new SettingsStore(directory);
            var writes = Enumerable.Range(1, 20).Select(index =>
            {
                var settings = AppSettings.CreateDefault();
                settings.Dock.Edge = index % 2 == 0 ? "top" : "bottom";
                return store.SaveAsync(settings);
            });

            await Task.WhenAll(writes);
            var loaded = await store.LoadAsync();

            Assert.Contains(loaded.Dock.Edge, new[] { "top", "bottom" });
            Assert.Empty(Directory.GetFiles(directory, "settings.json.*.tmp"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ConcurrentStoresWriteCompleteSettingsWithoutSharingTemporaryFiles()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var stores = Enumerable.Range(0, 20).Select(_ => new SettingsStore(directory)).ToArray();
            var writes = stores.Select((store, index) =>
            {
                var settings = AppSettings.CreateDefault();
                settings.Dock.Edge = index % 2 == 0 ? "top" : "bottom";
                return store.SaveAsync(settings);
            });

            await Task.WhenAll(writes);
            var loaded = await stores[0].LoadAsync();

            Assert.Contains(loaded.Dock.Edge, new[] { "top", "bottom" });
            Assert.Empty(Directory.GetFiles(directory, "settings.json.*.tmp"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ExistingLegacyTemporaryFileDoesNotPreventSaving()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var orphan = Path.Combine(directory, "settings.json.tmp");
            await File.WriteAllTextAsync(orphan, "orphan");
            var store = new SettingsStore(directory);

            await store.SaveAsync(AppSettings.CreateDefault());

            Assert.Equal("orphan", await File.ReadAllTextAsync(orphan));
            Assert.Equal("bottom", (await store.LoadAsync()).Dock.Edge);
            Assert.Empty(Directory.GetFiles(directory, "settings.json.*.tmp"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task FailedReplacementRemovesItsTemporaryFile()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(directory, "settings.json"));
            var store = new SettingsStore(directory);

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.SaveAsync(AppSettings.CreateDefault()));
            Assert.Empty(Directory.GetFiles(directory, "settings.json.*.tmp"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void CleanupFailurePreservesTheOriginalSaveError()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var saveError = new IOException("Original save error");
            var result = Assert.Throws<AggregateException>(() => SettingsStore.DeleteTemporaryFile(directory, saveError));

            Assert.Same(saveError, result.InnerExceptions[0]);
            Assert.IsType<UnauthorizedAccessException>(result.InnerExceptions[1]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTemporaryDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "DeskbarTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}
