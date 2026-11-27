namespace Deskbar.Core;

public sealed record WidgetDefinition(string Id, string Name, string Description);

public static class WidgetCatalog
{
    public static IReadOnlyList<WidgetDefinition> Definitions { get; } =
    [
        new("clock", "Uhr", "Lokale Uhrzeit und Datum"),
        new("cpu", "CPU", "Auslastung des Prozessors"),
        new("memory", "RAM", "Belegter Arbeitsspeicher"),
        new("media", "Medien", "Aktuelle Windows-Medienwiedergabe")
    ];
}
