using System.Net;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Deskbar.Services;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class CalDavCalendarClientTests
{
    private static readonly Uri Collection = new("https://calendar.example.test/calendars/personal/");
    private static readonly DateTimeOffset Start = new(2026, 3, 1, 0, 0, 0, TimeSpan.FromHours(2));
    private static readonly DateTimeOffset End = new(2026, 4, 1, 0, 0, 0, TimeSpan.FromHours(2));
    private const string EmptyMultistatus = "<multistatus xmlns=\"DAV:\" />";

    [Fact]
    public async Task QueriesEventResourcesWithUtcBoundsAndReturnsCalendarData()
    {
        const string response = """
            <d:multistatus xmlns:d="DAV:" xmlns:c="urn:ietf:params:xml:ns:caldav">
              <d:response>
                <d:href>/calendars/personal/a.ics</d:href>
                <d:propstat>
                  <d:prop><c:calendar-data>BEGIN:VCALENDAR&#13;&#10;END:VCALENDAR&#13;&#10;</c:calendar-data></d:prop>
                  <d:status>HTTP/1.1 200 OK</d:status>
                </d:propstat>
              </d:response>
            </d:multistatus>
            """;
        using var client = CreateClient(async (request, token) =>
        {
            Assert.Equal("REPORT", request.Method.Method);
            Assert.Equal(Collection, request.RequestUri);
            Assert.Equal("1", Assert.Single(request.Headers.GetValues("Depth")));
            Assert.Equal("application/xml", request.Content!.Headers.ContentType!.MediaType);
            var query = XDocument.Parse(await request.Content.ReadAsStringAsync(token));
            XNamespace dav = "DAV:";
            XNamespace cal = "urn:ietf:params:xml:ns:caldav";
            Assert.NotNull(query.Root!.Element(dav + "prop")!.Element(cal + "calendar-data"));
            var filter = query.Root.Element(cal + "filter")!.Element(cal + "comp-filter")!;
            Assert.Equal("VCALENDAR", (string?)filter.Attribute("name"));
            var events = filter.Element(cal + "comp-filter")!;
            Assert.Equal("VEVENT", (string?)events.Attribute("name"));
            var range = events.Element(cal + "time-range")!;
            Assert.Equal("20260228T220000Z", (string?)range.Attribute("start"));
            Assert.Equal("20260331T220000Z", (string?)range.Attribute("end"));
            return XmlResponse(HttpStatusCode.MultiStatus, response);
        });

        var resources = await client.QueryAsync(Start, End);

        var resource = Assert.Single(resources);
        Assert.Equal("/calendars/personal/a.ics", resource.Href);
        Assert.Equal("BEGIN:VCALENDAR\r\nEND:VCALENDAR\r\n", resource.CalendarData);
    }

    [Fact]
    public async Task EmptyMultistatusReturnsNoResources()
    {
        using var client = CreateClient((_, _) => Task.FromResult(XmlResponse(HttpStatusCode.MultiStatus, EmptyMultistatus)));
        Assert.Empty(await client.QueryAsync(Start, End));
    }

    [Theory]
    [InlineData("UID:a\nDTSTAMP:20260301T120000Z", true)]
    [InlineData("DTSTAMP:20260301T120000Z", false)]
    [InlineData("UID:a", false)]
    public async Task PreflightsSourceEventIdentityBeforeReturningResources(string properties, bool valid)
    {
        XNamespace dav = "DAV:";
        XNamespace cal = "urn:ietf:params:xml:ns:caldav";
        var calendar = $"BEGIN:VCALENDAR\nBEGIN:VEVENT\n{properties}\nEND:VEVENT\nEND:VCALENDAR\n";
        var xml = new XDocument(new XElement(dav + "multistatus",
            new XElement(dav + "response", new XElement(dav + "href", "/a.ics"),
                new XElement(dav + "propstat",
                    new XElement(dav + "prop", new XElement(cal + "calendar-data", calendar)),
                    new XElement(dav + "status", "HTTP/1.1 200 OK"))))).ToString();
        using var client = CreateClient((_, _) => Task.FromResult(XmlResponse(HttpStatusCode.MultiStatus, xml)));

        if (valid)
        {
            var resource = Assert.Single(await client.QueryAsync(Start, End));
            Assert.Equal(calendar, resource.CalendarData);
            var source = Assert.Single(resource.ReadEventSources());
            Assert.Equal(["UID", "DTSTAMP"], source.Properties.Select(property => property.Name));
            var fields = Assert.Single(resource.ReadEventFields());
            Assert.Equal("a", fields.Uid.Value);
            Assert.Equal(new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc), fields.TimestampUtc);
        }
        else
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => client.QueryAsync(Start, End));
        }
    }

    [Fact]
    public async Task MonthCandidateQueryUsesPaddedUtcBounds()
    {
        using var client = CreateClient(async (request, token) =>
        {
            var query = XDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            XNamespace cal = "urn:ietf:params:xml:ns:caldav";
            var range = Assert.Single(query.Descendants(cal + "time-range"));
            Assert.Equal("20260227T000000Z", (string?)range.Attribute("start"));
            Assert.Equal("20260403T000000Z", (string?)range.Attribute("end"));
            return XmlResponse(HttpStatusCode.MultiStatus, EmptyMultistatus);
        });

        Assert.Empty(await client.QueryMonthCandidatesAsync(new DateOnly(2026, 3, 15), TimeZoneInfo.Utc));
    }

    [Theory]
    [InlineData("http://calendar.example.test/calendar/")]
    [InlineData("https://user:password@calendar.example.test/calendar/")]
    [InlineData("https://calendar.example.test/calendar/?token=secret")]
    [InlineData("https://calendar.example.test/calendar/#fragment")]
    [InlineData("/relative/calendar/")]
    public void RejectsUnsafeOrRelativeCollectionUrls(string url)
    {
        Assert.Throws<ArgumentException>(() => new CalDavCalendarClient(new Uri(url, UriKind.RelativeOrAbsolute)));
    }

    [Fact]
    public void ProductionHandlerDisallowsRedirectsAndCookiesAndKeepsDefaultTlsValidation()
    {
        var credentials = new NetworkCredential("alice", "test");
        using var handler = CalDavCalendarClient.CreateHandler(credentials);
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
        Assert.Null(handler.ServerCertificateCustomValidationCallback);
        Assert.Same(credentials, handler.Credentials);
    }

    [Fact]
    public async Task RejectsInvalidTimeRangesBeforeSending()
    {
        using var client = CreateClient((_, _) => throw new InvalidOperationException("Request should not be sent."));
        await Assert.ThrowsAsync<ArgumentException>(() => client.QueryAsync(Start, Start));
        await Assert.ThrowsAsync<ArgumentException>(() => client.QueryAsync(End, Start));
        await Assert.ThrowsAsync<ArgumentException>(() => client.QueryAsync(Start.AddTicks(1), End));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Found)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task RejectsNonMultistatusResponses(HttpStatusCode status)
    {
        using var client = CreateClient((_, _) => Task.FromResult(XmlResponse(status, EmptyMultistatus)));
        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => client.QueryAsync(Start, End));
        Assert.Equal(status, exception.StatusCode);
    }

    [Theory]
    [InlineData("<d:response><d:href>/a.ics</d:href><d:status>HTTP/1.1 403 Forbidden</d:status></d:response>")]
    [InlineData("<d:response><d:href>/a.ics</d:href><d:propstat><d:prop><c:calendar-data /></d:prop><d:status>HTTP/1.1 404 Not Found</d:status></d:propstat></d:response>")]
    [InlineData("<d:response><d:href>/a.ics</d:href><d:propstat><d:prop /><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>")]
    [InlineData("<d:response><d:propstat><d:prop><c:calendar-data>DATA</c:calendar-data></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>")]
    [InlineData("<d:response><d:href>/a.ics</d:href><d:propstat><d:prop><c:calendar-data>DATA</c:calendar-data></d:prop><d:status>HTTP/1.1 200 OK</d:status><d:status>HTTP/1.1 403 Forbidden</d:status></d:propstat></d:response>")]
    [InlineData("<d:response><d:href>/a.ics</d:href><d:propstat><d:prop><c:calendar-data>DATA</c:calendar-data></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response><d:response><d:href>/b.ics</d:href><d:status>HTTP/1.1 403 Forbidden</d:status></d:response>")]
    [InlineData("<d:response><d:href>/a.ics</d:href><d:propstat><d:prop><c:calendar-data>DATA</c:calendar-data></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response><d:response><d:href>/a.ics</d:href><d:propstat><d:prop><c:calendar-data>DATA</c:calendar-data></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>")]
    [InlineData("<d:response><d:href>/a.ics</d:href><d:propstat><d:prop><c:calendar-data content-type=\"application/json\">DATA</c:calendar-data></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>")]
    [InlineData("<d:response><d:href>/a.ics</d:href><d:propstat><d:prop><c:calendar-data version=\"3.0\">DATA</c:calendar-data></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>")]
    [InlineData("<d:error />")]
    [InlineData("unexpected error")]
    public async Task RejectsPartialOrMalformedMultistatusRatherThanReturningIncompleteResults(string body)
    {
        var xml = $"<d:multistatus xmlns:d=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:caldav\">{body}</d:multistatus>";
        using var client = CreateClient((_, _) => Task.FromResult(XmlResponse(HttpStatusCode.MultiStatus, xml)));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.QueryAsync(Start, End));
    }

    [Fact]
    public async Task RejectsDtdsWithoutResolvingExternalEntities()
    {
        const string xml = "<!DOCTYPE x [<!ENTITY e SYSTEM 'file:///does-not-exist'>]><multistatus xmlns='DAV:'>&e;</multistatus>";
        using var client = CreateClient((_, _) => Task.FromResult(XmlResponse(HttpStatusCode.MultiStatus, xml)));
        await Assert.ThrowsAsync<XmlException>(() => client.QueryAsync(Start, End));
    }

    [Fact]
    public async Task RejectsOversizedResponseWithoutContentLength()
    {
        var bytes = new byte[8 * 1024 * 1024 + 1];
        using var client = CreateClient((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.MultiStatus)
        {
            Content = new StreamContent(new NonSeekableStream(bytes))
        }));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.QueryAsync(Start, End));
    }

    [Fact]
    public async Task RejectsOversizedContentLengthBeforeReading()
    {
        var stream = new BlockingStream();
        using var client = CreateClient((_, _) =>
        {
            var content = new StreamContent(stream);
            content.Headers.ContentLength = 8 * 1024 * 1024 + 1;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.MultiStatus) { Content = content });
        });
        await Assert.ThrowsAsync<InvalidDataException>(() => client.QueryAsync(Start, End));
        Assert.False(stream.ReadStarted.Task.IsCompleted);
    }

    [Fact]
    public async Task RejectsExcessiveXmlElementCount()
    {
        var xml = "<multistatus xmlns='DAV:'>" + string.Concat(Enumerable.Repeat("<a/>", 100_001)) + "</multistatus>";
        using var client = CreateClient((_, _) => Task.FromResult(XmlResponse(HttpStatusCode.MultiStatus, xml)));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.QueryAsync(Start, End));
    }

    [Fact]
    public async Task RejectsExcessiveXmlNesting()
    {
        var xml = "<multistatus xmlns='DAV:'>" + string.Concat(Enumerable.Repeat("<a>", 66)) +
            string.Concat(Enumerable.Repeat("</a>", 66)) + "</multistatus>";
        using var client = CreateClient((_, _) => Task.FromResult(XmlResponse(HttpStatusCode.MultiStatus, xml)));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.QueryAsync(Start, End));
    }

    [Fact]
    public async Task CancellationInterruptsAnInFlightRequest()
    {
        using var client = CreateClient(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return XmlResponse(HttpStatusCode.MultiStatus, EmptyMultistatus);
        });
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.QueryAsync(Start, End, cancellation.Token));
    }

    [Fact]
    public async Task CancellationInterruptsAStalledResponseBody()
    {
        var stream = new BlockingStream();
        using var client = CreateClient((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.MultiStatus)
        {
            Content = new StreamContent(stream)
        }));
        using var cancellation = new CancellationTokenSource();
        var query = client.QueryAsync(Start, End, cancellation.Token);
        await stream.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => query);
    }

    private static CalDavCalendarClient CreateClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) =>
        new(Collection, new StubHandler(send));

    private static HttpResponseMessage XmlResponse(HttpStatusCode status, string xml) => new(status)
    {
        Content = new StringContent(xml, Encoding.UTF8, "application/xml")
    };

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    private sealed class NonSeekableStream(byte[] bytes) : Stream
    {
        private readonly MemoryStream _inner = new(bytes);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _inner.ReadAsync(buffer, cancellationToken);
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) { _inner.Dispose(); }
            base.Dispose(disposing);
        }
    }

    private sealed class BlockingStream : Stream
    {
        public TaskCompletionSource<bool> ReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ReadStarted.TrySetResult(true);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
