using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Visuals;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>A map's own sky (map.json <c>sky</c>): the shader globals its sky, haze, gas and aerogel read (AurenaCore.hlsl), its sky
/// shader on the game's skybox, the amber sunlight by day and the far star's light by night. It belongs to the map and needs no
/// live weather. This client only.</summary>
internal sealed class MapSky : MonoBehaviour
{
    // The game's moon light while it is Solen A's: about 2.5 times full moonlight (the mod's sky takes that as 0.5), and with
    // that star down a faint light, never from below the height given.
    private const float FarStarLight = 1.25f, FaintLight = .1f, LowestLight = .1f;
    private static readonly Color FarStarHue = new Color(.125f / .165f, .140f / .165f, 1f);   // the night key colour of AurenaSky

    private static readonly int Sun = Shader.PropertyToID("_AuSun"), SunColor = Shader.PropertyToID("_AuSunColor"),
        Spark = Shader.PropertyToID("_AuSpark"), Key = Shader.PropertyToID("_AuKey"), KeyColor = Shader.PropertyToID("_AuKeyColor"),
        Moon = Shader.PropertyToID("_AuMoon"), North = Shader.PropertyToID("_AuNorth"), HazeId = Shader.PropertyToID("_AuHaze"),
        GasId = Shader.PropertyToID("_AuGas"), Stars = Shader.PropertyToID("_AuStars"), Origin = Shader.PropertyToID("_AuOrigin"),
        BrightId = Shader.PropertyToID("_AuBright"), NoiseId = Shader.PropertyToID("_Noise"),
        AirId = Shader.PropertyToID("_AuAirTex"), AirSizeId = Shader.PropertyToID("_AuAirSize"), TreesId = Shader.PropertyToID("_AuTrees");

    // Public, so that the map in play, a copy of the template, has them too (a class of the mod's own would not be copied).
    public float SparkHour, MoonHour, Aurora, Haze, HazeHeight, HazeLevel, Bright, GasLevel = -1e4f, GasThick = 100f, GasSwell = 1f;
    public Color Tint;
    public Shader SkyShader;
    public Texture SkyNoise;      // its high clouds, aurora and nebula are made of this
    public bool NeedsDepth;
    public Material Gas;          // the air over everything, with a pass "Reduced" that marches it at half size

    /// <summary>A map with its own sky shader is up: the weather's sky, sun shafts and northern lights stand back.</summary>
    internal static bool Owns { get; private set; }

    private static MapSky last;         // a new map may wake before the old one is destroyed
    private readonly AtmosphereSky takeover = new AtmosphereSky();
    private readonly Concealed bodies = new Concealed();
    private AirPass air;
    private int woke;
    private bool tookFog;
    private Light sun, moon;
    private Held<Color> sunColour, moonColour;
    private Held<float> sunPower, moonPower;
    private Held<LightShadows> moonShadows;
    private bool? moonOn;   // read once: the North Pole's night switches the light off after us, which is not the game's own
    private Held<Quaternion> moonTurn;

    public static void Attach(GameObject root, MapManifest manifest)
    {
        MapManifest.Sky sky = manifest.sky;
        if (sky == null || GameManager.IsHeadless) return;
        var rig = root.AddComponent<MapSky>();
        rig.SparkHour = sky.spark; rig.MoonHour = sky.moon; rig.Aurora = sky.aurora; rig.Bright = sky.bright;
        rig.Haze = sky.haze; rig.HazeHeight = sky.hazeHeight; rig.HazeLevel = sky.hazeLevel;
        rig.Tint = new Color(sky.sun[0], sky.sun[1], sky.sun[2]);
        MapManifest.Gas gas = manifest.aloft?.gas;
        if (gas != null) { rig.GasLevel = gas.level; rig.GasThick = gas.thick; rig.GasSwell = gas.swell; }
        rig.NeedsDepth = manifest.aloft != null;
        AssetBundle bundle = manifest.aloft != null ? MapAloft.Bundle(manifest.id) : null;
        if (bundle != null)
            foreach (Shader shader in bundle.LoadAllAssets<Shader>())
                if (shader.name == "Boscali/AurenaSky") rig.SkyShader = shader;
        Material look = bundle != null ? bundle.LoadAsset<Material>("Sky") : null;
        if (look != null) rig.SkyNoise = look.GetTexture(NoiseId);
        rig.Gas = bundle != null ? bundle.LoadAsset<Material>("Veil") : null;
        if (rig.SkyShader == null || !rig.SkyShader.isSupported)
            MapCatalog.Log?.LogWarning("[Maps] " + manifest.id + ": no usable Boscali/AurenaSky in its aloft bundle; the usual sky stays.");
    }

    private bool OwnShader => SkyShader != null && SkyShader.isSupported;

    private void OnEnable()
    {
        if (last != null && last != this) last.enabled = false;   // the old rig gives the sky and the lights back first
        last = this;
        Owns = OwnShader;
        woke = Time.frameCount;
        RenderPipelineManager.beginCameraRendering += Begin;
    }

    private void OnDisable()
    {
        Owns = false;
        RenderPipelineManager.beginCameraRendering -= Begin;
        GiveBack();
        takeover.Restore();
        if (tookFog) RenderSettings.fog = true;
        tookFog = false;
        bodies.Show();
    }

    private void LateUpdate()
    {
        // One frame late: the weather's sky, told to stand back by Owns, has then given the skybox back.
        if (!OwnShader || Time.frameCount <= woke) return;
        LevelInfo level = LevelInfo.i;
        takeover.Tick(level, WorldEffectCamera.Main, true, 0f, 0f, 0f, 0f, false, SkyShader);
        // The shader draws the sun and the stars itself; the game's would be drawn over them.
        if (!takeover.Applied) { bodies.Show(); return; }
        if (SkyNoise != null && RenderSettings.skybox != null) RenderSettings.skybox.SetTexture(NoiseId, SkyNoise);
        // Earth's clouds have no place over these maps; the game switches its layer on after the first look round.
        if (RenderSettings.fog) { RenderSettings.fog = false; tookFog = true; }   // AurenaVeil lays this air over everything; the game's fog would turn the land blue under it
        if (level.cloudLayer != null) bodies.Hide(level.cloudLayer.transform, null, inactive: true);
        if (level.sunObject != null) bodies.Hide(level.sunObject.transform, null, inactive: true);
        if (level.starfield != null) bodies.Hide(level.starfield.transform, null, inactive: true);
    }

    private AurenaSky Now(LevelInfo level, out Vec3 toSun, out Vec3 pole)
    {
        Vector3 to = -level.sun.transform.forward, axis = level.worldAxis != null ? level.worldAxis.transform.forward : Vector3.forward;
        toSun = new Vec3(to.x, to.y, to.z);
        pole = new Vec3(axis.x, axis.y, axis.z).Normalized;
        return new AurenaSky(toSun, pole, level.timeOfDay, SparkHour, MoonHour, new Vec3(Tint.r, Tint.g, Tint.b));
    }

    /// <summary>Right after the game has written its lights (MapSkyLightPatch), so that the clouds, their shadows and the caves,
    /// which read them later, are lit alike: the sunlight tinted; at night no sun, and the game's moon light stands for Solen A.
    /// Without the sky shader there is no such star to be seen, and the game's lights stay.</summary>
    internal static void Light(LevelInfo level)
    {
        if (!Owns || last == null || level == null || level.sun == null) return;
        if (last.takeover.Applied) last.TakeLights(level);
        else last.GiveBack();   // the skybox is not ours: no far star is drawn
    }

    private void TakeLights(LevelInfo level)
    {
        AurenaSky now = Now(level, out Vec3 toSun, out _);
        sun = level.sun;
        sun.color = sunColour.Own(sun.color) * Tint;
        sunColour.Wrote(sun.color);
        float own = sunPower.Own(sun.intensity);
        sun.intensity = now.Night ? 0f : own;
        sunPower.Wrote(sun.intensity);

        moon = level.moon;
        if (moon == null) return;
        moonColour.Own(moon.color); moonPower.Own(moon.intensity); moonShadows.Own(moon.shadows);
        moonOn ??= moon.enabled;
        moonTurn.Own(moon.transform.rotation);
        moon.color = FarStarHue;
        // As the sky's key light: nothing until the sun is down, or two lights would fight over the shadows at dusk. Then it
        // fades in by the sun's height, from where AurenaSky's night begins: at this strength a step would show.
        moon.intensity = now.Night ? Mathf.Lerp(FaintLight, FarStarLight, now.White) * (1f - now.Day) * Mathf.InverseLerp(-.017f, -.08f, toSun.Y) : 0f;
        moon.shadows = LightShadows.Soft;
        moon.enabled = true;
        var from = new Vector3(now.Spark.X, Mathf.Max(now.Spark.Y, LowestLight), now.Spark.Z);
        moon.transform.rotation = WeatherCloudShadows.Upright(-from.normalized);
        moonColour.Wrote(moon.color); moonPower.Wrote(moon.intensity); moonShadows.Wrote(moon.shadows);
        moonTurn.Wrote(moon.transform.rotation);
    }

    private void GiveBack()
    {
        if (sun != null) { sun.color = sunColour.Back(sun.color); sun.intensity = sunPower.Back(sun.intensity); }
        if (moon == null) return;
        moon.color = moonColour.Back(moon.color);
        moon.intensity = moonPower.Back(moon.intensity);
        moon.shadows = moonShadows.Back(moon.shadows);
        if (moonOn.HasValue) moon.enabled = moonOn.Value;
        moonOn = null;
        moon.transform.rotation = moonTurn.Back(moon.transform.rotation);
    }

    private void Begin(ScriptableRenderContext context, Camera view)
    {
        Shader.SetGlobalVector(AirSizeId, Vector4.zero);   // no half-size picture yet for this camera
        LevelInfo level = LevelInfo.i;
        if (view == null || level == null || level.sun == null) return;
        AurenaSky now = Now(level, out Vec3 toSun, out Vec3 pole);
        float seconds = Time.timeSinceLevelLoad;

        Shader.SetGlobalVector(Sun, V(toSun, seconds));
        Shader.SetGlobalVector(SunColor, V(now.Colour, now.Day));
        Shader.SetGlobalVector(Spark, V(now.Spark, now.White));
        Shader.SetGlobalVector(Key, V(now.Key, now.Night ? 0f : 1f));
        Shader.SetGlobalVector(KeyColor, V(now.KeyColour, 1f));
        Shader.SetGlobalVector(Moon, V(now.Moon, AurenaSky.MoonRadius));
        Shader.SetGlobalVector(North, V(pole, Aurora));
        Shader.SetGlobalVector(Stars, V(now.Stars, now.StarsW));
        Shader.SetGlobalVector(HazeId, new Vector4(1f / Haze, HazeHeight, HazeLevel, now.Glow));
        Shader.SetGlobalVector(GasId, new Vector4(GasLevel, GasSwell, 1f / GasThick, seconds));
        Shader.SetGlobalVector(Origin, transform.position);   // the game shifts its origin; shaders work in map metres
        Shader.SetGlobalVector(TreesId, new Vector4(MapGround.PlantsNear, MapGround.PlantsFar) * PlayerSettings.DetailSettings.TreeRangeMultiplier);
        Shader.SetGlobalFloat(BrightId, Bright * (1f + 1.2f * (1f - now.Day)));   // eyes get used to the dark

        if (NeedsDepth)
        {
            // The gas reads the camera's depth: this pass asks for it, so URP makes the texture, for these frames only.
            ScriptableRenderer renderer = view.TryGetComponent(out UniversalAdditionalCameraData data) ? data.scriptableRenderer : null;
            renderer?.EnqueuePass(air ??= new AirPass(Gas));
        }
    }

    private static Vector4 V(Vec3 v, float w) => new Vector4(v.X, v.Y, v.Z, w);

    // One value of a light taken over: what the game or another mod last wrote there, so that it can have it back.
    private struct Held<T> where T : struct
    {
        private T own, written;
        private bool held;
        public T Own(T current) { if (!held || !Same(current, written)) own = current; return own; }
        public void Wrote(T current) { written = current; held = true; }
        public T Back(T current) { bool mine = held && Same(current, written); held = false; return mine ? own : current; }
        private static bool Same(T a, T b) => EqualityComparer<T>.Default.Equals(a, b);   // object.Equals would box every frame
    }

    // Marches the gas at half size; its sheet in the scene (AurenaVeil) lays the picture over what stands there, smoothed along the depth.
    private sealed class AirPass : ScriptableRenderPass
    {
        private sealed class Data { public Material Look; public int Pass; public Vector4 Size; }

        private readonly Material look;
        private readonly int reduced;

        public AirPass(Material look)
        {
            this.look = look;
            reduced = look != null ? look.FindPass("Reduced") : -1;
            renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
            ConfigureInput(ScriptableRenderPassInput.Depth);
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (reduced < 0) return;
            RenderTextureDescriptor screen = frameData.Get<UniversalCameraData>().cameraTargetDescriptor;
            var size = new TextureDesc((screen.width + 1) / 2, (screen.height + 1) / 2)
            { name = "Aurena air", format = GraphicsFormat.R16G16B16A16_SFloat, filterMode = FilterMode.Point };
            using IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass<Data>("Aurena air", out Data data);
            data.Look = look; data.Pass = reduced; data.Size = new Vector4(size.width, size.height, 1f, 0f);
            TextureHandle picture = renderGraph.CreateTexture(size);
            builder.SetRenderAttachment(picture, 0, AccessFlags.WriteAll);
            builder.UseTexture(frameData.Get<UniversalResourceData>().cameraDepthTexture);
            builder.SetGlobalTextureAfterPass(picture, AirId);
            builder.AllowGlobalStateModification(true);
            builder.AllowPassCulling(false);
            builder.SetRenderFunc(static (Data d, RasterGraphContext c) =>
            {
                c.cmd.SetGlobalVector(AirSizeId, d.Size);
                c.cmd.DrawProcedural(Matrix4x4.identity, d.Look, d.Pass, MeshTopology.Triangles, 3);
            });
        }
    }
}
