namespace Deskbar.Core;

public static class DockDensityMetrics
{
    public static int Height(string size) => size switch
    {
        "small" => 52,
        "large" => 68,
        _ => 60
    };

    public static int ControlHeight(string size) => size switch
    {
        "small" => 34,
        "large" => 46,
        _ => 40
    };
}
