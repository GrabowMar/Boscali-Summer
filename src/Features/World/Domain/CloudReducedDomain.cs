using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.World.Domain;

internal readonly struct CloudReducedSize
{
    public readonly int Width, Height;

    public CloudReducedSize(int width, int height)
    {
        Width = width;
        Height = height;
    }

    public long Pixels => (long)Width * Height;
}

// How big the reduced-resolution cloud targets are. The march is capped at one box of texels at full quality, so a bigger
// screen or a lower tier gets a coarser ratio rather than a dearer pass; an allocation the render-target pool refuses is
// retried a little smaller (attempt 1, 2).
internal static class CloudReducedPlan
{
    public const float CapWidth = 1920f, CapHeight = 1080f;
    public const float MinQuality = 0.25f, MaxQuality = 1f;
    public const float ShrinkPerAttempt = 0.7f;
    public const int MinSide = 2, MaxAttempts = 3;

    // Bytes a texel costs: the raw march and the resolved image (ARGBHalf, 8 each), the march's depth info (RGHalf, 4), and
    // with the temporal blend the previous resolved image and depth info too.
    public const int BytesPerTexel = 20, BytesPerTexelTemporal = 32;

    public static CloudReducedSize Plan(int fullWidth, int fullHeight, float quality, int attempt = 0)
    {
        int w = Math.Max(1, fullWidth), h = Math.Max(1, fullHeight);
        float scale = Math.Min(1f, Math.Min(CapWidth / w, CapHeight / h)) * Scalar.Clamp(quality, MinQuality, MaxQuality);
        for (int i = 0; i < attempt; i++) scale *= ShrinkPerAttempt;
        return new CloudReducedSize(Math.Max(MinSide, (int)Math.Ceiling(w * scale / 2f)),
            Math.Max(MinSide, (int)Math.Ceiling(h * scale / 2f)));
    }

    public static long Bytes(CloudReducedSize size, bool temporal) =>
        size.Pixels * (temporal ? BytesPerTexelTemporal : BytesPerTexel);
}

internal enum CloudTargetStep
{
    Keep,
    RebuildNow,
    DrawThenRebuild,
}

// What to do about the targets this frame. A set the composite is reading is never replaced in the frame it is shown (the cloud
// came out blank for that frame): this frame draws with the set it has, and the next, under the cube's full-resolution march,
// builds the new one and draws into it once. A set nobody reads yet (the first frames, that next frame) is built at once.
internal static class CloudTargetPlan
{
    public static CloudTargetStep Decide(bool composited, bool usable, bool fits)
    {
        if (fits) return CloudTargetStep.Keep;
        return composited && usable ? CloudTargetStep.DrawThenRebuild : CloudTargetStep.RebuildNow;
    }
}

internal enum CloudHistoryReason
{
    Reusable,
    Disabled,
    NoPrevious,
    CameraChanged,
    TargetChanged,
    SizeChanged,
    ProjectionChanged,
    FrameGap,
    Teleported,
    Spun,
    ZoomJump,
}

internal readonly struct CloudViewChange
{
    public readonly bool Enabled, HasPrevious, SameCamera, SameTarget, SameSize, SameProjection;
    public readonly int FrameGap;
    public readonly float Travel, Turn, FovChange;

    public CloudViewChange(bool enabled, bool hasPrevious, bool sameCamera, bool sameTarget, bool sameSize,
        int frameGap, float travel, float turn, float fovChange, bool sameProjection = true)
    {
        Enabled = enabled;
        HasPrevious = hasPrevious;
        SameCamera = sameCamera;
        SameTarget = sameTarget;
        SameSize = sameSize;
        SameProjection = sameProjection;
        FrameGap = frameGap;
        Travel = travel;
        Turn = turn;
        FovChange = fovChange;
    }
}

// Whether the last resolved image may be reprojected into this frame. Anything that makes the two views unrelated (a cut,
// a respawn, a camera switch, a resize, a clipped or off-axis projection, a frame the pass skipped) starts the history
// over; ordinary flight and turns never do.
internal static class CloudHistoryGate
{
    public const float MaxTravel = 1500f;
    public const float MaxTurn = 50f;
    public const float MaxFovChange = 18f;
    public const int MaxFrameGap = 3;

    public static CloudHistoryReason Evaluate(in CloudViewChange c)
    {
        if (!c.Enabled) return CloudHistoryReason.Disabled;
        if (!c.HasPrevious) return CloudHistoryReason.NoPrevious;
        if (!c.SameCamera) return CloudHistoryReason.CameraChanged;
        if (!c.SameTarget) return CloudHistoryReason.TargetChanged;
        if (!c.SameSize) return CloudHistoryReason.SizeChanged;
        if (!c.SameProjection) return CloudHistoryReason.ProjectionChanged;
        if (c.FrameGap < 1 || c.FrameGap > MaxFrameGap) return CloudHistoryReason.FrameGap;
        if (!Scalar.IsFinite(c.Travel) || c.Travel > MaxTravel) return CloudHistoryReason.Teleported;
        if (!Scalar.IsFinite(c.Turn) || c.Turn > MaxTurn) return CloudHistoryReason.Spun;
        if (!Scalar.IsFinite(c.FovChange) || c.FovChange > MaxFovChange) return CloudHistoryReason.ZoomJump;
        return CloudHistoryReason.Reusable;
    }
}

// The march offsets every ray's samples by a blue-noise value plus this phase. With the temporal blend on the phase steps by
// the golden ratio each frame, so successive frames sample the clouds at well-spread depths and the blend converges on the
// average; with it off the phase holds still, so the grain is a fixed pattern that never shimmers.
internal static class CloudJitter
{
    public const float GoldenStep = 0.61803398875f;

    public static float Next(float phase, bool temporal)
    {
        if (!temporal) return 0f;
        float next = (Scalar.IsFinite(phase) ? phase : 0f) + GoldenStep;
        return next - (float)Math.Floor(next);
    }
}

// How much of a new frame goes into the blend. Right after a reset the history holds one frame, then two: weighting each new
// frame by 1 / (frames held + 1) makes the blend their plain average, so the grain of the first frames averages out in a few
// frames instead of lingering for a dozen. From then on the steady weight takes over (a small one for a still camera).
internal static class CloudBlend
{
    public static float NewFrameWeight(float steady, int framesHeld)
    {
        float catchUp = 1f / (Math.Max(0, framesHeld) + 1f);
        return Math.Max(Scalar.IsFinite(steady) ? Scalar.Clamp(steady, 0f, 1f) : 0f, catchUp);
    }
}

internal enum CloudRenderMode
{
    Hidden,
    Full,
    Reduced,
}

// Which path draws the volumetric clouds this frame, from settings and capability only: never from whether the render pass
// happened to run (a minimised window, a pause or a loading screen stops frames, and clouds must not flip to the native
// layer and back because of it).
internal static class CloudRenderPlan
{
    public static CloudRenderMode Decide(bool excludedCamera, bool wantReduced, bool compositeAvailable, bool reducedFailed,
        bool hasPlumes)
    {
        if (excludedCamera) return CloudRenderMode.Hidden;
        if (!wantReduced) return CloudRenderMode.Full;
        if (compositeAvailable && !reducedFailed) return CloudRenderMode.Reduced;
        return hasPlumes ? CloudRenderMode.Full : CloudRenderMode.Hidden;
    }
}

// Adaptive vertical ceiling for the 3D cloud caches. Three quantized ceilings (6 km / 10 km / 16 km) paired with the
// exact quadratic v^2 mapping (single hardware sqrt inverse in CacheUvw, zero pow/div/branch) give 2.65x vertical slice
// density on fair-weather/deck clouds and 1.60x on congestus while keeping 500-1200 m storm bases razor-sharp at 16 km
// with zero extra VRAM or flight thrashing.
internal static class CloudCacheAltitude
{
    public const float FloorY = -30f;
    public const float Power = 2f;
    public const float LowSpan = 6030f;
    public const float MidSpan = 10030f;
    public const float FullSpan = 16030f;
    public const float Headroom = 600f;
    public const float ExpandMargin = 300f;

    public static float BucketSpan(float maxY)
    {
        if (!Scalar.IsFinite(maxY)) return FullSpan;
        float needed = maxY + Headroom - FloorY;
        if (needed <= LowSpan) return LowSpan;
        if (needed <= MidSpan) return MidSpan;
        return FullSpan;
    }

    public static float ResolveSpan(float currentSpan, float maxY, bool wholeRebuild)
    {
        float wanted = BucketSpan(maxY);
        if (wholeRebuild || !Scalar.IsFinite(currentSpan) || currentSpan < LowSpan - 1f) return wanted;
        float safeTop = FloorY + currentSpan - ExpandMargin;
        if (!Scalar.IsFinite(maxY) || maxY > safeTop) return Math.Max(currentSpan, wanted);
        return currentSpan;
    }

    public static float SliceY(float v, float yMin, float ySpan, float power)
    {
        float t = Scalar.IsFinite(v) ? Scalar.Clamp01(v) : 0f;
        return yMin + Math.Max(1f, ySpan) * (float)Math.Pow(t, Math.Max(0.25f, power));
    }

    public static void SliceBounds(int slice, int depth, float yMin, float ySpan, float power, out float sLo, out float sHi)
    {
        int n = Math.Max(1, depth);
        float v0 = (float)Math.Max(0, slice) / n;
        float v1 = (float)Math.Min(n, slice + 1) / n;
        sLo = SliceY(v0, yMin, ySpan, power) - 250f;
        sHi = SliceY(v1, yMin, ySpan, power) + 250f;
    }
}

// When a nuclear or conventional blast drills a hole in the clouds the CPU sun-shadow cookie has to be rebaked, but the cookie
// covers 96 km and a barrage of bombs outside that footprint or inside a few seconds should not queue a full 256x256x14 bake
// for every revision. The march reads the same clearance spheres, so clouds already show the hole while the cookie catches up.
// The footprint is projected in the light's own right/up axes (the same basis the bake uses), because at a low sun or a rotated
// heading the orthographic cookie is an oriented strip, not an axis-aligned square on the ground.
internal static class CloudShadowCadence
{
    public const float ClearanceRebuildSeconds = 1.5f;

    public static bool TouchesCookie(float x, float y, float z, float radius, double centreX, double centreZ, float halfSpan,
        float rightX, float rightY, float rightZ, float upX, float upY, float upZ)
    {
        if (!Scalar.IsFinite(x) || !Scalar.IsFinite(y) || !Scalar.IsFinite(z) || !Scalar.IsFinite(radius) ||
            !Scalar.IsFinite(halfSpan) || halfSpan < 0f) return false;
        if (!Scalar.IsFinite(rightX) || !Scalar.IsFinite(rightY) || !Scalar.IsFinite(rightZ) ||
            !Scalar.IsFinite(upX) || !Scalar.IsFinite(upY) || !Scalar.IsFinite(upZ)) return true;
        if (double.IsNaN(centreX) || double.IsInfinity(centreX) || double.IsNaN(centreZ) || double.IsInfinity(centreZ))
            return false;
        double rightLen = Math.Sqrt((double)rightX * rightX + (double)rightY * rightY + (double)rightZ * rightZ);
        double upLen = Math.Sqrt((double)upX * upX + (double)upY * upY + (double)upZ * upZ);
        if (rightLen <= 1e-6 || upLen <= 1e-6) return true;
        double dx = x - centreX, dy = y, dz = z - centreZ;
        double r = Math.Max(0f, radius);
        // Bake coordinates are metres along right/up before the light scale; the cookie half-extent in world metres is
        // halfSpan * |axis| and a sphere's projected reach in axis units scales the same way.
        double reachR = halfSpan * rightLen * rightLen + r * rightLen;
        if (Math.Abs(dx * rightX + dy * rightY + dz * rightZ) > reachR) return false;
        double reachU = halfSpan * upLen * upLen + r * upLen;
        return Math.Abs(dx * upX + dy * upY + dz * upZ) <= reachU;
    }

    public static bool AnyTouchesCookie(CloudClearanceSphere[] spheres, double centreX, double centreZ, float halfSpan,
        float rightX, float rightY, float rightZ, float upX, float upY, float upZ)
    {
        if (spheres == null) return false;
        for (int i = 0; i < spheres.Length; i++)
        {
            CloudClearanceSphere s = spheres[i];
            if (s.Radius <= 0f || s.Strength <= 0f) continue;
            if (TouchesCookie(s.X, s.Y, s.Z, s.Radius + Math.Max(0f, s.Edge), centreX, centreZ, halfSpan,
                rightX, rightY, rightZ, upX, upY, upZ)) return true;
        }
        return false;
    }
}
