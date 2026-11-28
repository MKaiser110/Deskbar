using Deskbar.UI.Theme;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class ThemePreferenceTests
{
    [Theory]
    [InlineData("black", "black")]
    [InlineData("white", "white")]
    [InlineData("liquid-glass", "liquid-glass")]
    [InlineData("ios-glass", "ios-glass")]
    [InlineData("midnight", "midnight")]
    public void ExplicitThemePreferencesStayStable(string preference, string expected)
    {
        Assert.Equal(expected, ThemePreference.Resolve(preference));
    }
}
