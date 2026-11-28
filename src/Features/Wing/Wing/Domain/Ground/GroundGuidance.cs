using System;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Economy;

namespace BoscaliSummer.Features.Wing.Domain.Ground
{
    internal struct GroundCommand
    {
        public float Curvature, Speed;
        public bool Stop;
    }

    internal static class GroundGuidance
    {
        public static float Lookahead = 12f, LookaheadTime = 1.5f, TaxiSpeed = 12f, TurnAccel = 1.5f, BrakeDecel = 1.5f, StopRadius = 1f;
        public static float MinTurnRadius = 15f;
        public static int ProgressWindow = 3;

        public static GroundCommand Pursue(Vec3[] path, ref int progress, in AircraftState s, float stopDistance, bool extendEnd = false)
        {
            if (stopDistance < StopRadius || path == null || path.Length < 2) return new GroundCommand { Stop = true };
            Vec3 pos = s.Pos.Horizontal;
            Vec3 fwd = s.Fwd.Horizontal.SqrLength > 1e-4f ? s.Fwd.Horizontal.Normalized : Vec3.Forward;
            Vec3 right = Vec3.Cross(Vec3.Up, fwd);
            float speed = Math.Max(0f, Vec3.Dot(s.Vel, fwd));

            while (progress < path.Length - 2 && Along(path[progress].Horizontal, path[progress + 1].Horizontal, pos) >= 1f) progress++;
            float nearest = SegmentDistance(path, progress, pos);
            int searchEnd = Math.Min(progress + ProgressWindow, path.Length - 2);
            for (int k = progress + 1; k <= searchEnd; k++)
            {
                float d = SegmentDistance(path, k, pos);
                if (d <= Lookahead && d < nearest)
                {
                    nearest = d;
                    progress = k;
                }
            }
            Vec3 a = path[progress].Horizontal, b = path[progress + 1].Horizontal;
            float projection = Along(a, b, pos);
            float t = Scalar.Clamp(projection, 0f, 1f);

            float lookahead = Math.Max(Lookahead, LookaheadTime * speed);
            Vec3 target = Walk(path, progress, a + (b - a) * t, lookahead, extendEnd);
            if (extendEnd && progress == path.Length - 2 && projection > 1f)
                target += (b - a) * (projection - 1f);
            Vec3 toTarget = target - pos;
            float d2 = Math.Max(toTarget.SqrLength, 1e-2f);
            float lateral = Vec3.Dot(toTarget, right);
            float curvature = 2f * lateral / d2;
            if (Vec3.Dot(toTarget, fwd) < 0f)
                curvature = (lateral < 0f ? -1f : 1f) * Math.Max(Math.Abs(curvature), 1f / MinTurnRadius);

            float limit = Math.Min(TaxiSpeed, (float)Math.Sqrt(2f * BrakeDecel * stopDistance));
            if (Math.Abs(curvature) > 1e-4f) limit = Math.Min(limit, (float)Math.Sqrt(TurnAccel / Math.Abs(curvature)));

            float reach = TaxiSpeed * TaxiSpeed / (2f * BrakeDecel) + lookahead;
            float distance = (b - (a + (b - a) * t)).Length;
            for (int k = progress + 1; k < path.Length - 1 && distance <= reach; k++)
            {
                Vec3 inDir = (path[k].Horizontal - path[k - 1].Horizontal).Normalized;
                Vec3 outDir = (path[k + 1].Horizontal - path[k].Horizontal).Normalized;
                float theta = (float)Math.Acos(Scalar.Clamp(Vec3.Dot(inDir, outDir), -1f, 1f));
                if (theta > 0.05f)
                {
                    float corner = (float)Math.Sqrt(TurnAccel * lookahead / theta);
                    limit = Math.Min(limit, (float)Math.Sqrt(corner * corner + 2f * BrakeDecel * distance));
                }
                distance += (path[k + 1].Horizontal - path[k].Horizontal).Length;
            }
            return new GroundCommand { Curvature = curvature, Speed = limit };
        }

        private static float SegmentDistance(Vec3[] path, int k, Vec3 p)
        {
            Vec3 a = path[k].Horizontal, b = path[k + 1].Horizontal;
            return (a + (b - a) * Scalar.Clamp(Along(a, b, p), 0f, 1f) - p).Length;
        }

        private static float Along(Vec3 a, Vec3 b, Vec3 p)
        {
            Vec3 ab = b - a;
            float len2 = ab.SqrLength;
            return len2 < 1e-6f ? 1f : Vec3.Dot(p - a, ab) / len2;
        }

        private static Vec3 Walk(Vec3[] path, int segment, Vec3 from, float distance, bool extendEnd)
        {
            Vec3 at = from;
            for (int k = segment; k < path.Length - 1; k++)
            {
                Vec3 next = path[k + 1].Horizontal;
                float leg = (next - at).Length;
                if (leg >= distance)
                {
                    return at + (next - at) * (distance / Math.Max(leg, 1e-4f));
                }
                distance -= leg;
                at = next;
            }

            Vec3 last = (path[path.Length - 1] - path[path.Length - 2]).Horizontal.Normalized;
            return extendEnd ? at + last * distance : at;
        }
    }

    internal sealed class GroundController
    {
        public static float SpeedKp = 0.15f, SpeedKi = 0.05f, BrakeGain = 0.3f, ThrottleMax = 0.6f, OverspeedBand = 1f;
        public static float BreakawayMax = 0.85f, BreakawaySeconds = 3f, BreakawayRate = 0.05f, StuckSpeed = 0.5f;

        private float integrator, stuck;

        public ControlOutput Step(in GroundCommand c, in AircraftState s, AirframeProfile p, float dt)
        {
            float lock_ = Math.Abs(p.SteerLockDeg) > 1f ? p.SteerLockDeg : 45f;
            float yaw = Scalar.Clamp((float)Math.Atan(c.Curvature * p.WheelbaseM) * Scalar.Rad2Deg / lock_, -1f, 1f);
            Vec3 fwd = s.Fwd.Horizontal.SqrLength > 1e-4f ? s.Fwd.Horizontal.Normalized : Vec3.Forward;
            float speed = Vec3.Dot(s.Vel, fwd);

            yaw *= 0.25f + 0.75f * Scalar.Clamp01((speed - 0.5f) / 3.5f);
            if (c.Stop)
            {
                integrator = stuck = 0f;
                return new ControlOutput { Yaw = yaw, Brake = 1f };
            }
            float error = c.Speed - speed;
            stuck = c.Speed > StuckSpeed && speed < StuckSpeed ? stuck + dt : 0f;
            float limit = Math.Min(BreakawayMax, ThrottleMax + BreakawayRate * Math.Max(0f, stuck - BreakawaySeconds));
            if (error < -OverspeedBand)
            {
                integrator = Math.Max(0f, integrator - SpeedKi * dt);
                return new ControlOutput { Yaw = yaw, Brake = Scalar.Clamp01(BrakeGain * -error) };
            }
            integrator = Scalar.Clamp(integrator + SpeedKi * error * dt, 0f, limit);
            return new ControlOutput { Yaw = yaw, Throttle = Scalar.Clamp(SpeedKp * error + integrator, 0f, limit) };
        }
    }
}
