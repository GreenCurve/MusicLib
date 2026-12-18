using Android.Graphics;

namespace MusicLib.AndroidApp;

/// <summary>
/// Palette for the grey backdrop and the floating elements. Text colours are set explicitly (instead of
/// coming from the activity theme) so the text always matches the light-grey surfaces it sits on.
/// Same values as the "Light" brushes in the Windows app's LibraryPage.xaml.
/// </summary>
internal static class UiColors
{
    public static readonly Color Background = Color.Argb(255, 227, 227, 230);   // #E3E3E6  grey backdrop
    public static readonly Color Card = Color.Argb(255, 248, 248, 250);         // #F8F8FA  floating elements
    public static readonly Color CardStroke = Color.Argb(26, 0, 0, 0);          // faint outline

    public static readonly Color TextPrimary = Color.Argb(255, 28, 28, 30);
    public static readonly Color TextSecondary = Color.Argb(160, 28, 28, 30);
    public static readonly Color Accent = Color.Argb(255, 0, 121, 107);         // "now playing" track text
}
