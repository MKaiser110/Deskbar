using System.Globalization;

namespace Deskbar.Diagnostics;

public static class FileLog
{
    private static readonly object Gate = new();
    private static readonly string LogDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Deskbar",
        "logs");

    public static string CurrentLogPath =>
        Path.Combine(LogDirectory, $"deskbar-{DateTime.Now:yyyyMMdd}.log");

    public static void Write(string level, string message, Exception? exception = null)
    {
        Directory.CreateDirectory(LogDirectory);
        var line = string.Create(
            CultureInfo.InvariantCulture,
            $"{DateTimeOffset.Now:O} [{level}] {message}{(exception is null ? string.Empty : Environment.NewLine + exception)}{Environment.NewLine}");
        lock (Gate)
        {
            File.AppendAllText(CurrentLogPath, line);
        }
    }
}
