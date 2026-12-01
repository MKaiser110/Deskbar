# Deskbar

Deskbar is a native Windows 11 x64 desktop dock and compact media/system island. It is an independent implementation; it does not include Lumabar or Atoll source code or assets.

## Status

- 🚧 Dock overlay with top/bottom placement, monitor selection, three sizes and five visual themes
- 🚧 Horizontal Dock scrolling when favorites and widgets exceed the available width
- 🚧 Widget tiles (clock, CPU, RAM, media, optional battery and network) and a picker to enable, disable and reorder them
- 🚧 Add and reorder pinned app launchers; clicking activates a matching open window or launches the app
- 🚧 Show unpinned running apps as grouped Dock buttons; selecting a group with multiple windows opens a window menu
- 🚧 Track visible top-level windows from Windows accessibility events; restore only minimized windows when activating
- 🚧 Single-instance activation: a second launch forwards activation and exits without duplicate overlays; fragmented pipe messages are handled and stalled reads are bounded
- 🚧 Compact island with media playback and track controls, pausable timer, temporary file/folder Shelf, basic CPU/RAM/battery/network/volume display and an expansion fade that respects Windows animation settings; media calls after disposal are rejected
- 🚧 Default multimedia output volume/mute peeks; live changes and device switching still need validation
- 🚧 Internal-display brightness status in Island Stats via WMI (brightness is read but never changed)
- 🚧 Temporary Island Shelf for files and folders, with drag-and-drop and file selection
- 🚧 Local month view with date selection and on-demand display of supported CalDAV events; interactive validation pending
- 🚧 CalDAV account setup and connection test; day loading supports all-day daily, weekly, monthly and yearly series with weekly/monthly/yearly `BYDAY`, monthly/yearly `BYSETPOS`, monthly/yearly `BYMONTHDAY`, yearly `BYMONTH`, `INTERVAL`, `COUNT` or `UNTIL`, and date additions/exclusions; shows optional locations and identifies the account for common query failures
- 🚧 Daily, weekly, monthly and yearly UTC timed series, including weekly `BYDAY` weekdays, monthly `BYDAY` weekdays/ordinals, yearly `BYDAY` weekdays/ordinals, monthly/yearly `BYSETPOS`, positive/negative `BYMONTHDAY` and yearly `BYMONTH`, with `INTERVAL`, `COUNT` or inclusive UTC `UNTIL`, plus exact UTC `RDATE`/`EXDATE` additions and exclusions
- ⏳ Full monthly calendar with visible appointments and CalDAV synchronization
- 🚧 Fullscreen suppression (maximized and borderless test windows validated; games and multi-monitor behavior pending)
- 🚧 Widget picker for six widget types; expanded catalog remains planned
- 🚧 Unsigned x64 MSIX build and CI artifact (0.1.0 package built and unpacked; signing/installation/release automation still planned)
- 🚧 Tag-driven GitHub Release workflow (awaiting external PFX secrets and trusted signing validation)
- 🚧 Optional sign-in startup (unpackaged flow tested; signed MSIX startup validation pending)
- 🚧 Global `Win+Shift+I` activation shortcut (registration and synthetic activation pending smoke validation)
- 🚧 Native notification-area tray icon with activate and quit actions and taskbar-restart recovery (interactive validation pending)
- 🚧 Configurable startup behavior for the tray icon and Win+Shift+I shortcut
- 🚧 Display, work-area and DPI change handling (synthetic notification smoke-tested; real multi-monitor and DPI changes pending)
- 🚧 Descriptive accessibility names for the Dock's icon buttons and compact Island controls (screen-reader workflow not yet validated)
- 🚧 Offline Diagnostics and About dialogs

This is an early development build. The app builds and 868 automated tests pass, including Windows hotkey and window-message tests; process startup smoke tests succeeded previously. The Dock uses taskbar-like densities of 52/60/68 DIP. The latest ten-minute idle sample measured 1.10% CPU and 164.2 MiB private memory, exceeding both budgets. Visual behavior on varied monitors and packaged installation are not yet release-verified.

## Requirements

- Windows 11 x64, build 22631 or later
- .NET 10 SDK
- Windows App SDK 1.8.250907003
- Windows App Runtime 1.8 x64 for unpackaged execution
- Visual Studio Build Tools with Windows SDK 10.0.26100.0

## Build and run

From PowerShell:

```powershell
dotnet restore .\Deskbar.sln
dotnet build .\Deskbar.sln -c Debug -p:Platform=x64
dotnet test .\Deskbar.sln -c Debug -p:Platform=x64
dotnet run --project .\src\Deskbar.App\Deskbar.App.csproj -c Debug -p:Platform=x64
```

The normal app run is unpackaged for development. Build an unsigned x64 MSIX with:

```powershell
.\scripts\package-msix.ps1
```

The package is written under `artifacts\msix`. Its four-part package version is derived from the central SemVer version in `Directory.Build.props`. Unsigned packages are for CI inspection only; Windows requires a trusted signing certificate to install a sideloaded MSIX. Never commit signing certificates or passwords.

To sign an externally managed package, provide a local PFX and password from an environment variable:

```powershell
$securePassword = Read-Host -Prompt 'PFX password' -AsSecureString
$passwordPointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($securePassword)
$env:DESKBAR_PFX_PASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($passwordPointer)
[Runtime.InteropServices.Marshal]::ZeroFreeBSTR($passwordPointer)
.\scripts\sign-msix.ps1 -PfxPath 'C:\outside\Deskbar-signing.pfx'
```

Alternatively, install the trusted certificate in the Windows local-machine certificate store and pass its SHA-1 thumbprint:

```powershell
.\scripts\sign-msix.ps1 -CertificateThumbprint '<thumbprint>'
```

For a certificate in the current-user store, add `-CertificateStoreLocation CurrentUser`. The signing script never writes a certificate or password to the repository, but PFX signing passes the password to SignTool as a process argument that local process-inspection tools may expose. Use a trusted machine. SignTool and a trusted certificate remain external release prerequisites.

## Use

Use **+** to add an `.exe`, `.lnk` or `.url` favorite. Clicking a favorite activates a matching open window when detected, or launches the app otherwise; right-click it to move it left or right, or select **App aus Dock entfernen** to unpin it without uninstalling it. Open unpinned apps appear as grouped buttons in the Dock; click a single-window group to activate it, or choose a window from the menu when several are open. **Fenster** remains available for the full list of activatable top-level windows. The Island button exposes media-session controls, a local countdown timer, basic CPU/RAM metrics and **Shelf**. The Media tab provides previous/next track controls; unavailable player commands are disabled. Drop files or folders onto Shelf, use **Hinzufügen** for files or **Ordner** for a folder; select an item to open or remove it, or drag it to another app. Shelf retains references only until Deskbar exits and stays open while selected so files can be dragged to it. Removing an entry does not delete the original. The Timer tab accepts minutes and seconds from one second to 24 hours (seconds must be 0–59) and supports **Pausieren**, **Fortsetzen** and **Timer stoppen**; the paused remaining time is retained until resumed or stopped. A completed timer briefly appears in the Island and plays the Windows information sound when enabled in system settings; it does not wake a sleeping PC. The next update is scheduled against the remaining countdown time, though Windows scheduling can delay it. When fullscreen suppresses the Island, the visual notice appears after fullscreen ends. In **Kalender**, select a day and choose **Termine laden** to query all configured CalDAV accounts; choose **Abbrechen** to cancel. Non-recurring all-day, UTC and floating local events are supported; floating events use the Windows local time zone. If any account returns unsupported data or fails, no partial list is shown. Results are not cached, and navigation, display and provider compatibility have not been verified interactively. Right-click the Dock for quick access to widget customization and Settings. In the widget picker, drag the grip to reorder widgets, or select a row and use **Nach oben** or **Nach unten**; save to apply the changes. Dock dialogs open in a separate window so their controls fit on screen. Dock edge, monitor, size, theme, optional tray icon, optional Win+Shift+I activation and sign-in startup can be changed in Settings; tray/hotkey choices apply after the next start. The selected monitor also applies to the Island. Use **×** to exit.

The day view also supports all-day daily, weekly, monthly and yearly series. A weekly rule defaults to the weekday of `DTSTART`; optional weekly `BYDAY` lists may select multiple weekdays but must include the `DTSTART` weekday. Monthly rules use the day from `DTSTART` unless `BYMONTHDAY` selects positive/negative month days or `BYDAY` selects weekdays; monthly `BYDAY` accepts weekday lists (all matching weekdays) and ordinals such as `1MO` or `-1FR`. If both `BYMONTHDAY` and `BYDAY` are present, occurrences must match both; the selected dates must include `DTSTART`. Monthly `BYSETPOS` selects positive/negative positions (-31 through -1 or 1 through 31) from the dates remaining after `BYDAY`/`BYMONTHDAY` filtering, requires at least one of those selectors, and must select `DTSTART`. Dates absent from a month are skipped, not clamped, and do not consume `COUNT`; overlapping selectors are deduplicated. Yearly rules support `BYDAY` weekday lists and ordinal selectors: without `BYMONTH`, ordinals are ranked within the year; with `BYMONTH`, ordinals are ranked within each selected month. Yearly `BYDAY`, `BYMONTHDAY` and `BYMONTH` intersect when present together, and `DTSTART` must satisfy each selector. Yearly `BYMONTHDAY` selects positive/negative month days in every month unless `BYMONTH` narrows the months. Yearly `BYSETPOS` selects positive/negative positions (-366 through -1 or 1 through 366) from the sorted dates remaining after yearly selectors, requires `BYDAY`, `BYMONTHDAY` or `BYMONTH`, and must select `DTSTART`. Missing dates are skipped without consuming `COUNT`, and duplicate dates are emitted once. Without yearly selectors, rules retain the `DTSTART` month/day; February 29 is skipped in non-leap years. All four frequencies accept optional `INTERVAL`, either `COUNT` or an inclusive `UNTIL` date, plus `RDATE;VALUE=DATE` additions and `EXDATE;VALUE=DATE` exclusions. Ordinal `BYDAY` values for weekly rules, `BYSETPOS` outside monthly/yearly rules, custom `WKST`, other rule parts and recurrence overrides are not supported; overlapping occurrences show their own start dates.

Timed recurrence is supported only for UTC `FREQ=DAILY`, `FREQ=WEEKLY`, `FREQ=MONTHLY` and `FREQ=YEARLY` rules. Weekly rules without `BYDAY` use the weekday and time from `DTSTART`; optional weekly `BYDAY` lists support weekdays but not ordinals, use Monday as the default week start, and must include the `DTSTART` weekday. Monthly rules use the day and time from `DTSTART` unless `BYDAY` or `BYMONTHDAY` selects matching month dates; monthly `BYDAY` supports weekdays and ordinals, `BYMONTHDAY` supports positive/negative day numbers, and both selectors intersect when present. Monthly `BYSETPOS` selects positive/negative positions from the sorted dates remaining after `BYDAY`/`BYMONTHDAY` filtering and requires at least one of those selectors. Yearly rules use the month, day and time from `DTSTART` unless `BYDAY`, `BYMONTH` or `BYMONTHDAY` selects dates. Yearly `BYDAY` supports weekday lists across the year; ordinals are ranked within the year without `BYMONTH` and within each selected month with `BYMONTH`. `BYMONTH` alone retains the `DTSTART` day, `BYMONTHDAY` applies in every month unless `BYMONTH` narrows the months, and `BYDAY` and `BYMONTHDAY` intersect when both are present. Yearly `BYSETPOS` selects positive/negative positions across the sorted yearly candidate dates and requires `BYDAY`, `BYMONTHDAY` or `BYMONTH`. DTSTART must satisfy every selector, including the selected position; dates absent from the calendar month are skipped without consuming `COUNT`, and overlapping selections are deduplicated. Monthly positions range from -31 through -1 or 1 through 31; yearly positions range from -366 through -1 or 1 through 366. All supported frequencies preserve the event duration and accept `INTERVAL`, either `COUNT` or an inclusive UTC date-time `UNTIL`, and exact UTC `RDATE;VALUE=DATE-TIME`/`EXDATE;VALUE=DATE-TIME` values. Duplicate additions are collapsed, and exclusions do not extend `COUNT`. Other timed selectors, floating or TZID recurrence, and recurrence overrides remain unsupported.

Deskbar does not change Windows taskbar settings. To use an edge dock alongside a hidden taskbar, open **Windows-Taskleisteneinstellungen...** from the Dock context menu and enable taskbar auto-hide in Windows Settings.

Use **CalDAV-Konten...** in the Dock context menu to add or remove a local account with a known HTTPS collection URL. The password is stored in Windows Credential Manager, not settings JSON; the name and URL are stored as plaintext metadata. Selecting an account and choosing **Verbindung testen** sends credentials and a read-only query for the current month; returned calendar data is processed in memory but not displayed or cached. Adding an account alone does not connect. Neither operation modifies the remote calendar. To change credentials, remove and re-add the account. This UI, actual credential writes and real providers have not yet been validated.

Island Stats displays the volume and mute state of the default multimedia output device. Changes briefly appear as peeks; timer and battery notices take priority, and volume peeks are discarded while fullscreen is active. Deskbar does not change the volume or suppress the Windows volume OSD.

## Data and privacy

Dock preferences and CalDAV account metadata are stored in `%LOCALAPPDATA%\Deskbar\settings.json`. Pinned app paths are kept locally. CalDAV passwords use Windows Credential Manager. The connection test and explicit day loading send on-demand read-only requests to configured servers; no event cache, telemetry or automatic synchronization is implemented.

## Known limitations

- Current UI is an early functional shell, not feature parity with Lumabar or Atoll.
- Fullscreen classification was tested with maximized and borderless test windows, but not yet with games, video players or multiple monitors.
- Island behavior with Windows animations disabled has not yet been tested interactively.
- Battery peeks have not yet been validated using real charge or power-source changes.
- The calendar view, day loading, Windows Calendar launcher, real providers, account UI and credential writes have not been validated interactively.
- Timed recurrence is limited to UTC `FREQ=DAILY`, `FREQ=WEEKLY`, `FREQ=MONTHLY` and `FREQ=YEARLY`; monthly rules may use weekday/ordinal `BYDAY`, positive/negative `BYMONTHDAY` and `BYSETPOS`; yearly rules may use weekday/ordinal `BYDAY`, `BYMONTH`, positive/negative `BYMONTHDAY` and `BYSETPOS`. Yearly ordinals use year scope without `BYMONTH` and month scope with it; `BYDAY` and `BYMONTHDAY` intersect when combined, and `BYSETPOS` is applied after selector filtering. Unselected monthly/yearly rules use DTSTART's date and skip periods without it. Weekly `BYDAY` supports weekday lists that include the `DTSTART` weekday, with Monday as the default week start. Supported frequencies accept `INTERVAL`, either `COUNT` or inclusive UTC `UNTIL`, and UTC `RDATE`/`EXDATE`. Other timed selectors, `BYDAY` for daily rules, ordinal `BYDAY` for weekly rules, custom `WKST`, floating or TZID recurrence and recurrence overrides remain unsupported. All-day series support the documented daily/weekly/monthly/yearly subset; `EXRULE`, date lists without a supported rule, scheduling messages, TZID events and skipped floating times remain unsupported. One unsupported result fails the entire day load.
- Running-app buttons follow visible titled top-level windows, not every background process; native window-event behavior, grouping and activation still need interactive validation. Windows may deny foreground activation.
- The widget picker currently exposes only clock, CPU, RAM, media, battery and network; external notification integration is not implemented. Drag ordering has been tested with a mouse, not touch.
- Tray menu actions, real global-hotkey activation and activation during fullscreen suppression still need interactive validation. System-theme switching and rendered contrast also need visual validation.
- Network status is Windows' connectivity assessment, not an actual connectivity test; live network transitions and packaged behavior remain unverified.
- Real volume/mute changes, output-device switching and packaged audio behavior remain unverified.
- Timer resume handling was tested with synthetic Windows messages; actual sleep/resume remains unverified.
- Dock overflow scrolling was tested at 96 DPI via UI Automation; touch and high-DPI behavior still need validation.
- Windows Media Session access depends on the active player's GSMTC support.
- Global suppression/replacement of the Windows volume OSD is not supported.
- MSIX creation is configured, but signed installation, certificate management and release automation are pending.

## License and acknowledgments

Deskbar's original code is MIT-licensed; see [LICENSE](LICENSE). Lumabar is commercial proprietary software and its public repository contains release builds, not source. Atoll is GPL-3.0-or-later. Deskbar is an independent implementation and does not copy their code or assets. They are acknowledged as behavioral/design references:

- [Lumabar](https://github.com/Acadbek/lumabar)
- [Atoll](https://github.com/Ebullioscopic/Atoll)
