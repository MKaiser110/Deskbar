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

            Assert.Equal(2, settings.SchemaVersion);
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
    public async Task LegacySettingsWithoutAccountsLoadWithAnEmptyAccountList()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            const string legacy = """{"SchemaVersion":1,"Dock":{"Edge":"top"},"PinnedApps":[{"Name":"Editor","Path":"C:\\editor.exe"}]}""";
            await File.WriteAllTextAsync(Path.Combine(directory, "settings.json"), legacy);
            var store = new SettingsStore(directory);
            var settings = await store.LoadAsync();

            Assert.Empty(settings.CalDavAccounts);
            Assert.Equal("top", settings.Dock.Edge);
            Assert.Equal("Editor", Assert.Single(settings.PinnedApps).Name);
            Assert.Equal(2, settings.SchemaVersion);
            Assert.Equal(legacy, await File.ReadAllTextAsync(Path.Combine(directory, "settings.json")));
            await store.SaveAsync(settings);
            Assert.Contains("\"SchemaVersion\": 2", await File.ReadAllTextAsync(Path.Combine(directory, "settings.json")));
            var reloaded = await store.LoadAsync();
            Assert.Equal("top", reloaded.Dock.Edge);
            Assert.Equal("Editor", Assert.Single(reloaded.PinnedApps).Name);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task AccountsRoundTripAndSurviveUnrelatedSettingsEditsWithoutSecrets()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new SettingsStore(directory);
            var settings = AppSettings.CreateDefault();
            var id = Guid.NewGuid();
            settings.CalDavAccounts.Add(new CalDavAccount
            {
                Id = id, Name = "Private", CollectionUrl = "https://calendar.example.test/private/"
            });
            await store.SaveAsync(settings);

            var editor = new SettingsEditor(settings, store.SaveAsync);
            await editor.UpdateAsync(static (state, value) => state.Dock = value,
                new DockSettings { Edge = "top" }, CancellationToken.None);
            var loaded = await store.LoadAsync();
            var account = Assert.Single(loaded.CalDavAccounts);
            Assert.Equal(id, account.Id);
            Assert.Equal("Private", account.Name);
            Assert.Equal("https://calendar.example.test/private/", account.CollectionUrl);
            Assert.Equal("top", loaded.Dock.Edge);
            var json = await File.ReadAllTextAsync(Path.Combine(directory, "settings.json"));
            Assert.DoesNotContain("Password", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("UserName", json, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task WaitingSaveCapturesAnIndependentAccountSnapshot()
    {
        var directory = CreateTemporaryDirectory();
        using var gate = new SemaphoreSlim(0, 1);
        try
        {
            var store = new SettingsStore(directory, gate);
            var settings = AppSettings.CreateDefault();
            settings.CalDavAccounts.Add(new CalDavAccount
            {
                Id = Guid.NewGuid(), Name = "Original", CollectionUrl = "https://calendar.example.test/private/"
            });
            var save = store.SaveAsync(settings);
            settings.CalDavAccounts[0].Name = "Changed";
            settings.CalDavAccounts.Clear();
            gate.Release();
            await save;

            Assert.Equal("Original", Assert.Single((await store.LoadAsync()).CalDavAccounts).Name);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("http://calendar.example.test/private/")]
    [InlineData("https://user:password@calendar.example.test/private/")]
    [InlineData("https://calendar.example.test/private/?token=secret")]
    [InlineData("https://calendar.example.test/private/#fragment")]
    [InlineData("/relative/private/")]
    public async Task InvalidCalendarCollectionCannotBeSaved(string url)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var settings = AppSettings.CreateDefault();
            settings.CalDavAccounts.Add(new CalDavAccount { Id = Guid.NewGuid(), Name = "Calendar", CollectionUrl = url });
            await Assert.ThrowsAsync<InvalidDataException>(() => new SettingsStore(directory).SaveAsync(settings));
            Assert.False(File.Exists(Path.Combine(directory, "settings.json")));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task InvalidOrDuplicateCalendarAccountIdsAreRejected()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new SettingsStore(directory);
            var settings = AppSettings.CreateDefault();
            var account = new CalDavAccount { Name = "Calendar", CollectionUrl = "https://calendar.example.test/" };
            settings.CalDavAccounts.Add(account);
            await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(settings));
            account.Id = Guid.NewGuid();
            settings.CalDavAccounts.Add(new CalDavAccount { Id = account.Id, Name = "Other", CollectionUrl = account.CollectionUrl });
            await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(settings));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task CalendarAccountCountAndNameLimitsAreEnforced()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new SettingsStore(directory);
            var settings = AppSettings.CreateDefault();
            settings.CalDavAccounts = Enumerable.Range(0, 20).Select(index => new CalDavAccount
            {
                Id = Guid.NewGuid(), Name = $"Calendar {index}", CollectionUrl = "https://calendar.example.test/"
            }).ToList();
            await store.SaveAsync(settings);
            settings.CalDavAccounts.Add(new CalDavAccount
            {
                Id = Guid.NewGuid(), Name = "Extra", CollectionUrl = "https://calendar.example.test/"
            });
            await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(settings));
            settings.CalDavAccounts.RemoveAt(20);
            settings.CalDavAccounts[0].Name = new string('x', 129);
            await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(settings));
            Assert.Equal(20, (await store.LoadAsync()).CalDavAccounts.Count);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("""{"SchemaVersion":1,"CalDavAccounts":null}""")]
    [InlineData("""{"SchemaVersion":1,"CalDavAccounts":[null]}""")]
    [InlineData("""{"SchemaVersion":1,"CalDavAccounts":[{"Id":"00000000-0000-0000-0000-000000000001","Name":"x","CollectionUrl":"http://example.test/"}]}""")]
    public async Task InvalidPersistedCalendarAccountsAreRejectedWithoutOverwriting(string json)
    {
        var directory = CreateTemporaryDirectory();
        var path = Path.Combine(directory, "settings.json");
        try
        {
            await File.WriteAllTextAsync(path, json);
            await Assert.ThrowsAsync<InvalidDataException>(() => new SettingsStore(directory).LoadAsync());
            Assert.Equal(json, await File.ReadAllTextAsync(path));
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OverlappingEditsOnlyPersistCommittedChanges(bool firstSucceeds)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new SettingsStore(directory);
            var settings = AppSettings.CreateDefault();
            await store.SaveAsync(settings);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var saves = 0;
            var editor = new SettingsEditor(settings, async (candidate, cancellationToken) =>
            {
                if (Interlocked.Increment(ref saves) == 1)
                {
                    await release.Task;
                    if (!firstSucceeds)
                    {
                        throw new IOException("Simulated save failure.");
                    }
                }

                await store.SaveAsync(candidate, cancellationToken);
            });

            var first = editor.UpdateAsync(
                static (state, value) => state.Dock = value,
                new DockSettings { Edge = "top" },
                CancellationToken.None);
            var second = editor.UpdateAsync(
                static (state, value) => state.EnabledWidgets = value,
                new List<string> { "clock" },
                CancellationToken.None);

            Assert.Equal("bottom", settings.Dock.Edge);
            Assert.Contains("cpu", settings.EnabledWidgets);
            Assert.False(second.IsCompleted);
            release.SetResult();

            if (firstSucceeds)
            {
                await first;
            }
            else
            {
                await Assert.ThrowsAsync<IOException>(() => first);
            }

            await second;
            var loaded = await store.LoadAsync();
            Assert.Equal(firstSucceeds ? "top" : "bottom", settings.Dock.Edge);
            Assert.Equal(settings.Dock.Edge, loaded.Dock.Edge);
            Assert.Equal(["clock"], settings.EnabledWidgets);
            Assert.Equal(settings.EnabledWidgets, loaded.EnabledWidgets);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task QueuedDockEditRejectsOnlyAnEarlierSuccessfulEdit(bool firstSucceeds)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new SettingsStore(directory);
            var settings = AppSettings.CreateDefault();
            await store.SaveAsync(settings);
            var original = settings.Dock;
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var saves = 0;
            var editor = new SettingsEditor(settings, async (candidate, token) =>
            {
                if (Interlocked.Increment(ref saves) == 1)
                {
                    await release.Task;
                    if (!firstSucceeds)
                    {
                        throw new IOException("Simulated save failure.");
                    }
                }
                await store.SaveAsync(candidate, token);
            });

            var first = editor.UpdateAsync(
                static (state, value) => state.Dock = value,
                new DockSettings { Edge = "top" },
                CancellationToken.None);
            var stale = editor.TryUpdateAsync(
                static state => state.Dock,
                original,
                static (state, value) => state.Dock = value,
                new DockSettings { Size = "large" },
                CancellationToken.None);
            Assert.False(stale.IsCompleted);
            release.SetResult();

            if (firstSucceeds)
            {
                await first;
            }
            else
            {
                await Assert.ThrowsAsync<IOException>(() => first);
            }

            Assert.Equal(!firstSucceeds, await stale);
            var loaded = await store.LoadAsync();
            Assert.Equal(firstSucceeds ? "top" : "bottom", loaded.Dock.Edge);
            Assert.Equal(firstSucceeds ? "medium" : "large", loaded.Dock.Size);
            Assert.Equal(firstSucceeds ? 1 : 2, saves);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task WidgetConflictDoesNotBlockAnUnchangedDockSection()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var store = new SettingsStore(directory);
            var settings = AppSettings.CreateDefault();
            var editor = new SettingsEditor(settings, store.SaveAsync);
            var originalWidgets = settings.EnabledWidgets;
            var originalDock = settings.Dock;

            await editor.UpdateAsync(
                static (state, value) => state.EnabledWidgets = value,
                new List<string> { "clock" },
                CancellationToken.None);
            var stale = await editor.TryUpdateAsync(
                static state => state.EnabledWidgets,
                originalWidgets,
                static (state, value) => state.EnabledWidgets = value,
                new List<string> { "media" },
                CancellationToken.None);
            var unrelated = await editor.TryUpdateAsync(
                static state => state.Dock,
                originalDock,
                static (state, value) => state.Dock = value,
                new DockSettings { Edge = "top" },
                CancellationToken.None);

            var loaded = await store.LoadAsync();
            Assert.False(stale);
            Assert.True(unrelated);
            Assert.Equal(["clock"], loaded.EnabledWidgets);
            Assert.Equal("top", loaded.Dock.Edge);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task CancelledQueuedEditDoesNotChangeOrSaveSettings()
    {
        var settings = AppSettings.CreateDefault();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var saves = 0;
        var editor = new SettingsEditor(settings, async (_, _) =>
        {
            Interlocked.Increment(ref saves);
            await release.Task;
        });
        var first = editor.UpdateAsync(
            static (state, value) => state.Dock = value,
            new DockSettings { Edge = "top" },
            CancellationToken.None);
        using var lifetime = new CancellationTokenSource();
        var second = editor.UpdateAsync(
            static (state, value) => state.EnabledWidgets = value,
            new List<string> { "clock" },
            lifetime.Token);

        lifetime.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        release.SetResult();
        await first;

        Assert.Equal(1, saves);
        Assert.Contains("cpu", settings.EnabledWidgets);
        Assert.Equal("top", settings.Dock.Edge);
    }

    [Fact]
    public async Task CommittedSaveIsPublishedEvenIfShutdownStartsDuringSave()
    {
        var settings = AppSettings.CreateDefault();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var editor = new SettingsEditor(settings, async (_, _) => await release.Task);
        using var lifetime = new CancellationTokenSource();

        var save = editor.UpdateAsync(
            static (state, value) => state.Dock = value,
            new DockSettings { Edge = "top" },
            lifetime.Token);
        lifetime.Cancel();
        release.SetResult();
        await save;

        Assert.Equal("top", settings.Dock.Edge);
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
