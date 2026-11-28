using System.Reflection;
using System.Runtime.InteropServices;
using Deskbar.Platform.Windows;

var activated = 0;
var quit = 0;
for (var iteration = 0; iteration < 2; iteration++)
{
    using (var tray = new TrayIconService(() => activated++, () => quit++))
    {
        var type = typeof(TrayIconService);
        var window = (nint)type.GetField("_window", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(tray)!;
        SendMessage(window, 0x8001, 1, 0x0203);
        if (activated != iteration + 1 || quit != 0)
        {
            throw new InvalidOperationException("Tray double-click did not invoke the correct callback.");
        }

        var createData = type.GetMethod("CreateIconData", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var notify = type.GetMethod("Shell_NotifyIcon", BindingFlags.Static | BindingFlags.NonPublic)!;
        var taskbarCreated = (uint)type.GetField("_taskbarCreated", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(tray)!;
        bool RemoveIcon() => (bool)notify.Invoke(null, [2u, createData.Invoke(tray, null)])!;
        if (!RemoveIcon())
        {
            throw new InvalidOperationException("Initial icon not found.");
        }
        SendMessage(window, taskbarCreated, 0, 0);
        if (!RemoveIcon())
        {
            throw new InvalidOperationException("TaskbarCreated did not restore the icon.");
        }
        SendMessage(window, taskbarCreated, 0, 0);
    }

    if (PeekMessage(out _, nint.Zero, 0x0012, 0x0012, 1))
    {
        throw new InvalidOperationException("Disposing the tray posted WM_QUIT to the owning thread.");
    }
}

Console.WriteLine("PASS icon creation, double-click callback, simulated TaskbarCreated recovery, disposal and recreation without WM_QUIT");

[DllImport("user32.dll")]
static extern nint SendMessage(nint hwnd, uint message, nuint wParam, nint lParam);

[DllImport("user32.dll")]
[return: MarshalAs(UnmanagedType.Bool)]
static extern bool PeekMessage(out Message message, nint hwnd, uint min, uint max, uint remove);

[StructLayout(LayoutKind.Sequential)]
struct Message
{
    public nint Window;
    public uint Id;
    public nuint WParam;
    public nint LParam;
    public uint Time;
    public int X;
    public int Y;
    public uint Private;
}
