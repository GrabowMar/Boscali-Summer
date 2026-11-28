using System;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;

namespace BoscaliSummer.Features.Wing.Domain.Combat
{
    internal enum WingMissileSeeker : byte { Radar, Infrared }

    internal struct MissileThreat
    {
        public bool Present;

        public int Id;
        public Vec3 Pos, Vel;
        public WingMissileSeeker Seeker;
    }

    internal struct DefenceCommand
    {
        public bool Active, Idle, Full, Countermeasures;
        public RefState Ref;
        public float ImpactSeconds;
    }

    internal sealed class MissileDefence
    {
        public static float MinReaction = 1f, MaxReaction = 4f, ClearSeconds = 1f;
        public static float NotchDistance = 1000f, NotchDescent = 300f, EarlyImpactSeconds = 7f, EarlyBlend = 0.3f;
        public static float ChaffImpactSeconds = 8f, ChaffAlignDeg = 20f, PullUpImpactSeconds = 2f, PullUpHeight = 1000f;

        public static float DefendAggression = 1f;

        public static float IdleMinSpeedFactor = 1.3f;

        public static float SwitchCloserFraction = 0.8f;

        public static float PressBreakSeconds = 3f;

        private float seen, clear;
        private int lastId;

        public bool Active { get; private set; }

        public int Side { get; private set; }

        public void End()
        {
            Active = false;
            Side = 0;
            seen = clear = 0f;
            lastId = 0;
        }

        public static bool KeepCurrent(float currentSqr, float nearestSqr) =>
            nearestSqr >= SwitchCloserFraction * SwitchCloserFraction * currentSqr;

        public static float ReactionFor(float precision) => MaxReaction - (MaxReaction - MinReaction) * Scalar.Clamp01(precision);

        public static bool HoldsCourse(bool guardOff, bool pressing, WingMissileSeeker seeker, float impactSeconds) =>
            guardOff || pressing && seeker == WingMissileSeeker.Radar && impactSeconds > PressBreakSeconds;

        public DefenceCommand Step(in MissileThreat t, in AircraftState s, in RefState home, float precision, float dt,
            float reactionDelta = 0f, float breakRange = 0f, bool guardOff = false, bool pressing = false)
        {
            if (!t.Present)
            {
                seen = 0f;
                if (!Active) return default;
                clear += dt;
                if (clear < ClearSeconds - 1e-4f) return new DefenceCommand { Active = true, Ref = home, ImpactSeconds = float.PositiveInfinity };
                Active = false;
                Side = 0;
                return default;
            }
            clear = 0f;

            if (t.Id != lastId) Side = 0;
            lastId = t.Id;
            if (!Active)
            {
                seen += dt;
                float reaction = System.Math.Max(0f, ReactionFor(precision) + reactionDelta);
                if (breakRange > 0f && (s.Pos - t.Pos).Length < breakRange) reaction = 0f;
                if (seen < reaction - 1e-4f) return default;
                Active = true;
            }
            Vec3 los = s.Pos - t.Pos;
            float range = Math.Max(los.Length, 1f);
            float closing = Math.Max(Vec3.Dot(los / range, t.Vel - s.Vel), 1f);
            float impact = range / closing;
            if (HoldsCourse(guardOff, pressing, t.Seeker, impact))
                return new DefenceCommand
                {
                    Active = true, Ref = home, ImpactSeconds = impact,
                    Countermeasures = t.Seeker == WingMissileSeeker.Infrared || impact < ChaffImpactSeconds,
                };
            if (t.Seeker == WingMissileSeeker.Infrared)
                return new DefenceCommand { Active = true, Idle = true, Countermeasures = true, Ref = home, ImpactSeconds = impact };

            Vec3 heading = s.Vel.Horizontal.SqrLength > 1f ? s.Vel.Horizontal.Normalized : s.Fwd.Horizontal.Normalized;
            Vec3 toHome = home.Pos - s.Pos;
            (float nx, float nz, int side) = RadarDefenceGeometry.Notch(los.X, los.Z, heading.X, heading.Z, toHome.X, toHome.Z, true, Side);
            Side = side;
            var notch = new Vec3(nx, 0f, nz);
            float speed = Math.Max(home.Vel.Length, s.Vel.Length);
            Vec3 point, vel = notch * speed;
            if (impact < PullUpImpactSeconds) point = s.Pos + notch * NotchDistance + Vec3.Up * PullUpHeight;
            else
            {
                point = s.Pos + notch * NotchDistance - Vec3.Up * NotchDescent;
                if (impact > EarlyImpactSeconds)
                {
                    point = Vec3.Lerp(home.Pos, point, EarlyBlend);
                    vel = Vec3.Lerp(home.Vel, vel, EarlyBlend);
                }
            }
            float aligned = s.Vel.Horizontal.SqrLength > 1f ? Vec3.Dot(s.Vel.Horizontal.Normalized, notch) : -1f;
            bool chaff = impact < ChaffImpactSeconds && aligned >= (float)Math.Cos(ChaffAlignDeg * Scalar.Deg2Rad);
            return new DefenceCommand { Active = true, Full = true, Countermeasures = chaff, Ref = new RefState(point, vel, Vec3.Zero), ImpactSeconds = impact };
        }
    }
}
