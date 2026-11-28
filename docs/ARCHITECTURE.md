# Architecture

## Current layers

- `UI/Windows`: WinUI 3 overlay windows and input handling.
- `UI/Windows/DialogWindow`: temporary, work-area-bounded host for Dock dialogs, closed when the dialog finishes or the Dock exits.
- `Core`: settings and application data models.
- `Services`: GSMTC media session and bounded system metrics.
- The Island Shelf keeps user-selected `IStorageItem` references in memory; it never deletes source files and discards the collection when the app exits.
- `Platform/Windows`: window placement, fullscreen monitoring, running-window enumeration and Win32 overlay integration.
- `Persistence`: versioned JSON settings in the user's local app data.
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
