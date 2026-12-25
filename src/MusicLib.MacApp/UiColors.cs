using AppKit;
using Foundation;

namespace MusicLib.MacApp;

/// <summary>
/// Palette matching MusicLib.WinApp/LibraryPage.xaml (Light &amp; Default/Dark dictionaries)
/// and MusicLib.AndroidApp/UiColors.cs. Adapts automatically to macOS Light / Dark mode.
/// </summary>
internal static class UiColors
{
    public static readonly NSColor Background = Adaptive(
        name: "MusicLibBackground",
        light: Rgb(227, 227, 230),   // #E3E3E6
        dark: Rgb(42, 42, 45));      // #2A2A2D

    public static readonly NSColor Card = Adaptive(
        name: "MusicLibCard",
        light: Rgb(248, 248, 250),   // #F8F8FA
        dark: Rgb(59, 59, 63));      // #3B3B3F

    public static readonly NSColor CardStroke = Adaptive(
        name: "MusicLibCardStroke",
        light: Rgba(0, 0, 0, 0.10),
        dark: Rgba(255, 255, 255, 0.12));

    public static readonly NSColor TextPrimary = Adaptive(
        name: "MusicLibTextPrimary",
        light: Rgb(28, 28, 30),
        dark: Rgb(243, 243, 245));

    public static readonly NSColor TextSecondary = Adaptive(
        name: "MusicLibTextSecondary",
        light: Rgba(28, 28, 30, 0.63),
        dark: Rgba(243, 243, 245, 0.65));

    public static readonly NSColor Accent = Adaptive(
        name: "MusicLibAccent",
        light: Rgb(0, 121, 107),     // #00796B
        dark: Rgb(77, 182, 172));    // #4DB6AC

    public static readonly NSColor CoverPlaceholderBg = Adaptive(
        name: "MusicLibCoverPlaceholderBg",
        light: Rgba(128, 128, 128, 0.16),
        dark: Rgba(128, 128, 128, 0.22));

    public static readonly NSColor GearRed = Rgb(209, 52, 56);   // #D13438

    private static NSColor Rgb(int r, int g, int b) => Rgba(r, g, b, 1.0);

    private static NSColor Rgba(int r, int g, int b, double a) =>
        NSColor.FromRgba((nfloat)(r / 255.0), (nfloat)(g / 255.0), (nfloat)(b / 255.0), (nfloat)a);

    private static NSColor Adaptive(string name, NSColor light, NSColor dark)
        {
            _ = name;
            var appearance = NSApplication.SharedApplication?.EffectiveAppearance;
            var aqua = NSAppearance.NameAqua.ToString();
            var darkAqua = NSAppearance.NameDarkAqua.ToString();
            var match = appearance?.FindBestMatch(new[] { aqua, darkAqua });
            return match == darkAqua ? dark : light;
        }
}
