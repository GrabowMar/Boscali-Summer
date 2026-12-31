using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Flight.Guidance;

/// <summary>
/// Pure guidance for helicopters: from a moving target point to the wanted velocity, acceleration and nose heading, braking
/// in time to stop over the point and hover.
/// </summary>
internal static class RotaryGuidance
{
    public static float YawAlignSpeed = 15f, BrakeFraction = 0.6f, MovingReferenceSpeed = 1f;

    public static GuidanceCommand Evaluate(in FlightIntent intent, in AircraftState s, AirframeProfile p)
    {
        float precision = intent.Precision > 0f ? System.Math.Max(0.5f, intent.Precision) : 1f;
        RefState r = intent.Ref;
        float tiltAccel = Scalar.Pull * (float)System.Math.Tan(p.MaxTiltDeg * Scalar.Deg2Rad);
        float cruise = intent.Limits.Max > 0f ? System.Math.Min(p.CruiseSpeed, intent.Limits.Max) : p.CruiseSpeed;

        Vec3 e = r.Pos - s.Pos;
        Vec3 eh = e.Horizontal;
        float distance = eh.Length;
        Vec3 correction = eh * (precision / p.TauAlong);
        float allowed = System.Math.Min(cruise, (float)System.Math.Sqrt(2f * BrakeFraction * tiltAccel * distance));
        if (correction.Length > allowed) correction *= allowed / correction.Length;
        Vec3 vh = r.Vel.Horizontal + correction;
        if (vh.Length > cruise) vh *= cruise / vh.Length;

        float climbMax = p.ClimbRateMax;
        float vUp = Scalar.Clamp(r.Vel.Y + Scalar.Clamp(e.Y * precision / p.TauVert, -climbMax, climbMax), -climbMax, climbMax);
        Vec3 velCmd = vh + Vec3.Up * vUp;

        Vec3 accel = r.Acc + (velCmd - s.Vel) / System.Math.Max(0.1f, p.TauVel);
        Vec3 ah = accel.Horizontal;
        if (ah.Length > tiltAccel) ah *= tiltAccel / ah.Length;
        accel = ah + Vec3.Up * Scalar.Clamp(accel.Y, -p.VerticalAccelMax, p.VerticalAccelMax);

        var g = new GuidanceCommand { Accel = accel, VelCmd = velCmd, AirbrakeAllowed = intent.Limits.AirbrakeAllowed };
        if (vh.Length > YawAlignSpeed)
        {
            g.HasHeading = true;
            g.HeadingDeg = Vec3.HeadingDeg(vh);
        }
        else if (intent.HasHeading)
        {
            g.HasHeading = true;
            g.HeadingDeg = intent.HeadingDeg;
        }
        else if (r.Vel.Horizontal.Length > MovingReferenceSpeed)
        {
            g.HasHeading = true;
            g.HeadingDeg = Vec3.HeadingDeg(r.Vel);
        }
        return g;
    }
}
