using System;

namespace BoscaliSummer.Features.World.Domain;

/// <summary>
/// The light that the sky's air model gets (SkyAir.hlsl). A real evening loses its light a millionfold, while an eye or a camera opens
/// up with it, so the light given to the model grows as the sun goes down and the picture stays readable into the night.
/// </summary>
internal static class SkyLight
{
    private const float Darkest = -14f;     // below this the eye opens no further
    private const float PlanetKm = 6371f;

    /// <summary>The height, m, that the planet is shown from. Above 11 km it grows faster than the true one, up to 2.5 times: the horizon bends and
    /// sinks as on a smaller planet, which is what one expects to see from the stratosphere.</summary>
    internal static float Apparent(float height) => height * (1f + 1.5f * WeatherMath.Smoothstep(11000f, 24000f, height));

    /// <summary>How far the true horizon lies below level at this height, degrees.</summary>
    internal static float Dip(float height) =>
        (float)(Math.Acos(PlanetKm / (PlanetKm + Math.Max(height, 0f) / 1000f)) * 180.0 / Math.PI);

    /// <summary>The sun's light in the model. elevation: its height over level, degrees; the air under a high camera is lit longer.</summary>
    internal static float Sun(float elevation, float height)
    {
        double up = elevation + 0.8 * Dip(Apparent(height)), below = Math.Max(Math.Min(up, 0.0), Darkest);
        return (float)(14.0 * (1.0 + 1.6 * Math.Exp(-Math.Max(up, 0.0) / 6.0)) * Math.Exp(-0.36 * below + 0.012 * below * below) * (1.0 + 0.6 * High(height)));
    }

    /// <summary>0 by day, 1 from the end of dusk on. Scales the moon, the second sun and the air's own glow.</summary>
    internal static float Night(float elevation) => 1f - WeatherMath.Smoothstep(-0.09f, 0.025f, (float)Math.Sin(elevation * Math.PI / 180.0));

    /// <summary>From here up the real air takes over from the game's fog, which is far too thick for a view from the stratosphere.</summary>
    internal static float High(float height) => WeatherMath.Smoothstep(5000f, 16000f, height);

    /// <summary>The fog, 1/m, that hides a thing on the ground from this height as much as the real air does. It gets thinner with height: the
    /// air is the same, but the way through it is longer. haze: the model's low haze.</summary>
    internal static float Density(float height, float haze)
    {
        double km = Math.Max(height, 100f) / 1000.0;
        return (float)((0.112 * (1.0 - Math.Exp(-km / 8.0)) + 0.0053 * haze * (1.0 - Math.Exp(-km / 1.2))) / (km * 1000.0));
    }

    /// <summary>The model's low haze, 1 = clear country air, from the weather's (0 clear .. 1 thick mist).</summary>
    internal static float Haze(float weather) => 0.8f + 5f * weather * weather;
}
