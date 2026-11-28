# Windows APIs and porting boundaries

| Capability | Current or planned Windows API | Limitation |
|---|---|---|
| Overlay window | WinUI `AppWindow`, `SetWindowPos` with `SWP_FRAMECHANGED`, window style interop, WinUI `MicaBackdrop` | Recalculates the client area after removing the frame; topmost behavior must be tested with exclusive/fullscreen apps |
| Island animation | `UISettings.AnimationsEnabled`, WinUI `ElementCompositionPreview`, Windows Composition scalar animation | Expansion fades over 180 ms when Windows animations are enabled; disabled behavior needs interactive validation; full window resize is immediate |
| DPI/monitor | Per-Monitor-V2 manifest, `EnumDisplayMonitors`, `GetMonitorInfoW`, `WM_DISPLAYCHANGE`, `WM_DPICHANGED`, `WM_SETTINGCHANGE`, `SetWindowSubclass` | Dock handles global notifications; Island has its own DPI-only listener. Native synthetic message routing is tested; real hot-plug and DPI changes still need validation |
| Window sizing | `GetDpiForWindow`, `AppWindow.Resize` | Dock and Island dimensions are specified in DIPs and converted to physical pixels |
| Clock | Local `DateTime`, `TimeZoneInfo.ClearCachedData`, `WM_TIMECHANGE` and `WM_SETTINGCHANGE` | Clock-only refreshes at the next minute and on notifications; actual time-zone changes remain untested |
| Taskbar settings | `Windows.System.Launcher.LaunchUriAsync` with `ms-settings:taskbar` | Opens Windows Settings; Deskbar does not change auto-hide or restart Explorer |
| Media | `GlobalSystemMediaTransportControlsSessionManager`, session playback controls, `TryTogglePlayPauseAsync`, `TryPlayAsync`, `TryPauseAsync`, `TrySkipPreviousAsync`, `TrySkipNextAsync` | Player must expose GSMTC controls and metadata; unsupported actions are disabled and rejected commands are reported |
| Timer | `Stopwatch` (Windows `QueryPerformanceCounter` includes sleep time), WinUI `DispatcherTimer`, `WM_POWERBROADCAST` resume messages, `MessageBeep` | Resume rechecks a running countdown; synthetic messages tested, actual sleep/resume pending. Sound follows Windows sound settings; fullscreen defers visual completion; no wake-from-sleep or timer toast |
| CPU | `GetSystemTimes` | Two valid samples are needed; Stats samples while expanded and the Dock samples while its CPU widget is visible |
| Memory | `GlobalMemoryStatusEx` | System-wide memory use, not per-process widget data |
| Battery | `GetSystemPowerStatus`, `WM_POWERBROADCAST` / `PBT_APMPOWERSTATUSCHANGE` | Charging changes, low/critical flags and downward 20%/10%/5% crossings trigger Island peeks; no battery and unknown readings are explicit. Real hardware transitions and peeks remain unverified |
| Network | `NetworkInformation.GetInternetConnectionProfile`, `ConnectionProfile.GetNetworkConnectivityLevel`, `NetworkInformation.NetworkStatusChanged` | Preferred profile may be absent or lack Internet; Windows' assessment does not guarantee reachability. Real network transitions and packaged behavior unverified |
| Files | `FileOpenPicker`, `DataPackage`/`StorageItems`, `Launcher.LaunchFileAsync` / `LaunchFolderAsync`, ShellExecute | Shelf holds temporary references, not copies; folder drops and packaged behavior need validation. AirDrop has no direct Windows equivalent |
| Sign-in startup | Per-user `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` or packaged `Windows.ApplicationModel.StartupTask` | Opt-in only; Windows may block startup. MSIX startup requires signed-installation validation |
| Global hotkey | `RegisterHotKey`, `WM_HOTKEY`, `UnregisterHotKey` through the Dock window subclass | Default `Win+Shift+I`; conflicts are logged and do not block app startup |
| System tray | `Shell_NotifyIconW`, `TrackPopupMenu` with `TPM_RETURNCMD`, `TaskbarCreated`, hidden Win32 message window | The menu dispatches the returned selection and requests icon restoration after a taskbar restart; real menu use and Explorer restart still require validation. Deskbar does not manipulate Explorer or taskbar settings |
| Widgets | Local clock; `GetSystemTimes`; `GlobalMemoryStatusEx`; GSMTC; power and network-status notifications | CPU/RAM sampling is limited to enabled visible dock tiles |
| Fullscreen | WinEvent hooks, UI-dispatcher queue and one-shot dispatcher timer for foreground location-event coalescing, `GetForegroundWindow`, DWM extended frame bounds, monitor geometry | Activation and queued updates recheck the foreground state; per-monitor routing is unit-tested. Interactive activation, resize, games and multi-monitor still require testing |
| Running windows | `EnumWindows`, `GetWindowText`, process metadata, `ShowWindow`, `SetForegroundWindow` | Foreground activation remains subject to Windows foreground-lock policy |
| Calendar | Microsoft Graph or local provider | No universal public EventKit-equivalent API |
| Calendar launcher | `Windows.System.Launcher.LaunchUriAsync` with `ms-calendar:` | Opens the Windows Calendar app; Deskbar reads no account appointments and shows no synthetic agenda |
| Notifications | `AppNotificationManager` | Receiving other apps' notifications requires user consent and platform support |
| Audio HUD | `IMMDeviceEnumerator.GetDefaultAudioEndpoint`, `IMMNotificationClient.OnDefaultDeviceChanged`, `IAudioEndpointVolume` and `IAudioEndpointVolumeCallback.OnNotify` | Default multimedia output only; initial volume and callback ABI tested, real changes and packaged behavior unverified. Deskbar never changes volume or suppresses the Windows OSD |
| Brightness | WMI `root\WMI` `WmiMonitorBrightness.CurrentBrightness` and `WmiMonitorBrightnessEvent.Brightness` | Reads on demand and listens for WMI change events; no polling or brightness mutation and no external-DDC/CI control |
| Lock-screen widgets | Windows notifications | No general third-party lock-screen widget surface |

Atoll-specific macOS APIs such as EventKit, IOKit, AppKit panels, MediaRemote, SkyLightWindow and global event taps do not have one-to-one Windows counterparts. The product uses only documented Windows APIs and degrades explicitly when hardware or capabilities are unavailable.
