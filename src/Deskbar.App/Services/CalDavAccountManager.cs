using System.Net;
using Deskbar.Core;
using Deskbar.Persistence;
using Deskbar.Platform.Windows;

namespace Deskbar.Services;

internal sealed class CalDavAccountManager
{
    private readonly AppSettings _settings;
    private readonly SettingsEditor _editor;
    private readonly Action<Guid, Uri, NetworkCredential> _saveCredential;
    private readonly Func<Guid, Uri, bool> _deleteCredential;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public CalDavAccountManager(AppSettings settings, SettingsEditor editor, CalDavCredentialStore store)
        : this(settings, editor, store.Save, store.Delete) { }

    internal CalDavAccountManager(AppSettings settings, SettingsEditor editor,
        Action<Guid, Uri, NetworkCredential> saveCredential, Func<Guid, Uri, bool> deleteCredential)
    {
        _settings = settings;
        _editor = editor;
        _saveCredential = saveCredential;
        _deleteCredential = deleteCredential;
    }

    public async Task AddAsync(string name, string url, NetworkCredential credential, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var account = new CalDavAccount { Id = Guid.NewGuid(), Name = name, CollectionUrl = url };
            var original = _settings.CalDavAccounts;
            var updated = new List<CalDavAccount>(original) { account };
            SettingsStore.ValidateCalDavAccounts(updated);
            var collection = new Uri(account.CollectionUrl);
            await Task.Run(() => _saveCredential(account.Id, collection, credential));
            try
            {
                var saved = await _editor.TryUpdateAsync(
                    static state => state.CalDavAccounts, original,
                    static (state, value) => state.CalDavAccounts = value, updated, CancellationToken.None);
                if (!saved)
                {
                    throw new InvalidOperationException("Die Kalenderkonten wurden zwischenzeitlich geändert.");
                }
            }
            catch (Exception saveError)
            {
                try
                {
                    await Task.Run(() => _deleteCredential(account.Id, collection));
                }
                catch (Exception cleanupError)
                {
                    throw new AggregateException(
                        $"Das Konto konnte nicht gespeichert und seine Zugangsdaten konnten nicht entfernt werden. Konto-ID: {account.Id:N}.",
                        saveError, cleanupError);
                }
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RemoveAsync(Guid accountId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var original = _settings.CalDavAccounts;
            var account = original.SingleOrDefault(item => item.Id == accountId)
                ?? throw new InvalidOperationException("Das Kalenderkonto existiert nicht mehr.");
            var collection = new Uri(account.CollectionUrl);
            var updated = original.Where(item => item.Id != accountId).ToList();
            await Task.Run(() => _deleteCredential(accountId, collection));
            try
            {
                var saved = await _editor.TryUpdateAsync(
                    static state => state.CalDavAccounts, original,
                    static (state, value) => state.CalDavAccounts = value, updated, CancellationToken.None);
                if (!saved)
                {
                    throw new InvalidOperationException("Die Kalenderkonten wurden zwischenzeitlich geändert.");
                }
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    "Die Zugangsdaten sind entfernt, aber die Kontoeinstellungen konnten nicht gespeichert werden. Bitte erneut entfernen.", exception);
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}
