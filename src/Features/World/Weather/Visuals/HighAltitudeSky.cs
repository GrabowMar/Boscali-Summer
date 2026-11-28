using UnityEngine;
using BoscaliSummer.Core.Util;
using BoscaliSummer.Features.Weather.Domain;

namespace BoscaliSummer.Features.Weather.Visuals
{
    internal static class HighAltitudeSky
    {
        private static readonly int ViewId = Shader.PropertyToID("_EarthView");
        private static readonly int HazeId = Shader.PropertyToID("_EarthHaze");
        private static readonly int SunId = Shader.PropertyToID("_EarthSun");
        private static readonly int SeaId = Shader.PropertyToID("_EarthSea");

        private static readonly int OrbitCloudId = Shader.PropertyToID("_OrbitCloudTex");
        private const string OrbitCloudResource = "BoscaliSummer.Weather.orbit-clouds.png";
        private static Texture2D orbitClouds;

        internal static float Fade { get; private set; }

        internal static void Publish(float height, Light sun)
        {
            float fade = HighAir.EarthFade(height);
            if (fade <= 0f) { Clear(); return; }
            if (orbitClouds == null) LoadOrbitClouds();
            Fade = fade;
            Shader.SetGlobalVector(ViewId, new Vector4(height, fade, RenderSettings.fogDensity * height, HighAir.EarthRadius));
            Color haze = RenderSettings.fogColor.linear;
            Shader.SetGlobalVector(HazeId, new Vector4(haze.r, haze.g, haze.b, 0f));
            Vector3 toSun = sun != null ? -sun.transform.forward : Vector3.up;
            Shader.SetGlobalVector(SunId, new Vector4(toSun.x, toSun.y, toSun.z, 0f));

            Color deep = OceanDressing.CalmDeep * Mathf.Clamp01(haze.grayscale / 0.45f);
            Shader.SetGlobalVector(SeaId, new Vector4(deep.r, deep.g, deep.b, 0f));
        }

        private static void LoadOrbitClouds()
        {
            orbitClouds = new Texture2D(2, 2, TextureFormat.RGB24, true, true) { name = "BoscaliOrbitClouds", hideFlags = HideFlags.DontSave };
            bool loaded = false;
            try
            {
                byte[] bytes = EmbeddedResources.ReadAll(typeof(HighAltitudeSky).Assembly, OrbitCloudResource, 8 * 1024 * 1024);
                loaded = bytes != null && ImageConversion.LoadImage(orbitClouds, bytes, true);
                if (!loaded)
                    Debug.LogWarning("[BoscaliSummer] Orbit cloud texture missing; no clouds from orbit.");
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[BoscaliSummer] Orbit cloud texture load failed: " + e.Message);
            }
            if (!loaded)
            {
                Object.Destroy(orbitClouds);
                orbitClouds = new Texture2D(1, 1, TextureFormat.RGB24, false, true)
                    { name = "BoscaliOrbitClouds.Empty", hideFlags = HideFlags.DontSave };
                orbitClouds.SetPixel(0, 0, Color.black);
                orbitClouds.Apply(false, true);
            }
            orbitClouds.wrapMode = TextureWrapMode.Repeat;
            orbitClouds.filterMode = FilterMode.Trilinear;
            orbitClouds.anisoLevel = 4;
            Shader.SetGlobalTexture(OrbitCloudId, orbitClouds);
        }

        internal static void Clear()
        {
            if (Fade <= 0f) return;
            Fade = 0f;
            Shader.SetGlobalVector(ViewId, Vector4.zero);
        }
    }
}
