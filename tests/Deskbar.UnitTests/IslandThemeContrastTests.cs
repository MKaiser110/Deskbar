using System.Globalization;
using System.Xml.Linq;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class IslandThemeContrastTests
{
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Theory]
    [InlineData("Light", 0)]
    [InlineData("Light", 255)]
    [InlineData("Default", 0)]
    [InlineData("Default", 255)]
    public void TextRemainsReadableOnTheTransparentSurface(string theme, int backdrop)
    {
        var document = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "IslandWindow.xaml"));
        var dictionary = document.Descendants(Presentation + "ResourceDictionary")
            .Single(element => (string?)element.Attribute(Xaml + "Key") == theme);
        var brushes = dictionary.Elements(Presentation + "SolidColorBrush")
            .ToDictionary(element => (string)element.Attribute(Xaml + "Key")!,
                element => ParseColor((string)element.Attribute("Color")!));
        var shell = document.Descendants(Presentation + "Border")
            .Single(element => (string?)element.Attribute(Xaml + "Name") == "IslandShell");
        Assert.Equal("{ThemeResource IslandSurfaceBrush}", (string?)shell.Attribute("Background"));
        var surface = Composite(brushes["IslandSurfaceBrush"], backdrop);

        foreach (var text in document.Descendants(Presentation + "TextBlock"))
        {
            var foreground = (string?)text.Attribute("Foreground");
            var key = foreground switch
            {
                "{ThemeResource IslandPrimaryBrush}" => "IslandPrimaryBrush",
                "{ThemeResource IslandSecondaryBrush}" => "IslandSecondaryBrush",
                _ => throw new InvalidOperationException($"Island text lacks a themed foreground: {foreground}")
            };
            Assert.Equal(1, brushes[key].A);
            Assert.True(Contrast(brushes[key], surface) >= 4.5, $"{theme} {key} has insufficient surface contrast.");
        }

        var button = brushes["IslandButtonBrush"];
        Assert.Equal(1, button.A);
        foreach (var control in document.Descendants(Presentation + "Button")
                     .Where(element => element.Attribute("Foreground") is not null))
        {
            Assert.Equal("{ThemeResource IslandPrimaryBrush}", (string?)control.Attribute("Foreground"));
            Assert.Equal("{ThemeResource IslandButtonBrush}", (string?)control.Attribute("Background"));
        }
        Assert.True(Contrast(brushes["IslandPrimaryBrush"], (button.R, button.G, button.B)) >= 4.5,
            $"{theme} compact button has insufficient text contrast.");
    }

    private static (double A, double R, double G, double B) ParseColor(string value)
    {
        var color = uint.Parse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (((color >> 24) & 0xff) / 255.0, (color >> 16) & 0xff, (color >> 8) & 0xff, color & 0xff);
    }

    private static (double R, double G, double B) Composite(
        (double A, double R, double G, double B) color, int backdrop) =>
        (color.A * color.R + (1 - color.A) * backdrop,
         color.A * color.G + (1 - color.A) * backdrop,
         color.A * color.B + (1 - color.A) * backdrop);

    private static double Contrast((double A, double R, double G, double B) foreground, (double R, double G, double B) background)
    {
        static double Luminance(double r, double g, double b)
        {
            static double Linear(double channel)
            {
                channel /= 255;
                return channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Linear(r) + 0.7152 * Linear(g) + 0.0722 * Linear(b);
        }

        var front = Luminance(foreground.R, foreground.G, foreground.B);
        var back = Luminance(background.R, background.G, background.B);
        return (Math.Max(front, back) + 0.05) / (Math.Min(front, back) + 0.05);
    }
}
