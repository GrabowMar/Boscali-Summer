using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class TapePace
    {
        public const int MinPace = 1, MaxPace = 6, DefaultPace = 3;
        public const float MinSpeed = 18f, MaxSpeed = 45f;

        private static readonly float[] PaceSpeed = { 14f, 20f, 27f, 34f, 40f, 45f };

        public static float WindFactor(float missionWind)
        {
            float wind = float.IsNaN(missionWind) ? 6f : Scalar.Clamp(missionWind, 6f, 18f);
            return Scalar.Lerp(0.85f, 1.15f, (wind - 6f) / 12f);
        }

        public static float Speed(int pace, float missionWind)
        {
            int index = (pace < MinPace ? MinPace : pace > MaxPace ? MaxPace : pace) - 1;
            return Scalar.Clamp(PaceSpeed[index] * WindFactor(missionWind), MinSpeed, MaxSpeed);
        }
    }
}
