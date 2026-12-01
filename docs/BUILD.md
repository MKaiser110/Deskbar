# Build and run

## Prerequisites

- Windows 11 x64, build 22631 or later
- .NET 10 SDK
- Windows App SDK 1.8.250907003
- Windows SDK 10.0.26100.0

## Commands

```powershell
dotnet restore .\Deskbar.sln
dotnet build .\Deskbar.sln -c Debug -p:Platform=x64
dotnet test .\Deskbar.sln -c Debug -p:Platform=x64
dotnet run --project .\src\Deskbar.App\Deskbar.App.csproj -c Debug -p:Platform=x64
```

The development run is unpackaged. Unsigned MSIX generation is available through the script below; signing and clean-machine installation verification are still pending. NuGet packages are centrally pinned and `RestorePackagesWithLockFile` generates package lockfiles during restore.

On an isolated desktop, manually verify the Calendar tab by navigating between months and years, selecting and clearing a day, collapsing and reopening the Island, changing tabs and resizing to a small work area. With a separately authorized test provider or isolated trusted mock, verify on-demand day loading, cancellation, account changes, supported all-day/UTC/floating events, multiline locations, daily, weekly, monthly and yearly all-day series (including weekly and monthly `BYDAY` weekday/ordinal lists, monthly `BYSETPOS` positive/negative positions after filtering, positive/negative monthly `BYMONTHDAY` and their intersection, yearly weekday/ordinal `BYDAY`, yearly `BYSETPOS` positive/negative positions across the selected yearly dates, positive/negative `BYMONTHDAY` with and without `BYMONTH` and their intersections, skipped month/year dates, `INTERVAL`, `COUNT` or `UNTIL`, and `RDATE`/`EXDATE`), timed monthly `BYDAY`/`BYMONTHDAY` intersections and monthly `BYSETPOS` after filtering, timed yearly `BYDAY`/`BYMONTH`/`BYMONTHDAY` intersections and yearly `BYSETPOS` across the filtered year, both ordinal scopes, Gregorian-cycle `COUNT`, missing dates, `INTERVAL`, `COUNT`/`UNTIL`, exceptions and a duration spanning a day boundary. Also verify explicit errors for unsupported combinations or TZID events. Check all-day-first and chronological order across accounts, including equal start times, and verify UTC offsets distinguish both occurrences of a repeated local hour. Verify that failures identify the affected account without exposing server error text and that no partial or stale results remain after failure, date changes or closing. This interactive validation has not yet been performed.

On an isolated desktop, add a pinned executable and verify it launches, then click it again while its window is open and verify activation rather than a duplicate launch. Start an unpinned app and verify a grouped Dock button appears without polling; close its window and verify the button disappears. Open multiple top-level windows from one unpinned process and verify the button menu activates the selected window. Check a minimized window restores without changing a maximized or arranged layout, and test that right-clicking app buttons still opens the Dock menu. Native WinEvent delivery and these interactive flows have not yet been tested.

The live window grouping and multiple-window menu can also be smoke-tested on an unlocked, non-fullscreen desktop after a Release x64 build:

```powershell
powershell.exe -STA -File .\tests\Deskbar.IntegrationTests\RunningAppsSmoke.ps1
```

The test opens a small temporary foreground anchor and two WinForms windows in its own PowerShell process, checks the Dock group and menu through UI Automation, closes the windows, and exits Deskbar normally. It first verifies that Windows actually foregrounded its anchor; if not, it exits with an instruction to switch to an unlocked, non-fullscreen desktop. It reads pinned-app settings to account for a pinned PowerShell launcher and does not modify settings. Deskbar intentionally hides overlays on a fullscreen monitor, so do not run this while another fullscreen window is active. The test does not select a menu item or verify foreground activation, which remains subject to Windows foreground-lock policy.

On an isolated Windows user profile, test **CalDAV-Konten...** with synthetic credentials and a non-routable HTTPS URL: add, close and reopen, cancel a removal, then remove and verify the corresponding test credential is gone. Check that no password appears in settings JSON and that adding/removing does not request the network or modify a remote calendar. Do not use real credentials for this probe. The separate **Verbindung testen** button intentionally contacts the selected server; verify success, failure and dialog-close cancellation using a separately authorized test provider or isolated trusted mock. UI, native credential writes and real providers have not yet been validated interactively.

For the interactive display-notification smoke test, build Release x64, close any running Deskbar instance and run on an unlocked desktop:

```powershell
dotnet build .\Deskbar.sln -c Release -p:Platform=x64
.\tests\Deskbar.IntegrationTests\DisplayChangeSmoke.ps1
```

The test starts and closes its own Deskbar process, reads the current user settings, moves its windows and sends synthetic display/work-area notifications to the Dock. It does not change Windows display settings. Separate native tests exercise synthetic DPI routing on hidden test windows; real hot-plug, multi-monitor and DPI-change testing is still required.

The fullscreen smoke test temporarily opens its own maximized and borderless fullscreen windows on the Dock's monitor:

```powershell
.\tests\Deskbar.IntegrationTests\FullscreenSmoke.ps1
```

It checks maximized/fullscreen visibility and restoration, including resizing a foreground window without changing focus. It also checks that overlays remain hidden after a synthetic hotkey message and a second launch; these checks do not confirm that activation was handled. The resize and activation extensions have not yet been validated on an isolated desktop; games, video players and multi-monitor cases also still need testing.

For a nonintrusive dispatcher-level test of location-event filtering and coalescing, with a foreground window available:

```powershell
dotnet run --project .\tests\Deskbar.IntegrationTests\FullscreenEventProbe\FullscreenEventProbe.csproj -c Release -p:Platform=x64
```

The probe does not move or activate other windows. It injects callback arguments directly and does not replace the interactive resize test.

For the native tray lifecycle probe on a desktop with Explorer running:

```powershell
dotnet run --project .\tests\Deskbar.IntegrationTests\TrayIconProbe\TrayIconProbe.csproj -c Release -p:Platform=x64
```

The probe briefly creates and removes its own tray icon, sends a synthetic double-click and simulates `TaskbarCreated` after removing the icon. It checks recreation and that disposal does not post `WM_QUIT`. It does not restart Explorer or interact with the real menu; those still require interactive validation.

An interactive timer smoke test takes about 155 seconds and plays the Windows information sound three times:

```powershell
.\tests\Deskbar.IntegrationTests\CountdownSmoke.ps1
```

It starts and closes its own Deskbar process and verifies a seconds-only countdown, long-duration display, the five-second completion peek while collapsed, and its deferral while a borderless fullscreen test window suppresses the Island. Keep the desktop unlocked and do not switch foreground windows during the fullscreen phase. Games, multi-monitor behavior and sleep/resume still require separate validation.

A short resume-message smoke test starts a countdown and sends synthetic resume notifications to its own Deskbar window without putting the computer to sleep:

```powershell
.\tests\Deskbar.IntegrationTests\ResumeSmoke.ps1
```

The test checks that the countdown remains active and updates after the messages. Actual sleep/resume and completion while asleep still require separate validation.

The power-status smoke test checks actual Windows battery, network and default multimedia output volume readings, CPU sampling, picker availability and a synthetic power message without changing system settings:

```powershell
.\tests\Deskbar.IntegrationTests\PowerStatusSmoke.ps1
```

The test does not change volume or switch audio devices. It also reports brightness as available or unavailable without changing display settings; live brightness changes and external-monitor DDC/CI still require separate validation.

The global-hotkey route can be tested with a synthetic Win+Shift+I message:

```powershell
.\tests\Deskbar.IntegrationTests\HotkeySmoke.ps1
```

The test starts and closes its own process. If another app or Windows already owns the shortcut, real registration can fail explicitly and remain unavailable while Deskbar continues running.

The interactive media test requires Firefox, an unlocked desktop and a Release x64 build. It starts its own temporary Firefox profile and a local test page with a quiet tone; competing media sessions can interfere:

```powershell
.\tests\Deskbar.IntegrationTests\MediaSmoke.ps1
# Or specify a non-default Firefox location:
.\tests\Deskbar.IntegrationTests\MediaSmoke.ps1 -FirefoxPath 'C:\path\to\firefox.exe'
```

It verifies session metadata, previous/next, disabled unsupported commands, play/pause and normal shutdown. The temporary profile is removed afterwards; no existing browser profile is modified.

The interactive compact-Island sizing test verifies both header buttons fit at the active window DPI and checks accessible names for the Island and Dock icon controls:

```powershell
.\tests\Deskbar.IntegrationTests\IslandSizingSmoke.ps1
```

It starts and closes its own Deskbar process; high-DPI and mixed-DPI monitors still require separate testing.

With the clock widget enabled, the interactive clock test sends synthetic Windows time and settings notifications without changing the system clock:

```powershell
.\tests\Deskbar.IntegrationTests\ClockSmoke.ps1
```

Real time-zone or system-time changes still need separate testing.

The interactive Dock overflow test temporarily narrows its own Dock window and scrolls to the quit button:

```powershell
.\tests\Deskbar.IntegrationTests\DockOverflowSmoke.ps1
```

It does not change monitor or Deskbar settings. Touch and high-DPI scrolling still need separate testing.

The interactive taskbar-settings test opens the Windows taskbar settings page from the Dock menu without modifying settings:

```powershell
.\tests\Deskbar.IntegrationTests\TaskbarSettingsSmoke.ps1
```

It navigates any existing Windows Settings window to the taskbar page and leaves it open; a newly opened Settings window is closed afterwards. An unlocked desktop is required.

The single-instance smoke test starts Deskbar, launches a second process and verifies exactly one Dock and Island remain:

```powershell
.\tests\Deskbar.IntegrationTests\SingleInstanceSmoke.ps1
```

The second process must exit after forwarding activation. The test closes only the first instance with its own process control.

For an interactive idle-performance sample, close other Deskbar instances, build Release x64 and leave the app untouched during the ten-minute run:

```powershell
.\scripts\measure-idle.ps1
```

The script starts its own Deskbar process, observes one startup, waits five minutes, samples process CPU over the next five minutes and reports private bytes and working set after at least ten minutes. CPU is expressed relative to one logical core. It closes its process afterwards. Results are single observations, not startup p95 or a controlled benchmark; display and foreground activity may affect them.

## Unsigned x64 MSIX

The packaging script publishes the app, generates the package resource index, creates the unsigned MSIX with the Windows SDK tools, then unpacks it to verify the manifest version, disabled-by-default startup task and required resources:

```powershell
.\scripts\package-msix.ps1
```

The output is in `artifacts\msix`. The manifest's four-part package version is generated from `Version` in `Directory.Build.props`; its checked-in manifest is only a template. CI uploads the unsigned `.msix` as a build artifact. It is not installable for sideloading until signed with a trusted certificate. Store or release signing must use externally managed secrets and must never commit a certificate or password.

## Sign an externally managed MSIX

`sign-msix.ps1` uses SignTool from the Windows 11 SDK. It accepts exactly one signing source:

- `-PfxPath C:\outside\Deskbar.pfx` plus `DESKBAR_PFX_PASSWORD`
- `-CertificateThumbprint <SHA1>` from a certificate already installed in the local-machine store (default), or pass `-CertificateStoreLocation CurrentUser` for the current-user store

Examples:

```powershell
$securePassword = Read-Host -Prompt 'PFX password' -AsSecureString
$passwordPointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($securePassword)
$env:DESKBAR_PFX_PASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($passwordPointer)
[Runtime.InteropServices.Marshal]::ZeroFreeBSTR($passwordPointer)
.\scripts\sign-msix.ps1 -PfxPath 'C:\outside\Deskbar.pfx'

.\scripts\sign-msix.ps1 -CertificateThumbprint '0123456789...'
.\scripts\sign-msix.ps1 -CertificateThumbprint '0123456789...' -CertificateStoreLocation CurrentUser
```

The default package path uses the central version in `Directory.Build.props`. The script signs with SHA-256, adds a timestamp, verifies the package and prints only the package path. For PFX signing it passes the password to SignTool as a process argument, which other local process-inspection tools may expose; use only a trusted machine. PFX files, private keys, passwords and certificate-store secrets must remain outside the repository.

The build and release workflows run an isolated signing-script probe in Windows PowerShell 5.1. It checks arguments, version validation, and simulated signing/verification failures using a fake SignTool and synthetic data; it does not sign a package or access certificate stores. Run it locally with:

```powershell
.\tests\Deskbar.IntegrationTests\SignMsixSmoke.ps1
```

## Tag-driven GitHub release

A tag such as `v0.1.0` starts `.github/workflows/release.yml`. The workflow rejects tags that do not match `Version` in `Directory.Build.props`, restores/builds/tests x64, creates the unsigned MSIX, requires repository secrets `DESKBAR_PFX_BASE64` and `DESKBAR_PFX_PASSWORD`, signs and verifies the package, removes the temporary PFX, and creates a GitHub Release with the MSIX.

The PFX secret must contain base64-encoded PKCS#12 bytes. Never place the PFX or password in the repository or in workflow YAML. A release is blocked until a trusted signing certificate and externally managed secrets are available.

Timed UTC recurrence supports daily, weekly, monthly and yearly rules with `INTERVAL`, `COUNT` or inclusive UTC `UNTIL`, exact UTC `RDATE`/`EXDATE`, duration preservation, local-day boundaries and occurrence limits. Weekly `BYDAY` supports weekday lists; monthly `BYDAY` supports weekday/ordinal selectors and intersects with positive/negative `BYMONTHDAY`. Yearly `BYDAY` supports weekday lists and ordinals; ordinals are ranked within the year without `BYMONTH`, or within each selected month with it. Yearly `BYDAY`, `BYMONTH` and `BYMONTHDAY` intersect when combined; other monthly/yearly rules use the date from `DTSTART` and skip periods where it does not exist. Synthetic cases are covered by unit tests. Provider-backed UI validation remains pending; verify the supported UTC subset and its exceptions with an isolated authorized test calendar before relying on live-provider behavior.
