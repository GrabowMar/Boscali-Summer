using System;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Economy;

namespace BoscaliSummer.Features.Wing.Domain.Flight
{
    internal enum ReactionKind : byte { BreakLeft, BreakRight, PullUp, Split, Beam }

    internal struct ReactionOrder
    {
        public ReactionKind Kind;
        public int Side;
        public bool HasThreat;
        public Vec3 Threat;
    }

    internal sealed class ReactionManeuver
    {
        public static float BreakSeconds = 8f, SplitSeconds = 8f, PullUpSeconds = 10f, BeamSeconds = 20f, MaxSeconds = 120f;

        public static float MinDwell = 4f;
        public static float PullUpHeight = 500f, PullUpDone = 50f, SplitAngleDeg = 60f;

        public static float Aggression = 1f;

        private Vec3 goal;
        private float goalY, duration;

        public bool Active { get; private set; }

        public ReactionKind Kind { get; private set; }
        public float Elapsed { get; private set; }

        public static string Refusal(ReactionKind kind, in AircraftState s, float agl, AirframeProfile p, bool hasThreat)
        {
            if (kind == ReactionKind.Beam && !hasThreat) return "no threat to beam";
            float gate = kind == ReactionKind.PullUp ? 0f
                : ManeuverCatalog.MinEntryAltitudeAgl(kind == ReactionKind.Beam ? ManeuverKind.NotchThreat : ManeuverKind.BreakLeft);
            if (agl < gate) return "too low (below " + ((int)gate).ToString(System.Globalization.CultureInfo.InvariantCulture) + " m)";
            if (s.Tas < ManeuverCatalog.MinEntrySpeedFraction(ManeuverKind.BreakLeft) * p.MaxSpeed ||
                s.Eas < ConstraintChain.SpeedProtectFactor * p.MinimumSpeed(1f)) return "too slow";
            return null;
        }

        public void Begin(in ReactionOrder o, in AircraftState s)
        {
            Vec3 h = s.Vel.Horizontal;
            if (h.SqrLength < 1f) h = s.Fwd.Horizontal;
            h = h.SqrLength > 1e-6f ? h.Normalized : Vec3.Forward;
            Vec3 right = Vec3.Cross(Vec3.Up, h);
            goalY = s.Pos.Y;
            switch (o.Kind)
            {
                case ReactionKind.BreakLeft:
                    goal = -right;
                    duration = BreakSeconds;
                    break;
                case ReactionKind.BreakRight:
                    goal = right;
                    duration = BreakSeconds;
                    break;
                case ReactionKind.Split:
                {
                    double a = SplitAngleDeg * Math.PI / 180.0;
                    goal = (h * (float)Math.Cos(a) + right * ((o.Side >= 0 ? 1f : -1f) * (float)Math.Sin(a))).Normalized;
                    duration = SplitSeconds;
                    break;
                }
                case ReactionKind.PullUp:
                    goal = h;
                    goalY = s.Pos.Y + PullUpHeight;
                    duration = PullUpSeconds;
                    break;
                default:
                {
                    Vec3 source = s.Pos - o.Threat;
                    (float x, float z, int _) = RadarDefenceGeometry.Notch(source.X, source.Z, h.X, h.Z, 0f, 0f, false, 0);
                    goal = new Vec3(x, 0f, z);
                    goal = goal.SqrLength > 1e-6f ? goal.Normalized : h;
                    duration = BeamSeconds;
                    break;
                }
            }
            duration = Math.Min(duration, MaxSeconds);
            Kind = o.Kind;
            Elapsed = 0f;
            Active = true;
        }

        public RefState Step(in AircraftState s, in RefState home, float dt, out bool done)
        {
            Elapsed += dt;
            float speed = Math.Max(home.Vel.Length, s.Vel.Length);
            done = !Active || Elapsed >= duration || (Kind == ReactionKind.PullUp && s.Pos.Y >= goalY - PullUpDone);
            return new RefState(new Vec3(s.Pos.X, goalY, s.Pos.Z), goal * speed, Vec3.Zero);
        }

        public void End() => Active = false;

        public static string Label(ReactionKind k)
        {
            switch (k)
            {
                case ReactionKind.BreakLeft: return "BRK L";
                case ReactionKind.BreakRight: return "BRK R";
                case ReactionKind.PullUp: return "PULL UP";
                case ReactionKind.Split: return "SPLIT";
                default: return "BEAM";
            }
        }

        public static string Words(ReactionKind k)
        {
            switch (k)
            {
                case ReactionKind.BreakLeft: return "breaking left";
                case ReactionKind.BreakRight: return "breaking right";
                case ReactionKind.PullUp: return "pulling up";
                case ReactionKind.Split: return "splitting";
                default: return "beaming";
            }
        }

        public static int SplitSide(Vec3 pos, Vec3 centroid, bool haveCentroid, Vec3 leaderPos, Vec3 leaderTrack, int seat)
        {
            Vec3 t = leaderTrack.Horizontal;
            t = t.SqrLength > 1e-6f ? t.Normalized : Vec3.Forward;
            Vec3 right = Vec3.Cross(Vec3.Up, t);
            if (haveCentroid)
            {
                float d = Vec3.Dot(pos - centroid, right);
                if (Math.Abs(d) > 1f) return d > 0f ? 1 : -1;
            }
            float l = Vec3.Dot(pos - leaderPos, right);
            if (Math.Abs(l) > 1f) return l > 0f ? 1 : -1;
            return seat % 2 == 0 ? 1 : -1;
        }
    }
}
