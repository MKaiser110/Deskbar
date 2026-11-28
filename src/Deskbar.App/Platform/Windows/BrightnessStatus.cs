using System.Management;

namespace Deskbar.Platform.Windows;

public readonly record struct BrightnessStatus(int Percent)
{
    public static int Normalize(int percent) => Math.Clamp(percent, 0, 100);

    public static BrightnessStatus? Read()
    {
        using var searcher = new ManagementObjectSearcher(
            @"root\WMI",
            "SELECT CurrentBrightness FROM WmiMonitorBrightness");
        using var results = searcher.Get();
        foreach (var item in results)
        {
            using (item)
            {
                if (item["CurrentBrightness"] is byte brightness)
                {
                    return new BrightnessStatus(Normalize(brightness));
                }

                var value = item["CurrentBrightness"];
                if (value is not null)
                {
                    return new BrightnessStatus(Normalize(Convert.ToInt32(value)));
                }
            }
        }

        return null;
    }

    public string Describe() => $"{Percent}%";
}
