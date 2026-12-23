using Windows.UI;

using Microsoft.UI.Xaml;

namespace Squire.Obverse.App;

/// <summary>
///   Editor syntax colors from GitHub Primer primitives 11.10.0 (functional themes and prettylights syntax tokens).
///   Dark uses the dark dimmed theme.
/// </summary>
///
internal sealed class EditorPalette
{
    /// <summary>The dark palette.</summary>
    public static readonly EditorPalette Dark = new()
    {
        Foreground = FromHex(0xD1D7E0),
        Muted = FromHex(0x9198A1),
        Heading = FromHex(0x6CB6FF),
        Code = FromHex(0xF69D50),
        LinkText = FromHex(0xDCBDFB),
        ListMarker = FromHex(0xEAC55F),
        Quote = FromHex(0x8DDB8C),
        Html = FromHex(0xF47067),
    };

    /// <summary>The light palette.</summary>
    public static readonly EditorPalette Light = new()
    {
        Foreground = FromHex(0x1F2328),
        Muted = FromHex(0x59636E),
        Heading = FromHex(0x0969DA),
        Code = FromHex(0x953800),
        LinkText = FromHex(0x6639BA),
        ListMarker = FromHex(0x3B2300),
        Quote = FromHex(0x1A7F37),
        Html = FromHex(0xCF222E),
    };

    /// <summary>Gets the default text color.</summary>
    public required Color Foreground { get; init; }

    /// <summary>Gets the color for link destinations, fences, and rules.</summary>
    public required Color Muted { get; init; }

    /// <summary>Gets the heading color.</summary>
    public required Color Heading { get; init; }

    /// <summary>Gets the code color.</summary>
    public required Color Code { get; init; }

    /// <summary>Gets the link text color.</summary>
    public required Color LinkText { get; init; }

    /// <summary>Gets the list marker color.</summary>
    public required Color ListMarker { get; init; }

    /// <summary>Gets the block quote color.</summary>
    public required Color Quote { get; init; }

    /// <summary>Gets the raw HTML color.</summary>
    public required Color Html { get; init; }

    /// <summary>
    ///   Gets the palette for a theme.
    /// </summary>
    ///
    /// <param name="theme">The element's actual theme.</param>
    ///
    /// <returns>The palette.</returns>
    ///
    public static EditorPalette For(ElementTheme theme) => theme == ElementTheme.Light ? Light : Dark;

    /// <summary>
    ///   Builds a palette from an imported theme. The editor can't draw translucent text, so each color is blended
    ///   over the theme's background.
    /// </summary>
    ///
    /// <param name="theme">The imported theme.</param>
    ///
    /// <returns>The palette.</returns>
    ///
    public static EditorPalette FromImported(ImportedTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);

        var background = theme.GetColor(ThemeRole.Background);
        Color Get(ThemeRole role) => Blend(theme.GetColor(role), background);

        return new EditorPalette
        {
            Foreground = Get(ThemeRole.Foreground),
            Muted = Get(ThemeRole.Comment),
            Heading = Get(ThemeRole.Heading),
            Code = Get(ThemeRole.InlineCode),
            LinkText = Get(ThemeRole.Link),
            ListMarker = Get(ThemeRole.ListMarker),
            Quote = Get(ThemeRole.Quote),
            Html = Get(ThemeRole.Tag),
        };
    }

    /// <summary>
    ///   Converts an imported <c>0xRRGGBBAA</c> color to an opaque color, ignoring its alpha.
    /// </summary>
    ///
    /// <param name="rgba">The color.</param>
    ///
    /// <returns>The opaque color.</returns>
    ///
    public static Color ToOpaqueColor(uint rgba) => Color.FromArgb(0xFF, (byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8));

    private static Color Blend(uint rgba, uint background)
    {
        var alpha = (rgba & 0xFF) / 255.0;
        byte Mix(int shift) => (byte)Math.Round((((rgba >> shift) & 0xFF) * alpha) + (((background >> shift) & 0xFF) * (1 - alpha)));

        return Color.FromArgb(0xFF, Mix(24), Mix(16), Mix(8));
    }

    private static Color FromHex(uint rgb) => Color.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}
