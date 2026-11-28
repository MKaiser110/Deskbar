using System.Reflection;
using Deskbar.Platform.Windows;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class HotkeyInteropTests
{
    [Fact]
    public void RegisteredHotkeyCanBeUnregisteredAndRegisteredAgain()
    {
        var type = typeof(SystemEventListener);
        var register = type.GetMethod("RegisterHotKey", BindingFlags.NonPublic | BindingFlags.Static)!;
        var unregister = type.GetMethod("UnregisterHotKey", BindingFlags.NonPublic | BindingFlags.Static)!;
        const int id = 0x7d31;
        const uint modifiers = 0x0001 | 0x0002 | 0x0004;
        const uint f24 = 0x87;
        var registered = false;

        try
        {
            registered = (bool)register.Invoke(null, [nint.Zero, id, modifiers, f24])!;
            Assert.True(registered, "Could not register the test shortcut Ctrl+Alt+Shift+F24.");
            Assert.True((bool)unregister.Invoke(null, [nint.Zero, id])!);
            registered = false;
            registered = (bool)register.Invoke(null, [nint.Zero, id, modifiers, f24])!;
            Assert.True(registered, "The shortcut was not released.");
        }
        finally
        {
            if (registered)
            {
                Assert.True((bool)unregister.Invoke(null, [nint.Zero, id])!);
            }
        }
    }
}
