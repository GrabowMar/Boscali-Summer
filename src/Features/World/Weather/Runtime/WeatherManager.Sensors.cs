using UnityEngine;
using BoscaliSummer.Features.Weather.Domain;

namespace BoscaliSummer.Features.Weather.Runtime
{
    // What the weather does to sensors: cloud blinds infrared, rain shortens radar.
    internal sealed partial class WeatherManager
    {
        // The least of its range a radar keeps, however much rain is in the way.
        internal const float RadarRangeFloor = 0.6f;

        // Cloud on the line from a seeker to its target: a tap about every 500 m (at most 8), the last one on the target itself.
        internal bool CloudBetween(GlobalPosition from, GlobalPosition to)
        {
            float dx = to.x - from.x, dy = to.y - from.y, dz = to.z - from.z;
            int taps = Mathf.Clamp((int)(Mathf.Sqrt(dx * dx + dy * dy + dz * dz) / 500f) + 1, 1, 8);
            for (int i = 1; i <= taps; i++)
            {
                // Jittered, so a long shot's sparse taps do not always step over the same cloud.
                float t = i == taps ? 1f : (i - Random.value) / taps;
                if (InCloudAt(new GlobalPosition(from.x + dx * t, from.y + dy * t, from.z + dz * t))) return true;
            }
            return false;
        }

        // The share of its range a radar keeps through the rain between it and a target: 10 km of heavy rain (20 mm/h) leaves nine
        // tenths, a storm front about two thirds. Cloud alone costs nothing, as with a real set. The field is the same on every peer, so they all agree.
        internal float RadarRange(GlobalPosition from, GlobalPosition to)
        {
            WeatherField built = Field;
            float dx = to.x - from.x, dy = to.y - from.y, dz = to.z - from.z;
            float length = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
            if (!IsEnabled || built == null || !(length > 2000f)) return 1f;
            int taps = Mathf.Clamp((int)(length / 5000f), 2, 8);
            float rain = 0f;
            for (int i = 0; i < taps; i++)
            {
                float t = (i + 0.5f) / taps;
                WeatherPoint point = built.Sample(from.x + dx * t, from.z + dz * t);
                rain += point.RainRate * FlightWeatherAirMass.VerticalRain(point, from.y + dy * t);
            }
            return Mathf.Max(RadarRangeFloor, Mathf.Exp(-0.0005f * (rain / taps) * (length / 1000f)));
        }
    }
}
