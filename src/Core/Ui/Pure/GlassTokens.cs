namespace BoscaliSummer.Core.Ui.Pure;

/// <summary>What a colour means on a cockpit display. One meaning each, the same in every aircraft.</summary>
public enum GlassInk : byte
{
    /// <summary>A value of the aircraft.</summary>
    Data,
    /// <summary>The name or unit of a value, a scale.</summary>
    Label,
    /// <summary>Frames and dividers.</summary>
    Line,
    /// <summary>Safe, ready, locked.</summary>
    Normal,
    /// <summary>In transit, low, look soon.</summary>
    Caution,
    /// <summary>Act now.</summary>
    Warning,
    /// <summary>Selected or commanded by the pilot.</summary>
    Info,
    /// <summary>The aircraft's own colour: page name, tab, outline. Never a state.</summary>
    Accent,
    /// <summary>Something that is empty, off or gone.</summary>
    Off,
    Ground,
    Card,
    /// <summary>Text on a filled tab or a filled alert.</summary>
    Dark,
}

public enum GlassLevel : byte { None, Normal, Caution, Warning }

public enum GlassFace : byte { Label, Number }

public enum GlassAlign : byte { Left, Centre, Right }

/// <summary>
/// The measures of the display standard. A unit is 1.4 millimetres on the glass seen from 0.85 m, because the game looks into its
/// cockpits through a wide lens: at 1080 lines that is about one pixel. A screen farther away is laid out
/// with fewer, larger units, so a letter covers the same angle in every cockpit.
/// </summary>
public static class GlassRules
{
    public const float ReferenceDistance = 0.85f, MetresPerUnit = 0.0014f;

    // Heights of capitals.
    public const float Small = 4.0f, Text = 4.8f, Value = 6.2f, Large = 9.0f, Huge = 13f;
    public const float MinCap = 4.0f;

    public const float Hair = 0.35f, Thin = 0.55f, Line = 0.9f, Bold = 1.5f;

    public const float Margin = 3f, Gap = 2.4f, Pad = 3f;
    public const float Header = 10.5f, Alert = 8f, Tabs = 9f;

    /// <summary>From this size on a page shows its full layout, below it the compact one.</summary>
    public const float FullWidth = 205f, FullHeight = 140f;

    public const int MaxRuns = 120, MaxChars = 1400, MaxQuads = 3600, MaxLiveQuads = 900;

    /// <summary>Text and slow drawing per second. Only the horizon and the boot move with the frame.</summary>
    public const float SlowHz = 12f;

    /// <summary>Units per metre of glass for a screen at this distance from the eye.</summary>
    public static float UnitsPerMetre(float distance)
    {
        float k = distance / ReferenceDistance;
        if (!(k > 0.85f)) k = 0.85f;
        if (k > 8f) k = 8f;
        return 1f / (MetresPerUnit * k);
    }

    public static Rgba Colour(GlassInk ink, Rgba accent)
    {
        switch (ink)
        {
            case GlassInk.Data: return Rgb(0xE9F1F2);
            case GlassInk.Label: return Rgb(0x8FA3AB);
            case GlassInk.Line: return Rgb(0x33434B);
            case GlassInk.Normal: return Rgb(0x55D98A);
            case GlassInk.Caution: return Rgb(0xFFB23E);
            case GlassInk.Warning: return Rgb(0xFF4B3E);
            case GlassInk.Info: return Rgb(0x5CD6F5);
            case GlassInk.Accent: return accent;
            case GlassInk.Off: return Rgb(0x4B5A61);
            case GlassInk.Card: return Rgb(0x0E161A);
            case GlassInk.Dark: return Rgb(0x04080A);
            default: return Rgb(0x04080A);
        }
    }

    public static GlassInk Ink(GlassLevel level, GlassInk calm = GlassInk.Data) =>
        level == GlassLevel.Warning ? GlassInk.Warning : level == GlassLevel.Caution ? GlassInk.Caution :
        level == GlassLevel.Normal ? GlassInk.Normal : calm;

    public static Rgba Rgb(int hex) => new Rgba(((hex >> 16) & 255) / 255f, ((hex >> 8) & 255) / 255f, (hex & 255) / 255f, 1f);
}

/// <summary>Widths of the two faces, so that a page can measure its text without Unity.</summary>
public static class GlassFont
{
    // Rajdhani SemiBold, advances of U+0020 to U+007E in thousandths of an em; JetBrains Mono Bold is 0.6 em throughout.
    private static readonly short[] Cond =
    {
        238, 238, 344, 672, 518, 732, 610, 187, 297, 297, 401, 549, 199, 312, 199, 404, 528, 327, 487, 504, 533, 497, 515, 412, 533, 515,
        199, 199, 544, 554, 554, 469, 749, 548, 552, 540, 555, 480, 454, 543, 574, 253, 513, 548, 450, 715, 583, 552, 528, 564, 542, 548,
        434, 557, 513, 802, 526, 508, 506, 309, 404, 309, 494, 372, 287, 512, 518, 405, 518, 493, 335, 514, 517, 233, 233, 456, 233, 787,
        517, 504, 518, 512, 335, 435, 351, 517, 448, 691, 443, 467, 432, 308, 222, 308, 549,
    };

    /// <summary>Height of a capital in ems.</summary>
    public static float CapHeight(GlassFace face) => face == GlassFace.Label ? 0.643f : 0.73f;

    public static float Advance(GlassFace face, char c)
    {
        if (face == GlassFace.Number) return 0.6f;
        if (c >= ' ' && c <= '~') return Cond[c - ' '] / 1000f;
        return c == '\u00B0' ? 0.348f : 0.51f;
    }

    public static bool Has(char c) => (c >= ' ' && c <= '~') || c == '\u00B0' || c == '\u00D7';
}
