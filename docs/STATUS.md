# Project status

## Current milestone

0.1.0 development shell. The app builds successfully with .NET SDK 10.0.202 and Windows App SDK 1.8.250907003; 453 automated tests pass. Dock densities are 52/60/68 DIP. A latest ten-minute Release idle sample at commit `fb0cf07` measured 1.10% CPU and 164.2 MiB private bytes, exceeding both performance budgets.

## Implemented

- WinUI 3 app skeleton and two topmost overlay windows.
- Dock top/bottom placement, pinned-app picker and local persistence.
- Dock content scrolls horizontally when it exceeds the available width; a narrowed window was tested at 96 DPI, while touch and high-DPI behavior remain unverified.
- Pinned apps can be removed from the Dock context menu after confirmation; cancel and persisted removal were smoke-tested.
- Pinned apps can be moved left or right from the context menu. Reordering, settings round-trip and cancellation of queued operations on Dock close are unit-tested; actual menu interaction, picker/shutdown races and concurrent editing still need interactive validation. A save already being committed can still finish.
- Monitor enumeration and user-selected monitor placement for Dock and Island.
- Window placement constrains edge offsets to the remaining work-area height, including when a window fills a very small work area; position calculations are unit-tested.
- Display, work-area and DPI notifications trigger overlay resizing and repositioning; synthetic display/work-area messages and normal shutdown were tested on one display.
- User-selectable dock density (small/medium/large) and five visual themes.
- Light/dark Island colors and existing Dock favorites/widgets follow the resolved theme; Island text and compact-button colors are checked for at least 4.5:1 contrast against the specified colors and black/white backdrops. Actual rendering and system-theme changes still require interactive validation.
- Open top-level window enumeration and activation from the Dock. Only minimized windows are restored; activation decisions and denial handling are unit-tested with simulated actions, while real maximized/arranged-window activation remains unverified.
- GPU-backed opacity transition for Island expansion/collapse.
- Island expansion and collapse check the Windows animation setting; the animations-enabled path was smoke-tested, while the disabled path still needs interactive validation.
- The compact Island uses a 62-DIP window for its 36-DIP header buttons; visible button height was verified at 96 DPI.
- GSMTC media controls, timer and basic CPU/RAM view. Play/pause, previous/next and changing player capabilities were tested with a local Firefox media session. Disposal guards and a manager request completing after disposal are unit-tested; simultaneous media callbacks and shutdown still need further lifecycle testing.
- The temporary Shelf supports file and folder selection, file/folder drops, opening and removal without deleting originals. File picker, deduplication, mouse navigation and file drag in/out were previously smoke-tested. A folder/file deduplication test uses temporary Windows storage items; the new folder picker, folder drops and touch remain unverified interactively.
- The timer uses monotonic elapsed time and accepts minutes and seconds from one second to 24 hours; input bounds are unit-tested, but the seconds control and short-duration completion still need interactive validation. It supports pause/resume, a completion sound and a five-second Island peek. Paused time remains fixed without periodic countdown updates; pause/resume, stopping and the expiry boundary are unit-tested, but the new controls have not been tested interactively. Visible countdown/Stats updates are rescheduled against the remaining deadline; scheduling calculations are unit-tested, while actual near-deadline UI timing remains unverified. Resume messages re-evaluate a running timer; synthetic resume and elapsed-time edge cases were tested, but actual sleep/resume still needs validation. One-minute timers and peek visibility/expiry were previously tested collapsed and after a borderless fullscreen window on one display.
- Resume handling now refreshes countdown timing plus battery, network, audio, brightness and GSMTC status; synthetic resume smoke passed, physical sleep/resume remains unverified.
- An idle measurement script is available; its short-run, early-exit and full ten-minute paths were tested. A single full run exceeded both CPU and private-memory budgets.
- Configurable clock, CPU, RAM, media and optional battery/network Dock tiles with a picker.
- Dock and Island CPU/RAM readings fail independently and log each error. Simulated failures, pending CPU samples and disabled readings are unit-tested; actual error-state rendering has not been verified interactively.
- Island Stats and the optional network widget use Windows connectivity status and change notifications. Current status and picker availability were smoke-tested; real network changes and packaged behavior remain unverified.
- Island Stats reads the default multimedia output volume/mute state and uses Core Audio notifications for peeks; timer and battery notices take priority. Initial status and native callback ABI were tested without changing system volume; real volume and device changes remain unverified.
- Island Stats reads internal-display brightness from WMI on demand. External/internal unavailable states are explicit; this Desktop returned no internal monitor and showed the unavailable state correctly.
- The clock renders immediately and refreshes on time/settings notifications; when CPU/RAM widgets are disabled, its timer is aligned to the next minute. Notification and schedule tests pass; actual system time and time-zone changes were not applied during testing.
- Island Stats and the optional battery widget read Windows power status on startup and power-status events. Current hardware status and a synthetic notification were smoke-tested; real charge/power changes remain unverified.
- Battery peeks are triggered by charging changes, low/critical status or downward crossings of 20%, 10% and 5%. The first valid reading establishes a baseline; timer peeks take priority, fullscreen defers display, and absent/unknown battery states clear stale notices. Detection and queue ordering are unit-tested; actual hardware changes and visual battery peeks remain unverified.
- Timer, battery, volume, brightness and local notifications use priority ordering; interrupted brightness and notification peeks retain their latest pending value. Queue transitions are unit-tested, while real brightness/volume event behavior remains unverified.
- Single-instance mutex/pipe implementation and persistence tests. Fragmented activation messages, invalid messages and cancellation are covered by isolated stream and pipe tests; a stalled message has a five-second read deadline.
- Settings operations are serialized across store instances in one process, using unique temporary files; each save captures a validated copy before waiting. Dock, widget and pinned-app changes are serialized and become visible in shared settings only after a successful save. Outdated Dock or widget dialog edits are rejected, and error dialogs wait behind an open dialog. Simulated overlapping saves, conflicts, failure and cancellation are unit-tested; actual concurrent UI interactions and queued error presentation remain unverified. Forced termination can leave an orphaned temporary file, and separate processes are not serialized.
- Double-launch smoke passed: the second process forwards activation and exits, without duplicate Dock/Island overlays.
- Optional Windows sign-in startup. The unpackaged Settings flow and isolated registry tests pass; the MSIX startup task is present but has not been tested with a signed installation.
- The Dock listener registers Win+Shift+I and releases it on shutdown or native window destruction. A Windows API test registered, unregistered and re-registered a different shortcut; real Win+Shift+I activation, conflicts and app shutdown remain to be verified interactively.
- The native notification-area tray icon dispatches the returned activate/quit menu selection and requests restoration on `TaskbarCreated`. Menu dispatch and x64 structure layout are unit-tested. A native probe checked icon creation, synthetic double-click, simulated taskbar recovery and disposal without `WM_QUIT`; actual menu interaction, Explorer restart and hidden-overflow behavior still need UI validation.
- Event-driven fullscreen detector using WinEvent hooks and DWM bounds; hides overlays only on the covered monitor.
- A maximized test window left the overlays visible, while a borderless fullscreen test window hid them and closing it restored them on one monitor.
- Unsigned x64 MSIX generation from the centralized application version, with original package tile assets and a CI artifact step. An isolated build at commit `9e2029f` produced and unpacked version `0.1.0.0`; signed installation remains untested.
- Right-click Dock menu for widget, Settings and Windows taskbar settings access; window sizing is DPI-scaled. Opening the Windows taskbar page was smoke-tested without modifying taskbar settings.
- Dock add/quit and Island playback/expand icon buttons have descriptive accessibility names. UI Automation verified the names and playback-state changes; full screen-reader behavior still needs validation.
- Dock dialogs use a separate work-area-bounded window rather than the short overlay.
- The widget picker supports ordering via drag handles and up/down controls. Mouse dragging, checkbox state and dialog cancellation were smoke-tested; touch and saving a dragged order end-to-end remain unverified.
- The Island uses the updated monitor selection without collapsing when settings are saved. Expanded state and timer were smoke-tested on one display; switching between displays still needs validation.
- At 96 DPI, UI Automation confirmed a 40 px Dock button, both right-click dialog actions, dialog cancellation and normal app exit.
- An earlier regression run passed Island sizing, battery/network/volume/brightness status, display/work-area changes, Dock overflow, clock notifications, taskbar settings, a synthetic hotkey message and synthetic resume handling. It did not establish real hotkey activation.
- Dock handles global system notifications while a separate Island listener handles its own DPI changes only. Native hidden-window tests cover synthetic DPI/global-message routing and listener disposal; physical per-monitor DPI changes remain unverified. The latest shared-desktop display smoke could not find the Dock window.
- Activation rechecks the foreground fullscreen state and does not activate or raise suppressed overlays. Per-monitor decisions and activation routing are unit-tested; the extended interactive fullscreen activation test has not yet been run on an isolated desktop.
- The Island includes a Calendar tab with a local WinUI month view, single-date selection and a launcher for `ms-calendar:`. It initially selects today's local date and keeps the selected day across tab switches; clearing the selection is shown explicitly. The month control is created when first opened, and the Island grows for it; it can scroll if the work area is small. Calendar sizing and date formatting are unit-tested, but navigation, selection, rendering and launching the external calendar have not been verified interactively.
- An explicit CalDAV connection test sends a read-only query for the current month using the selected account. It checks component structure and original UID/UTC DTSTAMP on each returned event, but does not fully validate or interpret iCalendar; response data is discarded. Month bounds account for local time-zone offsets, DST and leap years; a padded query requests candidates beyond the visible month to account for server time-zone differences. Mocked HTTP and synthetic time-zone tests cover query shape, bounds, errors, resource limits and cancellation; the UI and real providers remain untested. Complete event parsing, recurrence expansion and caching remain open.
- CalDAV resources can internally extract the unfolded original properties and parameters of each VEVENT, including recurrence fields and overrides, with event/property limits and no partial result on failure. Values are not interpreted; timezone and alarm components remain in the original calendar text. Synthetic tests cover folding, nested components and limits, and the connection test does not invoke extraction.
- An internal parser can interpret individual DTSTART, DTEND and RECURRENCE-ID fields as dates, UTC, floating times or local times with an unresolved TZID. Synthetic tests cover valid and invalid forms and parameters; timezone definitions, date lists and recurrence are not interpreted. The connection test does not use this parser.
- A CalDAV resource can explicitly project each VEVENT into original and decoded UID/summary, UTC timestamp and optional start/end/recurrence-ID/duration fields while retaining the original properties. Durations distinguish nominal calendar days from clock time and are not applied at this projection stage. Synthetic tests cover text escapes, duration boundaries, master/override records, simultaneous events and invalid fields. This projection is not itself a validated event interval or expanded occurrence. Real provider compatibility is unverified.
- A separate internal calculation derives the unexpanded all-day or UTC base interval from DTSTART and DTEND or DURATION. Missing ends default to one calendar day for DATE or an instant for UTC DATE-TIME. Synthetic tests cover exclusive ends, leap days, overflows and invalid or unsupported time forms. Floating and TZID-based times are not resolved, and the calculation does not expand recurrences or process cancellations.
- The Island can explicitly load a selected day's supported non-recurring all-day and UTC events from all configured CalDAV accounts. Cancelled non-recurring events are omitted; recurrence, scheduling messages, local event times, ambiguous/invalid midnight boundaries or an account failure prevent partial results. Results are not cached and are cleared on date, account or relevant view changes. Simulated HTTP, formatting, DST boundaries, errors and cancellation are tested; the UI and real providers have not been tested interactively.
- A Windows Credential Manager adapter stores generic credentials scoped to an account and HTTPS origin without putting passwords in settings JSON. An authenticated-client factory uses the same collection for credential lookup and requests and fails on missing credentials. Synthetic backend and HTTP tests and a read-only native missing-entry probe pass; real writes, real providers and packaged behavior remain unverified.
- The Dock context menu can add and remove local CalDAV accounts and explicitly test a connection. Settings preserve account IDs, names and HTTPS collection URLs; the password uses Windows Credential Manager. Legacy settings load with an empty account list. Simulated tests cover add/remove, rollback, partial failures, concurrency and shutdown, but real credential writes and account UI have not been tested interactively. The two stores are not atomic, and synchronization is not implemented.
- Offline Diagnostics and About dialogs expose local version/log/license data without telemetry or update checks.

## Open

- Extend the limited on-demand day view to support recurring events, local event time zones, synchronization and offline states. The editing scope and provider compatibility still need definition and validation.
- Validate tray menu interaction and icon restoration after an actual Explorer restart; validate fullscreen activation, live theme changes and physical per-window DPI handling interactively.
- Validate the actual global hotkey, registration conflicts and shutdown with a real interactive Windows session; synthetic `WM_HOTKEY` does not prove registration or activation.
- Visually validate fullscreen classification with games, video players and maximized windows.
- Restore/build/test on a clean Windows SDK and Windows App SDK toolchain in CI.
- GitHub Actions runs for recent feature-branch pushes were still queued when checked on 2026-11-27; no successful clean-runner result has been confirmed.
- Optimize and profile memory; current WinUI idle sample is over budget.
- Sign and install the MSIX on a clean Windows 11 machine using the externally managed PFX/thumbprint script; actual certificate trust remains open.
- The tag-driven GitHub Release workflow passes local `actionlint`; its secret validation was exercised with synthetic data. It still requires external PFX secrets and a real GitHub release/signing validation.
- The signing script passes PFX passwords as SignTool process arguments, which may be exposed by local process-inspection tools; address this before production signing. Build and release workflows include a fake-SignTool probe for arguments, version validation and simulated failures; this is not real signing and a GitHub run with the probe is not yet confirmed.
- Validate real monitor hot-plug and DPI changes; add a broader widget registry.
- Verify startup/idle budgets with measurements.

## Known limitations

- Not yet release-tested; only single performance observations are available, not a benchmark series.
- Physical monitor hot-plug and DPI changes have not yet been validated.
- Dock sizing and dialogs still need visual testing on high-DPI and mixed-DPI monitors.
- A complete keyboard and screen-reader accessibility review remains open.
- Compact Island sizing has not been validated on high-DPI and mixed-DPI monitors.
- Settings currently cover edge, monitor, size, theme, enabled widgets and optional autostart; further preferences are not implemented.
- No broad widget catalog or trusted/signed MSIX release package.
- Fullscreen classification still needs testing with games, video players and multiple monitors.
- A new fullscreen resize regression could not run because its test window could not obtain foreground on the shared desktop; filtering and coalescing were verified by unit tests and a nonintrusive dispatcher probe, but actual resize behavior still needs interactive validation.
- Foreground location checks now dispatch to the WinUI UI queue, preventing WinEvent callbacks from starting a DispatcherTimer on an arbitrary thread. A repeated interactive fullscreen run could not keep its test window foreground, so fullscreen hide/restore remains unverified in this shared desktop session.
- The timer does not wake a sleeping computer; its expiry after resume has not been validated.
- A later countdown regression run passed the collapsed completion and peek checks but was interrupted during the fullscreen phase when another app took foreground; the earlier fullscreen countdown smoke test passed.
- Battery refresh follows Windows power-status notifications, which need not occur for each one-percent change; actual battery and charger changes remain unverified.
- Network status is Windows' connectivity assessment, not a connectivity guarantee; physical network transitions and packaged behavior remain unverified.
- Volume and output-device change notifications and packaged audio behavior need real-world validation; Deskbar does not suppress the Windows volume OSD.
- Brightness availability depends on WMI support for an internal display; external-monitor control is unavailable and brightness changes are not polled continuously.
- An audio/status smoke run timed out during shutdown and another lost the Stats control; a subsequent full run and five isolated startup/shutdown cycles passed. The intermittent interactive-test failures need further investigation.
- Shelf entries are temporary and do not survive app exit; the folder picker, folder drag-and-drop and touch have not been tested interactively.
