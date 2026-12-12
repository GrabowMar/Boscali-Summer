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
    FrameGap,
    Teleported,
    Spun,
    ZoomJump,
}

internal readonly struct CloudViewChange
{
    public readonly bool Enabled, HasPrevious, SameCamera, SameTarget, SameSize;
    public readonly int FrameGap;
    public readonly float Travel, Turn, FovChange;

    public CloudViewChange(bool enabled, bool hasPrevious, bool sameCamera, bool sameTarget, bool sameSize,
        int frameGap, float travel, float turn, float fovChange)
    {
        Enabled = enabled;
        HasPrevious = hasPrevious;
        SameCamera = sameCamera;
        SameTarget = sameTarget;
        SameSize = sameSize;
        FrameGap = frameGap;
        Travel = travel;
        Turn = turn;
        FovChange = fovChange;
    }
}

// Whether the last resolved image may be reprojected into this frame. Anything that makes the two views unrelated (a cut,
// a respawn, a camera switch, a resize, a frame the pass skipped) starts the history over; ordinary flight and turns never do.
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
