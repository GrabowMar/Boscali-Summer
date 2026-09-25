using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Immersion.Domain
{
    internal static class ImmersionMath
    {
        public const float MaxPitchDeg = 12f;
        public const float MaxYawDeg = 15f;
        public const float MaxRollDeg = 10f;

        private const float HeadOmega = 22f;
        private const float HeadDamping = 0.85f;

        public static (float pitch, float yaw, float roll) ComposeMotion(float pitch, float yaw,
            float roll, float strength, bool comfort)
        {
            if (strength <= 0f || float.IsNaN(strength) || float.IsInfinity(strength)) return (0f, 0f, 0f);
            float ceiling = Math.Min(strength, 2f);
            float scale = comfort ? 0.25f : 1f;
            return (FiniteClamp(pitch, 2f * ceiling) * scale,
                FiniteClamp(yaw, 1.2f * ceiling) * scale, FiniteClamp(roll, 2f * ceiling) * scale);
        }

        private static float FiniteClamp(float value, float limit) =>
            float.IsNaN(value) || float.IsInfinity(value) ? 0f : Scalar.Clamp(value, -limit, limit);

        public static (float pitch, float yaw, float roll) HeadTarget(
            float forceX, float forceY, float forceZ,
            float rollRateDeg, float yawRateDeg, float strength)
        {
            if (strength <= 0f) return (0f, 0f, 0f);
            float load = forceY - 1f;

            float pitch = Math.Sign(load) * 1.6f * (float)Math.Log(1f + Math.Abs(load)) - forceZ * 0.8f;
            float roll = -forceX * 3.5f + Scalar.Clamp(rollRateDeg / 90f, -1f, 1f) * 0.8f;
            float yaw = Scalar.Clamp(yawRateDeg / 20f, -1f, 1f) * 1.5f + Scalar.Clamp(rollRateDeg / 180f, -1f, 1f) * 0.6f;
            return (Scalar.Clamp(pitch * strength, -MaxPitchDeg, MaxPitchDeg),
                    Scalar.Clamp(yaw * strength, -MaxYawDeg, MaxYawDeg),
                    Scalar.Clamp(roll * strength, -MaxRollDeg, MaxRollDeg));
        }

        public static (float position, float velocity) SpringStep(float position, float velocity, float target, float dt)
        {
            if (dt <= 0f) return (position, velocity);
            float k = HeadOmega * HeadOmega;
            float c = 2f * HeadDamping * HeadOmega;
            int steps = Math.Max(1, (int)Math.Ceiling(dt / 0.01f));
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                velocity += (k * (target - position) - c * velocity) * h;
                position += velocity * h;
            }
            return (position, velocity);
        }

        public static float SpeedOfSound(float altitudeM)
        {
            float tempC = 15f - 0.0065f * Math.Max(0f, altitudeM);
            float tempK = Math.Max(180f, tempC + 273.15f);
            return (float)(20.05 * Math.Sqrt(tempK));
        }

        public static float MachBuffet(float machNumber, float strength)
        {
            if (strength <= 0f) return 0f;
            float dist = Math.Abs(machNumber - 0.98f);
            if (dist >= 0.12f) return 0f;
            float norm = 1f - dist / 0.12f;
            float intensity = norm * norm * 0.28f * strength;
            return Scalar.Clamp(intensity, 0f, 0.5f);
        }

        public static (float volume, float pitch) WindRush(float airspeedMps, float gLoad, float strength)
        {
            if (strength <= 0f || airspeedMps < 40f) return (0f, 1f);
            float speedNorm = Scalar.Clamp((airspeedMps - 40f) / 280f, 0f, 1f);
            float gNorm = Scalar.Clamp(gLoad / 8f, 0f, 0.4f);
            float volume = Scalar.Clamp((speedNorm * 0.72f + gNorm * 0.28f) * strength, 0f, 0.85f);
            float pitch = 0.85f + speedNorm * 0.5f + gNorm * 0.2f;
            return (volume, pitch);
        }

        public static float CreakVolume(float jerkGPerSec, float thresholdGPerSec = 2.5f)
        {
            if (jerkGPerSec < thresholdGPerSec) return 0f;
            return Scalar.Clamp((jerkGPerSec - thresholdGPerSec) / 20f, 0.15f, 0.5f);
        }
    }
}
