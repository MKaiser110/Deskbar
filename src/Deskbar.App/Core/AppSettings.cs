namespace Deskbar.Core;

public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public DockSettings Dock { get; set; } = new();
    public List<PinnedApp> PinnedApps { get; set; } = [];
    public List<string> EnabledWidgets { get; set; } = ["clock", "cpu", "memory", "media"];
    public List<CalDavAccount> CalDavAccounts { get; set; } = [];

    public static AppSettings CreateDefault() => new();
}

public sealed class CalDavAccount
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string CollectionUrl { get; set; } = string.Empty;
}

public sealed class DockSettings
{
    public string Edge { get; set; } = "bottom";
    public string Size { get; set; } = "medium";
    public string Theme { get; set; } = "midnight";
    public string? MonitorDeviceName { get; set; }
    public bool TrayEnabled { get; set; } = true;
    public bool HotkeyEnabled { get; set; } = true;
}

public sealed class PinnedApp
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
}
