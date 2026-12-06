using System;

namespace BoscaliSummer.Core.Ui.Pure;

public readonly struct Rgba
{
    public readonly float R;
    public readonly float G;
    public readonly float B;
    public readonly float A;

    public Rgba(float r, float g, float b, float a = 1f)
    {
        R = r;
        G = g;
        B = b;
        A = a;
    }

    public Rgba WithAlpha(float a) => new Rgba(R, G, B, a);

    public float RelativeLuminance =>
        0.2126f * Linear(R) + 0.7152f * Linear(G) + 0.0722f * Linear(B);

    private static float Linear(float c) =>
        c <= 0.03928f ? c / 12.92f : (float)System.Math.Pow((c + 0.055f) / 1.055f, 2.4);

    public static float Contrast(Rgba a, Rgba b)
    {
        float la = a.RelativeLuminance;
        float lb = b.RelativeLuminance;
        if (la < lb) { float t = la; la = lb; lb = t; }
        return (la + 0.05f) / (lb + 0.05f);
    }
}

public enum AvButtonStyle
{
    Default,
    Primary,
    Quiet,
    Danger,
    Tab,
    Toggle,
}

public static class AvTokens
{
    public static readonly Rgba Ground = new Rgba(0.020f, 0.039f, 0.059f, 0.985f);
    public static readonly Rgba Surface = new Rgba(0.039f, 0.078f, 0.110f, 0.980f);
    public static readonly Rgba SurfaceRaised = new Rgba(0.071f, 0.133f, 0.173f, 0.980f);
    public static readonly Rgba SurfaceInert = new Rgba(0.031f, 0.071f, 0.094f, 0.960f);
    public static readonly Rgba Hairline = new Rgba(0.212f, 0.376f, 0.427f, 0.750f);
    public static readonly Rgba Frame = new Rgba(0.353f, 0.620f, 0.686f, 0.900f);
    public static readonly Rgba PanelEdge = new Rgba(0.260f, 0.490f, 0.550f, 0.900f);

    public static readonly Rgba TextPrimary = new Rgba(0.929f, 0.973f, 0.980f, 1f);
    public static readonly Rgba TextDim = new Rgba(0.737f, 0.847f, 0.871f, 1f);
    public static readonly Rgba TextMuted = new Rgba(0.467f, 0.588f, 0.631f, 1f);
    public static readonly Rgba TextInk = new Rgba(0.004f, 0.047f, 0.024f, 1f);
    public static readonly Rgba RailInfo = new Rgba(0.500f, 0.760f, 0.850f, 1f);
    public static readonly Rgba RailInert = new Rgba(0.239f, 0.337f, 0.376f, 0.650f);

    public const float Space2 = 8f;
    public const float RowHeight = 30f;

    public const float FontTitle = 16f;
    public const float FontLead = 13f;
    public const float FontBody = 12f;
    public const float FontSmall = 11f;
    public const float FontMicro = 11f;

    public const float PanelWidth = 512f;
    public const float PanelHeight = 596f;
    public const float PanelHeightMax = 1064f;
    public const float BayReserve = 16f;
}

public enum AvFxKind { None = 0, Shine = 1, Glow = 2, Dissolve = 3, Scan = 4, Pulse = 5 }

public enum AvFxTier { Off = 0, Lite = 1, Full = 2 }

public static class AvFxPacking
{
    public const float AnimationSpeed = 2f;

    public static float DurationOf(AvFxKind k)
    {
        switch (k)
        {
            case AvFxKind.Shine: return 0.40f / AnimationSpeed;
            case AvFxKind.Dissolve: return 0.35f / AnimationSpeed;
            case AvFxKind.Scan: return 0.25f / AnimationSpeed;
            default: return 0f;
        }
    }

    public static bool IsTimed(AvFxKind k) => DurationOf(k) > 0f;

    public static AvFxKind Resolve(AvFxKind requested, AvFxTier tier, bool reducedMotion)
    {
        if (tier == AvFxTier.Off || requested == AvFxKind.None) return AvFxKind.None;
        if (IsTimed(requested) && (reducedMotion || tier == AvFxTier.Lite)) return AvFxKind.None;
        if (requested == AvFxKind.Pulse && reducedMotion) return AvFxKind.None;
        return requested;
    }

    public static float Aspect(float w, float h) => h <= 0f ? 1f : w / h;
    public static float U(float x, float xMin, float w) => w <= 0f ? 0f : (x - xMin) / w;
    public static float V(float y, float yMin, float h) => h <= 0f ? 0f : (y - yMin) / h;
}
