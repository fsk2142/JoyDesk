using System.Windows.Media;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;

namespace JoyDesk.UI.Helpers;

/// <summary>
/// Pre-frozen WPF solid color brushes for the Light White & Emerald Green theme.
/// All foreground/background pairs meet WCAG 2.1 AA (>= 4.5:1) contrast requirements.
/// </summary>
internal static class UiPalette
{
    public static readonly WpfBrush White = Freeze(255, 255, 255);
    public static readonly WpfBrush SurfaceSubtle = Freeze(248, 250, 252);
    public static readonly WpfBrush TextPrimary = Freeze(15, 23, 42);
    public static readonly WpfBrush TextSecondary = Freeze(71, 85, 105);
    public static readonly WpfBrush TextMuted = Freeze(100, 116, 139); // Slate-500 (#64748B, 4.76:1 on white)

    public static readonly WpfBrush BorderHairline = Freeze(226, 232, 240);
    public static readonly WpfBrush BorderStrong = Freeze(203, 213, 225);
    public static readonly WpfBrush LineHairline = Freeze(203, 213, 225);

    public static readonly WpfBrush ActiveGreen = Freeze(21, 128, 61); // Emerald-700 (#15803D, 5.02:1 on white)
    public static readonly WpfBrush ActiveGreenBg = Freeze(220, 252, 231);
    public static readonly WpfBrush ActiveGreenBorder = Freeze(134, 239, 172);
    public static readonly WpfBrush ActiveGreenFill = Freeze(22, 163, 74);
    public static readonly WpfBrush EmeraldDarkText = Freeze(21, 128, 61);

    public static readonly WpfBrush SelectedBorder = Freeze(3, 105, 161); // Sky-700 (#0369A1, 5.94:1 on white)
    public static readonly WpfBrush SelectedBg = Freeze(224, 242, 254);
    public static readonly WpfBrush SkySoftBorder = Freeze(186, 230, 253);
    public static readonly WpfBrush SkyMidBorder = Freeze(125, 211, 252);
    public static readonly WpfBrush SkyDarkText = Freeze(3, 105, 161);

    public static readonly WpfBrush AmberWarn = Freeze(146, 64, 14); // Amber-800 (#92400E, 6.37:1 on #FEF3C7)
    public static readonly WpfBrush AmberSoftBg = Freeze(254, 243, 199);
    public static readonly WpfBrush AmberSoftBorder = Freeze(253, 230, 138);
    public static readonly WpfBrush SlateSoftBg = Freeze(241, 245, 249);
    public static readonly WpfBrush KeycapBg = Freeze(241, 245, 249);
    public static readonly WpfBrush KeycapSelectedBg = Freeze(186, 230, 253);
    public static readonly WpfBrush KeycapActiveBg = Freeze(187, 247, 208);

    public static readonly WpfBrush FailRedBg = Freeze(254, 226, 226);
    public static readonly WpfBrush FailRedBorder = Freeze(252, 165, 165);
    public static readonly WpfBrush FailRedFg = Freeze(185, 28, 28); // Red-700 (#B91C1C, 5.30:1 on #FEE2E2)

    private static SolidColorBrush Freeze(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(WpfColor.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
