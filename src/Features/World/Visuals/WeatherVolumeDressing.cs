using System;
using System.Collections.Generic;
using System.Threading;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Visuals;

internal static class CloudVolumeView
{

    internal static readonly Func<bool> ActiveDelegate = IsActive;

    public static bool IsActive() =>
        WeatherVolumeDressing.AnyActiveFrame >= 0 && WeatherVolumeDressing.AnyActiveFrame >= Time.frameCount - 2;
}

internal sealed class WeatherVolumeDressing : IClientEffect
{
    public string EffectId => "clouds";
    public void ReleaseFx() => Restore();
    public void DescribeFx(IDictionary<string, object> state)
    {
        state["fx.clouds.active"] = Active;
        state["fx.clouds.targetBytes"] = TargetBytes;
        state["fx.clouds.cacheBytes"] = cache.VramBytes;
        state["fx.clouds.width"] = TargetWidth;
        state["fx.clouds.height"] = TargetHeight;
        state["fx.clouds.halfResolution"] = HalfResolution;
        state["fx.clouds.ready"] = pass.Ready;
        state["fx.clouds.temporal"] = HalfResolution && temporalBlend;
        state["fx.clouds.history"] = pass.HistoryReason.ToString();
        state["fx.clouds.maps"] = MapUpdates;
        state["fx.clouds.reason"] = HideReason ?? string.Empty;
    }

    internal const int NoiseSize = 64;
    internal const int NoiseTexels = NoiseSize * NoiseSize * NoiseSize;
    internal const int SteerSize = 256;
    private const float FarSpanScale = 3f;
    private const float MinFarHalf = 240000f;
    private static readonly int MapTexId = Shader.PropertyToID("_WeatherMapTex");
    private static readonly int ProfileTexId = Shader.PropertyToID("_WeatherProfileTex");
    private static readonly int FarMapTexId = Shader.PropertyToID("_WeatherFarMapTex");
    private static readonly int FarProfileTexId = Shader.PropertyToID("_WeatherFarProfileTex");
    private static readonly int EnvelopeTexId = Shader.PropertyToID("_WeatherEnvelopeTex");
    private static readonly int EnvelopeOnId = Shader.PropertyToID("_WeatherEnvelopeOn");
    private static readonly int PhaseMaskId = Shader.PropertyToID("_CloudPhaseMask");
    private static readonly int FuzzId = Shader.PropertyToID("_CloudFuzz");
    private static readonly int BlastCountId = Shader.PropertyToID("_CloudBlastCount");
    private static readonly int BlastCentersId = Shader.PropertyToID("_CloudBlastA");
    private static readonly int BlastShapesId = Shader.PropertyToID("_CloudBlastB");
    private static readonly int FlashChangeId = Shader.PropertyToID("_CloudFlashChange");
    private static readonly int NukePlumeCountId = Shader.PropertyToID("_NukePlumeCount");
    private static readonly int NukeAId = Shader.PropertyToID("_NukeA");
    private static readonly int NukeBId = Shader.PropertyToID("_NukeB");
    private static readonly int NukeCId = Shader.PropertyToID("_NukeC");
    private static readonly int NukeDId = Shader.PropertyToID("_NukeD");
    private static readonly int NukeEId = Shader.PropertyToID("_NukeE");
    private static readonly int NukeFId = Shader.PropertyToID("_NukeF");
    private static readonly int NukeGId = Shader.PropertyToID("_NukeG");

    internal static int AnyActiveFrame = -1;
    private readonly Vector4[] blastCenters = new Vector4[CloudClearance.MaxSpheres];
    private readonly Vector4[] blastShapes = new Vector4[CloudClearance.MaxSpheres];
    private readonly Vector4[] nukeA = new Vector4[NuclearCloudPlumes.MaxPlumes];
    private readonly Vector4[] nukeB = new Vector4[NuclearCloudPlumes.MaxPlumes];
    private readonly Vector4[] nukeC = new Vector4[NuclearCloudPlumes.MaxPlumes];
    private readonly Vector4[] nukeD = new Vector4[NuclearCloudPlumes.MaxPlumes];
    private readonly Vector4[] nukeE = new Vector4[NuclearCloudPlumes.MaxPlumes];
    private readonly Vector4[] nukeF = new Vector4[NuclearCloudPlumes.MaxPlumes];
    private readonly Vector4[] nukeG = new Vector4[NuclearCloudPlumes.MaxPlumes];
    private int uploadedBlastRevision = int.MinValue;
    private int uploadedNukeVersion = int.MinValue;
    private static byte[] sharedNoise;
    private static byte[] sharedDetailNoise;
    private static byte[] sharedSteerField;
    private static int generatingNoise;
    private static long warmNoiseRetryAt;
    private static Mesh cube;

    private readonly ManualLogSource logger;
    private readonly CloudVolumeUniforms uniforms = new CloudVolumeUniforms();
    private readonly CloudDynamicLights dynamicLights = new CloudDynamicLights();
    private readonly CloudReducedPass pass = new CloudReducedPass();
    private readonly CloudProbePass probePass = new CloudProbePass();
    private readonly CloudCache cache = new CloudCache();
    private WeatherKey bakedKey;
    private int bakedMaps;
    private readonly CloudReducedPass.ViewApplier onRender;
    private Material material, compositeMaterial;
    private Texture3D noise, detailNoise;
    private Texture2D steerField;
    private readonly MapPair near = new MapPair("Weather", CloudMaps.NearSize);
    private readonly MapPair far = new MapPair("Weather Far", CloudMaps.FarSize);
    private Texture2D envelope;

    private WeatherKey mapKey;
    private float mapOffset;
    private float rainMaximum;
    private bool halfResolution, temporalBlend;
    private Vector3 lightDirection = Vector3.up;
    private const int SightTaps = 96, SightTapsPerCall = 6;
    private const float SightReach = 30000f, SightCeiling = 14000f;
    private float sightDepth, sightOpen = 1f, nextSight;
    private int sightTap;
    private Vector3 sightOrigin, sightDirection;
    private float sightStep;

    private int mapUpdates;
    private GameObject root;
    private MeshRenderer renderer;
    private WeatherField activeField;
    private float mapHalf, farHalf;
    private int mapGenerating;
    private int mapRevision;
    private CloudMaps readyMap;
    private bool failed;
    private Material skybox;
    private float nativeSkyClouds;
    private readonly WeatherCloudShadows shadows;
    private readonly Func<float, float, WeatherPoint> displayedWeather;
    private TapeSampler displayedTape;
    private TapeFrame displayedFrame;
    private float displayedHeading;
    private CloudBodies bodies;
    private int bodiesFrame = -1;

    internal string HideReason { get; private set; } = "not started";
    internal int MapUpdates => mapUpdates;
    // The volume owns the sky from its first drawn frame. In reduced resolution the cube draws the full-resolution march until
    // the pass has drawn once (the first frames, or right after the setting is switched on), so the native clouds are given up
    // once and never come back because a frame happened to be missed.
    internal bool Active => renderer != null && renderer.enabled && near.Current != null && noise != null;
    internal bool HalfResolution => Active && halfResolution && pass.Ready;
    internal bool RainCurtainsEnabled { get; private set; }
    internal int TargetWidth => pass.Width;
    internal int TargetHeight => pass.Height;
    internal long TargetBytes => pass.TargetBytes;
    internal Texture2D NearWeatherMap => Active ? near.Current : null;
    internal Texture2D NearWeatherProfiles => Active ? near.CurrentProfiles : null;
    internal float NearMapSpan => Active ? mapHalf * 2f : 0f;

    internal WeatherVolumeDressing(ManualLogSource log)
    {
        logger = log;
        shadows = new WeatherCloudShadows();
        onRender = RenderTimeCamera;
        displayedWeather = SampleDisplayedWeather;
    }

    internal static byte[] NoiseData => Volatile.Read(ref sharedNoise);

    internal static void WarmNoise()
    {
        if (Volatile.Read(ref sharedNoise) != null) return;
        if (System.Diagnostics.Stopwatch.GetTimestamp() < Volatile.Read(ref warmNoiseRetryAt)) return;
        if (Interlocked.CompareExchange(ref generatingNoise, 1, 0) != 0) return;

        var results = new byte[3][];
        int remaining = 3;
        int failed = 0;

        void Complete(int index, byte[] result)
        {
            Volatile.Write(ref results[index], result);
            if (Interlocked.Decrement(ref remaining) != 0) return;
            bool anyFailed = Volatile.Read(ref failed) != 0;
            if (anyFailed)
            {
                // Leave the shared buffers null so Prepare keeps trying; a transient thread-pool/generator failure must not
                // permanently turn off volumetric clouds for the session. Retry after a short backoff.
                Volatile.Write(ref sharedDetailNoise, null);
                Volatile.Write(ref sharedSteerField, null);
                Volatile.Write(ref sharedNoise, null);
                Volatile.Write(ref warmNoiseRetryAt, System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency * 3L);
            }
            else
            {
                Volatile.Write(ref sharedDetailNoise, results[0]);
                Volatile.Write(ref sharedSteerField, results[1]);
                Volatile.Write(ref sharedNoise, results[2]);
                Volatile.Write(ref warmNoiseRetryAt, 0L);
            }
            Interlocked.Exchange(ref generatingNoise, 0);
        }

        void Queue(int index, Func<byte[]> generate)
        {
            try
            {
                bool queued = ThreadPool.QueueUserWorkItem(_ =>
                {
                    byte[] result;
                    try
                    {
                        result = generate();
                    }
                    catch (Exception ex)
                    {
                        Interlocked.Exchange(ref failed, 1);
                        ModLog.WarnOnce("WeatherVolumeDressing.WarmNoise", ex);
                        result = Array.Empty<byte>();
                    }
                    Complete(index, result);
                });
                if (queued) return;
                Interlocked.Exchange(ref failed, 1);
                ModLog.WarnOnce("WeatherVolumeDressing.WarmNoise", new InvalidOperationException("Thread pool rejected cloud noise generation."));
            }
            catch (Exception ex)
            {
                Interlocked.Exchange(ref failed, 1);
                ModLog.WarnOnce("WeatherVolumeDressing.WarmNoise", ex);
            }
            // A rejected queue never calls the callback, so count this slot as complete or preparation would wait forever.
            Complete(index, Array.Empty<byte>());
        }

        Queue(0, () => CloudNoise3D.GenerateDetail(NoiseSize, 131));
        Queue(1, () => AtmosphericSteeringField.Generate(SteerSize, 211));
        Queue(2, () => CloudNoise3D.Generate(NoiseSize, 47));
    }

    internal void Update(LevelInfo level, WeatherField field, Camera camera,
        float missionTime, bool wantHalfResolution, bool temporalUpdate, float nearSteps, float farSteps,
        float flash = 0f, Vector4 flashA = default, Vector4 flashB = default, bool rainVisualsEnabled = true, float fuzz = 0f)
    {
        if (Application.isBatchMode || level == null || field == null || !field.IsBuilt || camera == null)
        {
            Hide(level == null ? "no level" : field == null || !field.IsBuilt ? "no weather field" :
                camera == null ? "no camera" : "batch mode");
            return;
        }
        if (!Prepare()) { Hide(failed ? "shader or noise unavailable" : "preparing"); return; }
        activeField = field;
        float half = Mathf.Max(80000f, Mathf.Max(field.HalfX, field.HalfZ) + 45000f);
        if (half != mapHalf)
        {
            Invalidate();
            ReleaseMaps();
            mapKey = null;
            mapHalf = half;
            farHalf = Mathf.Max(half * FarSpanScale, MinFarHalf);
        }

        float mapOffsetNow = field.Frame.Offset;
        if (!field.Key.SameTape(mapKey) || Math.Abs(mapOffsetNow - mapOffset) > CloudMaps.DriftRebuild)
        {
            Invalidate();
            mapKey = field.Key;
            mapOffset = mapOffsetNow;
            QueueMap(field, field.Time);
        }

        CloudMaps ready = Interlocked.Exchange(ref readyMap, null);
        if (ready != null && ready.Revision == Volatile.Read(ref mapRevision))
        {
            if (near.Current == null) uniforms.Settle(field);
            Accept(ready);
        }
        if (near.Current == null) { Hide("preparing cloud maps"); return; }

        GlobalPosition global = camera.transform.GlobalPosition();
        Vector3 local = camera.transform.position;
        Vector3 offset = new Vector3(global.x - local.x, global.y - local.y, global.z - local.z);

        if (root.transform.parent != camera.transform)
        {
            root.transform.SetParent(camera.transform, false);
            root.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            root.transform.localScale = Vector3.one * 1000f;
        }
        CloudVolumeUniforms.ApplySpans(material, mapHalf, farHalf);

        bool hasPlumes = NuclearCloudPlumes.Current.Length > 0;
        bool excluded = WeatherState.IsCameraExcluded(camera);
        CloudRenderMode mode = CloudRenderPlan.Decide(excluded, wantHalfResolution,
            compositeMaterial != null && CloudReducedTargets.Supported, pass.Failed, hasPlumes);
        halfResolution = mode == CloudRenderMode.Reduced;
        temporalBlend = temporalUpdate;
        pass.Configure(camera, renderer, material, compositeMaterial, halfResolution, temporalUpdate, onRender);
        bool reducedLive = halfResolution && pass.Ready;
        renderer.sharedMaterial = reducedLive ? compositeMaterial : material;

        WeatherLight source = WeatherLighting.ResolveCloud(level);
        Vector3 sunDirection = source.Direction;
        Color sunColor = source.Colour;
        float sunHeight = level != null && level.sun != null ? -level.sun.transform.forward.y : 1f;
        if (source.IsMoon)
        {
            float sr = sunColor.r, sg = sunColor.g, sb = sunColor.b;
            OvercastLook.NightCloudDirect(true, ref sr, ref sg, ref sb);
            sunColor = new Color(sr, sg, sb, sunColor.a);
        }
        Color ambient = RenderSettings.ambientSkyColor * RenderSettings.ambientIntensity * 0.45f +
            RenderSettings.fogColor * 0.30f + sunColor * (Mathf.Clamp01(sunDirection.y) * 0.09f);
        Color ground = RenderSettings.ambientGroundColor * 0.25f + RenderSettings.fogColor * 0.10f;
        if (sunHeight < 0f)
        {
            float ar = ambient.r, ag = ambient.g, ab = ambient.b;
            float gr = ground.r, gg = ground.g, gb = ground.b;
            OvercastLook.NightCloudFill(sunHeight, ref ar, ref ag, ref ab, ref gr, ref gg, ref gb);
            ambient = new Color(ar, ag, ab, ambient.a);
            ground = new Color(gr, gg, gb, ground.a);
        }
        lightDirection = sunDirection;
        RainCurtainsEnabled = rainVisualsEnabled && rainMaximum > 0.02f;
        var frame = new CloudFrame
        {
            WorldOffset = offset,
            CameraPosition = camera.transform.position,
            CameraForward = camera.transform.forward,
            FieldOfView = camera.fieldOfView,
            PixelHeight = reducedLive && pass.Height > 0 ? pass.Height : camera.pixelHeight,
            SunDirection = sunDirection,
            SunColor = sunColor,
            Ambient = ambient,
            Ground = ground,
            Fog = RenderSettings.fogColor,
            Extinction = RenderSettings.fog ? Mathf.Clamp(RenderSettings.fogDensity, 0.000008f, 0.00055f) : 0.000008f,
            Flash = flash,
            FlashA = flashA,
            FlashB = flashB,
            NearSteps = nearSteps,
            FarSteps = farSteps,
            RainVisualsEnabled = RainCurtainsEnabled,
            DeltaTime = Time.deltaTime,
        };
        uniforms.Apply(material, field, frame, noise, detailNoise, steerField);
        float dynFlashDelta = dynamicLights.UpdateAndApply(material, global.AsVector3(), sunHeight, Time.time);
        if (dynFlashDelta > 0.001f)
            Shader.SetGlobalFloat(FlashChangeId, Mathf.Max(Shader.GetGlobalFloat(FlashChangeId), dynFlashDelta));
        material.SetFloat(FuzzId, fuzz);
        // The key changes first and its map arrives frames later: the cache is rebuilt when that map is taken, so the key it was
        // last baked from only moves on when a map was taken (moving it every frame made the rebuild impossible).
        bool mapTaken = mapUpdates != bakedMaps;
        bool newSky = mapTaken && !field.Key.SameTape(bakedKey);
        if (mapTaken)
        {
            if (newSky) pass.InvalidateHistory();
            bakedMaps = mapUpdates; bakedKey = field.Key;
        }
        float heroSig = 0f;
        float[] hs = uniforms.HeroStrengths;
        for (int hi = 0; hi < hs.Length; hi++) heroSig += hs[hi];
        SyncCloudBlasts();
        SyncNuclearPlumes();
        if (global.y < 32000f) cache.Bake(material, new Vector3(global.x, global.y, global.z), newSky, sunDirection, mapOffsetNow, CloudClearance.Revision, heroSig, uniforms.LowBounds, uniforms.HeroAltitudeBounds, uniforms.FogShown,
            HashCode.Combine(mapUpdates, CloudClearance.GpuRevision));
        else cache.Invalidate();
        pass.Scene = new CloudStillScene
        {
            Sun = sunDirection, SunColor = sunColor, Ambient = ambient, Ground = ground, Fog = frame.Fog,
            Extinction = frame.Extinction, Flash = flash, FlashA = flashA, FlashB = flashB,
            Stamp = HashCode.Combine(
                HashCode.Combine(mapUpdates, CloudClearance.GpuRevision, NuclearCloudPlumes.Version, heroSig, uniforms.FogShown),
                HashCode.Combine(nearSteps, farSteps, fuzz, RainCurtainsEnabled, dynamicLights.Stamp),
                uniforms.LowBounds, uniforms.HeroAltitudeBounds),
            Moving = cache.Drew || NuclearCloudPlumes.HasYoungPlume,
        };
        displayedTape = field.Tape;
        displayedFrame = field.Frame;
        displayedHeading = field.PrevailingHeading;
        bodiesFrame = -1;
        renderer.enabled = mode != CloudRenderMode.Hidden;
        probePass.Bind(renderer.enabled || excluded ? material : null);
        if (excluded)
        {
            HideReason = "camera supplies its own atmosphere";
            shadows.Restore();
        }
        if (renderer.enabled)
        {
            AnyActiveFrame = Time.frameCount;
            WeatherState.CloudVolume.BindActive(CloudVolumeView.ActiveDelegate);
            HideReason = null;
            ReplaceSkyClouds(level);
            shadows.Update(level, field, camera);
        }
        else if (!excluded)
        {
            AnyActiveFrame = -1;
            WeatherState.CloudVolume.UnbindActive();
            HideReason = pass.Failed ? "reduced cloud pass unavailable" : "clouds off for this path";
            shadows.Restore();
            RestoreSkyClouds();
        }
    }

    private void SyncNuclearPlumes()
    {
        int ver = NuclearCloudPlumes.Version;
        VolumetricMushroomPlume[] plumes = NuclearCloudPlumes.Current;
        int count = plumes != null ? Mathf.Min(plumes.Length, NuclearCloudPlumes.MaxPlumes) : 0;
        if (ver != uploadedNukeVersion)
        {
            uploadedNukeVersion = ver;
            for (int i = 0; i < count; i++)
            {
                VolumetricMushroomPlume p = plumes[i];
                nukeA[i] = new Vector4(p.GlobalX, p.GroundGlobalY, p.GlobalZ, p.AgeSeconds);
                nukeB[i] = new Vector4(p.CapAltAboveGround, p.CapRadius, p.CapHeight, p.AnvilRadius);
                nukeC[i] = new Vector4(p.OvershootHeight, p.OvershootRadius, p.StemRadius, p.StemBaseGap);
                nukeD[i] = new Vector4(p.PedestalHeight, p.PedestalRadius, p.RollTurns, p.EmberStrength);
                nukeE[i] = new Vector4(p.FireballAltAboveGround, p.FireballRadius, p.FireballEmission, p.GlobalAlpha);
                nukeF[i] = new Vector4(p.WindDirX, p.WindDirZ, p.WaterBurst01, p.BurstHeightM);
                nukeG[i] = new Vector4(p.FlashPhase, p.IonStrength, p.YieldScale, 0f);
            }
            Shader.SetGlobalFloat(NukePlumeCountId, count);
            if (count > 0)
            {
                Shader.SetGlobalVectorArray(NukeAId, nukeA);
                Shader.SetGlobalVectorArray(NukeBId, nukeB);
                Shader.SetGlobalVectorArray(NukeCId, nukeC);
                Shader.SetGlobalVectorArray(NukeDId, nukeD);
                Shader.SetGlobalVectorArray(NukeEId, nukeE);
                Shader.SetGlobalVectorArray(NukeFId, nukeF);
                Shader.SetGlobalVectorArray(NukeGId, nukeG);
            }
        }

        if (count > 0 && NuclearCloudPlumes.HasYoungPlume)
        {
            float youngest = NuclearCloudPlumes.YoungestAgeSeconds;
            if (youngest >= 0f && youngest < 35f)
            {
                float nukeChange = 0.25f * (1f - Scalar.SmoothStep(8f, 35f, youngest));
                if (nukeChange > 0.001f)
                {
                    float currentChange = Shader.GetGlobalFloat(FlashChangeId);
                    if (nukeChange > currentChange) Shader.SetGlobalFloat(FlashChangeId, nukeChange);
                }
            }
        }
    }

    private void SyncCloudBlasts()
    {
        int rev = CloudClearance.GpuRevision;
        if (rev == uploadedBlastRevision) return;
        uploadedBlastRevision = rev;
        CloudClearanceSphere[] spheres = CloudClearance.Current;
        int count = Mathf.Min(spheres.Length, CloudClearance.MaxSpheres);
        for (int i = 0; i < count; i++)
        {
            CloudClearanceSphere s = spheres[i];
            blastCenters[i] = new Vector4(s.X, s.Y, s.Z, s.Radius);
            blastShapes[i] = new Vector4(s.Strength, s.Edge, 0f, 0f);
        }
        Shader.SetGlobalFloat(BlastCountId, count);
        if (count > 0)
        {
            Shader.SetGlobalVectorArray(BlastCentersId, blastCenters);
            Shader.SetGlobalVectorArray(BlastShapesId, blastShapes);
        }
    }

    private Vector3 RenderTimeCamera(Camera camera, Matrix4x4 view, Matrix4x4 projection, CommandBuffer cmd)
    {
        if (material == null || camera == null) return Vector3.zero;
        root.transform.position = view.inverse.GetColumn(3);
        GlobalPosition global = camera.transform.GlobalPosition();
        return uniforms.ApplyView(camera, new Vector3(global.x, global.y, global.z), view, projection, material, cmd);
    }

    internal bool InCloud(float x, float y, float z) => DensityAt(x, y, z) > 0.08f;

    internal float DensityAt(float x, float y, float z)
    {
        if (!Active || activeField == null) return 0f;
        byte[] data = NoiseData;
        if (data == null || data.Length != NoiseTexels * 4) return 0f;
        if (bodiesFrame != Time.frameCount)
        {
            bodies = new CloudBodies(data, NoiseSize, displayedTape, displayedFrame, displayedHeading,
                uniforms.FogShown, activeField, uniforms.HeroStrengths, true, displayedWeather);
            bodiesFrame = Time.frameCount;
        }
        // No point is passed in: near detail samples the displayed weather itself, at the warped position.
        return Mathf.Clamp01(bodies.Density(default, x, y, z));
    }

    internal WeatherPoint SampleDisplayedWeather(float x, float z)
    {
        CloudBodies.MapWeights(x, z, mapHalf, farHalf, out float nearWeight, out float farFade);
        if (farFade <= 0f) return default;
        if (nearWeight >= 1f) return near.Sample(x, z, mapHalf);
        WeatherPoint outer = far.Sample(x, z, farHalf);
        outer.BackgroundCover *= farFade; outer.CellShape *= farFade;
        return nearWeight <= 0f ? outer : CloudBodies.BlendMaps(outer, near.Sample(x, z, mapHalf), nearWeight);
    }

    internal float TransmissionAt(float x, float y, float z)
    {
        if (!Active) { sightTap = 0; sightDepth = 0f; return sightOpen = 1f; }
        float reach = Mathf.Min(SightReach, (SightCeiling - y) / Mathf.Max(lightDirection.y, 0.03f));
        if (reach <= 0f) { sightTap = 0; sightDepth = 0f; return sightOpen = 1f; }
        if (Time.unscaledTime < nextSight) return sightOpen;
        nextSight = Time.unscaledTime + 1f / 75f;
        if (sightTap == 0)
        {
            sightOrigin = new Vector3(x, y, z);
            sightDirection = lightDirection;
            sightStep = reach / SightTaps;
        }
        for (int i = 0; i < SightTapsPerCall; i++)
        {
            Vector3 p = sightOrigin + sightDirection * (sightStep * (sightTap + 0.5f));
            sightDepth += DensityAt(p.x, p.y, p.z) * sightStep * 0.0021f;
            if (++sightTap < SightTaps) continue;
            sightOpen = Mathf.Clamp01(Mathf.Exp(-sightDepth));
            sightDepth = 0f; sightTap = 0;
        }
        return sightOpen;
    }

    internal void Restore()
    {
        RainCurtainsEnabled = false;
        sightTap = 0; sightDepth = nextSight = 0f; sightOpen = 1f;
        AnyActiveFrame = -1;
        WeatherState.CloudVolume.UnbindActive();
        uploadedBlastRevision = int.MinValue;
        uploadedNukeVersion = int.MinValue;
        Shader.SetGlobalFloat(BlastCountId, 0f);
        Shader.SetGlobalFloat(NukePlumeCountId, 0f);
        Invalidate();
        probePass.Dispose();
        pass.Dispose();
        cache.Dispose();
        bakedKey = null;
        dynamicLights.Reset(material);
        if (root != null) UnityEngine.Object.Destroy(root);
        if (material != null) UnityEngine.Object.Destroy(material);
        if (compositeMaterial != null) UnityEngine.Object.Destroy(compositeMaterial);
        if (noise != null) UnityEngine.Object.Destroy(noise);
        if (detailNoise != null) UnityEngine.Object.Destroy(detailNoise);
        if (steerField != null) UnityEngine.Object.Destroy(steerField);
        ReleaseMaps();
        shadows.Restore();
        uniforms.Reset();
        root = null;
        renderer = null;
        material = null;
        compositeMaterial = null;
        noise = null;
        detailNoise = null;
        steerField = null;
        mapKey = null;
        mapHalf = farHalf = 0f;
        mapUpdates = 0;
        activeField = null;
        halfResolution = false;
        failed = false;
        RestoreSkyClouds();
    }

    private void Hide(string reason)
    {
        RainCurtainsEnabled = false;
        sightTap = 0; sightDepth = nextSight = 0f; sightOpen = 1f;
        HideReason = reason;
        AnyActiveFrame = -1;
        WeatherState.CloudVolume.UnbindActive();
        uploadedNukeVersion = int.MinValue;
        Shader.SetGlobalFloat(NukePlumeCountId, 0f);
        if (renderer != null) renderer.enabled = false;
        dynamicLights.Reset(material);
        pass.Suspend();
        probePass.Bind(null);
        cache.Invalidate();
        halfResolution = false;
        shadows.Restore();
        RestoreSkyClouds();
    }

    private void Invalidate()
    {
        Interlocked.Increment(ref mapRevision);
        Interlocked.Exchange(ref readyMap, null);
    }

    private void Accept(CloudMaps result)
    {
        near.Accept(result.Near, result.NearProfiles);
        far.Accept(result.Far, result.FarProfiles);
        if (envelope == null)
        {
            envelope = new Texture2D(CloudMaps.EnvelopeSize, CloudMaps.EnvelopeSize, TextureFormat.RGBA32, false, true)
            { name = "Boscali Weather Envelope", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        }
        envelope.LoadRawTextureData(result.Envelope);
        envelope.Apply(false, false);
        material.SetTexture(MapTexId, near.Current);
        material.SetTexture(ProfileTexId, near.CurrentProfiles);
        material.SetTexture(FarMapTexId, far.Current);
        material.SetTexture(FarProfileTexId, far.CurrentProfiles);
        material.SetTexture(EnvelopeTexId, envelope);
        material.SetFloat(EnvelopeOnId, 1f);
        rainMaximum = result.RainMaximum;
        mapUpdates++;
    }

    private void QueueMap(WeatherField field, float time)
    {
        if (Interlocked.CompareExchange(ref mapGenerating, 1, 0) != 0)
        {
            mapKey = null;
            return;
        }
        int revision = Volatile.Read(ref mapRevision);
        WeatherKey key = field.Key;
        float halfX = field.HalfX, halfZ = field.HalfZ, hour = field.HourOfDay;
        float nearHalf = mapHalf, outerHalf = farHalf;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                CloudMaps result = CloudMaps.Build(key, time, halfX, halfZ, hour, nearHalf, outerHalf);
                if (revision == Volatile.Read(ref mapRevision))
                {
                    result.Revision = revision;
                    Interlocked.Exchange(ref readyMap, result);
                }
            }
            catch (Exception e) { logger?.LogWarning("[Weather] Volume map failed: " + e.Message); }
            finally { Interlocked.Exchange(ref mapGenerating, 0); }
        });
    }

    private void ReleaseMaps()
    {
        near.Release();
        far.Release();
        if (envelope != null) UnityEngine.Object.Destroy(envelope);
        envelope = null;
        if (material != null) material.SetFloat(EnvelopeOnId, 0f);
    }

    private bool Prepare()
    {
        if (failed) return false;
        if (!TapeTexture.Supported)
        {
            logger?.LogWarning("[Weather] RGBAFloat textures unsupported; native clouds remain visible.");
            failed = true;
            return false;
        }
        if (material == null)
        {
            Shader shader = CanopyShaderBundle.GetFlightCloudShader();
            if (shader == null || !shader.isSupported)
            {
                logger?.LogWarning("[Weather] Volume shader unavailable; native clouds remain visible.");
                failed = true;
                return false;
            }

            material = new Material(shader) { name = "Boscali Weather Volume", renderQueue = 2997 };
            Texture2D phaseMask = CanopyShaderBundle.GetCloudPhaseMask();
            if (phaseMask != null) material.SetTexture(PhaseMaskId, phaseMask);
            Shader compositeShader = CanopyShaderBundle.GetFlightCloudCompositeShader();
            if (compositeShader != null && compositeShader.isSupported)
                compositeMaterial = new Material(compositeShader) { name = "Boscali Weather Composite", renderQueue = 2997 };
            else logger?.LogWarning("[Weather] Cloud composite shader unavailable; Balanced retains native clouds.");
        }
        if (noise == null)
        {
            WarmNoise();
            byte[] ready = Volatile.Read(ref sharedNoise);
            if (ready == null) return false;
            if (ready.Length != NoiseSize * NoiseSize * NoiseSize * 4)
            {
                failed = true;
                logger?.LogWarning("[Weather] Volume noise generation failed.");
                return false;
            }
            noise = new Texture3D(NoiseSize, NoiseSize, NoiseSize, TextureFormat.RGBA32, true)
            {
                name = "Boscali Weather Detail", filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Repeat
            };
            noise.SetPixelData(ready, 0);
            noise.Apply(true, true);
            byte[] readyDetail = Volatile.Read(ref sharedDetailNoise);
            if (readyDetail != null && readyDetail.Length == NoiseTexels * 4)
            {
                detailNoise = new Texture3D(NoiseSize, NoiseSize, NoiseSize, TextureFormat.RGBA32, true)
                {
                    name = "Boscali Weather Detail Sculpt", filterMode = FilterMode.Trilinear,
                    wrapMode = TextureWrapMode.Repeat
                };
                detailNoise.SetPixelData(readyDetail, 0);
                detailNoise.Apply(true, true);
            }
            byte[] readySteer = Volatile.Read(ref sharedSteerField);
            if (readySteer != null && readySteer.Length == SteerSize * SteerSize * 4)
            {
                steerField = new Texture2D(SteerSize, SteerSize, TextureFormat.RGBA32, true, true)
                {
                    name = "Boscali Atmospheric Steering", filterMode = FilterMode.Trilinear,
                    wrapMode = TextureWrapMode.Repeat
                };
                steerField.SetPixelData(readySteer, 0);
                steerField.Apply(true, true);
            }
        }
        if (root == null)
        {
            if (cube == null) cube = BuildCube();
            root = new GameObject("Boscali Weather Volume") { hideFlags = HideFlags.DontSave };
            root.AddComponent<MeshFilter>().sharedMesh = cube;
            renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;
        }
        return true;
    }

    private static readonly int ConditionsId = Shader.PropertyToID("_Conditions");

    private void ReplaceSkyClouds(LevelInfo level)
    {
        Material current = RenderSettings.skybox;
        if (current != skybox)
        {
            RestoreSkyClouds();
            if (current == null || !current.HasProperty(ConditionsId)) return;
            skybox = current;
        }
        if (skybox != null)
        {
            nativeSkyClouds = level.conditions;
            skybox.SetFloat(ConditionsId, 0f);
        }
    }

    private void RestoreSkyClouds()
    {
        if (skybox != null && skybox.HasProperty(ConditionsId) &&
            Mathf.Approximately(skybox.GetFloat(ConditionsId), 0f))
            skybox.SetFloat(ConditionsId, nativeSkyClouds);
        skybox = null;
    }

    private static Mesh BuildCube()
    {
        var m = new Mesh { name = "Boscali Weather Bounds" };
        m.vertices = new[] {
            new Vector3(-.5f,-.5f,-.5f), new Vector3(.5f,-.5f,-.5f),
            new Vector3(.5f,.5f,-.5f), new Vector3(-.5f,.5f,-.5f),
            new Vector3(-.5f,-.5f,.5f), new Vector3(.5f,-.5f,.5f),
            new Vector3(.5f,.5f,.5f), new Vector3(-.5f,.5f,.5f) };
        m.triangles = new[] { 0,2,1, 0,3,2, 1,2,6, 1,6,5,
            5,6,7, 5,7,4, 4,7,3, 4,3,0, 3,7,6, 3,6,2,
            4,0,1, 4,1,5 };
        m.RecalculateBounds();
        return m;
    }

    private sealed class MapPair
    {
        private readonly string label;
        private readonly int size;
        private byte[] currentPixels, currentProfiles;

        internal Texture2D Current { get; private set; }
        internal Texture2D CurrentProfiles { get; private set; }

        internal MapPair(string label, int size) { this.label = label; this.size = size; }

        internal void Accept(byte[] pixels, byte[] profiles)
        {
            currentPixels = pixels; currentProfiles = profiles;
            Current = Upload(Current, pixels, label + " Structure");
            CurrentProfiles = Upload(CurrentProfiles, profiles, label + " Heights");
        }

        internal WeatherPoint Sample(float x, float z, float half)
        {
            if (currentPixels == null || currentProfiles == null) return default;
            float u = x / (half * 2f) + 0.5f, v = z / (half * 2f) + 0.5f;
            return CloudBodies.SampleMap(currentPixels, currentProfiles, size, u, v);
        }

        internal void Release()
        {
            Destroy(Current); Destroy(CurrentProfiles);
            Current = CurrentProfiles = null;
            currentPixels = currentProfiles = null;
        }

        private Texture2D Upload(Texture2D texture, byte[] pixels, string name)
        {
            if (texture == null) texture = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
            {
                name = "Boscali " + name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            texture.LoadRawTextureData(pixels);
            texture.Apply(false, false);
            return texture;
        }

        private static void Destroy(Texture2D texture)
        {
            if (texture != null) UnityEngine.Object.Destroy(texture);
        }
    }
}
