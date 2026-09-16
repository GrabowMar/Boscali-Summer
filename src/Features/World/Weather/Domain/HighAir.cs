namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class HighAir
    {
        internal const float ThinFrom = 12000f;
        internal const float EarthRadius = 6371000f;

        internal static float FogScale(float height) => height <= ThinFrom ? 1f : (float)System.Math.Pow(ThinFrom / height, 1.5);

        internal static float EarthFade(float height) => WeatherMath.Smoothstep(ThinFrom, 30000f, height);
    }
}
