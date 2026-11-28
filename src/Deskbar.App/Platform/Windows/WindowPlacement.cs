using System.ComponentModel;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WinRT.Interop;
using Windows.Graphics;

namespace Deskbar.Platform.Windows;

public sealed record DisplayMonitor(string DeviceName, int X, int Y, int Width, int Height, int WorkX, int WorkY, int WorkWidth, int WorkHeight, bool IsPrimary);

public static class WindowPlacement
{
    private const uint MonitorDefaultToNearest = 2;

    public static IReadOnlyList<DisplayMonitor> GetMonitors()
    {
        var monitors = new List<DisplayMonitor>();
        Exception? enumerationError = null;
        MonitorEnumProc callback = (monitor, _, _, _) =>
        {
            try
            {
                var info = new MonitorInfoEx { Size = (uint)Marshal.SizeOf<MonitorInfoEx>(), DeviceName = string.Empty };
                if (!GetMonitorInfo(monitor, ref info))
                {
                    enumerationError = new Win32Exception(
                        Marshal.GetLastWin32Error(),
                        "Could not read display monitor information.");
                    return false;
                }

                monitors.Add(new DisplayMonitor(
                    info.DeviceName,
                    info.Monitor.Left,
                    info.Monitor.Top,
                    info.Monitor.Right - info.Monitor.Left,
                    info.Monitor.Bottom - info.Monitor.Top,
                    info.Work.Left,
                    info.Work.Top,
                    info.Work.Right - info.Work.Left,
                    info.Work.Bottom - info.Work.Top,
                    (info.Flags & 1) != 0));
                return true;
            }
            catch (Exception exception)
            {
                enumerationError = exception;
                return false;
            }
        };

        var succeeded = EnumDisplayMonitors(nint.Zero, nint.Zero, callback, nint.Zero);
        GC.KeepAlive(callback);
        if (enumerationError is not null)
        {
            ExceptionDispatchInfo.Capture(enumerationError).Throw();
        }

        if (!succeeded)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not enumerate display monitors.");
        }

        return monitors;
    }

    public static void PlaceDock(Window window, string edge, string? monitorDeviceName = null)
    {
        var currentSize = GetAppWindow(window).Size;
        Place(
            window,
            currentSize.Width,
            currentSize.Height,
            DipToPixels(window, edge == "top" ? 16 : 12),
            edge == "top",
            monitorDeviceName);
    }

    public static void PlaceIsland(
        Window window, bool expanded, string? monitorDeviceName = null, bool calendarVisible = false)
    {
        var (width, height) = GetIslandSize(expanded, calendarVisible);
        Place(
            window,
            DipToPixels(window, width),
            DipToPixels(window, height),
            DipToPixels(window, 10),
            true,
            monitorDeviceName);
    }

    internal static (int Width, int Height) GetIslandSize(bool expanded, bool calendarVisible) =>
        expanded ? (500, calendarVisible ? 520 : 270) : (156, 62);

    public static void Resize(Window window, int width, int height)
    {
        GetAppWindow(window).Resize(new SizeInt32(
            DipToPixels(window, width),
            DipToPixels(window, height)));
    }

    private static int DipToPixels(Window window, int value)
    {
        var dpi = GetDpiForWindow(WindowNative.GetWindowHandle(window));
        if (dpi == 0)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not read the window DPI.");
        }

        return ScaleDipToPixels(value, dpi);
    }

    public static int ScaleDipToPixels(int dip, uint dpi)
    {
        if (dpi == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dpi), "DPI must be positive.");
        }

        return checked((int)Math.Round(dip * (double)dpi / 96, MidpointRounding.AwayFromZero));
    }

    public static (int Width, int Height) ClampToWorkArea(
        DisplayMonitor monitor, int width, int height)
    {
        var clampedWidth = Math.Clamp(width, 1, monitor.WorkWidth);
        var clampedHeight = Math.Clamp(height, 1, monitor.WorkHeight);
        return (clampedWidth, clampedHeight);
    }

    public static (int X, int Y) CalculatePosition(
        DisplayMonitor monitor, int width, int height, int edgeOffset, bool top)
    {
        var (clampedWidth, clampedHeight) = ClampToWorkArea(monitor, width, height);
        var x = monitor.WorkX + (monitor.WorkWidth - clampedWidth) / 2;
        var offset = Math.Clamp(edgeOffset, 0, monitor.WorkHeight - clampedHeight);
        var y = top
            ? monitor.WorkY + offset
            : monitor.WorkY + monitor.WorkHeight - clampedHeight - offset;
        return (x, y);
    }

    public static void SetVisible(Window window, bool visible)
    {
        var appWindow = GetAppWindow(window);
        if (visible)
        {
            appWindow.Show();
        }
        else
        {
            appWindow.Hide();
        }
    }

    public static nint GetMonitorHandle(Window window)
    {
        var hwnd = WindowNative.GetWindowHandle(window);
        return MonitorFromWindow(hwnd, MonitorDefaultToNearest);
    }

    private static void Place(
        Window window,
        int width,
        int height,
        int edgeOffset,
        bool top,
        string? monitorDeviceName)
    {
        var appWindow = GetAppWindow(window);
        var monitors = GetMonitors();
        var monitor = monitorDeviceName is null
            ? monitors.FirstOrDefault(item => item.IsPrimary) ?? monitors.FirstOrDefault()
            : monitors.FirstOrDefault(item => string.Equals(item.DeviceName, monitorDeviceName, StringComparison.OrdinalIgnoreCase))
                ?? monitors.FirstOrDefault(item => item.IsPrimary)
                ?? monitors.FirstOrDefault();
        if (monitor is null)
        {
            throw new InvalidOperationException("Windows did not report any display monitors.");
        }

        var clamped = ClampToWorkArea(monitor, width, height);
        width = clamped.Width;
        height = clamped.Height;
        var position = CalculatePosition(monitor, width, height, edgeOffset, top);
        var x = position.X;
        var y = position.Y;
        appWindow.Resize(new SizeInt32(width, height));
        appWindow.Move(new PointInt32(x, y));
    }

    private static AppWindow GetAppWindow(Window window)
    {
        var hwnd = WindowNative.GetWindowHandle(window);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);
        appWindow.Title = window is IslandWindow ? "Deskbar Island" : "Deskbar";
        return appWindow;
    }

    private delegate bool MonitorEnumProc(nint monitor, nint deviceContext, nint monitorRect, nint data);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public uint Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(
        nint deviceContext,
        nint clippingRect,
        MonitorEnumProc callback,
        nint data);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfoEx info);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint MonitorFromWindow(nint hwnd, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetDpiForWindow(nint hwnd);
}
