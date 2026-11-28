using System.Reflection;
using System.Runtime.InteropServices;
using Deskbar.Platform.Windows;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class TrayIconServiceTests
{
    [Theory]
    [InlineData(TrayIconService.ActivateCommand, 1, 0)]
    [InlineData(TrayIconService.QuitCommand, 0, 1)]
    [InlineData(0u, 0, 0)]
    [InlineData(999u, 0, 0)]
    public void MenuSelectionInvokesOnlyTheSelectedAction(uint command, int expectedActivate, int expectedQuit)
    {
        var activated = 0;
        var quit = 0;

        TrayIconService.DispatchMenuCommand(command, () => activated++, () => quit++);

        Assert.Equal(expectedActivate, activated);
        Assert.Equal(expectedQuit, quit);
    }

    [Fact]
    public void NotifyIconDataMatchesWindowsX64Layout()
    {
        var type = typeof(TrayIconService).GetNestedType("NotifyIconData", BindingFlags.NonPublic)!;

        Assert.Equal(976, Marshal.SizeOf(type));
        Assert.Equal(296, Marshal.OffsetOf(type, "State").ToInt32());
        Assert.Equal(952, Marshal.OffsetOf(type, "ItemGuid").ToInt32());
        Assert.Equal(968, Marshal.OffsetOf(type, "BalloonIcon").ToInt32());
    }
}
