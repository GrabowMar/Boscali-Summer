using System;
using UnityEngine;
using BoscaliSummer.Core.Assets;

namespace BoscaliSummer.Features.Weather.Visuals
{
    internal static class CanopyShaderBundle
    {
        private const string ResourceName = "BoscaliSummer.Weather.weatherrain.bundle";
        private const string ShaderName = "Boscali/CanopyRain";
        private const string UpdateShaderName = "Hidden/BoscaliCanopyDroplets";
        private const int MaxBundleBytes = 4 * 1024 * 1024;

        private static AssetBundle bundle;
        private static Shader shader;
        private static Shader terrainShader;
        private static Shader terrainSnowShader;
        private static Shader updateShader;
        private static Shader flightCloudShader;
        private static Shader flightCloudCompositeShader;
        private static Texture2D cloudPhaseMask;
        private static Shader sunShaftsShader;
        private static Shader sunDiscShader;
        private static Shader skyGlowShader;
        private static Shader oceanShader;
        private static bool attempted;
        private static bool prewarmed;

        internal static long Prewarm()
        {
            if (prewarmed) return 0;
            prewarmed = true;
            GetShader();
            GetTerrainShader();
            GetUpdateShader();
            GetFlightCloudShader();
            GetFlightCloudCompositeShader();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int warmed = 0;
            warmed += WarmOne(shader) ? 1 : 0;
            warmed += WarmOne(terrainShader) ? 1 : 0;
            warmed += WarmOne(updateShader) ? 1 : 0;
            warmed += WarmOne(flightCloudShader) ? 1 : 0;
            warmed += WarmOne(flightCloudCompositeShader) ? 1 : 0;
            warmed += WarmOne(SurfaceShaderBundle.Terrain) ? 1 : 0;
            warmed += WarmOne(SurfaceShaderBundle.Ocean) ? 1 : 0;
            watch.Stop();
            return warmed > 0 ? watch.ElapsedMilliseconds : -1;
        }

        private static bool WarmOne(Shader shader)
        {
            if (shader == null || !shader.isSupported) return false;
            RenderTexture src = null, dst = null;
            Material material = null;
            try
            {
                src = RenderTexture.GetTemporary(8, 8, 0, RenderTextureFormat.ARGB32);
                dst = RenderTexture.GetTemporary(8, 8, 0, RenderTextureFormat.ARGB32);
                material = new Material(shader);
                Graphics.Blit(src, dst, material);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                if (src != null) RenderTexture.ReleaseTemporary(src);
                if (dst != null) RenderTexture.ReleaseTemporary(dst);
                if (material != null) UnityEngine.Object.Destroy(material);
            }
        }

        internal static Shader GetTerrainShader()
        {
            GetShader();
            return terrainShader;
        }

        internal static Shader GetTerrainSnowShader()
        {
            GetShader();
            return terrainSnowShader;
        }

        internal static Shader GetUpdateShader()
        {
            GetShader();
            return updateShader;
        }

        internal static Shader GetFlightCloudShader()
        {
            GetShader();
            return flightCloudShader;
        }

        internal static Shader GetFlightCloudCompositeShader()
        {
            GetShader();
            return flightCloudCompositeShader;
        }

        internal static Texture2D GetCloudPhaseMask()
        {
            GetShader();
            if (cloudPhaseMask == null && bundle != null)
                cloudPhaseMask = bundle.LoadAsset<Texture2D>("assets/weathershader/cloud-phase.png");
            return cloudPhaseMask;
        }

        internal static Shader GetSunShaftsShader()
        {
            GetShader();
            return sunShaftsShader;
        }

        internal static Shader GetSunDiscShader()
        {
            GetShader();
            return sunDiscShader;
        }

        internal static Shader GetSkyGlowShader()
        {
            GetShader();
            return skyGlowShader;
        }

        internal static Shader GetOceanShader()
        {
            Shader enhanced = SurfaceShaderBundle.Ocean;
            if (enhanced != null) return enhanced;
            GetShader();
            return oceanShader;
        }

        internal static Shader GetShader()
        {
            if (shader != null) return shader;
            if (attempted) return null;
            attempted = true;

            try
            {
                bundle = ModAssets.Bundle(ResourceName, MaxBundleBytes);
                if (bundle == null) return null;
                Shader[] shaders = bundle.LoadAllAssets<Shader>();
                if (shaders != null)
                {
                    for (int i = 0; i < shaders.Length; i++)
                    {
                        if (shaders[i] != null && shaders[i].name == ShaderName && shaders[i].isSupported)
                        {
                            shader = shaders[i];
                        }
                        if (shaders[i] != null && shaders[i].name == "Boscali/TerrainSnowBake" && shaders[i].isSupported)
                            terrainSnowShader = shaders[i];
                        if (shaders[i] != null && shaders[i].name == "Boscali/TerrainRain" && shaders[i].isSupported)
                            terrainShader = shaders[i];
                        if (shaders[i] != null && shaders[i].name == UpdateShaderName && shaders[i].isSupported)
                            updateShader = shaders[i];
                        if (shaders[i] != null && shaders[i].name == "Boscali/FlightCloud" && shaders[i].isSupported)
                            flightCloudShader = shaders[i];
                        if (shaders[i] != null && shaders[i].name == "Boscali/FlightCloudComposite" && shaders[i].isSupported)
                            flightCloudCompositeShader = shaders[i];
                        if (shaders[i] != null && shaders[i].name == "Boscali/SunShafts" && shaders[i].isSupported)
                            sunShaftsShader = shaders[i];
                        if (shaders[i] != null && shaders[i].name == "Boscali/SunDisc" && shaders[i].isSupported)
                            sunDiscShader = shaders[i];
                        if (shaders[i] != null && shaders[i].name == "Boscali/SkyGlow" && shaders[i].isSupported)
                            skyGlowShader = shaders[i];
                        if (shaders[i] != null && shaders[i].name == "Boscali/Ocean" && shaders[i].isSupported)
                            oceanShader = shaders[i];
                    }
                }
                if (shader != null || terrainShader != null || updateShader != null ||
                    flightCloudShader != null)
                    return shader;
                ModAssets.Release(ResourceName, true);
                bundle = null;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[BoscaliSummer] Canopy shader bundle load failed: " + e.Message);
                shader = null;
            }

            return shader;
        }
    }
}
