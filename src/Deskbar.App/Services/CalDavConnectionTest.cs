using Deskbar.Core;

namespace Deskbar.Services;

internal sealed class CalDavConnectionTest(Func<Guid, Uri, CalDavCalendarClient> createClient)
{
    public async Task CheckAsync(
        CalDavAccount account, DateOnly month, TimeZoneInfo timeZone, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(timeZone);
        cancellationToken.ThrowIfCancellationRequested();
        var id = account.Id;
        var collection = CalDavCollectionUri.Validate(new Uri(account.CollectionUrl, UriKind.RelativeOrAbsolute));
        await Task.Run(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var client = createClient(id, collection);
            cancellationToken.ThrowIfCancellationRequested();
            await client.QueryMonthCandidatesAsync(month, timeZone, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }).ConfigureAwait(false);
    }
}
