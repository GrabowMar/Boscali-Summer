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

// How big the reduced-resolution cloud targets are. With the temporal blend the march sends one ray for every 2 x 2 texels of
// the image, through another of the four each frame (CloudJitter.Shift), and the frames before fill in the rest: a third of the
// screen is marched, two thirds are shown. Without it the march is the image, half the screen. Both are capped at one box of
// texels, so a bigger screen or a lower tier gets a coarser ratio rather than a dearer pass; an allocation the render-target
// pool refuses is retried a little smaller (attempt 1, 2).
internal static class CloudReducedPlan
{
    public const float CapWidth = 1920f, CapHeight = 1080f;
    public const float MinQuality = 0.25f, MaxQuality = 1f;
    public const float ShrinkPerAttempt = 0.7f;
    public const int MinSide = 2, MaxAttempts = 3;

    // Bytes a texel of the march, of the image and (with the temporal blend) of the previous image costs: colour in ARGBHalf, depth info in RGHalf.
    public const int BytesPerTexel = 12;

    // The march's size; Image gives the size of what it is resolved into.
    public static CloudReducedSize Plan(int fullWidth, int fullHeight, float quality, bool temporal, int attempt = 0)
    {
        float divide = temporal ? 3f : 2f;
        int w = Math.Max(1, fullWidth), h = Math.Max(1, fullHeight);
        float scale = Math.Min(1f, Math.Min(CapWidth / w, CapHeight / h)) * Scalar.Clamp(quality, MinQuality, MaxQuality);
        for (int i = 0; i < attempt; i++) scale *= ShrinkPerAttempt;
        return new CloudReducedSize(Math.Max(MinSide, (int)Math.Ceiling(w * scale / divide)),
            Math.Max(MinSide, (int)Math.Ceiling(h * scale / divide)));
    }

    public static CloudReducedSize Image(CloudReducedSize march, bool temporal) =>
        temporal ? new CloudReducedSize(march.Width * 2, march.Height * 2) : march;

    public static long Bytes(CloudReducedSize march, bool temporal) =>
        (march.Pixels + Image(march, temporal).Pixels * (temporal ? 2 : 1)) * BytesPerTexel;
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

// With the temporal blend on, each frame's rays go through another of the four image texels they stand for, and start their samples
// along the ray at another phase (added to a blue-noise value per ray). An image texel sees its own ray every fourth frame, so it is
// four steps of the phase that make the golden ratio: those samples spread evenly in depth and the blend converges on the average.
// With it off both hold still, so the grain is a fixed pattern that never shimmers.
internal static class CloudJitter
{
    public const int Cycle = 4;
    public const float PhaseStep = 1.61803398875f / Cycle;

    // Which ray of the cycle this frame takes. A still spell counts its own frames, so the same view always settles on the same rays.
    public static int Step(int frame, int spell) => spell >= 0 ? spell : frame & 1023;

    // Where along its samples a step's ray starts, 0..1.
    public static float Phase(int step, bool temporal)
    {
        if (!temporal) return 0f;
        float at = (step + 1) * PhaseStep;
        return at - (float)Math.Floor(at);
    }

    // Where in its texel the ray goes, from the middle, in march texels. Opposite corners follow each other.
    public static (float X, float Y) Shift(int frame, bool temporal)
    {
        if (!temporal) return (0f, 0f);
        int step = frame & (Cycle - 1);
        return (step == 0 || step == 3 ? -0.25f : 0.25f, step == 0 || step == 2 ? -0.25f : 0.25f);
    }
}

// How much of a new frame goes into the blend. Right after a reset the history holds one look at a texel, then two: weighting each
// new one by 1 / (looks held + 1) makes the blend their plain average, so the grain of the first frames averages out in a few
// frames instead of lingering for a dozen. From then on the steady weight takes over (a small one for a still camera).
internal static class CloudBlend
{
    public static float NewFrameWeight(float steady, float looksHeld)
    {
        float catchUp = 1f / (Math.Max(0f, looksHeld) + 1f);
        return Math.Max(Scalar.IsFinite(steady) ? Scalar.Clamp(steady, 0f, 1f) : 0f, catchUp);
    }
}

// Whether the picture can be kept as it is: nothing it depends on has changed for SettleFrames frames. The clouds themselves never
// move, so a camera at rest under the same light shows them exactly the same, and the march is skipped for what it already drew.
internal sealed class CloudStillGate
{
    // Long enough for the blend to have gathered some sixteen looks at every image texel (CloudJitter).
    public const int SettleFrames = 64;

    private float[] anchor = Array.Empty<float>();
    private int anchorContent, held = -1;

    // Frames the still spell has lasted: 0 as long as something changes. A settling picture takes its rays by this count, so the
    // same view always comes out the same.
    public int Held => held;

    // values: what the picture depends on; tolerance: how far each may drift from where the still spell started before it no longer
    // counts as the same picture. content: a stamp of everything else. usable: false while something animates or nothing is held.
    public bool Step(float[] values, float[] tolerance, int content, bool usable)
    {
        bool same = usable && held >= 0 && content == anchorContent && values.Length == anchor.Length;
        for (int i = 0; same && i < values.Length; i++) same = Math.Abs(values[i] - anchor[i]) <= tolerance[i];
        if (!same)
        {
            held = usable ? 0 : -1;
            anchorContent = content;
            if (anchor.Length != values.Length) anchor = new float[values.Length];
            Array.Copy(values, anchor, values.Length);
            return false;
        }
        if (held < SettleFrames) held++;
        return held >= SettleFrames;
    }

    public void Reset() => held = -1;
}

// When the sky reflection is drawn again. Nothing in it moves, so only changed light or weather asks for it, after a settling
// time in which a new sky's clouds are still being baked.
internal static class SkyReflectionCadence
{
    public const int LeastSeconds = 3, SettleSeconds = 15, MostSeconds = 60;

    // seen: seconds this probe has been around; since: seconds since it was last drawn; changed: light or weather differ from then.
    public static bool Due(int seen, int since, bool changed) =>
        since >= MostSeconds || since >= LeastSeconds && (changed || seen <= SettleSeconds);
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
// v^1.35 mapping (balanced low-deck sharpness and mid/anvil vertical resolution) keep 500-1200 m storm bases crisp
// across all three ceilings with zero extra VRAM or flight thrashing. Must stay matched with FlightCloud.shader CacheUvw/CacheTexel.
// Where the map of free space around the clouds keeps each cache volume (ClearRun in FlightCloud.shader has the same numbers): 32 x 32 cells a layer,
// 16 layers a row, a layer standing for two slices of the volume.
internal static class CloudClearMap
{
    public const int Tile = 32, TilesAcross = 16, Rows = 10, SlicesPerLayer = 2;
    private static readonly int[] FirstRow = { 0, 3, 6, 8 };

    public static int Layers(int slices) => slices / SlicesPerLayer;

    public static void RowsOf(int volume, int slices, out int first, out int count)
    {
        first = FirstRow[volume];
        count = (Layers(slices) + TilesAcross - 1) / TilesAcross;
    }
}

internal static class CloudCacheAltitude
{
    public const float FloorY = -30f;
    public const float Power = 1.35f;
    public const float LowSpan = 6030f;
    public const float MidSpan = 10030f;
    public const float HighSpan = 14030f;
    public const float FullSpan = 16030f;
    public const float Headroom = 600f;
    public const float ExpandMargin = 300f;

    public static float BucketSpan(float maxY)
    {
        if (!Scalar.IsFinite(maxY)) return FullSpan;
        float needed = maxY + Headroom - FloorY;
        if (needed <= LowSpan) return LowSpan;
        if (needed <= MidSpan) return MidSpan;
        if (needed <= HighSpan) return HighSpan;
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
