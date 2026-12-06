using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Flight.Guidance;

internal static class FormationClosure
{
    internal readonly struct Controls
    {
        public readonly float Throttle;
        public readonly bool Airbrake;
        public Controls(float throttle, bool airbrake) { Throttle = throttle; Airbrake = airbrake; }
    }

    public static float SafeClosure(float distance, float braking, float responseSeconds)
    {
        double decel = System.Math.Max(0.1f, braking);
        double lag = decel * System.Math.Max(0f, responseSeconds);
        return (float)(System.Math.Sqrt(lag * lag + 2d * decel * System.Math.Max(0f, distance)) - lag);
    }
}

internal static class TrackingGuidance
{
    public static float CatchUpMargin = 5f;
    public static float CatchUpCap = 1000f;
    public static float NearOvertakeCap = 25f;
    public static float NearSpacings = 3f;
    public static float CrossTrackMaxDeg = 45f;
    public static float TurnBlendStartDeg = 20f, TurnBlendFullDeg = 60f;

    public static GuidanceCommand Evaluate(in FlightIntent intent, in AircraftState s, AirframeProfile p)
    {
        float precision = intent.Precision > 0f ? System.Math.Max(0.5f, intent.Precision) : 1f;
        RefState r = intent.Ref;

        Vec3 track = r.Vel.Horizontal.Normalized;
        if (track.SqrLength < 0.5f) track = s.Vel.Horizontal.Normalized;
        if (track.SqrLength < 0.5f) track = s.Fwd.Horizontal.Normalized;
        if (track.SqrLength < 0.5f) track = Vec3.Forward;
        Vec3 cross = Vec3.Cross(Vec3.Up, track).Normalized;

        Vec3 e = r.Pos - s.Pos;
        float along = Vec3.Dot(e, track), side = Vec3.Dot(e, cross);
        float refSpeed = r.Vel.Length;
        float available = intent.Limits.AfterburnerAllowed ? p.MaxSpeed : p.MilSpeed;
        if (intent.Limits.Max > 0f) available = System.Math.Min(available, intent.Limits.Max);
        float catchUp = Scalar.Clamp(available - refSpeed - CatchUpMargin, 0f, CatchUpCap);
        if (intent.Spacing > 0f && e.Length < NearSpacings * intent.Spacing)
            catchUp = System.Math.Min(catchUp, NearOvertakeCap);

        float vAlong;
        if (along >= 0f)
        {
            float braking = intent.Limits.AirbrakeAllowed ? p.AirbrakeDecel : p.BrakeDecel;
            vAlong = System.Math.Min(System.Math.Min(along * precision / p.TauAlong, catchUp),
                FormationClosure.SafeClosure(along, braking, p.TauVel));
        }
        else
        {
            float slowdown = System.Math.Max(0f, refSpeed - System.Math.Max(0f, intent.Limits.Min));
            vAlong = -System.Math.Min(System.Math.Min(-along * precision / p.TauAlong, slowdown),
                FormationClosure.SafeClosure(-along, p.ThrustAccelMax, p.TauVel));
        }

        float sideMax = System.Math.Max(refSpeed, 1f) * (float)System.Math.Tan(CrossTrackMaxDeg * Scalar.Deg2Rad);
        float vSide = Scalar.Clamp(side * precision / p.TauCross, -sideMax, sideMax);

        float climbMax = System.Math.Min(p.ClimbRateMax, 0.5f * s.Tas);
        float vUp = Scalar.Clamp(e.Y * precision / p.TauVert, -climbMax, climbMax);

        Vec3 velCmd = r.Vel + track * vAlong + cross * vSide + Vec3.Up * vUp;
        float magnitude = velCmd.Length;
        if (magnitude > available) velCmd *= available / magnitude;
        else if (intent.Limits.Min > 0f && magnitude > 1f && magnitude < intent.Limits.Min)
            velCmd *= intent.Limits.Min / magnitude;

        Vec3 steer = velCmd;
        Vec3 heading = s.Vel.Horizontal, command = velCmd.Horizontal;
        float speedCmd = command.Length;
        if (heading.SqrLength > 1f && speedCmd > 1f)
        {
            Vec3 h = heading.Normalized;
            float cos = Scalar.Clamp(Vec3.Dot(command, h) / speedCmd, -1f, 1f);
            float angle = (float)System.Math.Acos(cos) * Scalar.Rad2Deg;
            float alongFactor = System.Math.Max(cos, Scalar.SmoothStep(TurnBlendStartDeg, TurnBlendFullDeg, angle));
            if (alongFactor > cos + 1e-4f)
            {
                Vec3 aside = Vec3.Cross(Vec3.Up, h);
                float lean = Vec3.Dot(command, aside);
                if (System.Math.Abs(lean) < 1f) lean = Vec3.Dot(e, aside);
                float sideways = cos >= 0f ? (float)System.Math.Sqrt(1f - cos * cos) : 1f;
                steer = (h * alongFactor + aside * ((lean < 0f ? -1f : 1f) * sideways)) * speedCmd + Vec3.Up * velCmd.Y;
            }
        }
        Vec3 accel = ClampAccel(r.Acc + (steer - s.Vel) / System.Math.Max(0.1f, p.TauVel), s, p,
            intent.Limits.AirbrakeAllowed);

        return new GuidanceCommand
        {
            Accel = accel,
            VelCmd = velCmd,
            AfterburnerAllowed = intent.Limits.AfterburnerAllowed,
            AirbrakeAllowed = intent.Limits.AirbrakeAllowed,
        };
    }

    private static Vec3 ClampAccel(Vec3 accel, in AircraftState s, AirframeProfile p, bool airbrake)
    {
        float speed = s.Vel.Length;
        if (speed < 1f) return accel;
        Vec3 v = s.Vel / speed;
        float along = Vec3.Dot(accel, v);
        Vec3 normal = accel - v * along;
        float normalMax = System.Math.Max(0f, System.Math.Min(p.GLimit, p.LiftLimitedG(s.Eas)) - 1f) * Scalar.G;
        float magnitude = normal.Length;
        if (magnitude > normalMax) normal *= normalMax / magnitude;
        along = Scalar.Clamp(along, -(airbrake ? p.AirbrakeDecel : p.BrakeDecel), p.ThrustAccelMax);
        return v * along + normal;
    }
}

internal static class AccelMapping
{
    public static float MinLiftForBank = 0.2f;

    public static AttitudeCommand Map(in GuidanceCommand cmd, Vec3 velocity, float previousBankDeg)
    {
        var result = new AttitudeCommand
        {
            BankDeg = previousBankDeg,
            Nz = 1f,
            AfterburnerAllowed = cmd.AfterburnerAllowed,
            AirbrakeAllowed = cmd.AirbrakeAllowed,
        };
        float speed = velocity.Length;
        if (speed < 1f) return result;

        Vec3 v = velocity / speed;
        Vec3 total = cmd.Accel + Vec3.Up * Scalar.G;
        Vec3 lift = total - v * Vec3.Dot(total, v);
        result.Nz = lift.Length / Scalar.G;

        Vec3 right = Vec3.Cross(Vec3.Up, v);
        if (right.SqrLength > 1e-6f)
        {
            right = right.Normalized;
            Vec3 up = Vec3.Cross(v, right);
            float lateral = Vec3.Dot(lift, right), vertical = System.Math.Max(0f, Vec3.Dot(lift, up));
            result.Nz = (float)System.Math.Sqrt(lateral * lateral + vertical * vertical) / Scalar.G;
            if (result.Nz >= MinLiftForBank)
                result.BankDeg = (float)System.Math.Atan2(lateral, vertical) * Scalar.Rad2Deg;
        }
        result.EnergyRate = speed * Vec3.Dot(cmd.Accel, v) / Scalar.G + cmd.VelCmd.Y;
        return result;
    }
}
