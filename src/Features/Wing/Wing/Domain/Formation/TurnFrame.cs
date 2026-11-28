using System;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Economy;

namespace BoscaliSummer.Features.Wing.Domain.Formation
{
    internal static class TurnFrame
    {
        public static float RollFollowNear = 15f, RollFollowFar = 45f;
        public static float DiffStep = 0.1f;

        public static float PathSpeedFloor = 50f;

        public static float PathDelay(float aft, float speed, out float rigidAft)
        {
            float delay = aft / Math.Max(PathSpeedFloor, speed);
            rigidAft = speed >= PathSpeedFloor ? 0f : aft * (1f - speed / PathSpeedFloor);
            return delay;
        }

        public static float RigidAftRate(float aft, float speed, float along) =>
            speed < PathSpeedFloor ? -aft * along / PathSpeedFloor : 0f;

        public static float Along(in LeaderEstimate leader)
        {
            float speed = leader.Vel.Length;
            return speed > 0.1f ? Vec3.Dot(leader.Acc, leader.Vel / speed) : Vec3.Dot(leader.Acc, leader.Track);
        }

        public static float RollFollowWeight(float distanceM, float overrideWeight) =>
            overrideWeight >= 0f
                ? Scalar.Clamp01(overrideWeight)
                : 1f - Scalar.SmoothStep(RollFollowNear, RollFollowFar, Math.Abs(distanceM));

        public static float Reach(float right, float aft, float up) => (float)Math.Sqrt(right * right + aft * aft + up * up);

        public static Vec3 Offset(Vec3 velocity, Vec3 track, float bankDeg, float right, float aft, float up, float w)
        {
            Vec3 t = velocity.Horizontal;
            t = t.Length >= LeaderEstimator.TrackBlendSpeed ? t.Normalized : track;
            Vec3 c = Vec3.Cross(Vec3.Up, t);
            if (w <= 0f) return c * right - t * aft + Vec3.Up * up;

            Vec3 path = velocity.Length >= LeaderEstimator.TrackBlendSpeed ? velocity.Normalized : t;
            Vec3 f = w >= 1f ? path : Vec3.Lerp(t, path, w).Normalized;
            if (f.SqrLength < 0.5f) f = t;
            Vec3 r = Vec3.Cross(Vec3.Up, f);
            r = r.SqrLength > 1e-4f ? r.Normalized : c;
            Vec3 u = Vec3.Cross(f, r);
            float phi = Scalar.Clamp01(w) * bankDeg * Scalar.Deg2Rad;
            float cb = (float)Math.Cos(phi), sb = (float)Math.Sin(phi);
            return (r * cb - u * sb) * right - f * aft + (u * cb + r * sb) * up;
        }

        public static RefState Evaluate(in LeaderEstimate leader, float frameBankDeg, float frameBankRateDps,
            float right, float aft, float up, float w, float rigidAft = 0f, float rigidAftRate = 0f)
        {
            LeaderEstimate at = leader;
            if (aft != 0f)
            {
                float speed = leader.Vel.Length;
                at = Delayed(leader, PathDelay(aft, speed, out float uncovered));
                rigidAft += uncovered;
                rigidAftRate += RigidAftRate(aft, speed, Along(leader));
            }
            float h = DiffStep;
            Vec3 back = Relative(at, -h, frameBankDeg, frameBankRateDps, right, rigidAft - rigidAftRate * h, up, w);
            Vec3 now = Relative(at, 0f, frameBankDeg, frameBankRateDps, right, rigidAft, up, w);
            Vec3 ahead = Relative(at, h, frameBankDeg, frameBankRateDps, right, rigidAft + rigidAftRate * h, up, w);
            return new RefState(at.Pos + now, (ahead - back) / (2f * h), (ahead - now * 2f + back) / (h * h));
        }

        public static LeaderEstimate Delayed(in LeaderEstimate leader, float seconds)
        {
            LeaderEstimate d = leader;
            Vec3 horizontal = leader.Vel.Horizontal;
            float speed = horizontal.Length;
            if (speed < LeaderEstimator.TrackBlendSpeed)
            {
                d.Pos = leader.Pos - leader.Vel * seconds + leader.Acc * (0.5f * seconds * seconds);
                d.Vel = leader.Vel - leader.Acc * seconds;
                return d;
            }
            Vec3 t = horizontal / speed, c = Vec3.Cross(Vec3.Up, t);
            double angle = -leader.TurnRate * seconds, squared = angle * angle;
            double sinc = Math.Abs(angle) < 1e-3 ? 1d - squared / 6d : Math.Sin(angle) / angle;
            double cosc = Math.Abs(angle) < 1e-3 ? angle / 2d : (1d - Math.Cos(angle)) / angle;
            float along = Vec3.Dot(leader.Acc, t), lateral = Vec3.Dot(leader.Acc, c);
            d.Pos = leader.Pos + (t * (float)sinc + c * (float)cosc) * (-seconds * speed)
                    + t * (0.5f * along * seconds * seconds)
                    + Vec3.Up * (-leader.Vel.Y * seconds + 0.5f * leader.Acc.Y * seconds * seconds);
            Vec3 tBack = t * (float)Math.Cos(angle) + c * (float)Math.Sin(angle);
            d.Vel = tBack * (speed - along * seconds) + Vec3.Up * (leader.Vel.Y - leader.Acc.Y * seconds);
            d.Acc = tBack * along + Vec3.Cross(Vec3.Up, tBack) * lateral + Vec3.Up * leader.Acc.Y;
            d.Track = tBack;
            return d;
        }

        public static Vec3 PredictVelocity(in LeaderEstimate leader, float tau)
        {
            Vec3 horizontal = leader.Vel.Horizontal;
            float speed = horizontal.Length;
            if (speed < 1f) return leader.Vel + leader.Acc * tau;
            Vec3 t = horizontal / speed;
            float psi = leader.TurnRate * tau + 0.5f * leader.TurnAccel * tau * tau;
            Vec3 turned = t * (float)Math.Cos(psi) + Vec3.Cross(Vec3.Up, t) * (float)Math.Sin(psi);
            return turned * (speed + Vec3.Dot(leader.Acc, t) * tau) + Vec3.Up * (leader.Vel.Y + leader.Acc.Y * tau);
        }

        private static Vec3 Relative(in LeaderEstimate leader, float tau, float bank, float bankRate,
            float right, float aft, float up, float w)
        {
            Vec3 travel = leader.Vel * tau + leader.Acc * (0.5f * tau * tau);
            return travel + Offset(PredictVelocity(leader, tau), leader.Track, bank + bankRate * tau, right, aft, up, w);
        }
    }
}
