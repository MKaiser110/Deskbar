# Architecture

## Current layers

- `UI/Windows`: WinUI 3 overlay windows and input handling.
- `UI/Windows/DialogWindow`: temporary, work-area-bounded host for Dock dialogs, closed when the dialog finishes or the Dock exits.
- `Core`: settings and application data models.
- `Services`: GSMTC media session and bounded system metrics.
- `Services/CalDavCalendarClient`: read-only client for a known CalDAV collection, used by the on-demand account connection test. Its account factory retrieves origin-scoped credentials; it preflights event identity and returns otherwise unparsed iCalendar resources. It does not discover accounts, interpret events or persist data.
- The Island Shelf keeps user-selected `IStorageItem` references in memory; it never deletes source files and discards the collection when the app exits.
- `Platform/Windows`: window placement, fullscreen monitoring, running-window enumeration and Win32 overlay integration.
- `Platform/Windows/CalDavCredentialStore`: internal generic Credential Manager adapter, indexed by a nonempty account GUID and HTTPS origin; available to the account-client factory but not wired into settings.
- `Persistence`: versioned JSON settings in the user's local app data.
- CalDAV account metadata in settings contains only a GUID, display name and collection URL; the Dock exposes local account add/remove and an explicit connection test without event synchronization.
- `Activation`: named mutex and per-user named-pipe activation.

```mermaid
flowchart TD
    User --> DockWindow
    User --> IslandWindow
    DockWindow --> DialogWindow
    DockWindow --> SettingsEditor
    SettingsEditor --> SettingsStore
    App --> SingleInstance
    App --> DockWindow
    App --> IslandWindow
    IslandWindow --> MediaSessionService
    App --> TrayIconService
    IslandWindow --> SystemMetricsService
    DockWindow --> WindowPlacement
    DockWindow --> RunningWindowsService
    DockWindow --> WidgetCatalog
    IslandWindow --> WindowPlacement
    SystemEventListener --> WindowPlacement
    SystemEventListener --> BatteryStatus
    AudioVolumeService --> IslandWindow
    IslandWindow --> BrightnessStatus
    FullscreenMonitor --> DockWindow
    FullscreenMonitor --> IslandWindow
```

## Lifecycle

One process creates the dock and Island windows. A second process sends an activation message and exits. The per-user byte pipe reads until client disconnect or a ninth byte, rejects messages other than `activate`, and bounds each message read to five seconds so a stalled client cannot block later requests indefinitely. Display notifications are coalesced on the UI dispatcher, reposition both overlays and refresh fullscreen suppression; window subclass listeners are removed on shutdown. Media startup is initiated and disposed on the UI thread; a manager request returning after disposal is ignored, but concurrent media callbacks and shutdown need further validation. Core Audio callbacks dispatch volume changes to the UI thread; device changes replace the endpoint subscription, generation checks reject stale notifications, and both callbacks are unregistered at shutdown. Windows system integrations are isolated behind service classes. The current first iteration has not yet generalized every service behind a public interface.

## Planned boundaries

The fullscreen detector is a disposable WinEvent-hook service; it checks DWM frame bounds and suppresses overlays only on the affected monitor. Maximized and borderless test windows were validated on one display; games, video players and multiple monitors still require testing. The current widget catalog is a small built-in registry, not a broad extension system. Notification adapters and package activation remain planned. UI-bound mutations must be dispatched to the WinUI dispatcher; long operations must be cancellable.

The CalDAV client implements the time-bounded `calendar-query` REPORT in [RFC 4791](https://www.rfc-editor.org/rfc/rfc4791#section-7.8), with an inclusive start and exclusive end in whole UTC seconds. The configured collection must be HTTPS without user info, query or fragment; credentials can be supplied in memory, and redirects and cookies are disabled. The client does not follow resource `href` values. It limits a request and response read to 30 seconds, rejects responses over 8 MiB and bounds XML depth and element count; DTDs are prohibited. Non-207 responses, invalid XML and individual resource/property failures are errors rather than empty or partial results. Calendar text is preflighted but not interpreted or saved and may have XML-normalized line endings. The query does not supply a CalDAV timezone, so floating and date-only values are filtered using the server's collection timezone or its choice; future event integration must handle this boundary explicitly. Only an explicit connection test sends a request; it runs credential lookup and query off the UI thread, discards the response after validation and cancels pending network work when its dialog closes. Server compatibility, recurrence expansion and synchronization are still future work.

`CalendarMonthRange` computes the first local instants of the selected Gregorian month and the next month in the display time zone. If midnight is ambiguous, it chooses its first occurrence; a skipped midnight or an unrepresentable padded range fails explicitly. The candidate query extends each end by two days to reduce omissions when the server interprets floating/date-only values in a different time zone. Candidates may include events outside the visible month: future integration must parse and filter them by the actual local calendar dates and event semantics, not present the response as a finished month view. The current range logic does not resolve skipped month boundaries automatically.

The [iCal.NET 5.2.4](https://github.com/ical-org/ical.net/blob/v5.2.4/Ical.Net/CalendarComponents/UniqueComponent.cs) deserializer was evaluated but is not a dependency: its `UniqueComponent` creates missing `UID` and `DTSTAMP` values during deserialization. Any future parser using it must detect missing source properties before that behavior can turn malformed input into fabricated data.

The client runs `ICalendarEventPreflight` on each resource before returning it. It unfolds CRLF or XML-normalized LF lines, checks component nesting and requires exactly one nonempty original UID and one parseable UTC DTSTAMP on every top-level VEVENT, including recurrence overrides; nested alarm properties cannot satisfy these requirements. Data and component depth are bounded. Invalid resources fail the whole query rather than being silently omitted. This is not a complete iCalendar validator or event parser: it does not validate property semantics, parameter meanings, time zones, recurrence or event dates. It accepts a missing final newline and rejects leap-second DTSTAMP values, so compatibility with real providers remains unverified. Any future deserializer must also verify that its interpretation matches the preflight rather than assume that this check guarantees full validity.

`CalDavResource.ReadEventSources` explicitly extracts each top-level VEVENT's original unfolded property names, parameter text and values in source order after preflight. It retains escaping, duplicate non-identity properties and recurrence overrides rather than interpreting them; nested alarm and timezone components are not included in this projection and remain available in the original calendar text. Extraction is limited to 10,000 events and 100,000 direct event properties per resource and fails rather than returning a partial result. The connection test does not invoke this extraction. In particular, [iCal.NET's calendar-level occurrence method](https://github.com/ical-org/ical.net/blob/v5.2.4/Ical.Net/Calendar.cs) applies `OrderedDistinct` based on occurrence start time, so future integration must not use it blindly where different events can start simultaneously.

`ICalendarDateTimeValue.Parse` interprets one extracted DTSTART, DTEND or RECURRENCE-ID, distinguishing DATE, UTC, floating and TZID-based local date-times. It validates VALUE/TZID parameters, decodes their RFC 6868 parameter escapes, and rejects conflicting, malformed or unsupported forms rather than guessing. DATE is represented as midnight with a distinct kind; UTC has `DateTimeKind.Utc`, and all other forms are `Unspecified`. A TZID remains an unresolved identifier: no VTIMEZONE, daylight-saving gap/overlap, recurrence or event-end calculation is applied. Date lists, leap seconds and numeric UTC offsets are unsupported. This internal parser is not called by the connection test or event UI.

`CalDavResource.ReadEventFields` explicitly projects each source VEVENT into original UID and SUMMARY properties and decoded text, UTC DTSTAMP, and optional parsed DTSTART, DTEND, RECURRENCE-ID and DURATION. Text decoding follows iCalendar TEXT escapes, rejects unsupported VALUE types, malformed escapes and unescaped delimiters, and preserves the original properties separately. Parameter parsing is shared and uses RFC 6868 escapes independently of TEXT escaping. Positive event durations preserve nominal calendar days separately from accurate clock time as specified by [RFC 5545](https://www.rfc-editor.org/rfc/rfc5545#section-3.3.6), so `P1D` is not flattened into `PT24H`; week values become seven calendar days. Values exceeding `Int32.MaxValue` calendar days or `TimeSpan` clock precision fail explicitly. DTEND and DURATION cannot coexist, and DATE starts require a day/week duration. Missing DTSTART remains missing rather than inventing an anchor. Duplicate projected fields and malformed projected values fail the entire projection. The original source remains attached, so recurrence, status and other properties are not discarded. Missing optional fields are not replaced with defaults, and events sharing a start time are not merged. This projection does not establish a valid event interval, apply the duration, resolve a TZID, interpret cancellations or expand recurrences; it must not be used directly as a list of appointments. It is not invoked by the connection test or UI, and real provider compatibility is unverified.

`ICalendarEventBaseInterval.Create` separately computes the unexpanded base interval for DATE and UTC DTSTART values. Explicit DTEND is exclusive and must have the same DATE/DATE-TIME value type and be later than DTSTART; otherwise a positive duration is applied. Without DTEND or DURATION, DATE occupies one calendar day, while UTC DATE-TIME is an instant (`IsInstant`), not an empty event to discard. Out-of-range ends and missing DTSTART fail explicitly. Floating and TZID-based date-times, including a local DTEND paired with a UTC start, are rejected until time-zone resolution exists. This calculation neither expands recurrence nor handles cancellation or overrides, and is not connected to the UI or connection test.

The credential adapter uses `CredWriteW`, `CredReadW`, `CredDeleteW` and `CredFree` for generic, local-machine-persistent entries scoped to the current Windows user. It stores a username and UTF-16 password under a Deskbar-prefixed account GUID and SHA-256 fingerprint of the HTTPS origin, never in settings JSON; missing entries are distinct from Windows errors. Collection validation is shared with the client. Hostnames use case-insensitive IDN ASCII normalization, the effective port is included, and IPv6 scope identifiers retain their case; paths do not affect lookup. Different origins require separate credentials and deletion must use the original origin. Entries manually created with the earlier, GUID-only internal adapter are not migrated or deleted; the app had not used that adapter. Temporary managed byte arrays and the write buffer are cleared, but .NET credential strings cannot be reliably erased from memory. The account-client factory uses the same validated collection for lookup and HTTP, fails when credentials are missing, and uses the existing no-redirect handler. The account manager serializes account operations, rolls back a credential if adding metadata fails, and reports a metadata failure after credential deletion so removal can be retried. The two stores are not atomic and crashes can leave partial state. Origin-scoped lookup does not prevent another caller from deliberately reusing the returned credential elsewhere. Tests use synthetic data and fake native and HTTP backends plus a read-only missing-entry probe; actual credential writes, account UI and packaged behavior remain unverified.
