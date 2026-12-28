using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Runtime;
using NuclearOption.SavedMission;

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
    private const string PictureResource = "BoscaliSummer.Weather.sky-bodies.bundle", SpaceResource = "BoscaliSummer.Weather.sky-space.bundle";
    private const float DefaultMoonPhase = 14f;      // what a mission has when its author never touched the moon
    private const float MoonLight = 0.35f, AmberLight = 0.1f;      // in the night's air, against a sun of 14 by day
    private static readonly int SunDirectionId = Shader.PropertyToID("_SunDirection");
    private static readonly int ScatterIntensityId = Shader.PropertyToID("_ScatterIntensity");
    private static readonly int AmbientIntensityId = Shader.PropertyToID("_AmbientIntensity");
    private static readonly int SkyShadeId = Shader.PropertyToID("_SkyShade");
    private static readonly int SkySunId = Shader.PropertyToID("_SkySun");
    private static readonly int SkyFogId = Shader.PropertyToID("_SkyFog");
    private static readonly int OwnHazeId = Shader.PropertyToID("_SkyAirOwn");
    private static readonly int BaseFogId = Shader.PropertyToID("_SkyAirBase");
    private static readonly int SeaFogColourId = Shader.PropertyToID("_OceanFogColor");
    private static readonly int SeaFogId = Shader.PropertyToID("_OceanFog");
    private static readonly int SkyStarRotationId = Shader.PropertyToID("_SkyStarRotation");
    private static readonly int PlanetId = Shader.PropertyToID("_SkyPlanet");
    private static readonly int PoleId = Shader.PropertyToID("_SkyPole");
    private static readonly int AmberId = Shader.PropertyToID("_SkyAmber");
    private static readonly int VelaId = Shader.PropertyToID("_SkyVela");
    private static readonly int VelaUpId = Shader.PropertyToID("_SkyVelaUp");
    private static readonly int YardId = Shader.PropertyToID("_SkyYard");
    private static readonly int YardUpId = Shader.PropertyToID("_SkyYardUp");
    private static readonly int GlobeEastId = Shader.PropertyToID("_SkyGlobeEast");
    private static readonly int LandMapId = Shader.PropertyToID("_SkyLandMap");
    private static readonly int LandAtId = Shader.PropertyToID("_SkyLandAt");
    private static readonly int NearId = Shader.PropertyToID("_SkyNearTex");
    private static readonly (int Id, string Name)[] PictureSlots =
    {
        (Shader.PropertyToID("_SkyRingTex"), "sky-ring"), (Shader.PropertyToID("_SkyVelaTex"), "sky-vela"),
        (Shader.PropertyToID("_SkyGalaxyTex"), "sky-galaxy"), (Shader.PropertyToID("_SkyYardTex"), "sky-yard"),
        (Shader.PropertyToID("_SkyYardMat"), "sky-yard-skin"),
    };
    private static readonly (int Id, string Name)[] SpaceSlots =
        { (Shader.PropertyToID("_SkyGlobeTex"), "sky-globe"), (Shader.PropertyToID("_SkyGlobeAir"), "sky-globe-air"), (Shader.PropertyToID("_SkyGrainTex"), "sky-globe-grain") };
    private static Shader shader, airShader;
    private static bool attempted;
    private readonly List<Renderer> hidden = new List<Renderer>();
    private readonly SkyAir air = new SkyAir();
    private Camera view;
    private float ownHaze;      // how far the scene's haze takes the sky's colours: the composite of the clouds puts them there
    private float thinFog, high;     // the real air's fog from the camera's height, and how far it has taken over from the game's
    private Material water;
    private Color gameFog, fog, baseFog, seaFogColour;
    private Vector4 seaFog;
    private float gameDensity, fogDensity;
    private bool hooked, fogTaken, seaTaken;
    private Material material;
    private Shader original;
    private int originalQueue;
    private Material yieldedMaterial;
    private MapSettings map;
    private SavraPlace place;
    private bool globe;

    /// <summary>The mod's own moon and stars are in the sky, so the game's are not.</summary>
    internal static bool Shown { get; private set; }

    /// <summary>The density of the fog that the main camera's scene is drawn with, 1/m; 0 while the sky is not the mod's.</summary>
    internal static float Density { get; private set; }

    public string EffectId => "atmosphere-sky";
    public void ReleaseFx() => Restore();
    public void DescribeFx(IDictionary<string, object> state) => state["fx.atmosphere-sky.active"] = material != null;

    /// <param name="overcast">0 clear .. 1 rain or a closed deck, where the game's grey fog is the right colour</param>
    /// <param name="hazeDrawn">the clouds' composite runs for this camera and can give the haze the sky's colours</param>
    internal void Tick(LevelInfo level, Camera camera, bool enabled, float haze, float nightLight, float cloudShade, float overcast, bool hazeDrawn)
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
            globe = ShowPictures(SpaceResource, SpaceSlots, true);
            if (ShowPictures(PictureResource, PictureSlots, false))
            {
                Hide(level.moonObject);
                Hide(level.starfield);
                Shown = true;
            }
        }
        GiveFogBack();
        Vector3 sun = level.sun != null ? -level.sun.transform.forward : Vector3.up;
        float height = Mathf.Max(2f, camera.transform.position.GlobalY());
        SkySystem sky = ShowBodies(level, height);
        if (sky.Globe)
        {
            material.SetVector(SkySunId, With(sky.Sun, 0f));
            material.SetMatrix(SkyStarRotationId, Matrix4x4.Rotate(Quaternion.Inverse(Quaternion.Euler(-sky.StarLatitude, 0f, sky.StarHour * 15f + 180f))));
            return;
        }
        float up = Mathf.Asin(Mathf.Clamp(sun.y, -1f, 1f)) * Mathf.Rad2Deg, mist = SkyLight.Haze(Mathf.Clamp01(haze));
        high = SkyLight.High(height);
        thinFog = SkyLight.Density(height, mist);
        float night = SkyLight.Night(up), shown = SkyLight.Apparent(height);
        Light moon = level.moon;
        float moonlight = moon != null && moon.isActiveAndEnabled ? Mathf.Clamp01(moon.intensity * 2f) : 0f;
        gameFog = RenderSettings.fogColor.linear;
        gameDensity = RenderSettings.fogDensity;
        Color sea = OceanDressing.CalmDeep * Mathf.Clamp01(gameFog.grayscale / 0.45f);
        air.Draw(airShader, new SkyAir.Light
        {
            Mix = new Vector4(mist, 0.6f, 0.12f, 0f),
            Eye = new Vector4(shown / 1000f, high, SkyLight.Dip(shown) * Mathf.Deg2Rad, night * nightLight),
            Sun = With(sun, SkyLight.Sun(up, height)),
            Moon = With(sky.Vela, MoonLight * moonlight * night),
            Amber = With(sky.Amber, AmberLight * night),
            Sea = new Vector4(sea.r, sea.g, sea.b, height / 1000f),
        });
        ShowLand(level, camera, sun.y);
        material.SetVector(SkySunId, With(sun, 0f));
        material.SetFloat(SkyShadeId, Mathf.Clamp01(cloudShade));
        Shader.SetGlobalVector(SkyFogId, new Vector4(gameFog.r, gameFog.g, gameFog.b, Datum.LocalSeaY));
        material.SetMatrix(SkyStarRotationId, level.starfield != null ? level.starfield.transform.worldToLocalMatrix : Matrix4x4.identity);
        view = camera;
        water = level.ocean != null && level.ocean.TryGetComponent(out MeshRenderer waves) ? waves.sharedMaterial : null;
        bool diving = camera.transform.position.y < Datum.LocalSeaY;
        ownHaze = hazeDrawn && !diving && RenderSettings.fog && RenderSettings.fogMode == FogMode.Exponential ? Mathf.Lerp(1f - Mathf.Clamp01(overcast), 1f, high) : 0f;
        Density = Mathf.Lerp(gameDensity, thinFog, high * ownHaze);
        if (hooked) return;
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        RenderPipelineManager.endCameraRendering += OnEndCamera;
        hooked = true;
    }

    // Only the main camera's haze is put right. A probe sees the sky alone, so it can have the sky's own horizon too.
    private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
    {
        GiveFogBack();
        float own = 0f;
        if (rendering == view) own = WeatherState.IsCameraExcluded(rendering) ? 0f : TakeFog(rendering);
        else if (rendering.cameraType == CameraType.Reflection) own = ownHaze;
        Shader.SetGlobalFloat(OwnHazeId, own);
    }

    private void OnEndCamera(ScriptableRenderContext context, Camera rendering) => GiveFogBack();

    // The game's fog has one colour. While this camera draws, that is the darkest haze in its view; the clouds' composite adds what the haze has
    // more of in each direction. It could also take the game's fog out again, but not on every card: the screen's colour format has no sign.
    private float TakeFog(Camera camera)
    {
        if (ownHaze <= 0f || !air.Darkest(camera, out Vector3 dark)) return 0f;
        fog = RenderSettings.fogColor;
        fogDensity = RenderSettings.fogDensity;
        // Fallout tints the fog after the weather has run. Then the fog as it stands is right, not the sky's.
        Color now = fog.linear, change = now - gameFog;
        float strange = Mathf.Max(Mathf.Abs(change.r), Mathf.Max(Mathf.Abs(change.g), Mathf.Abs(change.b))) / Mathf.Max(gameFog.maxColorComponent, 0.0001f) +
            Mathf.Abs(fogDensity - gameDensity) / Mathf.Max(gameDensity, 1e-7f);
        float own = ownHaze * Mathf.Clamp01(1f - 3f * strange);
        if (own <= 0f) return 0f;
        Color linear = Color.Lerp(now, new Color(dark.x, dark.y, dark.z), own);
        linear.r *= Mathf.Lerp(1f, Mathf.Lerp(0.75f, 0.5f, high), own);     // the composite's haze hides red later than the fog does
        float density = Mathf.Lerp(fogDensity, thinFog, high * own);
        RenderSettings.fogColor = baseFog = linear.gamma;
        RenderSettings.fogDensity = density;
        Shader.SetGlobalVector(BaseFogId, new Vector4(linear.r, linear.g, linear.b, density));
        fogTaken = true;
        seaTaken = water != null && water.HasProperty(SeaFogId);
        if (!seaTaken) return own;
        seaFogColour = water.GetColor(SeaFogColourId);
        seaFog = water.GetVector(SeaFogId);
        water.SetColor(SeaFogColourId, linear);
        water.SetVector(SeaFogId, new Vector4(density, seaFog.y, seaFog.z, seaFog.w));
        return own;
    }

    private void GiveFogBack()
    {
        if (seaTaken && water != null)
        {
            water.SetColor(SeaFogColourId, seaFogColour);
            water.SetVector(SeaFogId, seaFog);
        }
        seaTaken = false;
        // In the mouth of a cave the cave has changed the fog after this did (CameraDark) and has yet to put this one back.
        if (!fogTaken || RenderSettings.fogColor != baseFog) return;
        fogTaken = false;
        RenderSettings.fogColor = fog;
        RenderSettings.fogDensity = fogDensity;
    }

    private SkySystem ShowBodies(LevelInfo level, float height)
    {
        SkySystem sky = Places(level);
        material.SetVector(PlanetId, sky.Globe ? With(sky.Eye, 1f) : With(sky.Eye * (1f + height / HighAir.EarthRadius), 0f));
        material.SetVector(GlobeEastId, With(sky.East, 0f));
        material.SetVector(PoleId, With(sky.Pole, 1f));
        material.SetVector(AmberId, With(sky.Amber, 1f));
        material.SetVector(VelaId, With(sky.Vela, Mathf.Sin(sky.VelaSize * Mathf.Deg2Rad)));
        material.SetVector(VelaUpId, With(sky.VelaUp, 1f));
        material.SetVector(YardId, With(sky.Yard, Mathf.Tan(sky.YardSize * Mathf.Deg2Rad) * -sky.Side));
        material.SetVector(YardUpId, With(sky.YardUp, 1f));
        return sky;
    }

    /// <summary>The sky over this level now. A moon phase that the mission's author set is kept, with the moon where the game has it.</summary>
    internal static SkySystem Places(LevelInfo level)
    {
        if (SpaceSky.Here != null) return SkySystem.Above(SpaceSky.Here.kind, level.timeOfDay);
        MissionEnvironment set = MissionManager.CurrentMission?.environment;
        bool own = set == null || !set.moonPhaseNullable.HasValue || set.moonPhase == DefaultMoonPhase;
        Vector3? moon = own || level.moon == null ? (Vector3?)null : -level.moon.transform.forward;
        return SkySystem.At(level.worldAxis != null ? level.worldAxis.transform.forward : Vector3.forward,
            set != null ? set.timeOfDay : level.timeOfDay, level.timeOfDay, moon);
    }

    // The planet that the camera sees round the map from high up. The clouds' composite draws it too, so its numbers are global ones.
    private void ShowLand(LevelInfo level, Camera camera, float sunUp)
    {
        if (place.Shrink <= 0f || map != level.LoadedMapSettings)
        {
            map = level.LoadedMapSettings;
            MapEntry own = MapCatalog.Loaded();
            string id = own != null ? own.Manifest.id : map != null && map.gameObject.scene.name.Contains("naval") ? "ignus" : "heartland";
            place = SavraPlace.Of(id);
            Texture2D near = globe && place.Shrink == 1f ? AssetStore.Bundle(SpaceResource, 48 * 1024 * 1024).LoadAsset<Texture2D>("sky-near-" + id) : null;
            if (near != null) Shader.SetGlobalTexture(NearId, near);
            else if (!globe || place.Shrink == 1f) place = place.Alone(globe);
            Shader.SetGlobalVector(LandMapId, With(place.Up, place.OpenSea));
        }
        // How bright the game makes white ground there; 0.42 brings the world map's colours to those of the game's own land.
        float white = 0.42f * ((level.sun != null ? level.sun.intensity : 0f) * 0.8f * Mathf.Max(sunUp, 0f) + RenderSettings.ambientIntensity);
        GlobalPosition at = camera.transform.GlobalPosition();
        Shader.SetGlobalVector(LandAtId, new Vector4(at.x / 1000f, at.z / 1000f, place.Shrink, white));
    }

    private static Vector4 With(Vector3 v, float w) => new Vector4(v.x, v.y, v.z, w);

    private void Hide(GameObject body)
    {
        if (body == null) return;
        foreach (Renderer part in body.GetComponentsInChildren<Renderer>(true))
            if (part.enabled) { part.enabled = false; hidden.Add(part); }
    }

    internal void Restore()
    {
        yieldedMaterial = null;
        if (hooked)
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            RenderPipelineManager.endCameraRendering -= OnEndCamera;
            GiveFogBack();
        }
        hooked = false;
        Density = 0f;
        Shader.SetGlobalFloat(OwnHazeId, 0f);
        air.Release();
        place = default;
        if (material == null && hidden.Count == 0) return;
        Shown = false;
        for (int i = 0; i < hidden.Count; i++) if (hidden[i] != null) hidden[i].enabled = true;
        hidden.Clear();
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
                {
                    if (candidate == null || !candidate.isSupported) continue;
                    if (candidate.name == "Boscali/AtmosphereSky") shader = candidate;
                    if (candidate.name == "Boscali/SkyAir") airShader = candidate;
                }
            if (shader != null && airShader != null) return shader;
            shader = null;
            AssetStore.ReleaseBundle(Resource, true);
        }
        catch (Exception error)
        {
            AssetStore.ReleaseBundle(Resource, true);
            Debug.LogWarning("[BoscaliSummer] Atmospheric sky unavailable: " + error.Message);
        }
        return null;
    }

    private bool ShowPictures(string resource, (int Id, string Name)[] slots, bool everywhere)
    {
        AssetBundle bundle = AssetStore.Bundle(resource, 48 * 1024 * 1024);
        bool ready = bundle != null;
        for (int i = 0; i < slots.Length && ready; i++)
        {
            Texture2D picture = bundle.LoadAsset<Texture2D>(slots[i].Name);
            ready = picture != null;
            if (ready && everywhere) Shader.SetGlobalTexture(slots[i].Id, picture);
            else if (ready) material.SetTexture(slots[i].Id, picture);
        }
        if (!ready) Debug.LogWarning("[BoscaliSummer] Pictures of the sky are missing: " + resource);
        return ready;
    }
}

/// <summary>
/// Tells the shaders how to show the Earth from very high up: curved horizon, haze, sea colour and a cloud picture seen
/// from orbit, faded in with height.
/// </summary>
internal static class HighAltitudeSky
{
    private static readonly int ViewId = Shader.PropertyToID("_EarthView");
    private static readonly int OrbitCloudId = Shader.PropertyToID("_OrbitCloudTex");
    private const string OrbitCloudResource = "BoscaliSummer.Weather.orbit-clouds.png";
    private static Texture2D orbitClouds;

    internal static float Fade { get; private set; }

    internal static void Publish(float height)
    {
        float fade = HighAir.EarthFade(height);
        if (fade <= 0f) { Clear(); return; }
        if (orbitClouds == null) LoadOrbitClouds();
        Fade = fade;
        float density = AtmosphereSky.Density > 0f ? AtmosphereSky.Density : RenderSettings.fogDensity;
        Shader.SetGlobalVector(ViewId, new Vector4(height, fade, density * height, HighAir.EarthRadius * height / SkyLight.Apparent(height)));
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
        float altitude = view.transform.GlobalPosition().y;
        SunDiscMath.Transmission(elevation, altitude, out float r, out float g, out float b);
        float scale = Peak * SunDiscMath.AboveHorizon(elevation + SkyLight.Dip(SkyLight.Apparent(altitude)));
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
