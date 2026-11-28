using System.Reflection;
using System.Runtime.InteropServices;

namespace Deskbar.Diagnostics;

public sealed record DiagnosticReport(
    string Version,
    string Runtime,
    string OperatingSystem,
    string Architecture,
    string LogPath)
{
    public static DiagnosticReport Create()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unbekannt";
        var runtime = $".NET {Environment.Version}";
        var operatingSystem = Environment.OSVersion.VersionString;
        var architecture = RuntimeInformation.ProcessArchitecture.ToString();
        return new DiagnosticReport(version, runtime, operatingSystem, architecture, FileLog.CurrentLogPath);
    }

    public string Format() =>
        $"Deskbar {Version}\n{Runtime}\n{OperatingSystem}\nProzess: {Architecture}\nProtokoll:\n{LogPath}";
}
