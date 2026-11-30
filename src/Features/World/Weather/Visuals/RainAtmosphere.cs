using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Features.Weather.Domain;

namespace BoscaliSummer.Features.Weather.Visuals
{
    internal sealed class RainAtmosphere : IClientEffect
    {
        private struct Slot
        {
            public float Base, Written;
            public void Track(float now, bool applied)
            {
                if (!applied || !RainSkyMath.IsOwnWrite(Written, now)) Base = now;
            }
        }

        private struct ColorSlot
        {
            public Color Base, Written;
            public void Track(Color now, bool applied)
            {
                if (!applied || !RainAtmosphere.SameColor(Written, now)) Base = now;
            }
        }

        private static readonly int SkyFogId = Shader.PropertyToID("_FogColor");

        private static readonly int SkyAmbientId = Shader.PropertyToID("_AmbientIntensity");

        private bool applied;
        private Slot fog, ambient, skyAmbient;
        private ColorSlot fogColor, skyColor, equatorColor, groundColor, skyFog;
        private Material skyMaterial;
        private Slot sunSlot;
        private Light sunOwner;

        public string EffectId => "rain-haze";

        public void ReleaseFx()
        {
            Restore();
        }

        public void DescribeFx(IDictionary<string, object> state)
        {
            state["fx.rain-haze.applied"] = applied;
            state["fx.rain-haze.fog"] = LastFogMultiplier;
        }

        internal bool Applied => applied;
        internal float LastFogMultiplier { get; private set; } = 1f;

        internal float LastNightLight { get; private set; } = 1f;

        internal static float CurrentSunScale { get; private set; } = 1f;

        internal void Apply(float rain, bool underwater, float shade = 0f, Light sun = null, float moon = 0f, bool darkNight = false, float height = 0f, float visibility = 1f, float atmosphericHaze = 0f, float snow = 0f)
        {
            rain = Mathf.Clamp01(rain);
            float snowfall = rain * Mathf.Clamp01(snow);
            float wetRain = rain - snowfall;
            shade = Mathf.Clamp01(shade);
            atmosphericHaze = Mathf.Clamp01(atmosphericHaze);
            float sunHeight = sun != null ? -sun.transform.forward.y : 1f;
            float thin = HighAir.FogScale(height);
            if (underwater || (rain <= 0.001f && shade <= 0.001f && sunHeight >= 0f && thin >= 1f && visibility == 1f && atmosphericHaze <= 0.001f)) { Restore(); return; }

            fog.Track(RenderSettings.fogDensity, applied);
            ambient.Track(RenderSettings.ambientIntensity, applied);
            fogColor.Track(RenderSettings.fogColor, applied);
            skyColor.Track(RenderSettings.ambientSkyColor, applied);
            equatorColor.Track(RenderSettings.ambientEquatorColor, applied);
            groundColor.Track(RenderSettings.ambientGroundColor, applied);
            Material sky = RenderSettings.skybox;
            if (sky != skyMaterial) skyMaterial = null;
            if (sky != null && sky.HasProperty(SkyFogId))
            {
                skyFog.Track(sky.GetColor(SkyFogId), applied && skyMaterial != null);
                if (sky.HasProperty(SkyAmbientId)) skyAmbient.Track(sky.GetFloat(SkyAmbientId), applied && skyMaterial != null);
                skyMaterial = sky;
            }
            if (sun != null) { sunOwner = sun; sunSlot.Track(sun.intensity, applied); }

            if (fog.Base > 0.02f) { Restore(); return; }

            LastFogMultiplier = RainSkyMath.FogMultiplier(rain) * RainSkyMath.SnowFogMultiplier(snowfall) * RainSkyMath.ShadeFog(shade);
            float dim = RainSkyMath.AmbientMultiplier(wetRain) * RainSkyMath.SnowAmbient(snowfall) * RainSkyMath.ShadeAmbient(shade);
            float atmosFloor = OvercastLook.AtmosphericHazeFloor(atmosphericHaze, height, sunHeight);
            float floor = Mathf.Max(Mathf.Max(RainSkyMath.HazeFloor(rain, shade), atmosFloor), RainSkyMath.SnowFogFloor(snowfall));

            fog.Written = Mathf.Min(Mathf.Max(fog.Base * LastFogMultiplier + atmosFloor * 0.55f, floor), RainSkyMath.FogCap(snowfall)) * thin / Mathf.Max(0.25f, visibility);

            float night = darkNight ? OvercastLook.NightLight(sunHeight, moon) : 1f;
            LastNightLight = night;
            ambient.Written = ambient.Base * dim * night;

            fogColor.Written = Dim(NightGrey(GoldenTint(ShadeTint(Tint(fogColor.Base, wetRain, snowfall), shade), atmosphericHaze, sunHeight, shade, height), sunHeight, shade), night);

            float grey = RainSkyMath.ShadeAmbientGrey * Mathf.Max(shade, rain);
            skyColor.Written = Moonlit(Grey(Dim(skyColor.Base, dim), grey), sunHeight, moon, darkNight);
            equatorColor.Written = Moonlit(Grey(Dim(equatorColor.Base, dim), grey), sunHeight, moon, darkNight);
            groundColor.Written = Moonlit(Grey(Dim(groundColor.Base, dim), grey), sunHeight, moon, darkNight);

            RenderSettings.fogDensity = fog.Written;
            RenderSettings.ambientIntensity = ambient.Written;
            RenderSettings.fogColor = fogColor.Written;
            RenderSettings.ambientSkyColor = skyColor.Written;
            RenderSettings.ambientEquatorColor = equatorColor.Written;
            RenderSettings.ambientGroundColor = groundColor.Written;
            if (skyMaterial != null)
            {
                skyFog.Written = Dim(NightGrey(GoldenTint(ShadeTint(Tint(skyFog.Base, wetRain, snowfall), shade), atmosphericHaze, sunHeight, shade, height), sunHeight, shade), night);
                skyMaterial.SetColor(SkyFogId, skyFog.Written);
                if (skyMaterial.HasProperty(SkyAmbientId))
                {
                    skyAmbient.Written = skyAmbient.Base * night;
                    skyMaterial.SetFloat(SkyAmbientId, skyAmbient.Written);
                }
            }
            CurrentSunScale = OvercastLook.SunScale(shade);
            if (sunOwner != null) { sunSlot.Written = sunSlot.Base * CurrentSunScale; sunOwner.intensity = sunSlot.Written; }
            applied = true;
        }

        internal void Restore()
        {
            if (!applied) return;
            applied = false;
            LastFogMultiplier = 1f;
            LastNightLight = 1f;
            CurrentSunScale = 1f;
            if (sunOwner != null && RainSkyMath.IsOwnWrite(sunSlot.Written, sunOwner.intensity)) sunOwner.intensity = sunSlot.Base;
            sunOwner = null;
            if (RainSkyMath.IsOwnWrite(fog.Written, RenderSettings.fogDensity)) RenderSettings.fogDensity = fog.Base;
            if (RainSkyMath.IsOwnWrite(ambient.Written, RenderSettings.ambientIntensity)) RenderSettings.ambientIntensity = ambient.Base;
            if (SameColor(fogColor.Written, RenderSettings.fogColor)) RenderSettings.fogColor = fogColor.Base;
            if (SameColor(skyColor.Written, RenderSettings.ambientSkyColor)) RenderSettings.ambientSkyColor = skyColor.Base;
            if (SameColor(equatorColor.Written, RenderSettings.ambientEquatorColor)) RenderSettings.ambientEquatorColor = equatorColor.Base;
            if (SameColor(groundColor.Written, RenderSettings.ambientGroundColor)) RenderSettings.ambientGroundColor = groundColor.Base;
            if (skyMaterial != null && SameColor(skyFog.Written, skyMaterial.GetColor(SkyFogId))) skyMaterial.SetColor(SkyFogId, skyFog.Base);
            if (skyMaterial != null && skyMaterial.HasProperty(SkyAmbientId) && RainSkyMath.IsOwnWrite(skyAmbient.Written, skyMaterial.GetFloat(SkyAmbientId)))
                skyMaterial.SetFloat(SkyAmbientId, skyAmbient.Base);
            skyMaterial = null;
        }

        private static Color Tint(Color c, float rain, float snowfall)
        {
            float r = c.r, g = c.g, b = c.b;
            RainSkyMath.FogTint(rain, ref r, ref g, ref b);
            RainSkyMath.SnowFogTint(snowfall, ref r, ref g, ref b);
            return new Color(r, g, b, c.a);
        }

        private static Color ShadeTint(Color c, float shade)
        {
            float r = c.r, g = c.g, b = c.b;
            OvercastLook.Tint(shade, ref r, ref g, ref b);
            return new Color(r, g, b, c.a);
        }

        private static Color GoldenTint(Color c, float haze, float sunHeight, float shade, float height)
        {
            OvercastLook.GoldenHazeTint(haze, sunHeight, shade, height, ref c.r, ref c.g, ref c.b);
            return c;
        }

        private static Color NightGrey(Color c, float sunHeight, float shade)
        {
            OvercastLook.NightHaze(sunHeight, shade, ref c.r, ref c.g, ref c.b);
            return c;
        }

        private static Color Dim(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);

        private static Color Grey(Color c, float k)
        {
            float lum = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
            return new Color(c.r + (lum - c.r) * k, c.g + (lum - c.g) * k, c.b + (lum - c.b) * k, c.a);
        }

        private static Color Moonlit(Color c, float sunHeight, float moon, bool darkNight)
        {
            if (darkNight) OvercastLook.NightAmbient(sunHeight, moon, ref c.r, ref c.g, ref c.b);
            return c;
        }

        internal static bool SameColor(Color a, Color b) =>
            RainSkyMath.IsOwnWrite(a.r, b.r) && RainSkyMath.IsOwnWrite(a.g, b.g) &&
            RainSkyMath.IsOwnWrite(a.b, b.b) && RainSkyMath.IsOwnWrite(a.a, b.a);
    }
}
