using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Cockpit.Domain;

internal readonly struct HmdDeclutterMask
{
    public readonly bool ShowNav;
    public readonly bool ShowWarOps;
    public readonly bool ShowThreats;
    public readonly bool ShowShots;
    public readonly bool ShowMarkpoint;
    public readonly bool ShowRunwayAr;

    public HmdDeclutterMask(
        bool showNav,
        bool showWarOps,
        bool showThreats,
        bool showShots,
        bool showMarkpoint,
        bool showRunwayAr)
    {
        ShowNav = showNav;
        ShowWarOps = showWarOps;
        ShowThreats = showThreats;
        ShowShots = showShots;
        ShowMarkpoint = showMarkpoint;
        ShowRunwayAr = showRunwayAr;
    }

    public static HmdDeclutterMask For(BoardDeclutter level) => level switch
    {
        BoardDeclutter.Lean => new HmdDeclutterMask(
            showNav: false,
            showWarOps: false,
            showThreats: true,
            showShots: true,
            showMarkpoint: true,
            showRunwayAr: true),
        BoardDeclutter.Minimal => new HmdDeclutterMask(
            showNav: false,
            showWarOps: false,
            showThreats: false,
            showShots: false,
            showMarkpoint: false,
            showRunwayAr: false),
        _ => new HmdDeclutterMask(
            showNav: true,
            showWarOps: true,
            showThreats: true,
            showShots: true,
            showMarkpoint: true,
            showRunwayAr: true),
    };
}

internal readonly struct EllipseClampResult
{
    public readonly float X;
    public readonly float Y;
    public readonly float AngleDeg;
    public readonly bool OnScreen;
    public readonly int Side;

    public EllipseClampResult(float x, float y, float angleDeg, bool onScreen, int side)
    {
        X = x;
        Y = y;
        AngleDeg = angleDeg;
        OnScreen = onScreen;
        Side = side;
    }
}

internal readonly struct BreakXGeometry
{
    public readonly float Ax0, Ay0, Ax1, Ay1;
    public readonly float Bx0, By0, Bx1, By1;
    public readonly float Cx0, Cy0, Cx1, Cy1;
    public readonly float Dx0, Dy0, Dx1, Dy1;

    public BreakXGeometry(
        float ax0, float ay0, float ax1, float ay1,
        float bx0, float by0, float bx1, float by1,
        float cx0, float cy0, float cx1, float cy1,
        float dx0, float dy0, float dx1, float dy1)
    {
        Ax0 = ax0; Ay0 = ay0; Ax1 = ax1; Ay1 = ay1;
        Bx0 = bx0; By0 = by0; Bx1 = bx1; By1 = by1;
        Cx0 = cx0; Cy0 = cy0; Cx1 = cx1; Cy1 = cy1;
        Dx0 = dx0; Dy0 = dy0; Dx1 = dx1; Dy1 = dy1;
    }

    public void GetArm(int index, out float x0, out float y0, out float x1, out float y1)
    {
        switch (index)
        {
            case 0: x0 = Ax0; y0 = Ay0; x1 = Ax1; y1 = Ay1; return;
            case 1: x0 = Bx0; y0 = By0; x1 = Bx1; y1 = By1; return;
            case 2: x0 = Cx0; y0 = Cy0; x1 = Cx1; y1 = Cy1; return;
            default: x0 = Dx0; y0 = Dy0; x1 = Dx1; y1 = Dy1; return;
        }
    }
}

internal static class ArHmdDomain
{
    public const float EllipseRxShare = 0.40f;
    public const float EllipseRyShare = 0.38f;
    public const float RearHysteresisDeg = 4f;

    public const float RunwayArMaxDistM = 10000f;
    public const float RunwayArMinAlignCos = 0.707f;
    public const float DefaultGlideslopeDeg = 5f;
    public const float MinGlideslopeDeg = 3f;
    public const float MaxGlideslopeDeg = 8f;

    public const float JhmcsLocatorMinDeg = 18f;
    public const float ObjectiveDedupM = 250f;

    public const float OccludedAlpha = 0.38f;
    public const float LosCheckIntervalS = 0.25f;
    public const int MaxLosRaycastsPerFrame = 2;

    public static void EllipseRadii(float canvasW, float canvasH, out float rx, out float ry)
    {
        rx = float.IsFinite(canvasW) && canvasW > 0f ? EllipseRxShare * canvasW : 0f;
        ry = float.IsFinite(canvasH) && canvasH > 0f ? EllipseRyShare * canvasH : 0f;
    }

    public static int RearHysteresisSide(float localX, float localZ, int prevSide)
    {
        if (localZ > 0f) return localX >= 0f ? 1 : -1;
        double rearAzDeg = Math.Atan2(localX, -localZ) * (180.0 / Math.PI);
        if (prevSide > 0) return rearAzDeg < -RearHysteresisDeg ? -1 : 1;
        if (prevSide < 0) return rearAzDeg > RearHysteresisDeg ? 1 : -1;
        return localX >= 0f ? 1 : -1;
    }

    public static EllipseClampResult ClampToEllipse(
        float localX,
        float localY,
        float localZ,
        bool hasProjected,
        float projX,
        float projY,
        float canvasW,
        float canvasH,
        int prevSide)
    {
        EllipseRadii(canvasW, canvasH, out float rx, out float ry);
        if (rx <= 1e-3f || ry <= 1e-3f)
            return new EllipseClampResult(0f, 0f, 0f, false, prevSide >= 0 ? 1 : -1);

        if (localZ > 0f)
        {
            int side = localX >= 0f ? 1 : -1;
            if (hasProjected && float.IsFinite(projX) && float.IsFinite(projY))
            {
                double nx = projX / rx;
                double ny = projY / ry;
                double d2 = nx * nx + ny * ny;
                if (d2 <= 1.0)
                    return new EllipseClampResult(projX, projY, Atan2Deg(projY, projX), onScreen: true, side);
                double d = Math.Sqrt(d2);
                float cx = (float)(projX / d);
                float cy = (float)(projY / d);
                return new EllipseClampResult(cx, cy, Atan2Deg(cy, cx), onScreen: false, side);
            }

            return ClampDirection(localX, localY, rx, ry, side);
        }

        int rearSide = RearHysteresisSide(localX, localZ, prevSide);
        float horiz = (float)Math.Sqrt((double)localX * localX + (double)localZ * localZ);
        float dirX = rearSide * horiz;
        float dirY = localY;
        return ClampDirection(dirX, dirY, rx, ry, rearSide);
    }

    private static EllipseClampResult ClampDirection(float dirX, float dirY, float rx, float ry, int side)
    {
        if (!float.IsFinite(dirX) || !float.IsFinite(dirY) ||
            (Math.Abs(dirX) < 1e-6f && Math.Abs(dirY) < 1e-6f))
        {
            dirX = side;
            dirY = 0f;
        }
        double nx = dirX / rx;
        double ny = dirY / ry;
        double d = Math.Sqrt(nx * nx + ny * ny);
        if (d < 1e-9)
            return new EllipseClampResult(side * rx, 0f, side >= 0 ? 0f : 180f, onScreen: false, side);
        float cx = (float)(dirX / d);
        float cy = (float)(dirY / d);
        return new EllipseClampResult(cx, cy, Atan2Deg(cy, cx), onScreen: false, side);
    }

    public static bool IsRunwayArActive(bool gearDown, bool autoland, float distM, float alignCos) =>
        (gearDown || autoland)
        && float.IsFinite(distM) && distM >= 0f && distM <= RunwayArMaxDistM
        && float.IsFinite(alignCos) && alignCos >= RunwayArMinAlignCos;

    public static float ClampGlideslopeDeg(float slopeDeg)
    {
        if (!float.IsFinite(slopeDeg)) return DefaultGlideslopeDeg;
        return slopeDeg < MinGlideslopeDeg ? MinGlideslopeDeg : slopeDeg > MaxGlideslopeDeg ? MaxGlideslopeDeg : slopeDeg;
    }

    public static float GlideslopeHeightOffset(float horizontalDistM, float slopeDeg)
    {
        if (!float.IsFinite(horizontalDistM) || horizontalDistM <= 0f) return 0f;
        double rad = ClampGlideslopeDeg(slopeDeg) * (Math.PI / 180.0);
        return (float)(horizontalDistM * Math.Tan(rad));
    }

    public static float GlideslopeErrorDeg(float heightAboveTouchdownM, float horizontalDistM, float slopeDeg)
    {
        if (!float.IsFinite(heightAboveTouchdownM) || !float.IsFinite(horizontalDistM)) return 0f;
        float d = horizontalDistM < 30f ? 30f : horizontalDistM;
        float actualDeg = (float)(Math.Atan2(heightAboveTouchdownM, d) * (180.0 / Math.PI));
        return actualDeg - ClampGlideslopeDeg(slopeDeg);
    }

    public static bool IsWithinDedupDistance(float ax, float az, float bx, float bz, float thresholdM = ObjectiveDedupM)
    {
        if (!float.IsFinite(ax) || !float.IsFinite(az) || !float.IsFinite(bx) || !float.IsFinite(bz) || !float.IsFinite(thresholdM) || thresholdM < 0f)
            return false;
        double dx = (double)ax - bx;
        double dz = (double)az - bz;
        return dx * dx + dz * dz <= (double)thresholdM * thresholdM;
    }

    public static float OffBoresightDeg(float localX, float localY, float localZ)
    {
        if (!float.IsFinite(localX) || !float.IsFinite(localY) || !float.IsFinite(localZ)) return 0f;
        double len = Math.Sqrt((double)localX * localX + (double)localY * localY + (double)localZ * localZ);
        if (len < 1e-5) return 0f;
        double cos = Math.Clamp(localZ / len, -1.0, 1.0);
        return (float)(Math.Acos(cos) * (180.0 / Math.PI));
    }

    public static bool TryTargetLocatorLine(
        float offBoresightDeg,
        float targetX,
        float targetY,
        float innerRadius,
        float targetGap,
        out float x0,
        out float y0,
        out float x1,
        out float y1)
    {
        x0 = y0 = x1 = y1 = 0f;
        if (!float.IsFinite(offBoresightDeg) || offBoresightDeg <= JhmcsLocatorMinDeg) return false;
        if (!float.IsFinite(targetX) || !float.IsFinite(targetY)) return false;

        double dist = Math.Sqrt((double)targetX * targetX + (double)targetY * targetY);
        double minLen = Math.Max(0f, innerRadius) + Math.Max(0f, targetGap) + 4.0;
        if (dist <= minLen) return false;

        float ux = (float)(targetX / dist);
        float uy = (float)(targetY / dist);
        float startR = Math.Max(0f, innerRadius);
        float endR = (float)dist - Math.Max(0f, targetGap);
        x0 = ux * startR;
        y0 = uy * startR;
        x1 = ux * endR;
        y1 = uy * endR;
        return true;
    }

    public static BreakXGeometry ComputeBreakX(float centerX, float centerY, float halfSpan, float centerGap = 18f)
    {
        float span = Math.Max(1f, halfSpan);
        float gap = Math.Max(0f, Math.Min(centerGap, span - 1f));
        return new BreakXGeometry(
            centerX + gap, centerY + gap, centerX + span, centerY + span,
            centerX - gap, centerY + gap, centerX - span, centerY + span,
            centerX - gap, centerY - gap, centerX - span, centerY - span,
            centerX + gap, centerY - gap, centerX + span, centerY - span);
    }

    private static float Atan2Deg(float y, float x) => (float)(Math.Atan2(y, x) * (180.0 / Math.PI));
}
