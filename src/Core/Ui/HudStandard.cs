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

internal static class HudInk
{
    public const float HiLift = 0.76f, DimDarken = 0.22f;

    public const float InkFloorY = 0.45f, CautionFloorY = 0.45f, WarningFloorY = 0.22f;

    public const float LineFull = 1f, LineMid = 0.7f, LineLow = 0.4f;

    public static readonly Rgba TextEdge = new Rgba(3f / 255f, 14f / 255f, 21f / 255f, 1f);

    public static Rgba Ink(Rgba game)
    {
        // Reserve peak brightness for values. Non-green and neutral player themes retain their hue.
        float green = System.Math.Max(0f, game.G - System.Math.Max(game.R, game.B));
        return FloorY(new Rgba(game.R + green * 0.45f, game.G - green * 0.04f, game.B + green * 0.77f), InkFloorY);
    }

    public static Rgba Hi(Rgba ink) => Mix(ink.WithAlpha(1f), new Rgba(1f, 1f, 1f), HiLift);

    public static Rgba Dim(Rgba ink) => Mix(ink.WithAlpha(1f), TextEdge, DimDarken);

    public static Rgba Caution(Rgba game) => FloorY(Mix(game.WithAlpha(1f), new Rgba(1f, 0.56f, 0.48f), 0.5f), CautionFloorY);

    public static Rgba Warning(Rgba game) => FloorY(Mix(game.WithAlpha(1f), new Rgba(1f, 1f, 1f), 0.36f), WarningFloorY);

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

    public static float Text(float alpha) => alpha >= 0.5f ? 1f : alpha;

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
    public const float Alpha = 0.10f, Stroke = 0.70f, TextDilate = 0.12f, TextSoftness = 0.08f;
}

internal static class HudStroke
{
    public const float Hairline = 1f, Standard = 1.5f, Heavy = 2f;

    public static float Snap(float w) => w <= 1.25f ? Hairline : w <= 1.75f ? Standard : Heavy;
}
