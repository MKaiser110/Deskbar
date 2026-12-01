# Changelog

All notable changes to Deskbar are documented here.

## [Unreleased]

### Changed
- Calendar times in a repeated local hour show their UTC offset, distinguishing the two occurrences after a clock change.
- Calendar day loading identifies the failing account for common connection, credential and calendar-data errors without showing server error details.
- CalDAV account setup and connection-test messages now point to the available Island day view.
- Calendar day results are ordered across accounts with all-day events first, followed by timed events by start instant.

### Added
- Monthly UTC timed CalDAV recurrence supports `BYDAY` weekdays/ordinals, positive/negative `BYMONTHDAY` and `BYSETPOS`; yearly timed recurrence supports `BYDAY` weekdays/ordinals, `BYMONTH`, positive/negative `BYMONTHDAY` and `BYSETPOS`. Yearly ordinals use year scope without `BYMONTH` and month scope with it; selectors intersect, positions are applied after filtering, duplicates collapse, and missing dates do not consume `COUNT`.
- Daily, weekly, monthly and yearly UTC timed CalDAV recurrence, including weekly `BYDAY` weekday lists, with `INTERVAL`, `COUNT` or inclusive UTC `UNTIL`, plus exact UTC `RDATE`/`EXDATE` values.
- Live grouped Dock buttons for unpinned running apps, with activation menus for apps that have multiple open windows.
- Yearly all-day series support positive and negative `BYSETPOS` positions across each year's selected dates.
- Monthly all-day series support positive and negative `BYSETPOS` selectors applied after `BYDAY`/`BYMONTHDAY` filtering.
- Yearly all-day series support weekday lists and ordinal `BYDAY` values ranked within the year or each selected `BYMONTH`, including intersections with `BYMONTHDAY`.
- Yearly all-day series support positive and negative `BYMONTHDAY` selections, optionally intersected with `BYMONTH`.
- Monthly all-day series can combine `BYMONTHDAY` and `BYDAY`; only dates matching both selectors are included.
- Monthly all-day series support weekday and ordinal `BYDAY` selections, including negative ordinals such as `-1FR`; overlapping selectors are deduplicated.
- Yearly all-day series can select multiple `BYMONTH` values while keeping the DTSTART day; missing dates are skipped without consuming `COUNT`.
- Monthly all-day series can select multiple positive or negative `BYMONTHDAY` values; nonexistent dates are skipped without consuming `COUNT`.
- All-day yearly calendar series use the month and day from `DTSTART`; non-leap years skip February 29 and do not consume `COUNT`.
- All-day monthly calendar series recur on the day of month from `DTSTART`; months without that date are skipped and do not consume `COUNT`.
- All-day weekly calendar series accept `BYDAY` weekday lists that include the `DTSTART` weekday; ordinal values and custom `WKST` remain unsupported.
- Without `BYDAY`, all-day weekly calendar series recur on the `DTSTART` weekday; weekly series also support `INTERVAL`, `COUNT`, inclusive `UNTIL`, and date-only `RDATE`/`EXDATE`.
- All-day daily calendar series support `RDATE;VALUE=DATE` additions, deduplicated against rule occurrences and filtered by `EXDATE`.
- All-day daily calendar series support `EXDATE;VALUE=DATE` exclusions, including multiple dates and properties.
- All-day daily calendar series can end on an inclusive `UNTIL` date instead of using `COUNT`.
- On-demand calendar loading supports all-day daily recurrence with optional `INTERVAL` and `COUNT`; other series rules and exceptions remain unsupported.
- The Island day view displays an event's optional iCalendar location as text.
- On-demand calendar loading supports non-recurring floating local event times using the display time zone, with explicit handling of daylight-saving transitions.
- Explicit, cancellable Island day loading from configured CalDAV accounts for supported all-day and UTC events; unsupported data and account errors prevent partial results.
- Internal, cancellable CalDAV day query filters supported non-recurring all-day and UTC events using local-day boundaries; unsupported event forms fail explicitly.

### Fixed
- Serialize media-session startup, snapshot publication and event unsubscription against concurrent callbacks and shutdown.
- `COUNT` excludes selector matches before `DTSTART` consistently across later monthly and yearly recurrence periods.
- Internal all-day and UTC base-interval calculation from iCalendar start, end and duration fields; recurrence and local-time resolution remain pending.
- Internal iCalendar event-duration parsing preserves calendar days separately from elapsed clock time and rejects conflicting end/duration fields.
- Internal decoding of iCalendar UID and SUMMARY text escapes while retaining their original source properties.
- Internal projection of CalDAV event identity, original summary and individual date/time fields; recurrence and event display remain unimplemented.
- Internal iCalendar single date/time parsing distinguishes all-day, UTC, floating and unresolved TZID values without guessing time zones.
- Bounded extraction of original iCalendar event properties and parameters from CalDAV resources; recurrence and complete event interpretation remain unimplemented.
- On-demand CalDAV account connection test with cancellable, bounded month query and explicit error states; appointments are not displayed or cached.
- Add and remove local CalDAV accounts from the Dock context menu; credentials are stored separately in Windows Credential Manager. Event sync is not yet available.
- Backward-compatible CalDAV account metadata in settings, with validated HTTPS collection URLs and no password fields; account setup is not yet exposed.
- Internal authenticated CalDAV-client factory that retrieves origin-scoped account credentials and fails explicitly when they are missing.
- Internal Windows Credential Manager adapter for per-account CalDAV credentials; account setup and UI integration are not yet implemented.
- Preflight CalDAV iCalendar component structure and event UID/UTC DTSTAMP before returning raw resources; event interpretation remains unimplemented.
- Time-zone-aware month boundaries and a padded CalDAV candidate query, including DST and leap-year tests; not yet connected to the UI.
- Internal, read-only CalDAV calendar-query client with bounded responses and strict multistatus validation; not yet connected to the UI.
- Select a date in the Island month view; the selection remains when switching tabs.
- Local, navigable Island month view with an explicit notice that appointments and CalDAV are not yet available.
- Set Island countdowns in minutes and seconds, including durations shorter than one minute.
- Select a folder directly for the temporary Island Shelf using the Windows folder picker.
- Pause and resume the Island countdown while preserving the remaining time.
- Move pinned Dock apps left or right from their context menu and persist their order.
- Offline "Über Deskbar" dialog with SemVer, MIT license and source acknowledgments.
- Local diagnostics dialog with app version, runtime, Windows build, process architecture and log path; no telemetry or uploads.
- Event-driven WMI brightness status with a low-priority Island HUD and no continuous brightness polling.
- Local Deskbar activation/app-status peeks using the existing priority queue; foreign notification-center posts are not collected.
- Calendar Island tab that shows the local date and opens the Windows Calendar app; no fabricated appointments or account data.
- System theme preference for the Dock and Island, reapplied on Windows theme-setting changes.
- Settings switches for enabling the system tray and Win+Shift+I global activation at startup.
- Native notification-area tray icon with activate and quit actions.
- Tag-driven GitHub Release workflow for version validation, tests, external PFX signing and x64 MSIX publication.
- External MSIX signing script for PFX or installed-certificate thumbprint, SHA-256 signing and package verification.
- Island Stats WMI display-brightness status for internal monitors, with explicit unavailable state.
- Island Stats endpoint-volume status and event-driven volume/mute peeks for the default multimedia output device.
- Event-driven Windows connectivity status in Island Stats and an optional Dock network widget.
- Battery peeks for charging changes and low-battery thresholds, queued behind timer notices and deferred during fullscreen.
- A brief Island timer-completion peek, deferred while fullscreen hides the Island.
- Open Windows taskbar settings from the Dock context menu; auto-hide remains an explicit Windows setting.
- Previous/next track controls in the Island Media tab, enabled according to the active media session's capabilities.
- Optional battery widget and Island Stats battery status, updated on Windows power-status notifications.
- Temporary Island Shelf with file selection, file/folder drag-and-drop, opening and safe removal of references.
- Event-driven overlay repositioning for display, work-area and DPI changes, including fullscreen-state refresh.
- Widget-picker drag handles for reordering, with the destination shown while dragging; up/down controls remain available.
- Opt-in Windows sign-in startup: a per-user Run entry for unpackaged builds and a disabled-by-default MSIX startup task.
- Right-click removal of pinned apps, with confirmation and without uninstalling the app.
- Widget ordering through selection and up/down controls in the widget picker, persisted across restarts.
- Initial WinUI 3 and .NET 10 x64 application shell.
- Topmost dock and Island overlay windows with top/bottom dock placement.
- Local pinned-app persistence and ShellExecute launch.
- Basic GSMTC media controls, countdown timer and CPU/RAM metrics.
- User-configurable dock tiles for clock, CPU, memory and current media.
- Event-driven fullscreen suppression and lifecycle cleanup for media/overlay services.
- Monitor selection for Dock and Island positioning.
- Dock size and theme selection with Mica-backed overlay surfaces.
- Enumeration and activation of open top-level application windows.
- Composition-based Island expansion/collapse fade.
- Single-instance activation pipe and settings validation tests.
- Initial build and architecture documentation.
- Unsigned x64 MSIX packaging with versioned manifest and CI artifact upload.
- Right-click Dock context menu for widget customization and Settings, opened from all Dock content.

### Changed
- Settings schema advances to version 2; version 1 loads without modifying the file until the next successful save.
- Scope internal CalDAV credential lookup to the account GUID and normalized HTTPS origin; changing the origin requires a separate credential.
- Run the synthetic signing-script probe in build and release workflows, including failure handling checks.
- Bring both overlays to the topmost position after hotkey, tray or second-process activation.
- Replaced duplicate Dock/Island system subclasses with one shared Dock system listener for display, clock, power and resume notifications.
- Reduced Dock densities to taskbar-like heights: 52 DIP small, 60 DIP medium and 68 DIP large.
- Extracted Mixed-DPI monitor sizing and work-area position calculations into unit-tested helpers.
- Refresh battery, network, audio, brightness and media status immediately after Windows resume notifications.
- Settings retain tray-icon and Win+Shift+I choices across restarts; startup behavior is documented as restart-required.
- Recorded the latest ten-minute idle measurement: 1.10% CPU and 164.2 MiB private bytes after tray/hotkey integration.
- Documented and maintained the stable UI Automation regression suite for sizing, status, display changes, overflow, clock, taskbar settings, hotkey and resume.
- Coalesce foreground-window location events for fullscreen detection and ignore unrelated windows.
- Provide descriptive accessibility names for the Dock's add/quit buttons and the Island's playback/expand buttons; the playback name follows the current state.
- Refresh a clock-only Dock at minute boundaries and on Windows time/settings notifications instead of every two seconds.
- Add a repeatable idle measurement script that reports early application exit instead of an incomplete result.
- Respect the Windows animation setting when expanding or collapsing the Island.
- Add an interactive fullscreen smoke test covering maximized, borderless fullscreen and restoration behavior.
- Extend the interactive countdown smoke test to cover expiry during fullscreen suppression and overlay restoration.
- Countdown completion uses the Windows information sound; a collapsed or fullscreen-suppressed Island schedules the completion instead of refreshing every second.

### Fixed
- Reject outdated Dock and widget dialogs instead of overwriting newer edits, and defer error dialogs while another dialog is open.
- Serialize Dock, widget and pinned-app edits, publishing each only after its settings save succeeds.
- Save a validated settings snapshot so later edits cannot alter an already queued write.
- Keep the working CPU or RAM reading visible if the other system metric fails, and log each failure separately.
- Cancel queued pinned-app operations when the Dock closes and ignore picker or confirmation results received after shutdown.
- Schedule visible countdowns and Stats refreshes against the remaining countdown deadline, including after delayed ticks.
- Reject media operations after disposal and discard a pending media-manager result when shutdown has already completed.
- Preserve maximized and arranged window layouts when activating running applications from the Dock; only minimized windows are restored.
- Read fragmented single-instance activation messages completely, reject malformed messages and bound stalled pipe reads.
- Derive the default signing package path from the central version and allow thumbprint signing from either Windows certificate store.
- Validate release signing secrets inside the runner rather than in unsupported GitHub Actions `if` expressions.
- Preserve pending brightness and local notification peeks when higher-priority peeks interrupt them, and clear stale brightness peeks when brightness becomes unavailable.
- Serialize settings operations across store instances, use unique temporary files, and preserve the original save error if cleanup also fails.
- Clamp Dock and Island edge offsets to the available work area on very small displays.
- Listen for the Island window's own DPI changes without duplicating Dock-wide system notifications.
- Apply readable light/dark Island colors and update existing Dock favorites and widgets when the resolved theme changes.
- Recheck foreground fullscreen state during activation and avoid showing or raising overlays on the covered monitor; queued fullscreen updates also use the current foreground state.
- Dispatch the selected tray-menu command, use the complete Windows tray-icon structure, and attempt to restore the icon after a taskbar restart without ending the UI message loop.
- Use the correct Windows hotkey ID and native parameter types when unregistering the global shortcut, including during window destruction.
- Clean temporary settings files after failed/ canceled writes and report invalid JSON without replacing the original.
- Dispose a second instance after forwarding activation and cancel pipe-listener delays cleanly on shutdown.
- Dispatch foreground/location fullscreen checks through the WinUI UI queue instead of touching the timer from WinEvent callbacks.
- Keep Deskbar shutdown successful when Windows reports that a previously registered global hotkey is already absent.
- Recheck and reschedule a running countdown after Windows resume notifications.
- Keep Dock controls accessible through horizontal scrolling when content exceeds the available width.
- Give the compact Island enough height for its 36-DIP buttons instead of clipping them.
- Report rejected media commands and avoid showing stale metadata after an overlapping session refresh.
- Show CPU usage as pending until two valid samples are available rather than reporting a fabricated initial 0%.
- Keep the Island open while moving from its header into the expanded controls, and keep Shelf available when the pointer leaves it.
- Keep countdown timing independent of system clock adjustments, display durations longer than an hour correctly, and handle expiry while the Island is suppressed.
- Scale the bottom Dock's edge offset with the window DPI.
- Scale Dock and Island window sizes from DIPs to physical pixels to prevent clipping on high-DPI displays.
- Recalculate overlay client areas after removing their window frames so Dock contents are not vertically clipped.
- Keep the Island's expanded state and selected monitor when Dock settings are saved.
- Show Dock dialogs in a separate, screen-sized host rather than clipping them inside the short overlay.

### Removed
- None.
