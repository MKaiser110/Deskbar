using System.Globalization;
using System.Net;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Deskbar.Core;
using Deskbar.Platform.Windows;

namespace Deskbar.Services;

internal sealed record CalDavResource(string Href, string CalendarData)
{
    public IReadOnlyList<ICalendarEventSource> ReadEventSources() => ICalendarEventSourceReader.Read(CalendarData);

    public IReadOnlyList<ICalendarEventFields> ReadEventFields() =>
        ReadEventSources().Select(ICalendarEventFields.Read).ToArray();
}

internal sealed class CalDavCredentialMissingException()
    : InvalidOperationException("No CalDAV credential is available for this account and server.");

internal sealed class CalDavCalendarClient : IDisposable
{
    private const int MaxResponseBytes = 8 * 1024 * 1024;
    private const int MaxXmlElements = 100_000;
    private const int MaxXmlDepth = 64;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly XNamespace Dav = "DAV:";
    private static readonly XNamespace CalDav = "urn:ietf:params:xml:ns:caldav";
    private readonly Uri _collection;
    private readonly HttpClient _client;

    public CalDavCalendarClient(Uri collection, NetworkCredential? credentials = null)
        : this(CalDavCollectionUri.Validate(collection), CreateHandler(credentials))
    {
    }

    internal CalDavCalendarClient(Uri collection, HttpMessageHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _collection = CalDavCollectionUri.Validate(collection);
        _client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public static CalDavCalendarClient CreateForAccount(Guid accountId, Uri collection, CalDavCredentialStore credentialStore) =>
        CreateForAccount(accountId, collection, credentialStore, CreateHandler);

    internal static CalDavCalendarClient CreateForAccount(
        Guid accountId, Uri collection, CalDavCredentialStore credentialStore,
        Func<NetworkCredential, HttpMessageHandler> handlerFactory)
    {
        ArgumentNullException.ThrowIfNull(credentialStore);
        ArgumentNullException.ThrowIfNull(handlerFactory);
        var validatedCollection = CalDavCollectionUri.Validate(collection);
        var credentials = credentialStore.Read(accountId, validatedCollection)
            ?? throw new CalDavCredentialMissingException();
        return new CalDavCalendarClient(validatedCollection, handlerFactory(credentials));
    }

    internal static HttpClientHandler CreateHandler(NetworkCredential? credentials) => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        Credentials = credentials
    };

    public Task<IReadOnlyList<CalDavResource>> QueryMonthCandidatesAsync(
        DateOnly dateInMonth, TimeZoneInfo displayTimeZone, CancellationToken cancellationToken = default)
    {
        var range = CalendarMonthRange.Create(dateInMonth, displayTimeZone);
        return QueryAsync(range.QueryStartUtc, range.QueryEndUtc, cancellationToken);
    }

    public async Task<IReadOnlyList<CalDavResource>> QueryAsync(
        DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken = default)
    {
        var startUtc = start.UtcDateTime;
        var endUtc = end.UtcDateTime;
        if (startUtc.Ticks % TimeSpan.TicksPerSecond != 0 || endUtc.Ticks % TimeSpan.TicksPerSecond != 0)
        {
            throw new ArgumentException("Calendar query boundaries must be whole seconds.");
        }
        if (endUtc <= startUtc)
        {
            throw new ArgumentException("The exclusive end of the calendar query must be after its start.");
        }

        var startText = startUtc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var endText = endUtc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var query = new XDocument(
            new XElement(CalDav + "calendar-query",
                new XAttribute(XNamespace.Xmlns + "d", Dav),
                new XAttribute(XNamespace.Xmlns + "c", CalDav),
                new XElement(Dav + "prop", new XElement(CalDav + "calendar-data")),
                new XElement(CalDav + "filter",
                    new XElement(CalDav + "comp-filter", new XAttribute("name", "VCALENDAR"),
                        new XElement(CalDav + "comp-filter", new XAttribute("name", "VEVENT"),
                            new XElement(CalDav + "time-range",
                                new XAttribute("start", startText), new XAttribute("end", endText)))))));

        using var request = new HttpRequestMessage(new HttpMethod("REPORT"), _collection);
        request.Headers.Add("Depth", "1");
        request.Content = new StringContent(query.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "application/xml");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (response.StatusCode != HttpStatusCode.MultiStatus)
        {
            throw new HttpRequestException("The CalDAV server did not return a multistatus response.", null, response.StatusCode);
        }
        if (response.Content.Headers.ContentLength > MaxResponseBytes)
        {
            throw new InvalidDataException("The CalDAV response exceeds the size limit.");
        }

        await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var buffered = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await source.ReadAsync(buffer.AsMemory(), timeout.Token)) != 0)
        {
            if (buffered.Length + read > MaxResponseBytes)
            {
                throw new InvalidDataException("The CalDAV response exceeds the size limit.");
            }
            await buffered.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
        }
        buffered.Position = 0;
        var settings = new XmlReaderSettings
        {
            Async = true,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaxResponseBytes
        };
        using (var preflight = XmlReader.Create(buffered, settings))
        {
            var elements = 0;
            while (await preflight.ReadAsync())
            {
                timeout.Token.ThrowIfCancellationRequested();
                if (preflight.Depth > MaxXmlDepth ||
                    (preflight.NodeType == XmlNodeType.Element && ++elements > MaxXmlElements))
                {
                    throw new InvalidDataException("The CalDAV response exceeds XML complexity limits.");
                }
            }
        }
        buffered.Position = 0;
        using var reader = XmlReader.Create(buffered, settings);
        var document = await XDocument.LoadAsync(reader, LoadOptions.None, timeout.Token);
        return ReadResources(document);
    }

    private static IReadOnlyList<CalDavResource> ReadResources(XDocument document)
    {
        if (document.Root?.Name != Dav + "multistatus")
        {
            throw new InvalidDataException("The CalDAV response has no DAV multistatus root.");
        }
        if (document.Root.Elements().Any(element => element.Name != Dav + "response" && element.Name != Dav + "responsedescription") ||
            document.Root.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
        {
            throw new InvalidDataException("The CalDAV multistatus response contains unexpected elements.");
        }

        var resources = new List<CalDavResource>();
        var hrefsSeen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in document.Root.Elements(Dav + "response"))
        {
            var hrefs = item.Elements(Dav + "href").ToArray();
            if (hrefs.Length != 1 || hrefs[0].HasElements || string.IsNullOrWhiteSpace(hrefs[0].Value) ||
                item.Element(Dav + "status") is not null || item.Element(Dav + "error") is not null ||
                !hrefsSeen.Add(hrefs[0].Value))
            {
                throw new InvalidDataException("A CalDAV resource response is incomplete or failed.");
            }

            var data = new List<XElement>();
            foreach (var propstat in item.Elements(Dav + "propstat"))
            {
                var statuses = propstat.Elements(Dav + "status").ToArray();
                var status = statuses.Length == 1 ? statuses[0].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries) : null;
                if (status is null || statuses[0].HasElements || propstat.Element(Dav + "error") is not null ||
                    status.Length < 2 || !status[0].StartsWith("HTTP/", StringComparison.Ordinal) ||
                    status[1].Length != 3 || !int.TryParse(status[1], NumberStyles.None, CultureInfo.InvariantCulture, out var code) ||
                    code is < 200 or > 299)
                {
                    throw new InvalidDataException("A CalDAV property response is invalid or failed.");
                }

                var props = propstat.Elements(Dav + "prop").ToArray();
                if (props.Length != 1)
                {
                    throw new InvalidDataException("A CalDAV property response has missing or duplicate properties.");
                }
                data.AddRange(props[0].Elements(CalDav + "calendar-data"));
            }

            if (data.Count != 1 || data[0].HasElements || string.IsNullOrWhiteSpace(data[0].Value))
            {
                throw new InvalidDataException("A CalDAV resource has missing or invalid calendar data.");
            }
            var contentType = (string?)data[0].Attribute("content-type");
            var version = (string?)data[0].Attribute("version");
            if ((contentType is not null && !string.Equals(contentType, "text/calendar", StringComparison.OrdinalIgnoreCase)) ||
                (version is not null && version != "2.0"))
            {
                throw new InvalidDataException("The CalDAV resource has an unsupported calendar data format.");
            }
            ICalendarEventPreflight.Validate(data[0].Value);
            resources.Add(new CalDavResource(hrefs[0].Value, data[0].Value));
        }

        return resources;
    }

    public void Dispose() => _client.Dispose();
}
