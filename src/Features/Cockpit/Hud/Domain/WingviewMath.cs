using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal static class WingviewMath
    {
        public const float VelocityWeight = 0.6f;
        public const float PitchWeight = 0.5f;
        public const float MinSpeedForCourse = 1f;

        public const float LookAheadGain = 0.35f;
        public const float LookAheadClampDeg = 12f;
        public const float YawRateSmoothingRate = 6f;

        public const float PositionSmoothingRate = 6f;
        public const float RotationSmoothingRate = 8f;

        public const float RecentreIdleSeconds = 1.5f;
        public const float RecentreTau = 0.6f;

        public const float EyeUpFraction = 0.28f;
        public const float LookDistanceFraction = 3f;
        public const float LookUpFraction = 0.12f;

        public static float SmoothingAlpha(float rate, float dt)
        {
            if (rate <= 0f || dt <= 0f) return 0f;
            double a = 1.0 - Math.Exp(-(double)rate * dt);
            if (!double.IsFinite(a)) return 1f;
            return (float)Math.Min(1.0, Math.Max(0.0, a));
        }

        public static float ExpSmooth(float current, float target, float rate, float dt) =>
            current + (target - current) * SmoothingAlpha(rate, dt);

        public static Vec3 ExpSmooth(Vec3 current, Vec3 target, float rate, float dt) =>
            Vec3.Lerp(current, target, SmoothingAlpha(rate, dt));

        private static Vec3 Unit(Vec3 v, Vec3 fallback)
        {
            if (!(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z))) return fallback;
            float len = v.Length;
            return len < 1e-6f ? fallback : new Vec3(v.X / len, v.Y / len, v.Z / len);
        }

        public static Vec3 BlendDirection(Vec3 nose, Vec3 velocity, bool hasVelocity)
        {
            Vec3 noseDir = Unit(nose, Vec3.Forward);
            Vec3 courseDir = hasVelocity && velocity.SqrLength > MinSpeedForCourse * MinSpeedForCourse
                ? Unit(velocity, noseDir)
                : noseDir;

            Vec3 blend = Unit(Vec3.Lerp(noseDir, courseDir, VelocityWeight), noseDir);

            float horiz = (float)Math.Sqrt(blend.X * blend.X + blend.Z * blend.Z);
            float azimuth = horiz < 1e-6f ? 0f : (float)Math.Atan2(blend.X, blend.Z);

            float clampedY = Math.Min(1f, Math.Max(-1f, blend.Y));
            float pitch = (float)Math.Asin(clampedY) * PitchWeight;

            float cosPitch = (float)Math.Cos(pitch);
            float sinPitch = (float)Math.Sin(pitch);
            var result = new Vec3(
                (float)Math.Sin(azimuth) * cosPitch,
                sinPitch,
                (float)Math.Cos(azimuth) * cosPitch);
            return Unit(result, Vec3.Forward);
        }

        public static float LookAheadYaw(float smoothedYawRateDegPerSec)
        {
            if (!float.IsFinite(smoothedYawRateDegPerSec)) return 0f;
            float lead = smoothedYawRateDegPerSec * LookAheadGain;
            return Math.Min(LookAheadClampDeg, Math.Max(-LookAheadClampDeg, lead));
        }

        public static Vec3 ApplyYawOffset(Vec3 dir, float yawDeg)
        {
            double rad = yawDeg * Math.PI / 180.0;
            float cos = (float)Math.Cos(rad);
            float sin = (float)Math.Sin(rad);
            return new Vec3(dir.X * cos + dir.Z * sin, dir.Y, -dir.X * sin + dir.Z * cos);
        }

        public static Vec3 ApplyPitchOffset(Vec3 dir, float pitchDeg)
        {
            if (!float.IsFinite(pitchDeg)) return dir;
            Vec3 d = Unit(dir, Vec3.Forward);
            double horiz = Math.Sqrt(d.X * d.X + d.Z * d.Z);
            double pitch = Math.Atan2(d.Y, horiz) + pitchDeg * Math.PI / 180.0;
            double lim = 80.0 * Math.PI / 180.0;
            pitch = Math.Max(-lim, Math.Min(lim, pitch));
            double az = horiz < 1e-6 ? 0.0 : Math.Atan2(d.X, d.Z);
            return new Vec3((float)(Math.Sin(az) * Math.Cos(pitch)), (float)Math.Sin(pitch), (float)(Math.Cos(az) * Math.Cos(pitch)));
        }

        public static float FollowDistance(float followingMaxRadius, float viewDistAdjust) =>
            (1f + Math.Max(0f, followingMaxRadius) * (1f + viewDistAdjust)) * 2f;

        public readonly struct Pose
        {
            public readonly Vec3 Eye, LookTarget;
            public Pose(Vec3 eye, Vec3 lookTarget) { Eye = eye; LookTarget = lookTarget; }
        }

        public static Pose ComputePose(Vec3 aircraftPosition, Vec3 dir, Vec3 up, float distance)
        {
            float d = !float.IsFinite(distance) ? 0f : Math.Max(0f, distance);
            Vec3 eye = aircraftPosition - dir * d + up * (EyeUpFraction * d);
            Vec3 look = aircraftPosition + dir * (LookDistanceFraction * d) + up * (LookUpFraction * d);
            return new Pose(eye, look);
        }
    }
}
