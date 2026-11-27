namespace Deskbar.Core;

public sealed record WidgetDefinition(string Id, string Name, string Description);

public static class WidgetCatalog
{
    public static IReadOnlyList<WidgetDefinition> Definitions { get; } =
    [
        new("clock", "Uhr", "Lokale Uhrzeit und Datum"),
        new("cpu", "CPU", "Auslastung des Prozessors"),
        new("memory", "RAM", "Belegter Arbeitsspeicher"),
        new("media", "Medien", "Aktuelle Windows-Medienwiedergabe"),
        new("battery", "Akku", "Akkustand und Ladezustand"),
        new("network", "Netzwerk", "Windows-Verbindungsstatus")
    ];

    public static IReadOnlyList<WidgetDefinition> GetEnabledInOrder(IEnumerable<string> enabledIds)
    {
        var definitions = Definitions.ToDictionary(item => item.Id, StringComparer.Ordinal);
        return enabledIds
            .Where(definitions.ContainsKey)
            .Select(id => definitions[id])
            .ToArray();
    }
}
