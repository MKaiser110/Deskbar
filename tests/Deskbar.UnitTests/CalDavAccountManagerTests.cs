using System.Collections.Concurrent;
using System.Net;
using Deskbar.Core;
using Deskbar.Persistence;
using Deskbar.Platform.Windows;
using Deskbar.Services;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class CalDavAccountManagerTests
{
    private const string Url = "https://calendar.example.test/personal/";

    [Fact]
    public async Task AddsAndRemovesAccountMetadataAndCredential()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"deskbar-account-test-{Guid.NewGuid():N}");
        try
        {
            var store = new SettingsStore(directory);
            var settings = AppSettings.CreateDefault();
            var vault = new FakeVault();
            var manager = Create(settings, store.SaveAsync, vault);

            await manager.AddAsync("Personal", Url, new NetworkCredential("alice", "synthetic"), CancellationToken.None);
            var account = Assert.Single((await store.LoadAsync()).CalDavAccounts);
            Assert.True(vault.Entries.ContainsKey(account.Id));
            Assert.Equal(Url, vault.Entries[account.Id].Collection.AbsoluteUri);
            Assert.DoesNotContain("synthetic", await File.ReadAllTextAsync(Path.Combine(directory, "settings.json")));

            await manager.RemoveAsync(account.Id, CancellationToken.None);
            Assert.Empty((await store.LoadAsync()).CalDavAccounts);
            Assert.Empty(vault.Entries);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task AccountManagerUsesCredentialAdapterForTheConfiguredCollection()
    {
        var settings = AppSettings.CreateDefault();
        var native = new CalDavCredentialStoreTests.FakeNative();
        var vault = new CalDavCredentialStore(native);
        var manager = new CalDavAccountManager(settings, new SettingsEditor(settings, (_, _) => Task.CompletedTask), vault);
        await manager.AddAsync("Personal", Url, new NetworkCredential("alice", "synthetic"), CancellationToken.None);
        var account = Assert.Single(settings.CalDavAccounts);

        Assert.Equal("alice", vault.Read(account.Id, new Uri(Url))!.UserName);
        Assert.Null(vault.Read(account.Id, new Uri("https://other.example.test/")));
        await manager.RemoveAsync(account.Id, CancellationToken.None);
        Assert.Null(vault.Read(account.Id, new Uri(Url)));
    }

    [Fact]
    public async Task InvalidMetadataNeverWritesCredentials()
    {
        var settings = AppSettings.CreateDefault();
        var vault = new FakeVault();
        var manager = Create(settings, (_, _) => Task.CompletedTask, vault);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            manager.AddAsync("Personal", "http://example.test/", new NetworkCredential("a", "b"), CancellationToken.None));
        Assert.Equal(0, vault.Writes);
        Assert.Empty(settings.CalDavAccounts);
    }

    [Fact]
    public async Task FailedMetadataSaveRemovesNewCredential()
    {
        var settings = AppSettings.CreateDefault();
        var vault = new FakeVault();
        var manager = Create(settings, (_, _) => Task.FromException(new IOException("save failed")), vault);

        await Assert.ThrowsAsync<IOException>(() =>
            manager.AddAsync("Personal", Url, new NetworkCredential("a", "b"), CancellationToken.None));
        Assert.Empty(settings.CalDavAccounts);
        Assert.Empty(vault.Entries);
        Assert.Equal(1, vault.Deletes);
    }

    [Fact]
    public async Task FailedCredentialSaveDoesNotWriteAccountSettings()
    {
        var settings = AppSettings.CreateDefault();
        var vault = new FakeVault { FailSave = true };
        var saved = false;
        var manager = Create(settings, (_, _) =>
        {
            saved = true;
            return Task.CompletedTask;
        }, vault);

        await Assert.ThrowsAsync<IOException>(() =>
            manager.AddAsync("Personal", Url, new NetworkCredential("a", "b"), CancellationToken.None));
        Assert.False(saved);
        Assert.Empty(settings.CalDavAccounts);
    }

    [Fact]
    public async Task FailedRollbackReportsBothErrorsAndAccountId()
    {
        var settings = AppSettings.CreateDefault();
        var vault = new FakeVault { FailDelete = true };
        var manager = Create(settings, (_, _) => Task.FromException(new IOException("save failed")), vault);

        var exception = await Assert.ThrowsAsync<AggregateException>(() =>
            manager.AddAsync("Personal", Url, new NetworkCredential("a", "b"), CancellationToken.None));
        var remaining = Assert.Single(vault.Entries);
        Assert.Contains(remaining.Key.ToString("N"), exception.Message);
        Assert.Equal(2, exception.InnerExceptions.Count);
        Assert.Empty(settings.CalDavAccounts);
    }

    [Fact]
    public async Task FailedRemovalSaveKeepsMetadataAndCanBeRetriedWhenCredentialIsAlreadyGone()
    {
        var settings = AppSettings.CreateDefault();
        var vault = new FakeVault();
        var failSave = false;
        var manager = Create(settings,
            (_, _) => failSave ? Task.FromException(new IOException("save failed")) : Task.CompletedTask, vault);
        await manager.AddAsync("Personal", Url, new NetworkCredential("a", "b"), CancellationToken.None);
        var account = Assert.Single(settings.CalDavAccounts);
        failSave = true;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => manager.RemoveAsync(account.Id, CancellationToken.None));
        Assert.Contains("Zugangsdaten", error.Message);
        Assert.Empty(vault.Entries);
        Assert.Single(settings.CalDavAccounts);
        failSave = false;
        await manager.RemoveAsync(account.Id, CancellationToken.None);
        Assert.Empty(settings.CalDavAccounts);
    }

    [Fact]
    public async Task FailedCredentialDeletionLeavesMetadataIntact()
    {
        var settings = AppSettings.CreateDefault();
        var vault = new FakeVault();
        var manager = Create(settings, (_, _) => Task.CompletedTask, vault);
        await manager.AddAsync("Personal", Url, new NetworkCredential("a", "b"), CancellationToken.None);
        var account = Assert.Single(settings.CalDavAccounts);
        vault.FailDelete = true;

        await Assert.ThrowsAsync<IOException>(() => manager.RemoveAsync(account.Id, CancellationToken.None));
        Assert.Single(settings.CalDavAccounts);
        Assert.Single(vault.Entries);
    }

    [Fact]
    public async Task ClosingAfterCredentialWriteStartsStillFinishesTheAccountSave()
    {
        var settings = AppSettings.CreateDefault();
        var vault = new FakeVault();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var editor = new SettingsEditor(settings, (_, _) => Task.CompletedTask);
        var manager = new CalDavAccountManager(settings, editor, (id, uri, credential) =>
        {
            entered.SetResult();
            release.Wait();
            vault.Save(id, uri, credential);
        }, vault.Delete);
        using var cancellation = new CancellationTokenSource();
        var add = manager.AddAsync("Personal", Url, new NetworkCredential("a", "b"), cancellation.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cancellation.Cancel();
        }
        finally
        {
            release.Set();
        }
        await add;
        Assert.Single(settings.CalDavAccounts);
        Assert.Single(vault.Entries);
    }

    [Fact]
    public async Task ClosingCancelsAnAccountOperationThatIsStillQueued()
    {
        var settings = AppSettings.CreateDefault();
        var vault = new FakeVault();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var editor = new SettingsEditor(settings, (_, _) => Task.CompletedTask);
        var manager = new CalDavAccountManager(settings, editor, (id, uri, credential) =>
        {
            entered.SetResult();
            release.Wait();
            vault.Save(id, uri, credential);
        }, vault.Delete);
        var first = manager.AddAsync("First", Url, new NetworkCredential("a", "b"), CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var queued = manager.AddAsync("Second", Url, new NetworkCredential("a", "b"), cancellation.Token);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
        }
        finally
        {
            release.Set();
        }
        await first;
        Assert.Single(settings.CalDavAccounts);
        Assert.Equal(1, vault.Writes);
    }

    [Fact]
    public async Task ConcurrentAccountChangeRejectsStaleAddAndRollsBackCredential()
    {
        var settings = AppSettings.CreateDefault();
        var vault = new FakeVault();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var editor = new SettingsEditor(settings, (_, _) => Task.CompletedTask);
        var manager = new CalDavAccountManager(settings, editor, (id, uri, credential) =>
        {
            entered.SetResult();
            release.Wait();
            vault.Save(id, uri, credential);
        }, vault.Delete);
        var add = manager.AddAsync("Personal", Url, new NetworkCredential("a", "b"), CancellationToken.None);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            settings.CalDavAccounts = [new CalDavAccount { Id = Guid.NewGuid(), Name = "Other", CollectionUrl = Url }];
        }
        finally
        {
            release.Set();
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => add);
        Assert.Equal("Other", Assert.Single(settings.CalDavAccounts).Name);
        Assert.Empty(vault.Entries);
    }

    private static CalDavAccountManager Create(AppSettings settings, Func<AppSettings, CancellationToken, Task> save, FakeVault vault) =>
        new(settings, new SettingsEditor(settings, save), vault.Save, vault.Delete);

    private sealed class FakeVault
    {
        public ConcurrentDictionary<Guid, (Uri Collection, string User)> Entries { get; } = new();
        public int Writes { get; private set; }
        public int Deletes { get; private set; }
        public bool FailDelete { get; set; }
        public bool FailSave { get; set; }

        public void Save(Guid id, Uri collection, NetworkCredential credential)
        {
            Writes++;
            if (FailSave) throw new IOException("credential save failed");
            Entries[id] = (collection, credential.UserName);
        }

        public bool Delete(Guid id, Uri collection)
        {
            Deletes++;
            if (FailDelete) throw new IOException("delete failed");
            return Entries.TryRemove(id, out _);
        }
    }
}
