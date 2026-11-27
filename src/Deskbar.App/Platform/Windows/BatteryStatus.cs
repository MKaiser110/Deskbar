using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Deskbar.Platform.Windows;

public readonly record struct BatteryStatus(byte Flags, byte Percent)
{
    public string Describe()
    {
        if (Flags != 255 && (Flags & 128) != 0)
        {
            return "Kein Akku";
        }

        var charge = Percent <= 100 ? $"{Percent}%" : "unbekannt";
        return Flags != 255 && (Flags & 8) != 0 ? $"{charge} (lädt)" : charge;
    }

    public static BatteryStatus Read()
    {
        if (!GetSystemPowerStatus(out var status))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not read Windows power status.");
        }

        return new BatteryStatus(status.BatteryFlag, status.BatteryLifePercent);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);
}
