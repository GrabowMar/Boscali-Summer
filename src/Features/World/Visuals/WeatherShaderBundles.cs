using System;
using UnityEngine;
using BoscaliSummer.Core.Effects;

namespace BoscaliSummer.Features.World.Visuals;

/// <summary>
/// Loads the weather shaders from their asset bundle (canopy rain, wet ground, snow, clouds, sun, aurora glow, spare ocean)
/// and warms up the rain and cloud ones; a failed load can be retried.
/// </summary>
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
    private static Texture2D cloudPhaseMask, cloudCirrus;
    private static Shader sunShaftsShader;
    private static Shader sunDiscShader;
    private static Shader skyGlowShader, tornadoShader;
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
        warmed += WarmOne(SurfaceShaderBundle.Ocean) ? 1 : 0;
        watch.Stop();
        return warmed > 0 ? watch.ElapsedMilliseconds : -1;
    }

    // Drops a failed load so a later prewarm/get can retry; a working bundle stays live.
    // If only the primary shader is missing while sibling assets loaded, clear the latch without releasing them.
    internal static void ResetFailed()
    {
        if (HasLoadedAsset())
        {
            if (shader == null && (attempted || prewarmed))
            {
                attempted = false;
                prewarmed = false;
            }
            return;
        }
        if (!attempted && !prewarmed && bundle == null) return;
        ReleaseBundleSafe("CanopyShaderBundle.ResetFailed");
        ClearLoadedAssets();
        bundle = null;
        attempted = false;
        prewarmed = false;
    }

    // Drops weather cloud textures and bundle header on Main Menu return while keeping Contrails' persistent shader material valid.
    internal static void ReleaseForMenu()
    {
        if (cloudPhaseMask != null) Resources.UnloadAsset(cloudPhaseMask);
        if (cloudCirrus != null) Resources.UnloadAsset(cloudCirrus);
        ClearLoadedAssets();
        bundle = null;
        attempted = false;
        prewarmed = false;
        AssetStore.ReleaseBundle(ResourceName, false);
    }

    private static void ReleaseBundleSafe(string key)
    {
        try
        {
            // AssetStore caches failed (null) bundles too: evict the failure entry so a retry can reload.
            AssetStore.ReleaseBundle(ResourceName, true);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce(key, ex);
        }
    }

    // Any surviving asset means the bundle loaded something usable; never unload a working bundle.
    private static bool HasLoadedAsset() =>
        shader != null || terrainShader != null || terrainSnowShader != null ||
        updateShader != null || flightCloudShader != null || flightCloudCompositeShader != null ||
        cloudPhaseMask != null || cloudCirrus != null || sunShaftsShader != null || sunDiscShader != null ||
        skyGlowShader != null || tornadoShader != null || oceanShader != null;

    // Clears stale or partially loaded references so a retry cannot return assets from a released bundle.
    private static void ClearLoadedAssets()
    {
        shader = null;
        terrainShader = null;
        terrainSnowShader = null;
        updateShader = null;
        flightCloudShader = null;
        flightCloudCompositeShader = null;
        cloudPhaseMask = cloudCirrus = null;
        sunShaftsShader = null;
        sunDiscShader = null;
        skyGlowShader = null;
        tornadoShader = null;
        oceanShader = null;
    }

    private static bool WarmOne(Shader target)
    {
        if (target == null || !target.isSupported) return false;
        RenderTexture src = null, dst = null;
        Material material = null;
        try
        {
            src = RenderTexture.GetTemporary(8, 8, 0, RenderTextureFormat.ARGB32);
            dst = RenderTexture.GetTemporary(8, 8, 0, RenderTextureFormat.ARGB32);
            material = new Material(target);
            Graphics.Blit(src, dst, material);
            return true;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("CanopyShaderBundle.WarmOne", ex);
            return false;
        }
        finally
        {
            if (src != null) RenderTexture.ReleaseTemporary(src);
            if (dst != null) RenderTexture.ReleaseTemporary(dst);
            if (material != null) UnityEngine.Object.Destroy(material);
        }
    }

    internal static Shader GetTerrainShader() { GetShader(); return terrainShader; }
    internal static Shader GetTerrainSnowShader() { GetShader(); return terrainSnowShader; }
    internal static Shader GetUpdateShader() { GetShader(); return updateShader; }
    internal static Shader GetFlightCloudShader() { GetShader(); return flightCloudShader; }
    internal static Shader GetFlightCloudCompositeShader() { GetShader(); return flightCloudCompositeShader; }

    internal static Texture2D GetCloudPhaseMask()
    {
        GetShader();
        if (cloudPhaseMask == null && bundle != null)
            cloudPhaseMask = bundle.LoadAsset<Texture2D>("assets/weathershader/cloud-phase.png");
        return cloudPhaseMask;
    }

    internal static Texture2D GetCloudCirrus()
    {
        GetShader();
        if (cloudCirrus == null && bundle != null)
            cloudCirrus = bundle.LoadAsset<Texture2D>("assets/weathershader/cirrus.png");
        return cloudCirrus;
    }

    internal static Shader GetSunShaftsShader() { GetShader(); return sunShaftsShader; }
    internal static Shader GetSunDiscShader() { GetShader(); return sunDiscShader; }
    internal static Shader GetSkyGlowShader() { GetShader(); return skyGlowShader; }
    internal static Shader GetTornadoShader() { GetShader(); return tornadoShader; }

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
            if (bundle == null)
                bundle = AssetStore.Bundle(ResourceName, MaxBundleBytes);
            if (bundle == null) return null;
            Shader[] shaders = bundle.LoadAllAssets<Shader>();
            if (shaders != null)
            {
                for (int i = 0; i < shaders.Length; i++)
                {
                    Shader candidate = shaders[i];
                    if (candidate == null || !candidate.isSupported) continue;
                    if (shader == null && candidate.name == ShaderName) shader = candidate;
                    if (terrainSnowShader == null && candidate.name == "Boscali/TerrainSnowBake") terrainSnowShader = candidate;
                    if (terrainShader == null && candidate.name == "Boscali/TerrainRain") terrainShader = candidate;
                    if (updateShader == null && candidate.name == UpdateShaderName) updateShader = candidate;
                    if (flightCloudShader == null && candidate.name == "Boscali/FlightCloud") flightCloudShader = candidate;
                    if (flightCloudCompositeShader == null && candidate.name == "Boscali/FlightCloudComposite") flightCloudCompositeShader = candidate;
                    if (sunShaftsShader == null && candidate.name == "Boscali/SunShafts") sunShaftsShader = candidate;
                    if (sunDiscShader == null && candidate.name == "Boscali/SunDisc") sunDiscShader = candidate;
                    if (skyGlowShader == null && candidate.name == "Boscali/SkyGlow") skyGlowShader = candidate;
                    if (tornadoShader == null && candidate.name == "Boscali/Tornado") tornadoShader = candidate;
                    if (oceanShader == null && candidate.name == "Boscali/Ocean") oceanShader = candidate;
                }
            }
            if (HasLoadedAsset()) return shader;
            ReleaseBundleSafe("CanopyShaderBundle.Unload");
            ClearLoadedAssets();
            bundle = null;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[BoscaliSummer] Canopy shader bundle load failed: " + e.Message);
            ClearLoadedAssets();
            ReleaseBundleSafe("CanopyShaderBundle.LoadFailed");
            bundle = null;
        }

        return shader;
    }
}

internal static class SurfaceShaderBundle
{
    private const string Resource = "BoscaliSummer.Weather.surfaces.bundle";
    private static Shader ocean;
    private static bool attempted;

    internal static Shader Ocean { get { Load(); return ocean; } }

    // Drops a failed load so OceanDressing can retry after a scene reset; a working shader is left untouched.
    internal static void ResetFailed()
    {
        if (ocean != null || !attempted) return;
        ReleaseFailedBundle("SurfaceShaderBundle.ResetFailed");
        ocean = null;
        attempted = false;
    }

    internal static void Release()
    {
        ocean = null;
        attempted = false;
        AssetStore.ReleaseBundle(Resource, true);
    }

    private static void ReleaseFailedBundle(string key)
    {
        try
        {
            // AssetStore caches failed (null) bundles too: evict the failure entry so a retry can reload.
            AssetStore.ReleaseBundle(Resource, true);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce(key, ex);
        }
    }

    private static void Load()
    {
        if (attempted || Application.isBatchMode) return;
        attempted = true;
        try
        {
            AssetBundle bundle = AssetStore.Bundle(Resource, 2 * 1024 * 1024);
            if (bundle == null) return;
            foreach (Shader s in bundle.LoadAllAssets<Shader>())
                if (s != null && s.isSupported && s.name == "Boscali/Ocean") ocean = s;
            if (ocean != null) return;
            ocean = null;
            ReleaseFailedBundle("SurfaceShaderBundle.Unload");
        }
        catch (Exception error)
        {
            ocean = null;
            ReleaseFailedBundle("SurfaceShaderBundle.LoadFailed");
            Debug.LogWarning("[BoscaliSummer] Surface assets unavailable: " + error.Message);
        }
    }
}
