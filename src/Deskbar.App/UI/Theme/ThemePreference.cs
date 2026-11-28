using Windows.UI.ViewManagement;

namespace Deskbar.UI.Theme;

public static class ThemePreference
{
    public static bool IsSystemDark()
    {
        var settings = new UISettings();
        var background = settings.GetColorValue(UIColorType.Background);
        return background.R < 128 && background.G < 128 && background.B < 128;
    }

    public static string Resolve(string preference)
    {
        if (string.Equals(preference, "system", StringComparison.OrdinalIgnoreCase))
        {
            return IsSystemDark() ? "midnight" : "white";
        }

        return preference;
    }
}
