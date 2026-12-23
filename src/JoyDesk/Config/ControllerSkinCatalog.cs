using System.Windows.Media;
using JoyDesk.Core;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace JoyDesk.Models;

/// <summary>
/// Curated official & custom controller skins for the 3D stage, plus Nintendo Switch SPI 0x6050
/// (12-byte Body/Buttons/LeftGrip/RightGrip RGB) hardware edition auto-detection.
/// </summary>
public sealed record ControllerSkinDefinition(
    string Id,
    string DisplayName,
    string BadgeText,
    string SwatchHexA,
    string SwatchHexB,
    // Switch Pro rich-contrast colors (calibrated for bright light stage — never washed out)
    string ProShellTopHex,
    string ProShellBottomHex,
    string ProGripLeftHex,
    string ProGripRightHex,
    string ProButtonHex,
    string ProShoulderHex,
    string ProStickHex,
    string ProRingHex,
    string ProGlyphHex,
    string? ProShellTextureUri,
    // Joy-Con L & R rich-contrast colors / textures
    string JoyLeftTopHex,
    string? JoyLeftBottomHex,
    string JoyRightTopHex,
    string? JoyRightBottomHex,
    bool JoyBackWhite,
    string? JoyLeftTextureUri,
    string? JoyRightTextureUri,
    // Independent WaterRippleBase accent colors (bling-bling light-stage glow)
    string RipplePrimaryHex,
    string RippleSecondaryHex);

public static class ControllerSkinCatalog
{
    public const string AutoSkinId = "Auto";
    public const string StandardSkinId = "Standard";
    public const string Splatoon3SkinId = "Splatoon3";
    public const string TotkSkinId = "TearsOfTheKingdom";
    public const string GlacierWhiteSkinId = "GlacierWhite";
    public const string AnimalCrossingSkinId = "AnimalCrossing";

    private const string PackBase = "pack://application:,,,/JoyDesk;component/Assets/Models/";

    public static readonly IReadOnlyList<ControllerSkinDefinition> Skins =
    [
        new(
            StandardSkinId,
            "经典烟熏黑 / 电光蓝红",
            "官方经典款",
            "#2A2E38", "#0AB9E6",
            ProShellTopHex: "#363B45",
            ProShellBottomHex: "#191C22",
            ProGripLeftHex: "#1E2229",
            ProGripRightHex: "#1E2229",
            ProButtonHex: "#15181F",
            ProShoulderHex: "#1E222A",
            ProStickHex: "#161920",
            ProRingHex: "#272C36",
            ProGlyphHex: "#E2E8F0",
            ProShellTextureUri: PackBase + "tex_pro_standard.jpg",
            JoyLeftTopHex: "#0AB9E6",
            JoyLeftBottomHex: null,
            JoyRightTopHex: "#FF3C28",
            JoyRightBottomHex: null,
            JoyBackWhite: false,
            JoyLeftTextureUri: null,
            JoyRightTextureUri: null,
            RipplePrimaryHex: "#38BDF8",
            RippleSecondaryHex: "#7DD3FC"),

        new(
            Splatoon3SkinId,
            "斯普拉遁 3 限定版",
            "斯普拉遁 3 限定",
            "#3B4BE8", "#CBE81C",
            ProShellTopHex: "#232730",
            ProShellBottomHex: "#171A21",
            ProGripLeftHex: "#3948E6",
            ProGripRightHex: "#C8E619",
            ProButtonHex: "#14171D",
            ProShoulderHex: "#1E222B",
            ProStickHex: "#15181F",
            ProRingHex: "#262A34",
            ProGlyphHex: "#F1F5F9",
            ProShellTextureUri: PackBase + "tex_pro_splatoon3.jpg",
            JoyLeftTopHex: "#1D4ED8",
            JoyLeftBottomHex: "#7C3AED",
            JoyRightTopHex: "#FACC15",
            JoyRightBottomHex: "#84CC16",
            JoyBackWhite: true,
            JoyLeftTextureUri: PackBase + "tex_jc_splatoon3_l.jpg",
            JoyRightTextureUri: PackBase + "tex_jc_splatoon3_r.jpg",
            RipplePrimaryHex: "#38BDF8",
            RippleSecondaryHex: "#A3E635"),

        new(
            TotkSkinId,
            "王国之泪限定版",
            "王国之泪限定",
            "#1B1E24", "#D7BC77",
            ProShellTopHex: "#1B1E25",
            ProShellBottomHex: "#14171D",
            ProGripLeftHex: "#1B1E25",
            ProGripRightHex: "#F3F5F8",
            ProButtonHex: "#14171D",
            ProShoulderHex: "#1E222A",
            ProStickHex: "#15181F",
            ProRingHex: "#282C34",
            ProGlyphHex: "#F1F5F9",
            ProShellTextureUri: PackBase + "tex_pro_totk.jpg",
            JoyLeftTopHex: "#D7BC77",
            JoyLeftBottomHex: null,
            JoyRightTopHex: "#D7BC77",
            JoyRightBottomHex: null,
            JoyBackWhite: true,
            JoyLeftTextureUri: PackBase + "tex_jc_totk_l.jpg",
            JoyRightTextureUri: PackBase + "tex_jc_totk_r.jpg",
            RipplePrimaryHex: "#EAB308",
            RippleSecondaryHex: "#2DD4BF"),

        new(
            GlacierWhiteSkinId,
            "冰川纯白 / OLED 白",
            "冰川纯白",
            "#F3F4F6", "#262A33",
            ProShellTopHex: "#F2F3F5",
            ProShellBottomHex: "#E2E5EA",
            ProGripLeftHex: "#EAECEF",
            ProGripRightHex: "#EAECEF",
            ProButtonHex: "#1E222A",
            ProShoulderHex: "#D5D9E0",
            ProStickHex: "#1B1F27",
            ProRingHex: "#262A33",
            ProGlyphHex: "#F8FAFC",
            ProShellTextureUri: null,
            JoyLeftTopHex: "#F3F4F6",
            JoyLeftBottomHex: null,
            JoyRightTopHex: "#F3F4F6",
            JoyRightBottomHex: null,
            JoyBackWhite: true,
            JoyLeftTextureUri: null,
            JoyRightTextureUri: null,
            RipplePrimaryHex: "#60A5FA",
            RippleSecondaryHex: "#BAE6FD"),

        new(
            AnimalCrossingSkinId,
            "动森薄荷绿 / 天空蓝",
            "动森限定",
            "#82E8B5", "#7CDCF2",
            ProShellTopHex: "#F4F3EE",
            ProShellBottomHex: "#E4E2DA",
            ProGripLeftHex: "#82E8B5",
            ProGripRightHex: "#7CDCF2",
            ProButtonHex: "#222730",
            ProShoulderHex: "#DCE2E0",
            ProStickHex: "#1E222A",
            ProRingHex: "#7CE5B5",
            ProGlyphHex: "#F8FAFC",
            ProShellTextureUri: null,
            JoyLeftTopHex: "#82E8B5",
            JoyLeftBottomHex: null,
            JoyRightTopHex: "#7CDCF2",
            JoyRightBottomHex: null,
            JoyBackWhite: true,
            JoyLeftTextureUri: null,
            JoyRightTextureUri: null,
            RipplePrimaryHex: "#14B8A6",
            RippleSecondaryHex: "#38BDF8"),
    ];

    public static string NormalizeSkinId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return AutoSkinId;
        string trimmed = id.Trim();
        if (string.Equals(trimmed, AutoSkinId, StringComparison.OrdinalIgnoreCase))
            return AutoSkinId;
        foreach (var s in Skins)
        {
            if (string.Equals(s.Id, trimmed, StringComparison.OrdinalIgnoreCase))
                return s.Id;
        }
        return AutoSkinId;
    }

    public static ControllerSkinDefinition Resolve(string? configuredSkinId, string? detectedSkinId)
    {
        string norm = NormalizeSkinId(configuredSkinId);
        string targetId = string.Equals(norm, AutoSkinId, StringComparison.OrdinalIgnoreCase)
            ? (string.IsNullOrWhiteSpace(detectedSkinId) ? StandardSkinId : detectedSkinId)
            : norm;

        foreach (var s in Skins)
        {
            if (string.Equals(s.Id, targetId, StringComparison.OrdinalIgnoreCase))
                return s;
        }
        return Skins[0];
    }

    public static Color ParseColor(string hex)
    {
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }
        catch
        {
            return Colors.SlateGray;
        }
    }

    /// <summary>
    /// Matches Nintendo Switch SPI Flash 0x6050..0x605B (12 bytes: Body RGB, Buttons RGB, LeftGrip RGB, RightGrip RGB)
    /// against known official Nintendo edition color signatures.
    /// </summary>
    public static string MatchEditionFromSpiColors(byte[]? spi12, ControllerMode mode)
    {
        if (spi12 is null || spi12.Length < 6)
            return StandardSkinId;

        // Ignore unprogrammed / invalid 0xFF 0xFF 0xFF 0xFF 0xFF 0xFF SPI flash
        bool allFf = true;
        for (int i = 0; i < Math.Min(spi12.Length, 12); i++)
        {
            if (spi12[i] != 0xFF) { allFf = false; break; }
        }
        if (allFf) return StandardSkinId;

        byte bodyR = spi12[0], bodyG = spi12[1], bodyB = spi12[2];
        bool hasGrips = spi12.Length >= 12 && !(spi12[6] == 0xFF && spi12[7] == 0xFF && spi12[8] == 0xFF);
        byte glR = hasGrips ? spi12[6] : bodyR, glG = hasGrips ? spi12[7] : bodyG, glB = hasGrips ? spi12[8] : bodyB;
        byte grR = hasGrips ? spi12[9] : bodyR, grG = hasGrips ? spi12[10] : bodyG, grB = hasGrips ? spi12[11] : bodyB;

        if (mode == ControllerMode.SwitchPro)
        {
            // Splatoon 3 Pro: Blue-ish left grip + Yellow-green right grip (or swapped)
            bool leftBlue = glB > 130 && glB > glR + 40;
            bool rightYellow = grR > 150 && grG > 170 && grB < 110;
            bool leftYellow = glR > 150 && glG > 170 && glB < 110;
            bool rightBlue = grB > 130 && grB > grR + 40;
            if ((leftBlue && rightYellow) || (leftYellow && rightBlue))
                return Splatoon3SkinId;

            // Tears of the Kingdom Pro: dark left grip + bright white right grip
            bool leftDark = (glR + glG + glB) / 3 < 95;
            bool rightWhite = (grR + grG + grB) / 3 > 185;
            if (leftDark && rightWhite)
                return TotkSkinId;

            // Glacier / White custom Pro
            if ((bodyR + bodyG + bodyB) / 3 > 195)
                return GlacierWhiteSkinId;

            return StandardSkinId;
        }

        // Joy-Con editions (SPI body RGB of L or R)
        // TOTK Gold Joy-Con: warm champagne gold (~#D2B45A: R~210, G~180, B~90) — exclude bright Neon Yellow (~#E6DB4D: G>205, R-G<15)
        if (bodyR >= 175 && bodyR <= 230 && bodyG >= 140 && bodyG <= 198 && bodyB >= 55 && bodyB <= 128 &&
            bodyR > bodyG + 14 && bodyR > bodyB + 55)
            return TotkSkinId;

        // OLED Pure White Joy-Con (~#E6E6E6)
        if (bodyR > 205 && bodyG > 205 && bodyB > 205)
            return GlacierWhiteSkinId;

        // Animal Crossing Mint (#82FF96 / #78E2C2) or Pastel Sky (#96F5F5)
        if (bodyG > 185 && bodyB > 160 && bodyR < 175)
            return AnimalCrossingSkinId;

        // Splatoon 3 Joy-Con (deep blue-violet #6455F5 or vivid lemon-yellow #F0E628; excludes standard Neon Yellow ~230,219,77 & Neon Purple)
        if ((bodyR >= 232 && bodyG >= 224 && bodyB <= 60) ||
            (bodyB >= 210 && bodyR >= 75 && bodyR <= 130 && bodyG >= 60 && bodyG <= 110))
            return Splatoon3SkinId;

        return StandardSkinId;
    }
}
