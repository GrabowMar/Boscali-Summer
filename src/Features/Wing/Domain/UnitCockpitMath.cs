using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain;

/// <summary>The view from inside a surface unit, without the engine: the order of the views, how far a head turns, what the controls in the cabin show.</summary>
internal static class UnitCockpitMath
{
    /// <summary>How far the crew member turns the head from straight ahead; the interiors are closed as far as that.</summary>
    public const float MaxYawDeg = 120f, MinPitchDeg = -35f, MaxPitchDeg = 40f;

    /// <summary>Taking the driver's seat with the view further off than this starts with a look ahead.</summary>
    public const float FrontDeg = 75f;

    public const float MinFovDeg = 30f, MaxFovDeg = 75f, PlainFovDeg = 60f;

    private const float StickDeg = 12f, LeverDeg = 14f;

    /// <summary>
    /// The order of the view key: outside, inside, the sight, the bridge, and outside again. A unit without an interior or a
    /// bridge leaves those out.
    /// </summary>
    public static SurfaceCameraMode NextView(SurfaceCameraMode now, bool cockpit, bool bridge) => now switch
    {
        SurfaceCameraMode.Orbit => cockpit ? SurfaceCameraMode.Cockpit : SurfaceCameraMode.Optic,
        SurfaceCameraMode.Cockpit => SurfaceCameraMode.Optic,
        SurfaceCameraMode.Optic => bridge ? SurfaceCameraMode.Bridge : SurfaceCameraMode.Orbit,
        _ => SurfaceCameraMode.Orbit,
    };

    /// <summary>Holds a look, measured from straight ahead, inside what the head can do. False when it already was.</summary>
    public static bool Limit(ref float yawDeg, ref float pitchDeg)
    {
        float yaw = Scalar.Clamp(Scalar.Wrap180(yawDeg), -MaxYawDeg, MaxYawDeg), pitch = Scalar.Clamp(pitchDeg, MinPitchDeg, MaxPitchDeg);
        bool moved = MathF.Abs(yaw - Scalar.Wrap180(yawDeg)) > 1e-3f || MathF.Abs(pitch - pitchDeg) > 1e-3f;
        yawDeg = yaw;
        pitchDeg = pitch;
        return moved;
    }

    /// <summary>The field of view that a seat opens with: the player's cockpit setting, kept to what an interior is made for.</summary>
    public static float OpeningFov(float settingDeg) =>
        settingDeg > 20f && settingDeg < 130f ? Scalar.Clamp(settingDeg, 50f, MaxFovDeg) : PlainFovDeg;

    /// <summary>One frame of zooming. past is true when the wheel rolls in although the view is at its narrowest: then the sight takes over.</summary>
    public static float ZoomedFov(float fovDeg, float wheel, float axis, float dt, out bool past)
    {
        past = wheel > 0.15f && fovDeg <= MinFovDeg + 0.01f;
        float narrower = MathF.Abs(wheel) > 0.01f ? wheel * 6f : MathF.Abs(axis) > 0.05f ? axis * 28f * dt : 0f;
        return Scalar.Clamp(fovDeg - narrower, MinFovDeg, MaxFovDeg);
    }

    /// <summary>Lean of the left hand controller: ahead with the throttle, aside with the steering.</summary>
    public static void DriveStick(float throttle, float steer, out float aheadDeg, out float rightDeg)
    {
        aheadDeg = Scalar.Clamp(throttle, -1f, 1f) * StickDeg;
        rightDeg = Scalar.Clamp(steer, -1f, 1f) * StickDeg;
    }

    /// <summary>Lean of the right hand controller from how fast the look moves: a quick turn of the head is a full deflection.</summary>
    public static void AimStick(float yawDegPerSec, float pitchDegPerSec, out float aheadDeg, out float rightDeg)
    {
        const float full = 60f;
        aheadDeg = -Scalar.Clamp(pitchDegPerSec / full, -1f, 1f) * StickDeg;
        rightDeg = Scalar.Clamp(yawDegPerSec / full, -1f, 1f) * StickDeg;
    }

    /// <summary>The gear lever: ahead in drive, back in reverse, upright when idle.</summary>
    public static float GearLeverDeg(float throttle) => throttle < -0.05f ? -LeverDeg : throttle > 0.05f ? LeverDeg : 0f;
}
