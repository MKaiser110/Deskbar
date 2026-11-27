# Architecture decisions

## ADR-001: Native WinUI 3 application

- Date: 2026-11-27
- Status: Accepted
- Context: The product requires native Win32/WinRT access, desktop overlays, composition animation and Windows system integration.
- Decision: Use C# 14, .NET 10, WinUI 3 and Windows App SDK 1.8.250907003.
- Consequences: Good native interop and modern composition APIs; packaging and startup budgets must be measured and verified.

## ADR-002: Preserve Windows taskbar settings

- Date: 2026-11-27
- Status: Accepted
- Context: Hiding or changing Explorer taskbar settings can destabilize the user's desktop and depends on unsupported behavior.
- Decision: Deskbar never changes taskbar settings or terminates Explorer. Explain Windows auto-hide and provide a Settings link if needed.
- Consequences: Deskbar is a floating dock, not a destructive shell replacement.

## ADR-003: Independent implementation

- Date: 2026-11-27
- Status: Accepted
- Context: Lumabar is proprietary and Atoll is GPL-3.0-or-later.
- Decision: Reimplement behavior independently; do not copy source code, assets or trademarks.
- Consequences: Document source acknowledgments and review licenses before distribution.
