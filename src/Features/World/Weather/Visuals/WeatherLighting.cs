using UnityEngine;

namespace BoscaliSummer.Features.Weather.Visuals
{
    internal readonly struct WeatherLight
    {
        internal readonly Vector3 Direction;
        internal readonly Color Colour;
        internal readonly bool IsMoon;
        internal WeatherLight(Vector3 direction, Color colour, bool moon)
        { Direction = direction; Colour = colour; IsMoon = moon; }
    }

    internal static class WeatherLighting
    {
        internal static WeatherLight Resolve(LevelInfo level)
        {
            return Resolve(level, Source(level));
        }
        internal static WeatherLight ResolveCloud(LevelInfo level)
        {
            Light sun = level != null ? level.sun : null;
            bool day = sun != null && sun.intensity > 0f && sun.color.maxColorComponent > 0f &&
                -sun.transform.forward.y > 0f;
            return Resolve(level, day ? sun : Source(level));
        }
        private static WeatherLight Resolve(LevelInfo level, Light source)
        {
            if (source == null) return new WeatherLight(Vector3.up, Color.black, false);

            float dimmed = source == level.sun ? Mathf.Max(0.05f, RainAtmosphere.CurrentSunScale) : 1f;
            Color colour = source.color * (source.intensity / dimmed);
            float peak = Mathf.Max(colour.r, Mathf.Max(colour.g, colour.b));
            if (peak > 2f) colour *= 2f / peak;
            return new WeatherLight(-source.transform.forward, colour, source == level.moon);
        }
        internal static Light Source(LevelInfo level) =>
            Visible(level != null ? level.sun : null) ? level.sun :
            Visible(level != null ? level.moon : null) ? level.moon : null;
        private static bool Visible(Light light) => light != null && light.isActiveAndEnabled && light.intensity > 0f;
    }
}
