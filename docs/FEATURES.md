# Features

| Feature | Behavior | Status | Introduced |
|---|---|---:|---:|
| Dock overlay | Top/bottom placement, monitor selection and topmost floating dock | In progress | 0.1.0 |
| Dock overflow | Horizontally scrollable controls when the available width is insufficient; automation-tested at 96 DPI | In progress | 0.1.0 |
| Display changes | Reposition Dock and Island after display, work-area and per-window DPI notifications; synthetic native message routing tested, physical hot-plug and DPI changes remain unverified | In progress | 0.1.0 |
| Mixed-DPI placement | DIP scaling, work-area clamping and top/bottom positioning, including offsets on very small work areas, are unit-tested | In progress; physical mixed-DPI hotplug remains unverified | 0.1.0 |
| Dock appearance | Three compact density sizes (52/60/68 DIP), six theme choices including system theme and Mica system backdrop | In progress | 0.1.0 |
| System theme | Optional theme preference follows Windows light/dark background and reapplies to Island text and Dock controls; explicit color/glass themes remain available | In progress; Island palette contrast tested, live switching and rendering unverified | 0.1.0 |
| Dock context menu | Right-click access to widget customization, settings, Windows taskbar settings and quit; Deskbar does not change taskbar settings | In progress | 0.1.0 |
| Diagnostics | Right-click menu includes a local report with app version, runtime, Windows build, process architecture and log path; no telemetry or uploads | In progress | 0.1.0 |
| About | Offline dialog with central app SemVer, MIT license and Lumabar/Atoll license acknowledgments; no update check or external link launch | In progress | 0.1.0 |
| Accessible icon controls | Dock add/quit and Island playback/expand controls expose descriptive UI Automation names; playback name follows play/pause state. Names and state changes were smoke-tested; full screen-reader workflow remains unverified | In progress | 0.1.0 |
| Dock dialogs | Settings, widgets, window list and errors use a separate dialog host; settings and widgets smoke-tested at 96 DPI | In progress | 0.1.0 |
| Pinned apps | Add executable/shortcut, launch, reorder or remove it via context menu; order persists | In progress; reorder logic and persistence tested, interactive menu validation pending | 0.1.0 |
| Running windows | Enumerate visible top-level windows and request activation; restore only minimized windows, preserving other layouts | In progress; activation decisions unit-tested, interactive validation pending | 0.1.0 |
| Settings persistence | Versioned local JSON, serialized edits published after saving, stale Dock/widget dialog conflicts rejected, and temporary-file replacement | In progress; concurrent UI interaction unverified, cross-process writes not serialized | 0.1.0 |
| Sign-in startup | Opt-in per-user Run entry or packaged startup task; packaged installation remains untested | In progress | 0.1.0 |
| Global hotkey | Win+Shift+I activates/forwards focus to Deskbar; registration conflicts are logged and leave the app usable | In progress | 0.1.0 |
| System tray | Native Shell tray icon; double-click activates, right-click offers Activate/Exit, and taskbar-restart notifications request icon restoration; startup enablement editable in Settings | In progress; command dispatch and native structure tested, interactive menu and actual Explorer restart pending | 0.1.0 |
| Widget picker | Enable/disable and reorder clock, CPU, RAM, GSMTC media, battery and network tiles using drag handles or up/down controls | In progress | 0.1.0 |
| Clock widget | Immediately shows local time; schedules minute boundaries when metrics are disabled and refreshes on Windows time/settings notifications | In progress | 0.1.0 |
| Single instance | Mutex and activation pipe; fragmented messages and cancellation tested with isolated streams/pipes, second launch previously verified via UI Automation | In progress | 0.1.0 |
| Dynamic Island | Compact top overlay, expandable controls, selected monitor and composition opacity transition; uses immediate transitions when Windows animations are disabled. Compact sizing smoke-tested at 96 DPI; animations-disabled behavior needs interactive validation | In progress | 0.1.0 |
| Now Playing | Current GSMTC session, play/pause and previous/next; unsupported commands disabled, tested with a local Firefox media session; disposed operations and delayed startup guarded | In progress; concurrent callback/shutdown lifecycle needs further validation | 0.1.0 |
| Timer | Monotonic local countdown from one second to 24 hours, with minute/second inputs, pause/resume, completion sound and five-second Island peek; fullscreen defers the peek until the overlay returns. Paused countdowns do not trigger periodic refreshes; input validation, pause and scheduling logic are unit-tested | In progress; second input, pause controls, near-deadline timing and physical sleep/resume need interactive validation | 0.1.0 |
| Resume refresh | Windows resume notifications recheck timer, battery, network, audio, brightness and GSMTC status; synthetic resume smoke passed | In progress; physical sleep/resume and hardware changes pending | 0.1.0 |
| Shelf | Temporary file/folder references with separate file/folder pickers, open, remove and drag in/out; references are discarded on exit and originals are not deleted by Deskbar | In progress; folder picker and folder drops need interactive validation | 0.1.0 |
| Local month view | WinUI month navigation and single-date selection in the Island, initially selecting today; selection remains across tab switches and events are explicitly unavailable | In progress; navigation, selection and rendering need interactive validation | 0.1.0 |
| Calendar launcher | Island tab offers a Windows Calendar app launcher; no appointments or account integration | In progress; launch unverified | 0.1.0 |
| Full calendar and CalDAV | Monthly views showing real events from one or more CalDAV calendars; recurring events, time zones, sync, offline/errors and secure Windows credential storage | Planned; local month view exists, CalDAV and event display are not implemented | Planned |
| Local app notifications | Hotkey/activation status appears as a brief low-priority Island peek behind timer, battery and volume notices; foreign notification-center posts are not collected | In progress; unit-tested, global activation smoke-tested | 0.1.0 |
| CPU/RAM | Basic metrics while Stats view is open; CPU displays a pending state until a valid interval is sampled, and CPU/RAM failures are independent | In progress | 0.1.0 |
| Battery | Optional Dock widget and Island Stats status; event-driven charging/low-battery peeks, explicit no-battery/unknown states | In progress; physical power changes and visual peeks unverified | 0.1.0 |
| Network | Optional Dock widget and Island Stats show the Windows connectivity assessment; network-status events trigger updates | In progress; current status smoke-tested, real transitions and packaged behavior pending | 0.1.0 |
| Volume | Island Stats shows default multimedia output volume/mute; changes trigger peeks behind timer and battery notices. Fullscreen drops volume peeks rather than replaying stale values | In progress; initial status and COM callback ABI tested, real volume/device changes and packaged behavior pending | 0.1.0 |
| Brightness | Island Stats reads internal-monitor brightness through WMI and subscribes to WMI brightness events for a low-priority HUD; interrupted peeks wait behind higher priorities, and unavailable status clears them | In progress; queue transitions tested, real brightness changes unverified | 0.1.0 |
| Fullscreen suppression | Event-driven foreground/location listener with coalescing and DWM frame-bound check; activation rechecks fullscreen and skips suppressed overlays | In progress; per-monitor decisions and activation routing unit-tested, interactive activation, resize, games and multi-monitor pending | 0.1.0 |
| Widget ordering | Drag handles and up/down controls; mouse drag and cancellation smoke-tested, touch and saving a drag order end-to-end remain unverified | In progress | 0.1.0 |
| MSIX | Unsigned x64 package built and unpacked; external PFX/thumbprint SignTool workflow and tag-driven GitHub Release workflow added; trusted signing, installation and release remain open | In progress | 0.1.0 |
| Performance measurement | Interactive startup/idle process measurement script; a ten-minute sample exceeded CPU and private-memory budgets | In progress | 0.1.0 |

Unavailable player, hardware and permission capabilities must be shown as unavailable rather than replaced with synthetic values.
