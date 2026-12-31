using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Visuals;

internal readonly struct CanopySurface
{
    internal readonly MeshRenderer Renderer;
    internal readonly Mesh Mesh;
    internal readonly int Submesh;
    internal readonly int Score;
    internal readonly LODGroup Lod;
    internal readonly Vector3 Centre;
    internal readonly float Diameter;

    internal CanopySurface(MeshRenderer renderer, Mesh mesh, int submesh, int score)
    {
        Renderer = renderer; Mesh = mesh; Submesh = submesh; Score = score;
        Lod = renderer.GetComponentInParent<LODGroup>();
        Bounds local = submesh < mesh.subMeshCount ? mesh.GetSubMesh(submesh).bounds : mesh.bounds;
        if (local.size.sqrMagnitude <= 0f) local = mesh.bounds;
        Matrix4x4 world = renderer.localToWorldMatrix;
        Centre = world.MultiplyPoint3x4(local.center);
        Diameter = world.MultiplyVector(local.size).magnitude;
    }
}

/// <summary>
/// Finds which meshes of the cockpit are canopy glass near the pilot's eye, so rain can be drawn on them; skips hidden
/// panes and doubled inner shells.
/// </summary>
internal static class CanopyGlassResolver
{
    internal const int MaxSurfaces = 8;
    private const int MaxNodes = 1024;
    private static readonly List<CanopySurface> surfaces = new List<CanopySurface>(MaxSurfaces);
    private static readonly List<Material> materials = new List<Material>(16);
    private static readonly Stack<Transform> pending = new Stack<Transform>(MaxNodes);
    private static int aircraftId, resolvedMask;
    private static float retryAt;

    internal static IReadOnlyList<CanopySurface> Resolve(Transform root, Vector3 eye, int layerMask = -1)
    {
        if (root == null) { ResetForScene(); return surfaces; }
        if (aircraftId != root.GetInstanceID() || resolvedMask != layerMask)
        {
            ResetForScene();
            aircraftId = root.GetInstanceID();
            resolvedMask = layerMask;
        }
        for (int i = surfaces.Count - 1; i >= 0; i--)
            if (surfaces[i].Renderer == null || surfaces[i].Mesh == null) surfaces.RemoveAt(i);
        if (surfaces.Count > 0 || Time.unscaledTime < retryAt) return surfaces;
        retryAt = Time.unscaledTime + 2f;
        pending.Push(root);
        int visited = 0;
        try
        {
            while (pending.Count > 0 && visited < MaxNodes)
            {
                Transform node = pending.Pop();
                visited++;
                if (node == null) continue;
                var renderer = node.GetComponent<MeshRenderer>();
                var filter = renderer != null ? node.GetComponent<MeshFilter>() : null;
                Mesh mesh = filter != null ? filter.sharedMesh : null;
                // Only glass the game draws in this view: from 0.35 the cockpit view hides the exterior canopy (Aircraft.exteriorRenderers) behind an interior pane.
                if (mesh != null && renderer.enabled && renderer.gameObject.activeInHierarchy &&
                    (layerMask & (1 << renderer.gameObject.layer)) != 0)
                {
                    Bounds bounds = renderer.bounds;
                    float distance = Vector3.Distance(bounds.ClosestPoint(eye), eye);
                    if (CanopyScoring.PlausibleBounds(distance, bounds.size.magnitude))
                    {
                        renderer.GetSharedMaterials(materials);
                        int count = Math.Min(16, Math.Min(materials.Count, mesh.subMeshCount));
                        for (int slot = 0; slot < count; slot++)
                        {
                            Material mat = materials[slot];
                            if (mat == null || mat.shader == null) continue;
                            bool transparent = mat.renderQueue >= 2501 ||
                                mat.GetTag("RenderType", false) == "Transparent" ||
                                (mat.HasProperty(ShaderIds.Surface) && mat.GetFloat(ShaderIds.Surface) > 0.5f);
                            int score = CanopyScoring.ScoreSurface(node.name, mat.name, mat.shader.name,
                                transparent, distance, bounds.size.magnitude);
                            if (score <= 0) continue;

                            bool duplicate = false;
                            for (int i = 0; i < surfaces.Count; i++)
                                if (surfaces[i].Renderer == renderer && surfaces[i].Submesh == slot) { duplicate = true; break; }
                            if (duplicate) continue;

                            // Skip inner canopy shells co-located with the exterior glass so droplets are not drawn twice.
                            var candidate = new CanopySurface(renderer, mesh, slot, score);
                            if (!CanopyScoring.PlausibleBounds(distance, candidate.Diameter)) continue;
                            int shell = -1;
                            for (int i = 0; i < surfaces.Count; i++)
                                if (CanopyScoring.SamePane(Vector3.Distance(surfaces[i].Centre, candidate.Centre), surfaces[i].Diameter, candidate.Diameter))
                                { shell = i; break; }
                            if (shell >= 0)
                            {
                                if (surfaces[shell].Score >= score) continue;
                                surfaces.RemoveAt(shell);
                            }

                            int at = 0;
                            while (at < surfaces.Count && surfaces[at].Score >= score) at++;
                            if (at >= MaxSurfaces) continue;
                            if (surfaces.Count == MaxSurfaces) surfaces.RemoveAt(MaxSurfaces - 1);
                            surfaces.Insert(at, candidate);
                        }
                    }
                }

                int children = Math.Min(node.childCount, MaxNodes - visited - pending.Count);
                for (int i = children - 1; i >= 0; i--) pending.Push(node.GetChild(i));
            }
        }
        catch (MissingReferenceException ex) { ModLog.WarnOnce("CanopyGlassResolver.Resolve", ex); surfaces.Clear(); }
        finally { pending.Clear(); materials.Clear(); }
        return surfaces;
    }

    internal static void ResetForScene()
    {
        surfaces.Clear(); materials.Clear(); pending.Clear();
        aircraftId = 0; retryAt = 0f;
    }
}

internal static class CanopyGlassView
{
    public static int Resolve(Transform cockpit, Vector3 eye, int layerMask, CanopyPane[] output)
    {
        if (output == null) return 0;
        var surfaces = CanopyGlassResolver.Resolve(cockpit, eye, layerMask);
        int count = Mathf.Min(output.Length, surfaces.Count);
        for (int i = 0; i < count; i++)
        {
            CanopySurface surface = surfaces[i];
            output[i] = new CanopyPane(surface.Renderer, surface.Mesh, surface.Submesh, surface.Lod);
        }
        for (int i = count; i < output.Length; i++) output[i] = default;
        return count;
    }
}

/// <summary>
/// Fallback rain drops on the canopy as plain particles, used in the cockpit when the glass shader cannot draw; needs glass
/// whose mesh is readable.
/// </summary>
internal sealed class CanopyDropletEmitter : MonoBehaviour
{
    internal const int MaxDroplets = 256;
    private const float MaxEmission = 140f;

    private ParticleSystem ps;
    private ParticleSystemRenderer psRenderer;
    private Material dropMaterial;
    private Texture2D streakTexture;

    public void Initialize()
    {
        streakTexture = RainStreakMaterial.CreateTexture();
        dropMaterial = RainStreakMaterial.CreateMaterial(streakTexture, cameraFade: false);
        if (dropMaterial == null) return;

        ps = gameObject.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        psRenderer = gameObject.GetComponent<ParticleSystemRenderer>();
        psRenderer.renderMode = ParticleSystemRenderMode.Stretch;
        psRenderer.cameraVelocityScale = 0.0f;
        psRenderer.velocityScale = 0.01f;
        psRenderer.lengthScale = 1.0f;
        psRenderer.sharedMaterial = dropMaterial;
        psRenderer.shadowCastingMode = ShadowCastingMode.Off;
        psRenderer.receiveShadows = false;
        psRenderer.maxParticleSize = 0.05f;

        var main = ps.main;
        main.playOnAwake = false;
        main.loop = true;
        main.maxParticles = MaxDroplets;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.startSize = 0.02f;
        main.startColor = new Color(0.78f, 0.86f, 0.95f, 0.30f);
        main.gravityModifier = 0f;

        var drift = ps.velocityOverLifetime;
        drift.enabled = true;
        drift.space = ParticleSystemSimulationSpace.Local;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(1.1f, 0.7f, 0.05f);

        var col = ps.colorOverLifetime;
        col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(1f, 0.2f),
                new GradientAlphaKey(1f, 0.7f),
                new GradientAlphaKey(0f, 1f)
            }
        );
        col.color = grad;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
    }

    public void UpdateDrops(CanopySurface surface, float rainIntensity)
    {
        if (ps == null) return;
        Renderer glass = surface.Renderer;
        if (glass != null) gameObject.layer = glass.gameObject.layer;

        if (glass == null || !glass.enabled || (surface.Lod != null && !glass.isVisible) ||
            surface.Mesh == null || !surface.Mesh.isReadable || rainIntensity <= 0.02f)
        {
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            return;
        }

        if (!ps.isPlaying) ps.Play();
        transform.SetPositionAndRotation(glass.transform.position, glass.transform.rotation);
        transform.localScale = glass.transform.lossyScale;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Mesh;
        shape.mesh = surface.Mesh;
        shape.meshShapeType = ParticleSystemMeshShapeType.Triangle;
        shape.useMeshMaterialIndex = true;
        shape.meshMaterialIndex = surface.Submesh;

        var main = ps.main;
        main.startSpeed = 0f;
        main.startLifetime = 1.6f;
        var drift = ps.velocityOverLifetime;
        drift.enabled = false;
        float alpha = RainVisualMath.StreakAlpha(rainIntensity) * 0.9f;
        main.startColor = new Color(0.78f, 0.86f, 0.95f, alpha);

        var emission = ps.emission;
        emission.rateOverTime = Mathf.Min(MaxEmission, MaxEmission * rainIntensity);
    }

    private void OnDestroy()
    {
        if (dropMaterial != null) Destroy(dropMaterial);
        if (streakTexture != null) Destroy(streakTexture);
    }
}

/// <summary>Moves the water on each canopy pane from step to step in a small texture: drops land, run with the airflow, dry, and gather or melt snow.</summary>
internal sealed class CanopyDropletSim
{
    internal const int MaxPanes = 8;
    internal const int StateSize = 256;
    private const float StepSeconds = 1f / 30f;
    private const float FastStepSeconds = 1f / 60f;
    private const float FastFlowTiles = 0.5f;
    private const float MaxFlowTiles = 4f; // same cap in CanopyDroplets.shader
    private const float MaxTexelsPerBlit = 6f; // a bead's width, so a runner's streak has no gaps
    private const int MaxSubsteps = 3;
    private const int MaxBlitsPerStep = 24;

    private static readonly int FlowTilesId = Shader.PropertyToID("_FlowTiles");
    private static readonly int RainId = Shader.PropertyToID("_Rain");
    private static readonly int SplashId = Shader.PropertyToID("_Splash");
    private static readonly int SpeedId = Shader.PropertyToID("_SpeedN");
    private static readonly int ShearId = Shader.PropertyToID("_Shear");
    private static readonly int CondensationId = Shader.PropertyToID("_Condensation");
    private static readonly int EvaporationId = Shader.PropertyToID("_Evaporation");
    private static readonly int DtId = Shader.PropertyToID("_Dt");
    private static readonly int SimTimeId = Shader.PropertyToID("_SimTime");
    private static readonly int SnowId = Shader.PropertyToID("_Snow");
    private static readonly int MeltId = Shader.PropertyToID("_Melt");

    private sealed class Pane
    {
        public RenderTexture Read;
        public RenderTexture Write;
        public Vector2 Salt;
        public bool Disabled;
    }

    private readonly Dictionary<int, Pane> panes = new Dictionary<int, Pane>(MaxPanes);
    private float simTime;
    private float pendingTime;

    internal static int KeyFor(int rendererId, int submesh) => rendererId * 31 + submesh;

    internal bool Update(Material updateMaterial, IReadOnlyList<CanopySurface> surfaces,
        Vector2[] flowsTiles, float rain, float speedNorm, float shear, float dt,
        float condensation = 0f, float evaporation = 1f, float snow = 0f, float melt = 0f,
        float splash = 0f, int maxSubsteps = MaxSubsteps)
    {
        if (updateMaterial == null || surfaces == null) return false;
        updateMaterial.SetFloat(SnowId, Mathf.Clamp01(snow));
        updateMaterial.SetFloat(MeltId, Mathf.Max(0f, melt));
        updateMaterial.SetFloat(ShearId, Mathf.Clamp01(shear));
        updateMaterial.SetFloat(SplashId, Mathf.Clamp01(splash));

        int activePanes = 0;
        float fastest = 0f;
        for (int i = 0; i < surfaces.Count && i < flowsTiles.Length; i++)
        {
            CanopySurface surface = surfaces[i];
            if (surface.Renderer == null || surface.Mesh == null) continue;
            activePanes++;
            fastest = Mathf.Max(fastest, Mathf.Min(flowsTiles[i].magnitude, MaxFlowTiles));
        }
        pendingTime = Mathf.Min(pendingTime + Mathf.Max(0f, dt), 0.1f);
        if (activePanes == 0 || pendingTime + 0.000001f < (fastest > FastFlowTiles ? FastStepSeconds : StepSeconds)) return false;
        float step = Mathf.Min(pendingTime, 0.05f);
        pendingTime -= step;
        int subs = Mathf.Clamp(Mathf.CeilToInt(fastest * step * StateSize / MaxTexelsPerBlit), 1, Mathf.Clamp(maxSubsteps, 1, MaxSubsteps));
        int subCap = Mathf.Max(1, MaxBlitsPerStep / activePanes);
        if (subs > subCap) subs = subCap;
        float sub = step / subs;
        bool stepped = false;
        for (int s = 0; s < subs; s++)
        {
            simTime += sub;
            stepped |= StepPanes(updateMaterial, surfaces, flowsTiles, rain, speedNorm, sub, step, s == 0, condensation, evaporation);
        }
        return stepped;
    }

    private bool StepPanes(Material updateMaterial, IReadOnlyList<CanopySurface> surfaces,
        Vector2[] flowsTiles, float rain, float speedNorm, float step, float fullStep, bool firstSub, float condensation, float evaporation)
    {
        bool stepped = false;
        for (int i = 0; i < surfaces.Count && i < flowsTiles.Length; i++)
        {
            CanopySurface surface = surfaces[i];
            if (surface.Renderer == null || surface.Mesh == null) continue;
            bool zeroFlow = flowsTiles[i].sqrMagnitude < 0.0001f;
            if (zeroFlow && !firstSub) continue;
            int key = KeyFor(surface.Renderer.GetInstanceID(), surface.Submesh);
            if (!panes.TryGetValue(key, out Pane pane))
            {
                if (panes.Count >= MaxPanes) continue;
                pane = new Pane { Salt = SaltFor(key) };
                panes[key] = pane;
            }
            if (pane.Disabled) continue;
            EnsureTargets(pane);
            if (pane.Read == null || pane.Write == null)
            {
                ReleaseTargets(pane);
                pane.Disabled = true;
                continue;
            }
            updateMaterial.SetTexture(ShaderIds.MainTex, pane.Read);
            updateMaterial.SetVector(FlowTilesId, new Vector4(flowsTiles[i].x, flowsTiles[i].y, 0f, 0f));
            updateMaterial.SetFloat(RainId, Mathf.Clamp01(rain));
            updateMaterial.SetFloat(SpeedId, Mathf.Clamp01(speedNorm));
            updateMaterial.SetFloat(CondensationId, Mathf.Clamp01(condensation));
            updateMaterial.SetFloat(EvaporationId, Mathf.Clamp(evaporation, 0.2f, 1.4f));
            updateMaterial.SetFloat(DtId, zeroFlow ? fullStep : step);
            updateMaterial.SetFloat(SimTimeId, simTime);
            Graphics.Blit(pane.Read, pane.Write, updateMaterial);
            RenderTexture tmp = pane.Read;
            pane.Read = pane.Write;
            pane.Write = tmp;
            stepped = true;
        }
        return stepped;
    }

    internal RenderTexture StateFor(int key) => panes.TryGetValue(key, out Pane pane) ? pane.Read : null;

    internal Vector2 SaltFor(int key)
    {
        if (panes.TryGetValue(key, out Pane pane)) return pane.Salt;
        uint h = (uint)key * 2654435761u;
        return new Vector2(((h >> 8) & 1023) / 1023f * 8f, (h & 1023) / 1023f * 8f);
    }

    internal int PaneCount => panes.Count;

    internal void Release()
    {
        foreach (KeyValuePair<int, Pane> pair in panes) ReleaseTargets(pair.Value);
        panes.Clear();
        simTime = 0f;
        pendingTime = 0f;
    }

    private static void ReleaseTargets(Pane pane)
    {
        if (pane.Read != null) { FxRtPool.Disown(pane.Read); pane.Read.Release(); UnityEngine.Object.Destroy(pane.Read); pane.Read = null; }
        if (pane.Write != null) { FxRtPool.Disown(pane.Write); pane.Write.Release(); UnityEngine.Object.Destroy(pane.Write); pane.Write = null; }
    }

    private static void EnsureTargets(Pane pane)
    {
        if (pane.Read == null) pane.Read = AllocTarget();
        if (pane.Write == null) pane.Write = AllocTarget();
    }

    private static RenderTexture AllocTarget()
    {
        var target = new RenderTexture(StateSize, StateSize, 0,
            RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Repeat,
            useMipMap = false,
            autoGenerateMips = false,
            hideFlags = HideFlags.HideAndDontSave
        };
        if (!target.Create()) { target.Release(); UnityEngine.Object.Destroy(target); return null; }
        if (!FxRtPool.Own(target)) { target.Release(); UnityEngine.Object.Destroy(target); return null; }
        Graphics.SetRenderTarget(target);
        GL.Clear(false, true, Color.clear);
        Graphics.SetRenderTarget(null);
        return target;
    }
}

/// <summary>Copies the view outside at half size before the cockpit is drawn, so raindrops on the canopy can bend the scene behind them.</summary>
internal sealed class CanopySceneCopy : ScriptableRenderPass, ICommandBufferPass, IDisposable
{
    private RenderTexture target;
    private Camera camera;
    private bool hooked;
    private int executedFrame = -1;
    private float parkedAt = -1f;

    internal CanopySceneCopy() { renderPassEvent = RenderPassEvent.BeforeRenderingOpaques; requiresIntermediateTexture = true; }
    internal RenderTexture Texture => target;
    internal bool Ready(Camera glass) => glass == camera && target != null && executedFrame >= Time.frameCount - 1;

    internal void Arm(Camera glass)
    {
        camera = glass;
        if (!hooked)
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            hooked = true;
        }
    }

    private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
    {
        if (rendering == null || rendering != camera) return;
        UniversalAdditionalCameraData data = rendering.GetUniversalAdditionalCameraData();
        if (data == null || data.renderType != CameraRenderType.Overlay || data.scriptableRenderer == null) return;
        data.scriptableRenderer.EnqueuePass(this);
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
        if (cameraData.camera != camera) return;
        RenderTextureDescriptor screen = cameraData.cameraTargetDescriptor;
        if (!Ensure(Mathf.Max(1, screen.width / 2), Mathf.Max(1, screen.height / 2))) return;
        UnsafeFxPass.Record(renderGraph, frameData, "Boscali Canopy Scene", this);
    }

    void ICommandBufferPass.Draw(CommandBuffer cmd, RTHandle color, RTHandle depth)
    {
        cmd.Blit(color, target);
        cmd.SetRenderTarget(color, depth);
        executedFrame = Time.frameCount;
        parkedAt = -1f;
    }

    private bool Ensure(int width, int height)
    {
        if (target != null && target.width == width && target.height == height) return true;
        Release();
        RenderTextureFormat format = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGB111110Float)
            ? RenderTextureFormat.RGB111110Float : RenderTextureFormat.ARGBHalf;
        var created = new RenderTexture(width, height, 0, format)
        {
            name = "BoscaliCanopyScene",
            useMipMap = true,
            autoGenerateMips = true,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            hideFlags = HideFlags.HideAndDontSave,
        };
        if (!FxRtPool.Own(created)) { created.Release(); UnityEngine.Object.Destroy(created); return false; }
        target = created;
        return true;
    }

    private void Release()
    {
        if (target == null) return;
        FxRtPool.Disown(target);
        target.Release();
        UnityEngine.Object.Destroy(target);
        target = null;
    }

    internal void Park()
    {
        if (hooked) RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        hooked = false;
        if (target == null) return;
        float holdSeconds = FxBus.Scales.RenderTargets < CloudCacheBudget.FullScaleThreshold ? 1f : 5f;
        if (parkedAt < 0f) parkedAt = Time.unscaledTime;
        else if (Time.unscaledTime - parkedAt > holdSeconds) Dispose();
    }

    public void Dispose()
    {
        if (hooked) RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        hooked = false;
        camera = null;
        executedFrame = -1;
        parkedAt = -1f;
        Release();
    }
}

/// <summary>
/// Draws rain, runoff, frost and snow over the canopy glass on top of the aircraft's own material, with airflow,
/// temperature and sunlight taken into account.
/// </summary>
internal sealed class CanopyShaderDressing : IClientEffect
{
    private static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    private static readonly int DropTexId = Shader.PropertyToID("_DropTex");
    private static readonly int SaltId = Shader.PropertyToID("_Salt");
    private static readonly int MapAxisId = Shader.PropertyToID("_MapAxis");
    private static readonly int SunDirId = Shader.PropertyToID("_SunDir");
    private static readonly int FogColorId = Shader.PropertyToID("_FogColor");
    private static readonly int RefractId = Shader.PropertyToID("_Refract");
    private static readonly int FrostId = Shader.PropertyToID("_Frost");
    private static readonly int PaneBoundsId = Shader.PropertyToID("_PaneBounds");
    private static readonly int SceneTexId = Shader.PropertyToID("_SceneTex");
    private static readonly int SnowId = Shader.PropertyToID("_Snow");
    private static readonly int CloudMistId = Shader.PropertyToID("_CloudMist");
    private static readonly int FlashColorId = Shader.PropertyToID("_FlashColor");

    private const float PatternDensity = 3f;
    // Tiles per second of runoff: per G the water feels, and per m/s of slipstream.
    private const float RunoffPerG = 0.24f;
    private const float RunoffPerAirspeed = 0.014f * PatternDensity;

    private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
    private readonly CanopyDropletSim sim = new CanopyDropletSim();
    private readonly Vector2[] flowsTiles = new Vector2[CanopyDropletSim.MaxPanes];
    private Material material;
    private Material updateMaterial;
    private Vector3 sunDirection = Vector3.zero;
    private Color sunColor = Color.black;
    private Color fogColor = new Color(0.55f, 0.6f, 0.68f, 1f);
    private Color flashColor = Color.clear;
    private bool refract;
    private Texture scene;
    private float recentLiquid, frost, snowfall, snowCover, melt, lastSplash, cloudMist;

    public string EffectId => "canopy";

    public void ReleaseFx()
    {
        Detach();
        sim.Release();
    }

    public void DescribeFx(IDictionary<string, object> state)
    {
        state["fx.canopy.panes"] = sim.PaneCount;
        state["fx.canopy.materials"] = (material != null ? 1 : 0) + (updateMaterial != null ? 1 : 0);
        state["fx.canopy.frost"] = frost;
        state["fx.canopy.splash"] = lastSplash;
        state["fx.canopy.cloudMist"] = cloudMist;
    }

    internal void SetLighting(Vector3 sunDirWorld, Color sun, Color fog, bool sceneRefraction, Color flash = default)
    {
        sunDirection = sunDirWorld;
        sunColor = sun;
        fogColor = fog;
        flashColor = flash;
        refract = sceneRefraction;
    }

    internal void SetScene(Texture sceneTexture) => scene = sceneTexture;

    internal void SetColdMoisture(float temperatureC, float deposition, float dt, float snowfall = 0f,
        float cloudCondensation = 0f, float altitudeM = 0f)
    {
        float step = Mathf.Clamp(dt, 0f, 0.1f);
        cloudMist = Mathf.Clamp01(cloudCondensation);
        recentLiquid = Mathf.Max(Mathf.Clamp01(deposition), Mathf.MoveTowards(recentLiquid, 0f, step / 90f));
        float snowFrost = Mathf.Lerp(0.35f, 0.6f, Mathf.Clamp01(-temperatureC / 5f));
        float coldTarget = WaterSplashMath.CloudPerimeterFrostTarget(temperatureC, cloudMist, altitudeM, recentLiquid);
        float target = Mathf.Max(coldTarget, snowFrost * Mathf.Clamp01(snowfall * 2.5f));
        frost = Mathf.MoveTowards(frost, target, step / (target > frost ? 24f : 55f));
        this.snowfall = Mathf.Clamp01(snowfall);
        snowCover = Mathf.MoveTowards(snowCover, this.snowfall, step / (this.snowfall > snowCover ? 2f : 20f));
        melt = CanopyShaderParams.SnowMelt(temperatureC);
    }

    internal float SnowCover => snowCover;
    internal float FrostCover => frost;

    internal void UpdateSim(IReadOnlyList<CanopySurface> surfaces, float rain,
        float speedNorm, Vector3 slipWorld, float dt, float condensation = 0f, float evaporation = 1f,
        float splash = 0f, Vector3? apparentGravityWorld = null, int maxSubsteps = 3, Vector3? aircraftUp = null)
    {
        lastSplash = Mathf.Clamp01(splash);
        if (surfaces == null || surfaces.Count == 0 ||
            (rain <= 0.001f && lastSplash <= 0.001f && condensation <= 0.001f && snowfall <= 0.001f && sim.PaneCount == 0)) return;
        if (updateMaterial == null)
        {
            Shader updateShader = CanopyShaderBundle.GetUpdateShader();
            if (updateShader == null || !updateShader.isSupported) return;
            updateMaterial = new Material(updateShader) { name = "BoscaliCanopyDroplets", hideFlags = HideFlags.HideAndDontSave };
        }
        Vector3 gravWorld = apparentGravityWorld ?? Vector3.down;
        int count = Mathf.Min(surfaces.Count, flowsTiles.Length);
        for (int i = 0; i < count; i++)
        {
            CanopySurface surface = surfaces[i];
            if (surface.Renderer == null || surface.Mesh == null) { flowsTiles[i] = Vector2.zero; continue; }
            Transform glass = surface.Renderer.transform;
            int axis = MapAxis(surface.Mesh);
            Vector3 flowObj = glass.InverseTransformDirection(gravWorld * RunoffPerG + slipWorld * RunoffPerAirspeed);
            flowsTiles[i] = ProjectFlow(flowObj, axis) + RakeClimb(flowObj, glass.InverseTransformDirection(aircraftUp ?? Vector3.up), surface.Mesh.bounds.size, axis);
        }
        using (FxBus.Time("canopy"))
        {
            sim.Update(updateMaterial, surfaces, flowsTiles,
                rain, speedNorm, CanopyShaderParams.Shear(slipWorld.magnitude, gravWorld.magnitude), dt, condensation, evaporation, snowfall, melt, lastSplash, maxSubsteps);
        }
    }

    internal bool Draw(IReadOnlyList<CanopySurface> surfaces, Camera camera, float wetness, float lightLevel)
    {
        if (camera == null || surfaces == null || surfaces.Count == 0) return false;
        if (wetness <= 0.001f && frost <= 0.001f && snowCover <= 0.001f && cloudMist <= 0.001f) { sim.Release(); return false; }
        if (material == null)
        {
            Shader shader = CanopyShaderBundle.GetShader();
            if (shader == null || !shader.isSupported) return false;
            material = new Material(shader) { name = "BoscaliCanopyRain", hideFlags = HideFlags.HideAndDontSave };
        }
        properties.SetFloat(IntensityId, wetness);
        properties.SetFloat(ShaderIds.LightLevel, Mathf.Clamp(lightLevel, 0.04f, 1f));
        properties.SetVector(SunDirId, new Vector4(sunDirection.x, sunDirection.y, sunDirection.z, 0f));
        properties.SetColor(ShaderIds.SunColor, sunColor);
        properties.SetColor(FogColorId, fogColor);
        properties.SetFloat(CloudMistId, cloudMist);
        properties.SetColor(FlashColorId, flashColor);
        bool refracting = refract && scene != null;
        properties.SetFloat(RefractId, refracting ? 1f : 0f);
        if (refracting) properties.SetTexture(SceneTexId, scene);
        properties.SetFloat(FrostId, frost);
        properties.SetFloat(SnowId, snowCover);
        bool drawn = false;
        for (int i = 0; i < surfaces.Count; i++)
        {
            CanopySurface surface = surfaces[i];
            MeshRenderer renderer = surface.Renderer;
            if (renderer == null || surface.Mesh == null || !renderer.enabled ||
                !renderer.gameObject.activeInHierarchy || renderer.forceRenderingOff ||
                (surface.Lod != null && !renderer.isVisible) ||
                (camera.cullingMask & (1 << renderer.gameObject.layer)) == 0) continue;
            int key = CanopyDropletSim.KeyFor(renderer.GetInstanceID(), surface.Submesh);
            RenderTexture state = sim.StateFor(key);
            if (state == null && frost <= 0.001f && cloudMist <= 0.001f) continue;
            Vector2 salt = sim.SaltFor(key);
            properties.SetTexture(DropTexId, state != null ? (Texture)state : Texture2D.blackTexture);
            properties.SetVector(SaltId, new Vector4(salt.x, salt.y, 0f, 0f));
            int axis = MapAxis(surface.Mesh);
            properties.SetFloat(MapAxisId, axis);
            Bounds b = surface.Mesh.bounds;
            properties.SetVector(PaneBoundsId, axis == 0 ? new Vector4(b.min.x, b.min.y, b.max.x, b.max.y) :
                axis == 1 ? new Vector4(b.min.z, b.min.y, b.max.z, b.max.y) : new Vector4(b.min.x, b.min.z, b.max.x, b.max.z));
            Graphics.DrawMesh(surface.Mesh, renderer.localToWorldMatrix, material,
                renderer.gameObject.layer, camera, surface.Submesh, properties,
                ShadowCastingMode.Off, false, null, LightProbeUsage.Off);
            drawn = true;
        }
        return drawn;
    }

    private static int MapAxis(Mesh mesh)
    {
        Vector3 size = mesh.bounds.size;
        if (size.z <= size.x && size.z <= size.y) return 0;
        return size.x <= size.y ? 1 : 2;
    }

    private static Vector2 ProjectFlow(Vector3 flowObj, int axis)
    {
        if (axis == 1) return new Vector2(flowObj.z, flowObj.y);
        if (axis == 2) return new Vector2(flowObj.x, flowObj.z);
        return (Vector2)flowObj;
    }

    // Wind that meets an upright, raked windscreen head-on drives the water up the glass; a flat projection would lose it.
    private static Vector2 RakeClimb(Vector3 flowObj, Vector3 upObj, Vector3 size, int axis)
    {
        Vector2 up = ProjectFlow(upObj, axis);
        if (up.sqrMagnitude < 0.5f) return Vector2.zero;
        int normal = axis == 0 ? 2 : axis == 1 ? 0 : 1;
        Vector2 extent = ProjectFlow(size, axis);
        float height = Mathf.Abs(up.x) > Mathf.Abs(up.y) ? extent.x : extent.y;
        float rake = size[normal] / Mathf.Max(0.01f, new Vector2(size[normal], height).magnitude);
        return up.normalized * (Mathf.Abs(flowObj[normal]) * rake);
    }

    internal void Detach()
    {
        sim.Release();
        if (material != null) UnityEngine.Object.Destroy(material);
        material = null;
        if (updateMaterial != null) UnityEngine.Object.Destroy(updateMaterial);
        updateMaterial = null;
        recentLiquid = frost = snowfall = snowCover = melt = lastSplash = cloudMist = 0f;
        flashColor = Color.clear;
    }

    internal void ClearWater() => sim.Release();
}

/// <summary>
/// Deep controller unifying cockpit canopy wetness from rain, cloud moisture, low-altitude sea/lake skim spray, hovering
/// rotor/VTOL downwash over water, and nearby ordnance/crash water splashes — including tier-gated scene refraction,
/// substep budgets, high-G streak acceleration, and fallback particle drops.
/// </summary>
internal sealed class CanopyWaterController
{
    internal struct FrameInput
    {
        internal bool IsCockpit;
        internal bool ShaderAllowed;
        internal bool PipelineOpaqueTexture;
        internal byte CanopyTier;
        internal Aircraft Aircraft;
        internal Transform CockpitRoot;
        internal Camera GlassCamera;
        internal Vector3 AircraftVelocity;
        internal Vector3 WorldWind;
        internal float AirspeedMps;
        internal float LiquidRain;
        internal float RainSnow;
        internal float Condensation;
        internal float CloudDensity;
        internal float Sunlight;
        internal float AltitudeM;
        internal float TemperatureC;
        internal float DewpointC;
        internal Vector3 SunDirection;
        internal Color SunColor;
        internal Color FogColor;
        internal Color FlashColor;
        internal float LightLevel;
        internal float DeltaTime;
        internal CanopyDropletEmitter FallbackDrops;
        internal Action<string> LogOnce;
    }

    internal readonly CanopyShaderDressing ShaderDressing = new CanopyShaderDressing();
    private readonly CanopySceneCopy sceneCopy = new CanopySceneCopy();
    private IReadOnlyList<CanopySurface> surfaces;
    private int aircraftId;
    private float wetness;
    private float cloudExposure;
    private float dryTime;
    private float impactPulse;
    private Vector3 prevVelocity;
    private Vector3 smoothAccel;
    private bool hasPrevVelocity;
    private bool loggedActive;

    internal IReadOnlyList<CanopySurface> Surfaces => surfaces;
    internal float Wetness => wetness;
    internal float SplashDrive { get; private set; }
    internal float CloudCondensation => cloudExposure;
    internal int DrawnFrames { get; private set; }
    internal bool HasWater => wetness > 0.001f || impactPulse > 0.001f || SplashDrive > 0.001f || cloudExposure > 0.001f || ShaderDressing.FrostCover > 0.001f;

    /// <summary>Evaluates clear-weather water splash sources before ticking so WeatherManager wakes the canopy system.</summary>
    internal float SampleWaterSplash(Aircraft aircraft, Camera glassCamera, bool isCockpit, byte canopyTier, float dt)
    {
        impactPulse = WaterSplashMath.DecaySplashPulse(impactPulse, dt);
        if (!isCockpit || canopyTier == 0 || aircraft == null || glassCamera == null)
        {
            SplashDrive = 0f;
            return 0f;
        }
        Vector3 eyePos = glassCamera.transform.position;
        Vector3 craftPos = aircraft.transform.position;
        float spawnOffsetY = aircraft.definition != null ? aircraft.definition.spawnOffset.y : 0f;
        float waterHeight = WaterManager.GetHeightAboveWater(craftPos, 45f + spawnOffsetY);
        float eyeWaterHeight = WaterManager.GetHeightAboveWater(eyePos, 240f);
        float impulse = BoscaliSummer.Features.World.Patches.WaterSplashRing.ConsumeCanopyImpulse(eyePos, eyeWaterHeight);
        if (impulse > impactPulse) impactPulse = impulse;

        bool overWater = WaterSplashMath.IsOverOpenWater(waterHeight, spawnOffsetY, aircraft.radarAlt, 42f, out float bellyHeight);
        bool poweredAirborne = !aircraft.disabled && aircraft.radarAlt > 0.35f;
        SplashDrive = WaterSplashMath.CanopySplashDrive(
            Mathf.Max(0f, bellyHeight), aircraft.speed, aircraft.maxRadius, poweredAirborne, overWater, impactPulse);
        return SplashDrive;
    }

    internal void InjectSplash(float impulse01)
    {
        if (impulse01 > impactPulse) impactPulse = Mathf.Clamp01(impulse01);
    }

    internal void Tick(in FrameInput input)
    {
        int id = input.Aircraft != null ? input.Aircraft.gameObject.GetInstanceID() : 0;
        if (id != aircraftId)
        {
            aircraftId = id;
            surfaces = null;
            wetness = 0f;
            cloudExposure = 0f;
            dryTime = 0f;
            impactPulse = 0f;
            hasPrevVelocity = false;
            smoothAccel = Vector3.zero;
            CanopyGlassResolver.ResetForScene();
            ShaderDressing.Detach();
            loggedActive = false;
        }

        if (input.IsCockpit && input.Aircraft != null && input.GlassCamera != null)
            surfaces = CanopyGlassResolver.Resolve(input.CockpitRoot, input.GlassCamera.transform.position, input.GlassCamera.cullingMask);

        bool hasGlass = surfaces != null && surfaces.Count > 0;
        bool enabled = input.CanopyTier >= 1;
        bool shaderRequested = enabled && input.ShaderAllowed && hasGlass;

        cloudExposure = enabled && hasGlass
            ? WaterSplashMath.AdvanceCloudCondensation(cloudExposure, input.CloudDensity, input.AirspeedMps, input.Sunlight, input.DeltaTime)
            : 0f;
        float activeCondensation = Mathf.Max(input.Condensation, cloudExposure);
        float combinedMoisture = Mathf.Max(Mathf.Max(input.LiquidRain, activeCondensation), SplashDrive);
        wetness = enabled && hasGlass
            ? CanopyShaderParams.Wetness(wetness, combinedMoisture, input.AirspeedMps / 250f, input.DeltaTime)
            : 0f;
        if (enabled && hasGlass && SplashDrive > 0.04f)
            wetness = Mathf.Max(wetness, Mathf.Clamp01(SplashDrive * 0.96f));
        if (enabled && hasGlass && cloudExposure > 0.04f)
            wetness = Mathf.Max(wetness, Mathf.Clamp01(cloudExposure * 0.85f));

        Vector3 apparentGravity = Vector3.down;
        if (input.IsCockpit && input.DeltaTime > 0.0005f)
        {
            if (hasPrevVelocity)
            {
                Vector3 rawAccel = (input.AircraftVelocity - prevVelocity) / input.DeltaTime;
                if (rawAccel.sqrMagnitude > 3600f) rawAccel = Vector3.zero; // ignore teleport / respawn
                float alpha = 1f - Mathf.Exp(-input.DeltaTime * 7f);
                smoothAccel = Vector3.Lerp(smoothAccel, rawAccel, alpha);
            }
            prevVelocity = input.AircraftVelocity;
            hasPrevVelocity = true;
            WaterSplashMath.ApparentGravity(smoothAccel.x, smoothAccel.y, smoothAccel.z, input.CanopyTier >= 3,
                out float gx, out float gy, out float gz);
            apparentGravity = new Vector3(gx, gy, gz);
        }
        else
        {
            hasPrevVelocity = false;
            smoothAccel = Vector3.zero;
        }

        Vector3 glassAirflow = input.WorldWind - input.AircraftVelocity;
        float speedNorm = Mathf.Clamp01(glassAirflow.magnitude / 250f);
        bool canopyDry = wetness <= 0.001f && ShaderDressing.SnowCover <= 0.001f && SplashDrive <= 0.001f &&
            cloudExposure <= 0.001f && ShaderDressing.FrostCover <= 0.001f;
        dryTime = canopyDry ? dryTime + input.DeltaTime : 0f;
        bool cockpitShader = input.IsCockpit && shaderRequested;

        if (!shaderRequested || dryTime > 5f) ShaderDressing.ClearWater();
        else if (cockpitShader)
        {
            ShaderDressing.UpdateSim(surfaces, input.LiquidRain, speedNorm,
                glassAirflow, input.DeltaTime, activeCondensation,
                CanopyShaderParams.Evaporation(input.TemperatureC, input.DewpointC),
                SplashDrive, apparentGravity, WaterSplashMath.CanopySubstepCap(input.CanopyTier), input.Aircraft.transform.up);
        }

        bool shaderDrawn = false;
        if (!shaderRequested) ShaderDressing.Detach();
        else if (cockpitShader)
            ShaderDressing.SetColdMoisture(input.TemperatureC, combinedMoisture, input.DeltaTime, input.RainSnow,
                cloudExposure, input.AltitudeM);

        bool useRefract = WaterSplashMath.UseSceneRefraction(input.CanopyTier, input.PipelineOpaqueTexture);
        if (cockpitShader && input.GlassCamera != null)
        {
            ShaderDressing.SetLighting(input.SunDirection, input.SunColor, input.FogColor, useRefract, input.FlashColor);
            if (useRefract)
            {
                sceneCopy.Arm(input.GlassCamera);
                ShaderDressing.SetScene(sceneCopy.Ready(input.GlassCamera) ? sceneCopy.Texture : null);
            }
            else
            {
                sceneCopy.Dispose();
                ShaderDressing.SetScene(null);
            }

            shaderDrawn = ShaderDressing.Draw(surfaces, input.GlassCamera,
                dryTime <= 5f ? Mathf.Max(wetness, 0.0011f) : wetness, input.LightLevel);

            if (shaderDrawn && !loggedActive)
            {
                loggedActive = true;
                input.LogOnce?.Invoke("Canopy droplets active on " + surfaces.Count + " glass submeshes (tier " + input.CanopyTier + ", refract " + useRefract + ").");
            }
        }
        if (!shaderDrawn) sceneCopy.Park();
        if (shaderDrawn && DrawnFrames < int.MaxValue) DrawnFrames++;
        if (input.FallbackDrops != null)
            input.FallbackDrops.UpdateDrops(hasGlass ? surfaces[0] : default,
                input.IsCockpit && !shaderDrawn ? wetness : 0f);
    }

    internal void TeardownActive()
    {
        ShaderDressing.Detach();
        sceneCopy.Dispose();
        wetness = cloudExposure = dryTime = impactPulse = SplashDrive = 0f;
        hasPrevVelocity = false;
        smoothAccel = Vector3.zero;
    }

    internal void ResetForScene()
    {
        TeardownActive();
        CanopyGlassResolver.ResetForScene();
        surfaces = null;
        aircraftId = 0;
        loggedActive = false;
        DrawnFrames = 0;
    }
}
