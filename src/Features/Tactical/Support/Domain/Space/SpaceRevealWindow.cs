using System;

namespace BoscaliSummer.Features.Support.Domain.Space
{
    internal readonly struct SpaceRevealWindow
    {
        public const float ObservationSeconds = 20f;

        public const float BirdBusySeconds = ObservationSeconds + 1f;

        public const float AnySpeed = float.MaxValue;
        public readonly BirdKind Source;
        public readonly bool Booked;
        public readonly float X, Z, Radius, CreatedAt, ExpiresAt, MinimumSpeed, MaximumSpeed;

        private SpaceRevealWindow(BirdKind source, float x, float z, float radius, float now,
            float expiresAt, float minimumSpeed, float maximumSpeed, bool booked)
        {
            Source = source; X = x; Z = z; Radius = radius; CreatedAt = now; ExpiresAt = expiresAt;
            MinimumSpeed = minimumSpeed; MaximumSpeed = maximumSpeed; Booked = booked;
        }

        public static bool TryCreate(BirdKind source, float x, float z, float radius, float now,
            float seconds, float minimumSpeed, float maximumSpeed, out SpaceRevealWindow window, bool booked = false)
        {
            window = default;
            float expiresAt = now + seconds;
            if ((source != BirdKind.Optical && source != BirdKind.Radar) || !SpaceRules.Coordinate(x) || !SpaceRules.Coordinate(z) ||
                !float.IsFinite(radius) || radius <= 0 || radius > 100000 || !SpaceRules.MissionTime(now) ||
                !float.IsFinite(seconds) || seconds <= 0 || seconds > 300 || !float.IsFinite(expiresAt) ||
                expiresAt <= now || !float.IsFinite(minimumSpeed) || minimumSpeed < 0 ||
                !float.IsFinite(maximumSpeed) || maximumSpeed < minimumSpeed) return false;
            window = new SpaceRevealWindow(source, x, z, radius, now, expiresAt, minimumSpeed, maximumSpeed, booked);
            return true;
        }

        public bool Active(float now) => SpaceRules.MissionTime(now) && Radius > 0 && now >= CreatedAt && now < ExpiresAt;

        public bool Contains(float x, float z, float speed, float now)
        {
            if (!Active(now) || !SpaceRules.Coordinate(x) || !SpaceRules.Coordinate(z) || !float.IsFinite(speed) ||
                Math.Abs(speed) < MinimumSpeed || Math.Abs(speed) > MaximumSpeed) return false;
            double dx = (double)x - X, dz = (double)z - Z;
            return dx * dx + dz * dz <= (double)Radius * Radius;
        }

        public static bool NativeFresh(float nativeNow, float nativeSpotted)
        {
            if (!SpaceRules.MissionTime(nativeNow) ||
                !SpaceRules.MissionTime(nativeSpotted)) return false;
            float age = nativeNow - nativeSpotted;
            return age >= 0 && age < ObservationSeconds;
        }
    }
}
