using System.Runtime.InteropServices;
using System.ComponentModel;
using WinRT.Interop;
using Microsoft.UI.Xaml;

namespace Deskbar.Platform.Windows;

public static class WindowInterop
{
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const long WsPopup = unchecked((int)0x80000000);
    private const long WsExToolWindow = 0x00000080;
    private static readonly nint HwndTopmost = new(-1);
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpFrameChanged = 0x0020;
    private const uint SwpShowWindow = 0x0040;

    public static void ConfigureOverlay(Window window)
    {
        var hwnd = WindowNative.GetWindowHandle(window);
        var style = GetWindowLongPtr(hwnd, GwlStyle).ToInt64();
        SetLastError(0);
        if (SetWindowLongPtr(hwnd, GwlStyle, new nint((style & ~0x00CF0000L) | WsPopup)) == 0 &&
            Marshal.GetLastWin32Error() != 0)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not configure the overlay window style.");
        }

        var extendedStyle = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        SetLastError(0);
        if (SetWindowLongPtr(hwnd, GwlExStyle, new nint(extendedStyle | WsExToolWindow)) == 0 &&
            Marshal.GetLastWin32Error() != 0)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not configure the overlay extended style.");
        }

        SetTopmost(hwnd, frameChanged: true);
    }

    public static void BringToFront(Window window)
    {
        var hwnd = WindowNative.GetWindowHandle(window);
        SetTopmost(hwnd);
    }

    private static void SetTopmost(nint hwnd, bool frameChanged = false)
    {
        var flags = SwpNoActivate | SwpNoMove | SwpNoSize | SwpShowWindow;
        if (frameChanged)
        {
            flags |= SwpFrameChanged;
        }

        if (!SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, flags))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not keep the Deskbar overlay above other windows.");
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern nint GetWindowLongPtr(nint hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("kernel32.dll")]
    private static extern void SetLastError(uint errorCode);
}
