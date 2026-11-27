# Changelog

All notable changes to Deskbar are documented here.

## [Unreleased]

### Added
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
- None.

### Fixed
- Scale Dock and Island window sizes from DIPs to physical pixels to prevent clipping on high-DPI displays.

### Removed
- None.
