using Deskbar.Diagnostics;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class DiagnosticReportTests
{
    [Fact]
    public void FormatsLocalDiagnosticInformationWithoutSecrets()
    {
        var report = new DiagnosticReport(
            "0.1.0",
            ".NET 10",
            "Microsoft Windows 11",
            "X64",
            @"C:\Users\Test\AppData\Local\Deskbar\logs\deskbar.log");

        var text = report.Format();

        Assert.Contains("Deskbar 0.1.0", text);
        Assert.Contains(".NET 10", text);
        Assert.Contains("Prozess: X64", text);
        Assert.Contains(@"Deskbar\logs\deskbar.log", text);
    }
}
