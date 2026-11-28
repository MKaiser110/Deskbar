using System.Net;
using System.Text;
using System.Xml.Linq;
using Deskbar.Core;
using Deskbar.Services;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class CalDavConnectionTestTests
{
    private static readonly DateOnly Month = new(2026, 3, 10);
    private static readonly Uri Collection = new("https://calendar.example.test/personal/");

    [Fact]
    public async Task SendsBoundedMonthQueryForTheSelectedAccountAndDisposesClient()
    {
        var id = Guid.NewGuid();
        var handler = new StubHandler(async (request, token) =>
        {
            Assert.Equal(Collection, request.RequestUri);
            Assert.Equal("REPORT", request.Method.Method);
            var query = XDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            XNamespace cal = "urn:ietf:params:xml:ns:caldav";
            var range = Assert.Single(query.Descendants(cal + "time-range"));
            Assert.Equal("20260227T000000Z", (string?)range.Attribute("start"));
            Assert.Equal("20260403T000000Z", (string?)range.Attribute("end"));
            return new HttpResponseMessage(HttpStatusCode.MultiStatus)
            {
                Content = new StringContent("<multistatus xmlns=\"DAV:\" />", Encoding.UTF8, "application/xml")
            };
        });
        var tester = new CalDavConnectionTest((accountId, uri) =>
        {
            Assert.Equal(id, accountId);
            Assert.Equal(Collection, uri);
            return new CalDavCalendarClient(uri, handler);
        });

        await tester.CheckAsync(Account(id), Month, TimeZoneInfo.Utc, CancellationToken.None);
        Assert.True(handler.Disposed);
    }

    [Fact]
    public async Task AuthenticationFailureIsReportedAndClientDisposed()
    {
        var handler = new StubHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)));
        var tester = new CalDavConnectionTest((_, uri) => new CalDavCalendarClient(uri, handler));
        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            tester.CheckAsync(Account(Guid.NewGuid()), Month, TimeZoneInfo.Utc, CancellationToken.None));

        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.True(handler.Disposed);
    }

    [Fact]
    public async Task ClosingTheDialogCancelsTheInFlightRequest()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHandler(async (_, token) =>
        {
            entered.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new HttpResponseMessage(HttpStatusCode.MultiStatus);
        });
        var tester = new CalDavConnectionTest((_, uri) => new CalDavCalendarClient(uri, handler));
        using var cancellation = new CancellationTokenSource();
        var check = tester.CheckAsync(Account(Guid.NewGuid()), Month, TimeZoneInfo.Utc, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => check);
        Assert.True(handler.Disposed);
    }

    [Fact]
    public async Task CancellationWhileLoadingCredentialsDisposesClientWithoutSending()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var handler = new StubHandler((_, _) => throw new InvalidOperationException("Request should not be sent."));
        var tester = new CalDavConnectionTest((_, uri) =>
        {
            entered.SetResult();
            release.Wait();
            return new CalDavCalendarClient(uri, handler);
        });
        using var cancellation = new CancellationTokenSource();
        var check = tester.CheckAsync(Account(Guid.NewGuid()), Month, TimeZoneInfo.Utc, cancellation.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cancellation.Cancel();
        }
        finally
        {
            release.Set();
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => check);
        Assert.True(handler.Disposed);
    }

    [Fact]
    public async Task InvalidCollectionIsRejectedBeforeLoadingCredentials()
    {
        var tester = new CalDavConnectionTest((_, _) => throw new InvalidOperationException("Unexpected credential access."));
        var account = Account(Guid.NewGuid());
        account.CollectionUrl = "http://calendar.example.test/";
        await Assert.ThrowsAsync<ArgumentException>(() =>
            tester.CheckAsync(account, Month, TimeZoneInfo.Utc, CancellationToken.None));
    }

    private static CalDavAccount Account(Guid id) =>
        new() { Id = id, Name = "Personal", CollectionUrl = Collection.AbsoluteUri };

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public bool Disposed { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing) Disposed = true;
            base.Dispose(disposing);
        }
    }
}
