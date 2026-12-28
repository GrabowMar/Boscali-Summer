using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Visuals;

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
    internal static WeatherLight Resolve(LevelInfo level) => Resolve(level, Source(level));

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

/// <summary>
/// Swaps the shader of the game's skybox for the mod's sky, with haze, moonlight, stars and altitude, and steps back when
/// another mod changes that sky.
/// </summary>
internal sealed class AtmosphereSky : IClientEffect
{
    private const string Resource = "BoscaliSummer.Weather.sky.bundle";
    private static readonly int SunDirectionId = Shader.PropertyToID("_SunDirection");
    private static readonly int ScatterIntensityId = Shader.PropertyToID("_ScatterIntensity");
    private static readonly int AmbientIntensityId = Shader.PropertyToID("_AmbientIntensity");
    private static readonly int SkyViewId = Shader.PropertyToID("_SkyView");
    private static readonly int SkySunId = Shader.PropertyToID("_SkySun");
    private static readonly int SkyMoonId = Shader.PropertyToID("_SkyMoon");
    private static readonly int SkyFogId = Shader.PropertyToID("_SkyFog");
    private static readonly int SkyStarRotationId = Shader.PropertyToID("_SkyStarRotation");
    private static Shader shader;
    private static bool attempted;
    private Material material;
    private Shader original;
    private int originalQueue;
    private Material yieldedMaterial;

    public string EffectId => "atmosphere-sky";
    public void ReleaseFx() => Restore();
    public void DescribeFx(IDictionary<string, object> state) => state["fx.atmosphere-sky.active"] = material != null;

    internal void Tick(LevelInfo level, Camera camera, bool enabled, float haze, float nightLight, float cloudShade = 0f)
    {
        if (!enabled || level == null || camera == null || Application.isBatchMode)
        { Restore(); return; }
        Material current = RenderSettings.skybox;
        if (material != null && material.shader != shader)
        {
            Material foreign = material;
            Restore();
            yieldedMaterial = foreign;
        }
        if (current == yieldedMaterial) return;
        if (material != null && current != material) Restore();
        if (material == null)
        {
            Shader skyShader = LoadShader();
            if (skyShader == null || current == null || !current.HasProperty(SunDirectionId) ||
                !current.HasProperty(ScatterIntensityId) || !current.HasProperty(AmbientIntensityId)) return;
            material = current;
            original = current.shader;
            originalQueue = current.renderQueue;
            material.shader = skyShader;
            material.renderQueue = 1000;
        }
        Vector3 rawSun = level.sun != null ? -level.sun.transform.forward : Vector3.up;
        Vector3 sun = rawSun.sqrMagnitude > 1e-4f ? rawSun.normalized : Vector3.up;
        Light moon = level.moon;
        Vector3 rawMoon = moon != null ? -moon.transform.forward : Vector3.down;
        Vector3 moonDirection = rawMoon.sqrMagnitude > 1e-4f ? rawMoon.normalized : Vector3.down;
        float moonlight = moon != null && moon.isActiveAndEnabled && moonDirection.y > 0f ? Mathf.Clamp01(moon.intensity * 2f) : 0f;
        material.SetVector(SkyViewId, new Vector4(Mathf.Max(0f, camera.transform.position.GlobalY()), Mathf.Clamp01(cloudShade), nightLight, Mathf.Clamp01(haze)));
        material.SetVector(SkySunId, new Vector4(sun.x, sun.y, sun.z, 0f));
        material.SetVector(SkyMoonId, new Vector4(moonDirection.x, moonDirection.y, moonDirection.z, moonlight));
        Color fog = RenderSettings.fogColor.linear;
        material.SetVector(SkyFogId, new Vector4(fog.r, fog.g, fog.b, 0f));
        material.SetMatrix(SkyStarRotationId, level.starfield != null ? level.starfield.transform.worldToLocalMatrix : Matrix4x4.identity);
    }

    internal void Restore()
    {
        yieldedMaterial = null;
        if (material == null) return;
        if (material.shader == shader) { material.shader = original; material.renderQueue = originalQueue; }
        material = null;
        original = null;
    }

    private static Shader LoadShader()
    {
        if (attempted) return shader;
        attempted = true;
        try
        {
            AssetBundle bundle = AssetStore.Bundle(Resource, 512 * 1024);
            if (bundle != null)
                foreach (Shader candidate in bundle.LoadAllAssets<Shader>())
                    if (candidate != null && candidate.name == "Boscali/AtmosphereSky" && candidate.isSupported)
                    { shader = candidate; return shader; }
            AssetStore.ReleaseBundle(Resource, true);
        }
        catch (Exception error)
        {
            AssetStore.ReleaseBundle(Resource, true);
            Debug.LogWarning("[BoscaliSummer] Atmospheric sky unavailable: " + error.Message);
        }
        return null;
    }
}

/// <summary>
/// Tells the shaders how to show the Earth from very high up: curved horizon, haze, sea colour and a cloud picture seen
/// from orbit, faded in with height.
/// </summary>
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
            byte[] bytes = AssetStore.Bytes(OrbitCloudResource, 8 * 1024 * 1024);
            loaded = bytes != null && ImageConversion.LoadImage(orbitClouds, bytes, true);
            if (!loaded) Debug.LogWarning("[BoscaliSummer] Orbit cloud texture missing; no clouds from orbit.");
        }
        catch (Exception e)
        {
            Debug.LogWarning("[BoscaliSummer] Orbit cloud texture load failed: " + e.Message);
        }
        if (!loaded)
        {
            UnityEngine.Object.Destroy(orbitClouds);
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

/// <summary>
/// Colours and brightens the visible disc of the sun by its height above the horizon and the viewer's altitude, and lets
/// cloud cover hide it.
/// </summary>
internal sealed class SunDisc
{
    private static readonly int CloudMaskId = Shader.PropertyToID("_SunCloudMask");
    private static readonly int FallbackId = Shader.PropertyToID("_SunFallbackTransmission");
    private const float Peak = 12000f;

    private GameObject owner;
    private MeshRenderer renderer;
    private Material original, material;
    private Material fallbackOwner;
    private Color fallbackBase, fallbackWritten;
    private Camera camera;
    private bool hooked;

    internal Color Shown { get; private set; }

    internal void Tick(LevelInfo level, Camera view, float cloudTransmission)
    {
        GameObject disc = level != null ? level.sunObject : null;
        if (disc == null || level.sun == null || view == null) { Release(); return; }
        if (disc != owner)
        {
            Release();
            owner = disc;
            renderer = disc.GetComponent<MeshRenderer>();
            original = renderer != null ? renderer.sharedMaterial : null;
            Shader shader = CanopyShaderBundle.GetSunDiscShader();
            if (original != null && shader != null && shader.isSupported)
            {
                material = new Material(shader) { name = "Boscali Sun Disc", hideFlags = HideFlags.HideAndDontSave };
                renderer.sharedMaterial = material;
                RenderPipelineManager.beginCameraRendering += OnBeginCamera;
                hooked = true;
            }
        }
        camera = view;
        if (original == null || !disc.activeInHierarchy) { Shown = Color.black; return; }

        float elevation = Mathf.Asin(Mathf.Clamp(-level.sun.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        SunDiscMath.Transmission(elevation, view.transform.GlobalPosition().y, out float r, out float g, out float b);
        float scale = Peak * SunDiscMath.AboveHorizon(elevation);
        if (material == null) scale *= Mathf.Pow(Mathf.Clamp01(cloudTransmission), 8f);
        Shown = new Color(r * scale, g * scale, b * scale, 1f);
        if (material != null) material.SetColor(ShaderIds.EmissionColor, Shown);
        else WriteFallbackEmission(Shown);
        if (material != null) material.SetFloat(FallbackId, Mathf.Pow(Mathf.Clamp01(cloudTransmission), 8f));
    }

    private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
    {
        if (material == null) return;
        material.SetFloat(CloudMaskId, rendering == camera ? 1f : 0f);
    }

    private void WriteFallbackEmission(Color value)
    {
        // A missing replacement shader must not leave the native sun permanently
        // brightened. Only touch the material still owned by this renderer.
        if (original == null || renderer == null || renderer.sharedMaterial != original ||
            !original.HasProperty(ShaderIds.EmissionColor)) { RestoreFallbackEmission(); return; }
        if (fallbackOwner != original) RestoreFallbackEmission();
        Color current = original.GetColor(ShaderIds.EmissionColor);
        if (fallbackOwner == null || !RainAtmosphere.SameColor(current, fallbackWritten))
            fallbackBase = current;
        fallbackOwner = original;
        fallbackWritten = value;
        original.SetColor(ShaderIds.EmissionColor, value);
    }

    private void RestoreFallbackEmission()
    {
        if (fallbackOwner != null && fallbackOwner.HasProperty(ShaderIds.EmissionColor) &&
            RainAtmosphere.SameColor(fallbackOwner.GetColor(ShaderIds.EmissionColor), fallbackWritten))
            fallbackOwner.SetColor(ShaderIds.EmissionColor, fallbackBase);
        fallbackOwner = null;
    }

    internal void Release()
    {
        if (hooked) RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        hooked = false;
        RestoreFallbackEmission();
        if (renderer != null && material != null && renderer.sharedMaterial == material) renderer.sharedMaterial = original;
        if (material != null) UnityEngine.Object.Destroy(material);
        owner = null;
        renderer = null;
        original = material = null;
        camera = null;
        Shown = Color.black;
    }
}

/// <summary>
/// Draws sun shafts (god rays) and the glow around the sun at quarter resolution, stronger near sunrise and sunset, and off
/// while night vision is in use.
/// </summary>
internal sealed class SunShaftsPass : ScriptableRenderPass, ICommandBufferPass, IDisposable
{
    internal static float Reach = 0.80f, Strength = 0.25f;
    internal static float GlowRadius = 0.36f;

    private static readonly int A = Shader.PropertyToID("_BoscaliShaftsA"), B = Shader.PropertyToID("_BoscaliShaftsB");
    private static readonly int SunId = Shader.PropertyToID("_ShaftSun"), ParamsId = Shader.PropertyToID("_ShaftParams");
    private static readonly int TintId = Shader.PropertyToID("_ShaftTint");

    private Material material;
    private Camera camera;
    private Vector3 toSun;
    private Color tint;
    private float fallbackTransmission = 1f, hazeScale = 1f;
    private bool active, hooked, shaderMissing;
    private RenderTextureDescriptor shaftFrame;
    private Vector4 shaftSun;
    private float shaftStrength;

    internal SunShaftsPass()
    {
        renderPassEvent = RenderPassEvent.AfterRenderingTransparents;
        ConfigureInput(ScriptableRenderPassInput.Depth);
    }

    internal void Tick(LevelInfo level, Camera view, bool enabled, float transmission = 1f, float haze = 0f)
    {
        active = enabled && view != null && level != null && level.sun != null && level.sunObject != null &&
            level.sunObject.activeInHierarchy && !shaderMissing &&
            !(GameAccess.TryGetNightVisionState(out bool selected, out bool on) && (selected || on));
        if (!active) return;
        if (material == null)
        {
            Shader shader = CanopyShaderBundle.GetSunShaftsShader();
            if (shader == null) { shaderMissing = true; active = false; return; }
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }
        camera = view;
        fallbackTransmission = Mathf.Clamp01(transmission);
        toSun = -level.sun.transform.forward;

        float elevation = Mathf.Asin(Mathf.Clamp(toSun.y, -1f, 1f)) * Mathf.Rad2Deg;
        float golden = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-2f, 5f, elevation)) *
            (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(10f, 26f, elevation)));
        hazeScale = (1f + Mathf.Clamp01(haze) * (0.35f + 0.65f * golden)) * (1f + 0.30f * golden);
        float altitude = view.transform.GlobalPosition().y;
        SunDiscMath.Transmission(elevation, altitude, out float r, out float g, out float b);
        float overcast = Mathf.InverseLerp(OvercastLook.SunFloor, 1f, RainAtmosphere.CurrentSunScale);
        tint = new Color(r, g, b) * (SunDiscMath.AboveHorizon(elevation) * SunDiscMath.AirDensity(altitude) * overcast);
        if (!hooked)
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            hooked = true;
        }
    }

    private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
    {
        if (!active || rendering == null || rendering != camera || material == null) return;
        UniversalAdditionalCameraData data = rendering.GetUniversalAdditionalCameraData();
        if (data == null || data.renderType != CameraRenderType.Base || data.scriptableRenderer == null) return;
        data.scriptableRenderer.EnqueuePass(this);
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
        if (!active || material == null || cameraData.camera != camera || tint.maxColorComponent < 0.001f) return;
        Vector4 clip = cameraData.GetProjectionMatrix() * camera.worldToCameraMatrix *
            new Vector4(toSun.x, toSun.y, toSun.z, 0f);
        if (clip.w <= 1e-4f) return;
        float u = clip.x / clip.w * 0.5f + 0.5f, v = clip.y / clip.w * 0.5f + 0.5f;
        float strength = Strength * hazeScale * SunDiscMath.ScreenFade(u, v);
        if (strength <= 0f) return;

        RenderTextureDescriptor frame = cameraData.cameraTargetDescriptor;
        float aspect = frame.width / (float)frame.height;
        frame.width = Mathf.Max(1, frame.width / 4);
        frame.height = Mathf.Max(1, frame.height / 4);
        frame.depthBufferBits = 0;
        frame.msaaSamples = 1;
        shaftFrame = frame;
        shaftSun = new Vector4(u, v, aspect, GlowRadius);
        shaftStrength = strength;
        UnsafeFxPass.Record(renderGraph, frameData, "Boscali Sun Shafts", this);
    }

    void ICommandBufferPass.Draw(CommandBuffer cmd, RTHandle color, RTHandle depth)
    {
        cmd.GetTemporaryRT(A, shaftFrame, FilterMode.Bilinear);
        cmd.GetTemporaryRT(B, shaftFrame, FilterMode.Bilinear);
        cmd.SetGlobalVector(SunId, shaftSun);
        cmd.SetGlobalColor(TintId, tint);
        cmd.SetGlobalVector(ParamsId, new Vector4(1f, fallbackTransmission, Reach, shaftStrength));
        cmd.Blit(Texture2D.blackTexture, A, material, 0);
        cmd.Blit(A, B, material, 1);

        cmd.SetGlobalVector(ParamsId, new Vector4(1f, fallbackTransmission, Reach * 0.25f, shaftStrength));
        cmd.Blit(B, A, material, 1);
        cmd.Blit(A, color, material, 2);

        cmd.SetRenderTarget(color, depth);
        cmd.ReleaseTemporaryRT(A);
        cmd.ReleaseTemporaryRT(B);
    }

    public void Dispose()
    {
        if (hooked) RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        hooked = active = false;
        camera = null;
        if (material != null) UnityEngine.Object.Destroy(material);
        material = null;
    }
}
