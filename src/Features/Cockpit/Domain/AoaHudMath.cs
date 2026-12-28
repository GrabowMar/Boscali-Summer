using System;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Cockpit.Domain;

internal enum AoaHudTone : byte
{
    Normal = 0,
    Warning = 1,
    Alert = 2,
}

/// <summary>
/// Pure maths for the angle of attack (AoA) arc on the HUD: limiter and override zones, warning colour, readout text,
/// anchor position and the tether from nose to velocity vector.
/// </summary>
internal static class AoaHudMath
{
    // Lower-left combiner glass continuation below native AoADisplay and ArcsHud,
    // strictly outside |x| >= 195 ref px so pitch ladder and centre callouts stay clear.
    public const float DefaultAnchorX = -265f;
    public const float DefaultAnchorY = -167f;
    public const float MinAnchorY = -230f;
    public const float MaxAnchorY = -145f;
    public const float MinClearBelowAoaPx = 20f;
    public const float GaugeTopExtent = 48f;

    // Curved vertical alpha arc echoing ArcsHud's circular left-side geometry.
    public const float ArcCenterX = 74f;
    public const float ArcCenterY = 0f;
    public const float ArcRadius = 112f;
    public const float ArcBottomDeg = 205f;
    public const float ArcTopDeg = 155f;

    // Piecewise two-zone arc: 0..LimiterDeg uses 64% of arc for high combat resolution;
    // LimiterDeg..OverrideCeilingDeg uses the upper 36% over-alpha band with zero scale jump.
    public const float CarefreeShare = 0.64f;
    public const float OptimalLiftDeg = 9f;
    public const float DefaultLimiterDeg = 31f;
    public const float DefaultCritDeg = 22f;
    public const float DefaultCeilingDeg = 75f;

    // Velocity-vector disconnect tether thresholds.
    public const float TetherMinAlphaDeg = 18f;
    public const float TetherFullAlphaDeg = 26f;
    public const float TetherMinSpeedMps = 15f;
    public const float TetherNoseTrimPx = 14f;
    public const float TetherFpvTrimPx = 14f;

    public static float SafeLimiter(float limiterDeg) =>
        float.IsFinite(limiterDeg) && limiterDeg >= 10f && limiterDeg <= 60f ? limiterDeg : DefaultLimiterDeg;

    public static float SafeCeiling(float ceilingDeg, float limiterDeg)
    {
        float lim = SafeLimiter(limiterDeg);
        if (!float.IsFinite(ceilingDeg) || ceilingDeg <= lim + 5f) return Math.Max(DefaultCeilingDeg, lim + 20f);
        return Math.Min(90f, ceilingDeg);
    }

    public static float SafeCrit(float critDeg, float limiterDeg)
    {
        float lim = SafeLimiter(limiterDeg);
        if (!float.IsFinite(critDeg) || critDeg <= 5f) return Math.Min(DefaultCritDeg, lim * 0.75f);
        return Math.Min(critDeg, lim - 1f);
    }

    public static float AlphaToFraction(float alphaDeg, float limiterDeg, float ceilingDeg)
    {
        if (!float.IsFinite(alphaDeg) || alphaDeg <= 0f) return 0f;
        float lim = SafeLimiter(limiterDeg);
        float ceil = SafeCeiling(ceilingDeg, lim);
        if (alphaDeg <= lim) return (alphaDeg / lim) * CarefreeShare;
        float over = (alphaDeg - lim) / Math.Max(1f, ceil - lim);
        if (over > 1f) over = 1f;
        return CarefreeShare + over * (1f - CarefreeShare);
    }

    public static float FractionToAngleDeg(float fraction)
    {
        float f = fraction < 0f ? 0f : fraction > 1f ? 1f : fraction;
        return ArcBottomDeg + (ArcTopDeg - ArcBottomDeg) * f;
    }

    public static AoaHudTone ToneOf(in AoaTelemetry t)
    {
        if (t.OverrideEngaged || t.InPostStall) return AoaHudTone.Alert;
        float lim = SafeLimiter(t.LimiterDeg);
        float absAlpha = float.IsFinite(t.AlphaDeg) ? Math.Abs(t.AlphaDeg) : 0f;
        if (t.Recovering || absAlpha >= lim * 0.80f || t.Buffet01 >= 0.25f) return AoaHudTone.Warning;
        return AoaHudTone.Normal;
    }

    public static bool ShowUnderDeclutter(BoardDeclutter declutter, in AoaTelemetry t)
    {
        if (declutter != BoardDeclutter.Minimal) return true;
        return t.OverrideEngaged || t.Recovering || t.InPostStall || ToneOf(t) != AoaHudTone.Normal;
    }

    public static float PulseAlpha(float now, bool reducedMotion)
    {
        if (reducedMotion || !float.IsFinite(now)) return 1f;
        float wave = 0.5f + 0.5f * (float)Math.Sin(now * Math.PI * 5.0);
        return 0.62f + 0.38f * wave;
    }

    public static float TetherAlpha(float absAlphaDeg)
    {
        if (!float.IsFinite(absAlphaDeg) || absAlphaDeg <= TetherMinAlphaDeg) return 0f;
        float u = (absAlphaDeg - TetherMinAlphaDeg) / (TetherFullAlphaDeg - TetherMinAlphaDeg);
        if (u > 1f) u = 1f;
        return 0.35f + 0.57f * u;
    }

    public static float ClampAnchorY(float measuredAoaBottomY, bool hasAoaBottom)
    {
        float y = DefaultAnchorY;
        if (hasAoaBottom && float.IsFinite(measuredAoaBottomY))
        {
            float clearY = measuredAoaBottomY - MinClearBelowAoaPx - GaugeTopExtent;
            if (clearY < y) y = clearY;
        }
        if (y < MinAnchorY) return MinAnchorY;
        if (y > MaxAnchorY) return MaxAnchorY;
        return y;
    }

    public static bool TrimSegment(
        float ax, float ay, float bx, float by,
        float trimA, float trimB,
        out float x0, out float y0, out float x1, out float y1)
    {
        x0 = y0 = x1 = y1 = 0f;
        if (!float.IsFinite(ax) || !float.IsFinite(ay) || !float.IsFinite(bx) || !float.IsFinite(by)) return false;
        float dx = bx - ax, dy = by - ay;
        float len = (float)Math.Sqrt(dx * dx + dy * dy);
        if (len <= trimA + trimB + 4f) return false;
        float ux = dx / len, uy = dy / len;
        x0 = ax + ux * trimA;
        y0 = ay + uy * trimA;
        x1 = bx - ux * trimB;
        y1 = by - uy * trimB;
        return true;
    }

    public static void ClampEndpointToBox(float ax, float ay, ref float bx, ref float by, float maxAbsX, float maxAbsY)
    {
        if (!float.IsFinite(ax) || !float.IsFinite(ay) || !float.IsFinite(bx) || !float.IsFinite(by)) return;
        float dx = bx - ax, dy = by - ay;
        float t = 1f;
        if (dx > 1e-4f && bx > maxAbsX) t = Math.Min(t, (maxAbsX - ax) / dx);
        else if (dx < -1e-4f && bx < -maxAbsX) t = Math.Min(t, (-maxAbsX - ax) / dx);
        if (dy > 1e-4f && by > maxAbsY) t = Math.Min(t, (maxAbsY - ay) / dy);
        else if (dy < -1e-4f && by < -maxAbsY) t = Math.Min(t, (-maxAbsY - ay) / dy);
        if (t < 0f) t = 0f;
        if (t < 1f)
        {
            bx = ax + dx * t;
            by = ay + dy * t;
        }
    }

    public static int FormatAlpha(char[] buf, float alphaDeg, bool hasAlphaGlyph)
    {
        int n = AvNumFormat.Append(buf, 0, hasAlphaGlyph ? "\u03b1 " : "AOA ");
        n = AvNumFormat.Write(buf, n, float.IsFinite(alphaDeg) ? alphaDeg : 0f, 1);
        if (n < buf.Length) buf[n++] = '\u00b0';
        return n;
    }

    public static int FormatLimit(char[] buf, bool overrideEngaged, float limiterDeg, float ceilingDeg)
    {
        float lim = SafeLimiter(limiterDeg);
        float shown = overrideEngaged ? SafeCeiling(ceilingDeg, lim) : lim;
        int n = AvNumFormat.Append(buf, 0, overrideEngaged ? "MAX " : "LIM ");
        n = AvNumFormat.Write(buf, n, Math.Round(shown, MidpointRounding.AwayFromZero), 0);
        if (n < buf.Length) buf[n++] = '\u00b0';
        return n;
    }
}
