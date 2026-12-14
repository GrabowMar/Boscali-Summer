using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

internal enum HudStep : byte { Label, Body, Value, Emphasis, Hero }

internal static class HudType
{
    public const float Label = 12f, Body = 14f, Value = 16f, Emphasis = 22f, Hero = 44f;

    public const float BodyRow = 20f, LabelRow = 16f, ShelfGap = 4f;

    public const float BoardBoost = 1f / 0.85f;

    public static float Of(HudStep step)
    {
        switch (step)
        {
            case HudStep.Body: return Body;
            case HudStep.Value: return Value;
            case HudStep.Emphasis: return Emphasis;
            case HudStep.Hero: return Hero;
            default: return Label;
        }
    }

    public static HudStep StepOf(float size)
    {
        if (size <= 12.5f) return HudStep.Label;
        if (size <= 15f) return HudStep.Body;
        if (size <= 18f) return HudStep.Value;
        return size <= 30f ? HudStep.Emphasis : HudStep.Hero;
    }

    public static float Snap(float size) => Of(StepOf(size));

    public static bool Bold(HudStep step, bool warning = false) => warning || step >= HudStep.Value;

    public static float Tracking(HudStep step) => step <= HudStep.Body ? 2f : step == HudStep.Value ? 1f : 0f;
}

/// <summary>The drawn type scale at 1080p, matched to the game HUD's 16-20 px readouts. HudType stays the authoring scale (AoaHud reads it).</summary>
internal static class NativeType
{
    public const float Label = 14f, Body = 18f, Value = 20f, Emphasis = 26f, Hero = 40f, Warning = 32f, WarningTracking = 2f;
    public const float BoardTextMax = 1.15f, MinScale = 0.75f, MaxScale = 1.6f;

    public static float Of(HudStep step)
    {
        switch (step)
        {
            case HudStep.Body: return Body;
            case HudStep.Value: return Value;
            case HudStep.Emphasis: return Emphasis;
            case HudStep.Hero: return Hero;
            default: return Label;
        }
    }

    /// <summary>The game's HUD text-size setting as a multiplier (40 is the game default).</summary>
    public static float Scale(float hudTextSize) =>
        float.IsNaN(hudTextSize) || float.IsInfinity(hudTextSize) || hudTextSize <= 0f ? 1f : System.Math.Max(MinScale, System.Math.Min(MaxScale, hudTextSize / 40f));

    /// <summary>An authored size (12/14/16/22/44) as drawn: its step's native size times the text scale, never under Label.</summary>
    public static float Drawn(float nominal, float typeScale) => System.Math.Max(Of(HudType.StepOf(nominal)) * typeScale, Label);
}

/// <summary>The one flash rule: frames flash at 3 Hz only at onset and in the terminal seconds; text never blinks.</summary>
internal static class HudFlash
{
    public const float Hz = 3f, OnsetS = 2f, TerminalS = 3f, OffAlpha = 0.25f;

    public static bool On(float t) => ((int)(t * Hz * 2f) & 1) == 0;

    public static bool Window(float sinceOnsetS, float ttiS) => sinceOnsetS < OnsetS || ttiS <= TerminalS;

    public static float FrameAlpha(float sinceOnsetS, float ttiS) => !Window(sinceOnsetS, ttiS) || On(sinceOnsetS) ? 1f : OffAlpha;
}

internal static class HudInk
{
    public const float HiLift = 0.76f, DimDarken = 0.22f;

    public const float InkFloorY = 0.45f, CautionFloorY = 0.45f, WarningFloorY = 0.22f;

    public const float LineFull = 1f, LineMid = 0.7f, LineLow = 0.4f;

    private static readonly Rgba FlatEdge = new Rgba(0f, 0.035f, 0f, 0.90f), VisorEdge = new Rgba(3f / 255f, 14f / 255f, 21f / 255f, 1f);

    /// <summary>The dark keyline under text and marks: deep green on Vanilla+, the visor navy on Default.</summary>
    public static Rgba TextEdge => HudLooks.Default ? VisorEdge : FlatEdge;

    public static Rgba Ink(Rgba game) => game.WithAlpha(1f);

    public static Rgba Hi(Rgba ink) => HudLooks.Default ? Mix(ink.WithAlpha(1f), new Rgba(1f, 1f, 1f), HiLift) : ink.WithAlpha(1f);

    public static Rgba Dim(Rgba ink) => HudLooks.Default ? Mix(ink.WithAlpha(1f), VisorEdge, DimDarken) : ink.WithAlpha(0.62f);

    public static Rgba Caution(Rgba game) => game.WithAlpha(1f);

    public static Rgba Warning(Rgba game) => game.WithAlpha(1f);

    /// <summary>The Default visor ink: the theme's green washed toward mint-cyan; non-green themes keep their hue.</summary>
    public static Rgba DefaultInk(Rgba game)
    {
        float green = System.Math.Max(0f, game.G - System.Math.Max(game.R, game.B));
        return FloorY(new Rgba(game.R + green * 0.45f, game.G - green * 0.04f, game.B + green * 0.77f), InkFloorY);
    }

    public static Rgba DefaultCaution(Rgba game) => FloorY(Mix(game.WithAlpha(1f), new Rgba(1f, 0.56f, 0.48f), 0.5f), CautionFloorY);

    public static Rgba DefaultWarning(Rgba game) => FloorY(Mix(game.WithAlpha(1f), new Rgba(1f, 1f, 1f), 0.36f), WarningFloorY);

    public static Rgba FloorY(Rgba c, float y)
    {
        if (c.RelativeLuminance >= y) return c;
        // Find the first five-percent lift meeting the contrast floor, even on very dark themes.
        int lo = 1, hi = 20;
        Rgba white = new Rgba(1f, 1f, 1f);
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (Mix(c, white, mid * 0.05f).RelativeLuminance < y) lo = mid + 1;
            else hi = mid;
        }
        return Mix(c, white, lo * 0.05f);
    }

    public static float Line(float alpha)
    {
        if (alpha >= 0.85f) return alpha > 1f ? 1f : LineFull;
        if (alpha >= 0.55f) return LineMid;
        return alpha >= 0.3f ? LineLow : alpha;
    }

    public const float DimText = 0.75f, FullFrom = 0.81f, FadeBelow = 0.5f;

    /// <summary>Three text tiers: full, the dim tier, or a fade passing through; no in-between greys.</summary>
    public static float Text(float alpha) => alpha >= FullFrom ? 1f : alpha >= FadeBelow ? DimText : alpha;

    /// <summary>Toward white by k, opaque: the emphasis tint that stays in the theme's hue.</summary>
    public static Rgba Lift(Rgba c, float k) => Mix(c, new Rgba(1f, 1f, 1f), k);

    public const float RangeNear = 5000f, RangeFar = 40000f, RangeSatFar = 0.35f, RangeValueFar = 0.65f;
    public const int RangeSteps = 16;

    public static int RangeStep(float metres)
    {
        float x = (metres - RangeNear) / (RangeFar - RangeNear);
        if (!(x > 0f)) return 0;
        if (x > 1f) x = 1f;
        float t = x * x * (3f - 2f * x);
        return (int)(t * (RangeSteps - 1) + 0.5f);
    }

    public static Rgba Range(Rgba ink, float metres)
    {
        int step = RangeStep(metres);
        if (step == 0) return ink;
        float k = step / (float)(RangeSteps - 1);
        float s = 1f - (1f - RangeSatFar) * k, v = 1f - (1f - RangeValueFar) * k;
        float l = 0.2126f * ink.R + 0.7152f * ink.G + 0.0722f * ink.B;
        return new Rgba(l + (ink.R - l) * s, l + (ink.G - l) * s, l + (ink.B - l) * s, ink.A * v);
    }

    private static Rgba Mix(Rgba a, Rgba b, float k) => new Rgba(a.R + (b.R - a.R) * k, a.G + (b.G - a.G) * k, a.B + (b.B - a.B) * k);
}

internal static class HudGlow
{
    public const float TextDilate = 0.12f, TextSoftness = 0.08f;

    /// <summary>The stroke halo: none on Vanilla+ (flat like the game), the soft visor halo on Default.</summary>
    public static float Alpha => HudLooks.Default ? 0.10f : 0f;

    public static float Stroke => HudLooks.Default ? 0.70f : 0f;
}

internal static class HudStroke
{
    public const float Hairline = 1f, Standard = 1.5f, Heavy = 2f;

    public static float Snap(float w) => w <= 1.25f ? Hairline : w <= 1.75f ? Standard : Heavy;
}
