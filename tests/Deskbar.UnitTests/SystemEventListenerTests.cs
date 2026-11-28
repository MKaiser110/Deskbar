using System.Runtime.InteropServices;
using Deskbar.Platform.Windows;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class SystemEventListenerTests
{
    [Fact]
    public void DpiOnlyWindowReceivesItsOwnDpiChangesWithoutDuplicatingGlobalEvents()
    {
        var dock = CreateTestWindow();
        var island = nint.Zero;
        var rectangle = nint.Zero;
        try
        {
            island = CreateTestWindow();
            rectangle = Marshal.AllocHGlobal(16);
            Marshal.Copy(new[] { 0, 0, 200, 80 }, 0, rectangle, 4);
            using var dockListener = new SystemEventListener(dock, SystemEventScope.All);
            using var islandListener = new SystemEventListener(island, SystemEventScope.DpiOnly);
            var dockChanges = 0;
            var islandChanges = 0;
            var islandClockChanges = 0;
            dockListener.Changed += () => dockChanges++;
            islandListener.Changed += () => islandChanges++;
            islandListener.ClockChanged += () => islandClockChanges++;

            SendMessage(dock, 0x007e, 0, 0);
            SendMessage(island, 0x007e, 0, 0);
            SendMessage(island, 0x001a, 0x002f, 0);
            Assert.Equal(1, dockChanges);
            Assert.Equal(0, islandChanges);
            Assert.Equal(0, islandClockChanges);

            SendMessage(island, 0x02e0, 96 | (96u << 16), rectangle);
            Assert.Equal(1, islandChanges);
            SendMessage(dock, 0x02e0, 96 | (96u << 16), rectangle);
            Assert.Equal(2, dockChanges);
            islandListener.Dispose();
            SendMessage(island, 0x02e0, 96 | (96u << 16), rectangle);
            Assert.Equal(1, islandChanges);
        }
        finally
        {
            Marshal.FreeHGlobal(rectangle);
            if (island != nint.Zero)
            {
                Assert.True(DestroyWindow(island));
            }
            Assert.True(DestroyWindow(dock));
        }
    }

    [Fact]
    public void DpiListenerCanBeDisposedAfterItsWindowIsDestroyed()
    {
        var window = CreateTestWindow();
        using var listener = new SystemEventListener(window, SystemEventScope.DpiOnly);
        Assert.True(DestroyWindow(window));
        listener.Dispose();
    }

    private static nint CreateTestWindow()
    {
        var window = CreateWindowEx(0, "STATIC", "", 0, 0, 0, 1, 1, 0, 0, 0, 0);
        Assert.NotEqual(nint.Zero, window);
        return window;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(uint exStyle, string className, string name, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint hwnd, uint message, nuint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hwnd);
}
