using System.Collections.Generic;
using System;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using BoscaliSummer.ThirdParty;
using HarmonyLib;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal sealed class Sa74Mushroom : MonoBehaviour, ISceneService
{
    private const string Resource = "BoscaliSummer.Vanguard.sa74-mushroom.bundle";
    private static Shader shader;
    private static bool loaded;
    private static Sa74Mushroom instance;
    private static readonly uint[] renderedSiteIds = new uint[2];
    private static int renderedSiteCount;
    private readonly Vector4[] sites = new Vector4[2];
    private readonly Vector4[] winds = new Vector4[2];
    private readonly uint[] siteIds = new uint[2];
    private readonly MushroomPass pass = new MushroomPass();
    private readonly List<NativeCloudView> nativeClouds = new List<NativeCloudView>();
    private int observedEvents = -1;
    private Material material;
    private Texture3D noise;
    private readonly struct NativeCloudView
    {
        internal readonly Renderer Renderer;
        internal readonly bool WasForcedOff;
        internal readonly uint SiteId;
        internal NativeCloudView(Renderer renderer, uint siteId) { Renderer = renderer; WasForcedOff = renderer.forceRenderingOff; SiteId = siteId; }
    }
    internal static int RenderedFrame { get; private set; } = -1;
    internal static int VisibleSites { get; private set; }

    internal static bool DrawsSite(uint siteId)
    {
        if (instance == null || RenderedFrame < Time.frameCount - 1) return false;
        for (int i = 0; i < renderedSiteCount; i++) if (renderedSiteIds[i] == siteId) return true;
        return false;
    }
    private static void MarkRendered()
    {
        RenderedFrame = Time.frameCount;
        renderedSiteCount = instance != null ? VisibleSites : 0;
        for (int i = 0; i < renderedSiteCount; i++) renderedSiteIds[i] = instance.siteIds[i];
    }

    private void Awake()
    {
        if (Application.isBatchMode) return;
        instance = this;
        WeatherState.CloudVolume.GetNoise(out _);
        RenderPipelineManager.beginCameraRendering += BeginCamera;
    }

    internal static Shader BlastShader() { LoadShader(); return shader; }
    private static void LoadShader()
    {
        if (!loaded)
        {
            loaded = true;
            AssetBundle bundle = AssetStore.Bundle(Resource, 4 * 1024 * 1024);
            if (bundle != null)
                foreach (Shader candidate in bundle.LoadAllAssets<Shader>()) if (candidate.name == "Boscali/SA74Mushroom") shader = candidate;
            if (shader == null) Debug.LogWarning("[Vanguard] SA-74N volumetric mushroom shader bundle is missing.");
        }
    }

    private bool Prepare()
    {
        LoadShader();
        if (shader == null || !shader.isSupported) return false;
        if (noise == null)
        {
            byte[] data = WeatherState.CloudVolume.GetNoise(out int size);
            if (data == null) return false;
            noise = new Texture3D(size, size, size,
                TextureFormat.RGBA32, true) { name = "SA-74N shared cloud billows", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear };
            noise.SetPixelData(data, 0);
            noise.Apply(true, true);
        }
        if (material == null)
        {
            material = new Material(shader) { name = "SA-74N volumetric mushroom", hideFlags = HideFlags.DontUnloadUnusedAsset };
            material.SetTexture("_Sa74Noise", noise);
        }
        return true;
    }

    private void BeginCamera(ScriptableRenderContext context, Camera camera)
    {
        if (!Sa74Fallout.Active)
        {
            NativeCloudFallback(false);
            VisibleSites = 0;
            pass.ReleaseTargets(); pass.Bind(null, null);
            RenderedFrame = -1;
            return;
        }
        if (Application.isBatchMode || camera == null || camera.cameraType != CameraType.Game ||
            WeatherState.IsCameraExcluded(camera)) return;
        UniversalAdditionalCameraData cameraData = camera.GetUniversalAdditionalCameraData();
        if (cameraData == null || cameraData.renderType != CameraRenderType.Base) return;
        NativeCloudFallback(false);
        int count = 0;
        Vector4 groundClearance = Vector4.zero, wet = Vector4.zero;

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        Vector3 wind = level != null ? level.GetWind() : Vector3.zero;

        for (int i = Sa74Fallout.Sites.Count - 1; i >= 0; i--)
        {
            Sa74Fallout.Site site = Sa74Fallout.Sites[i];
            float age = Mathf.Max(0f, Time.time - site.Started);
            if (age >= Sa74BlastShape.MaximumVisualAge) { continue; }
            if (count >= sites.Length) continue;
            Vector3 at = site.Position.ToLocalPosition();
            if ((at - camera.transform.position).sqrMagnitude > 250000f * 250000f) continue;
            siteIds[count] = site.Id;
            groundClearance[count] = site.GroundClearance;

            wet[count] = at.y - site.GroundClearance <= Datum.LocalSeaY + 1f ? 1f : 0f;
            winds[count] = new Vector4(wind.x, 0f, wind.z, 0f);
            sites[count++] = new Vector4(at.x, Mathf.Max(at.y, Datum.LocalSeaY + 8f), at.z, age);
        }
        VisibleSites = count;
        if (count == 0)
        {
            pass.ReleaseTargets(); pass.Bind(null, null); RenderedFrame = -1;
            return;
        }
        if (cameraData.scriptableRenderer == null || !Prepare()) return;
        NativeCloudFallback(RenderedFrame >= Time.frameCount - 1);
        material.SetInt("_Sa74Count", count);
        material.SetVectorArray("_Sa74Sites", sites);
        material.SetVectorArray("_Sa74Winds", winds);
        material.SetVector("_Sa74Clearance", groundClearance);
        material.SetVector("_Sa74Wet", wet);
        material.SetFloat("_Sa74ShockRadius", Sa74Fallout.ShockRadius);
        float fog = RenderSettings.fog ? RenderSettings.fogDensity : 0f;
        // Lit by the weather clouds' own light, so the mushroom sits in the same sky; the fallback mirrors it without Weather.
        if (!WeatherState.CloudVolume.TryGetLight(out CloudLight light))
        {
            Light source = RenderSettings.sun;
            Color sunColor = source != null ? source.color * Mathf.Clamp(source.intensity, 0f, 1.5f) : Color.white;
            light = new CloudLight
            {
                Sun = source != null ? -source.transform.forward : new Vector3(.45f, .65f, -.40f).normalized, SunColor = sunColor * .75f,
                Ambient = RenderSettings.ambientSkyColor * RenderSettings.ambientIntensity * .45f + RenderSettings.fogColor * .30f,
                Ground = RenderSettings.ambientGroundColor * .25f + RenderSettings.fogColor * .10f,
                Fog = RenderSettings.fogColor, Extinction = Mathf.Clamp(fog, .000008f, .00055f)
            };
        }
        material.SetVector("_Sa74Sun", light.Sun);
        material.SetColor("_Sa74SunColor", light.SunColor);
        material.SetColor("_Sa74Ambient", light.Ambient);
        material.SetColor("_Sa74Ground", light.Ground);
        material.SetColor("_Sa74Fog", light.Fog);
        material.SetFloat("_Sa74Air", light.Extinction);
        material.SetFloat("_Sa74SeaY", Datum.LocalSeaY);
        pass.Bind(camera, material);
        cameraData.scriptableRenderer.EnqueuePass(pass);
        cameraData.scriptableRenderer.EnqueuePass(pass.DeferredComposite);
    }

    private void NativeCloudFallback(bool hide, bool retireDispersed = true)
    {
        if (observedEvents != Sa74Fallout.Events)
        {
            observedEvents = Sa74Fallout.Events;
            foreach (MushroomCloud cloud in UnityEngine.Object.FindObjectsOfType<MushroomCloud>())
            {
                Sa74BlastTag tag = cloud.GetComponentInParent<Sa74BlastTag>();
                if (tag == null) continue;
                MushroomCloud.Cloud owner = cloud.cloud;
                Track(owner != null ? owner.meshRenderer : null, tag.SiteId);
                MushroomCloud.Fireball fireball = cloud.fireball.Value;
                Track(fireball != null ? fireball.renderer : null, tag.SiteId);
            }
        }
        foreach (NativeCloudView view in nativeClouds)
        {
            if (view.Renderer == null) continue;
            bool replaced = false;
            if (retireDispersed)
                foreach (Sa74Fallout.Site site in Sa74Fallout.Sites)
                    if (site.Id == view.SiteId && Time.time - site.Started >= Sa74BlastShape.MaximumVisualAge) { replaced = true; break; }
            if (hide)
                for (int i = 0; i < VisibleSites; i++) replaced |= siteIds[i] == view.SiteId;
            view.Renderer.forceRenderingOff = view.WasForcedOff || replaced;
        }

        void Track(Renderer renderer, uint siteId)
        {
            if (renderer != null && !nativeClouds.Exists(view => view.Renderer == renderer))
                nativeClouds.Add(new NativeCloudView(renderer, siteId));
        }
    }

    public void ResetForScene()
    {
        NativeCloudFallback(false, false); nativeClouds.Clear(); observedEvents = -1;
        pass.ReleaseTargets(); RenderedFrame = -1; VisibleSites = 0;
    }
    private void OnDestroy()
    {
        if (instance == this) { instance = null; renderedSiteCount = 0; }
        RenderPipelineManager.beginCameraRendering -= BeginCamera;
        NativeCloudFallback(false, false); nativeClouds.Clear();
        pass.ReleaseTargets();
        if (material != null) Destroy(material);
        if (noise != null) Destroy(noise);
        RenderedFrame = -1; VisibleSites = 0;
    }

    private sealed class MushroomPass : ScriptableRenderPass
    {
        private readonly RenderTargetIdentifier[] targets = new RenderTargetIdentifier[2];
        // Private in URP; resolved by name so a pipeline update only loses the refresh.
        private static readonly System.Reflection.FieldInfo OpaqueCopy = typeof(UniversalRenderer).GetField("m_OpaqueColor",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        private Camera camera;
        private Material material;
        private RenderTexture color, depth;
        private int requestedWidth, requestedHeight;
        private float retryAt;
        private long refusedBytes = -1;
        private int marchedFrame = -1;
        private bool deferComposite;
        internal readonly ScriptableRenderPass DeferredComposite;
        internal MushroomPass()
        {
            renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingTransparents - 1);
            ConfigureInput(ScriptableRenderPassInput.Depth);
            DeferredComposite = new CompositePass(this);
        }
        internal void Bind(Camera view, Material shaderMaterial) { camera = view; material = shaderMaterial; }
        private bool Ensure(int width, int height)
        {
            float scale = Mathf.Min(.5f, Mathf.Min(960f / Mathf.Max(1, width), 540f / Mathf.Max(1, height)));
            if (color != null && requestedWidth == width && requestedHeight == height && color.IsCreated() && depth.IsCreated()) return true;
            if (refusedBytes == FxRtPool.UsedBytes && requestedWidth == width && requestedHeight == height && Time.unscaledTime < retryAt) return false;
            ReleaseTargets();
            requestedWidth = width; requestedHeight = height;
            for (int attempt = 0; attempt < 3; attempt++, scale *= .7f)
            {
                int w = Mathf.Max(2, Mathf.CeilToInt(width * scale)), h = Mathf.Max(2, Mathf.CeilToInt(height * scale));
                color = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf) { name = "SA-74N half-size density", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                depth = new RenderTexture(w, h, 0, RenderTextureFormat.RFloat) { name = "SA-74N scene-depth resolve", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                if (color.Create() && depth.Create() && FxRtPool.Own(color) && FxRtPool.Own(depth))
                {
                    refusedBytes = -1;
                    material.SetTexture("_Sa74Color", color); material.SetTexture("_Sa74Depth", depth);
                    material.SetVector("_Sa74Size", new Vector4(w, h, 1f / w, 1f / h));
                    return true;
                }
                ReleaseTargets();
            }
            refusedBytes = FxRtPool.UsedBytes; retryAt = Time.unscaledTime + .5f;
            return false;
        }
        public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            if (camera == null || renderingData.cameraData.camera != camera || material == null) return;
            RenderTextureDescriptor descriptor = renderingData.cameraData.cameraTargetDescriptor;
            if (!Ensure(descriptor.width, descriptor.height)) return;
            Matrix4x4 inverseView = camera.worldToCameraMatrix.inverse;
            Matrix4x4 inverseProjection = renderingData.cameraData.GetProjectionMatrix().inverse;
            material.SetMatrix("_Sa74Frustum", VolumeFrustum.Rays(inverseView, inverseProjection));
            material.SetVector("_Sa74Camera", inverseView.GetColumn(3));
            CommandBuffer cmd = CommandBufferPool.Get("SA-74N volumetric mushroom");
            try
            {
                cmd.DisableScissorRect();
                targets[0] = color; targets[1] = depth;
                cmd.SetRenderTarget(targets, color);
                cmd.SetViewport(new Rect(0f, 0f, color.width, color.height));
                cmd.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3);
                deferComposite = WeatherState.CloudVolume.HasResolved(camera);
                RestoreTarget(cmd, ref renderingData);
                if (!deferComposite)
                {
                    cmd.DrawProcedural(Matrix4x4.identity, material, 1, MeshTopology.Triangles, 3);
                    // The game's jet heat-haze quads repaint the screen from URP's opaque copy, taken before this
                    // composite: without the cloud in it every quad is a clear rectangle cut out of the dust.
                    ScriptableRenderer renderer = renderingData.cameraData.renderer;
                    RTHandle opaque = renderingData.cameraData.requiresOpaqueTexture && OpaqueCopy != null
                        ? OpaqueCopy.GetValue(renderer) as RTHandle : null;
                    if (opaque != null && opaque.rt != null)
                    {
                        cmd.Blit(renderer.cameraColorTargetHandle.nameID, opaque.nameID);
                        RestoreTarget(cmd, ref renderingData);
                    }
                }
                context.ExecuteCommandBuffer(cmd);
                marchedFrame = Time.frameCount;
                if (!deferComposite) MarkRendered();
            }
            finally { CommandBufferPool.Release(cmd); }
        }
        private static void RestoreTarget(CommandBuffer cmd, ref RenderingData renderingData)
        {
            ScriptableRenderer renderer = renderingData.cameraData.renderer;
            cmd.SetRenderTarget(renderer.cameraColorTargetHandle, renderer.cameraDepthTargetHandle);

            RenderTextureDescriptor descriptor = renderingData.cameraData.cameraTargetDescriptor;
            cmd.SetViewport(new Rect(0f, 0f, descriptor.width, descriptor.height));
        }
        private sealed class CompositePass : ScriptableRenderPass
        {
            private readonly MushroomPass owner;
            internal CompositePass(MushroomPass owner) { this.owner = owner; renderPassEvent = RenderPassEvent.AfterRenderingTransparents; }
            public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
            {
                if (!owner.deferComposite || owner.marchedFrame != Time.frameCount || owner.camera != renderingData.cameraData.camera || owner.material == null) return;
                CommandBuffer cmd = CommandBufferPool.Get("SA-74N weather-ordered composite");
                try
                {
                    cmd.DisableScissorRect();
                    RestoreTarget(cmd, ref renderingData);
                    cmd.DrawProcedural(Matrix4x4.identity, owner.material, 1, MeshTopology.Triangles, 3);
                    context.ExecuteCommandBuffer(cmd);
                    MarkRendered();
                }
                finally { CommandBufferPool.Release(cmd); }
            }
        }
        internal void ReleaseTargets()
        {
            marchedFrame = -1; deferComposite = false;
            if (color != null) { FxRtPool.Disown(color); color.Release(); UnityEngine.Object.Destroy(color); }
            if (depth != null) { FxRtPool.Disown(depth); depth.Release(); UnityEngine.Object.Destroy(depth); }
            color = depth = null;
        }
    }
}

[DefaultExecutionOrder(1900)]
internal sealed class Sa74Particles : MonoBehaviour, ISceneService
{
    private const int MaximumSites = 2;
    private readonly List<Rig> rigs = new List<Rig>(MaximumSites);
    private static Sa74Particles instance;
    private void Awake() => instance = this;
    internal static bool DrawsPressure(uint siteId)
    {
        if (instance == null || !Ready) return false;
        foreach (Rig rig in instance.rigs)
            if (rig.Site.Id == siteId && rig.Root != null && rig.Root.activeInHierarchy) return true;
        return false;
    }
    private Material condensation, dust, heat, pressure;
    private Texture2D billow;
    private Mesh pressureShell;
    private static int groundQueries;
    internal static bool Ready { get; private set; }


    private enum Kind { PressureMist, Condensation, GroundDust, Ejecta, StemDust, SettlingDust, PressureShell }
    private sealed class Layer
    {
        internal Kind Kind;
        internal ParticleSystem System;
        internal ParticleSystem.Particle[] Buffer;
        internal Vector2[] GroundAt;
        internal float[] GroundHeight;
        internal ParticleSystemRenderer Renderer;
    }
    private sealed class Rig
    {
        internal Sa74Fallout.Site Site;
        internal GameObject Root;
        internal Layer[] Layers;
        internal bool Wet;
        internal float NextPose;
    }

    public void ResetForScene() => Clear();

    private bool Prepare()
    {
        if (Ready && condensation != null && dust != null && heat != null) return true;
        Material smokeSource = SmokeFx.Puff, glowSource = GlowFx.Glow;
        if (smokeSource == null || glowSource == null) return false;
        billow = MakeBillow();
        condensation = new Material(smokeSource) { name = "SA-74N pressure condensation", renderQueue = 3001 };
        dust = new Material(smokeSource) { name = "SA-74N boiling ejecta dust", renderQueue = 3000 };
        heat = new Material(glowSource) { name = "SA-74N incandescent cores", renderQueue = 3003 };
        pressure = new Material(smokeSource) { name = "SA-74N continuous pressure shell", renderQueue = 3002 };
        pressureShell = MakePressureShell();
        Bind(condensation, billow, new Color(1f, 1.03f, 1.04f));
        Bind(dust, billow, new Color(.80f, .77f, .72f));
        dust.DisableKeyword("_SOFTPARTICLES_ON"); dust.DisableKeyword("_FADING_ON");
        if (dust.HasProperty("_SoftParticlesEnabled")) dust.SetFloat("_SoftParticlesEnabled", 0f);
        if (dust.HasProperty("_CameraFadingEnabled")) dust.SetFloat("_CameraFadingEnabled", 0f);
        Bind(pressure, billow, new Color(1.32f, 1.35f, 1.38f));
        if (heat.HasProperty("_BaseColor")) heat.SetColor("_BaseColor", new Color(3.5f, 2.7f, 1.5f));
        if (heat.HasProperty("_Color")) heat.SetColor("_Color", new Color(3.5f, 2.7f, 1.5f));
        Ready = true;
        return true;
    }

    private void LateUpdate()
    {
        if (Application.isBatchMode || Datum.origin == null) return;
        groundQueries = 256;
        if (Sa74Fallout.Sites.Count == 0) { Clear(); return; }
        if (!Prepare()) return;
        float retireAge = Mathf.Max(900f, Sa74BlastShape.ArrivalSeconds(Sa74Fallout.ShockRadius) + 20f);
        int first = Mathf.Max(0, Sa74Fallout.Sites.Count - MaximumSites);
        for (int i = rigs.Count - 1; i >= 0; i--)
        {
            Rig rig = rigs[i];
            int index = Sa74Fallout.Sites.IndexOf(rig.Site);
            if (rig.Root != null && index >= first && Time.time - rig.Site.Started < retireAge) continue;
            if (rig.Root != null) Destroy(rig.Root);
            rigs.RemoveAt(i);
        }
        for (int i = first; i < Sa74Fallout.Sites.Count; i++)
        {
            Sa74Fallout.Site site = Sa74Fallout.Sites[i];
            if (Time.time - site.Started >= retireAge || HasRig(site)) continue;
            rigs.Add(Build(site));
        }
        foreach (Rig rig in rigs)
        {
            float age = Mathf.Max(0f, Time.time - rig.Site.Started);

            float growth = Sa74MushroomShape.Growth(age);
            float height = 7000f + 51000f * growth;
            float radius = Sa74Fallout.FrontRadius(age);
            Vector3 origin = Datum.origin.InverseTransformPoint(rig.Site.Position.ToLocalPosition());
            rig.Root.transform.position = rig.Site.Position.ToLocalPosition();

            bool pose = age < Sa74MushroomShape.FastPoseSeconds || Time.time >= rig.NextPose;
            foreach (Layer layer in rig.Layers)
            {
                if (pose) Pose(layer, rig.Site.Id, origin, age, growth, height, radius, rig.Site.GroundClearance, rig.Wet);
            }
            if (pose) rig.NextPose = Time.time + Sa74MushroomShape.PoseInterval(age);
        }
    }

    private bool HasRig(Sa74Fallout.Site site)
    {
        foreach (Rig rig in rigs) if (ReferenceEquals(rig.Site, site)) return true;
        return false;
    }

    private Rig Build(Sa74Fallout.Site site)
    {
        var root = new GameObject("SA-74N cinematic shock / " + site.Id);
        root.transform.SetParent(Datum.origin, false);
        root.transform.position = site.Position.ToLocalPosition();

        Vector3 at = site.Position.ToLocalPosition();
        return new Rig { Site = site, Root = root, Wet = at.y - site.GroundClearance <= Datum.LocalSeaY + 1f, Layers = new[]
        {
            Make(root.transform, Kind.PressureMist, 480, condensation),
            Make(root.transform, Kind.PressureShell, 1, pressure),
            Make(root.transform, Kind.Condensation, 256, condensation),
            Make(root.transform, Kind.GroundDust, 1152, dust),
            Make(root.transform, Kind.Ejecta, 160, heat),
            Make(root.transform, Kind.StemDust, 320, dust),
            Make(root.transform, Kind.SettlingDust, 8, dust)
        } };
    }

    private Layer Make(Transform parent, Kind kind, int budget, Material material)
    {
        var root = new GameObject("SA-74N " + kind);
        root.SetActive(false);
        root.transform.SetParent(parent, false);
        ParticleSystem system = root.AddComponent<ParticleSystem>();
        var main = system.main;
        main.playOnAwake = false; main.loop = false; main.startSpeed = 0f;
        main.startLifetime = 10000f; main.maxParticles = budget;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        var emission = system.emission; emission.enabled = false;
        var shape = system.shape; shape.enabled = false;
        system.useAutoRandomSeed = false; system.randomSeed = 7400u + (uint)kind;
        var renderer = root.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.sortMode = ParticleSystemSortMode.Distance;
        renderer.minParticleSize = 0f; renderer.maxParticleSize = kind == Kind.Ejecta ? .2f : kind == Kind.GroundDust ? .3f : .5f;
        if (kind == Kind.PressureShell)
        {
            renderer.renderMode = ParticleSystemRenderMode.Mesh;
            renderer.mesh = pressureShell;
            renderer.alignment = ParticleSystemRenderSpace.World;
        }
        if (kind == Kind.Ejecta)
        {
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.lengthScale = 2f; renderer.velocityScale = .18f;
            renderer.cameraVelocityScale = 0f;
        }
        root.SetActive(true);
        system.Play(); system.Pause();
        var layer = new Layer { Kind = kind, System = system, Renderer = renderer, Buffer = new ParticleSystem.Particle[budget] };
        if (kind == Kind.GroundDust || kind == Kind.SettlingDust)
        {
            layer.GroundAt = new Vector2[budget];
            layer.GroundHeight = new float[budget];
            for (int i = 0; i < budget; i++) layer.GroundHeight[i] = float.NaN;
            renderer.allowOcclusionWhenDynamic = false;
        }
        return layer;
    }

    private static void Pose(Layer layer, uint id, Vector3 origin, float age, float growth, float height, float front, float groundClearance, bool wet)
    {
        int count = 0;
        Vector3 minimum = Vector3.positiveInfinity, maximum = Vector3.negativeInfinity;
        float appear = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(age / 2f));
        if (layer.GroundHeight != null)
        {
            float groundAge = age - Sa74BlastShape.ArrivalSeconds(groundClearance);
            if (groundAge <= 0f) { layer.System.SetParticles(layer.Buffer, 0); return; }
            appear = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(groundAge / 2f));
            front = Mathf.Sqrt(Mathf.Max(0f, front * front - groundClearance * groundClearance));
        }
        float disperse = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(240f, 900f, age));

        float condensationFade = Mathf.Exp(-age / 18f) *
            (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(45f, 75f, age)));
        float arrival = Sa74BlastShape.ArrivalSeconds(Sa74Fallout.ShockRadius);
        float pressureFade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(arrival, arrival + 20f, age));

        bool gone = layer.Kind == Kind.Condensation ? condensationFade < .004f
            : layer.Kind == Kind.PressureShell ? pressureFade <= 0f
            : layer.Kind == Kind.PressureMist && pressureFade <= 0f && condensationFade < .004f;
        if (gone) { if (layer.System.particleCount > 0) layer.System.SetParticles(layer.Buffer, 0); return; }
        for (int i = 0; i < layer.Buffer.Length; i++)
        {
            uint seed = unchecked(id * 7919u + (uint)i * 104729u + (uint)layer.Kind * 4937u);
            float a = Sa74Firestorm.Hash(seed), b = Sa74Firestorm.Hash(seed + 7u), c = Sa74Firestorm.Hash(seed + 37u);
            float angle = i * 2.39996323f + a * .7f;
            Vector3 position, velocity = Vector3.zero;
            Color color;
            float size;
            switch (layer.Kind)
            {
                case Kind.PressureMist:
                {
                    int band = i % 6;
                    angle = (i / 6f) * (Mathf.PI * 2f / 80f) + a * .022f;
                    angle += (b - .5f) * .055f;
                    float elevation = (groundClearance > 120f ? -.35f + band * .18f : .025f + band * .105f) + (c - .5f) * .065f;
                    float ripple = Mathf.Sin(angle * 13f + age * .075f) * 140f + Mathf.Sin(angle * 29f) * 70f;
                    float radius = front - 180f - b * 420f + ripple;
                    float radial = Mathf.Cos(elevation) * radius;
                    position = Ring(angle, radial, Mathf.Sin(elevation) * radius);
                    size = Mathf.Max(650f, radial * .075f) * (.65f + a * .70f);
                    float patch = .35f + .65f * Mathf.SmoothStep(0f, 1f, .5f + .5f * Mathf.Sin(angle * 5f + band));
                    color = new Color(.91f, .91f, .89f, (.05f * pressureFade + .18f * condensationFade) * patch * appear);
                    break;
                }
                case Kind.PressureShell:
                {
                    position = Vector3.zero;
                    size = front;
                    color = new Color(.93f, .96f, 1f, .32f * pressureFade * appear);
                    break;
                }
                case Kind.Condensation:
                {
                    float altitude = i % 2 == 0 ? 2200f : 5600f;
                    if (front <= altitude || condensationFade < .004f) continue;
                    angle = (i / 2f) * (Mathf.PI * 2f / 128f) + a * .018f;
                    float radial = Mathf.Sqrt(front * front - altitude * altitude) - b * 380f;
                    position = Ring(angle, radial, altitude + Mathf.Sin(angle * 11f + age * .08f) * 150f);
                    size = Mathf.Max(900f, radial * .10f) * (.85f + b * .4f);
                    float formation = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((front - altitude) / 900f));
                    color = new Color(.92f, .94f, .95f, .45f * condensationFade * formation * appear);
                    break;
                }
                case Kind.GroundDust:
                {
                    int band = i % 3;
                    angle = (i / 3f) * (Mathf.PI * 2f / 384f) + b * .012f;
                    float roll = .5f + .5f * Mathf.Sin(age * (.15f + b * .08f) + angle * 3f);
                    float radial;
                    if (band == 0)
                    {
                        radial = Mathf.Max(0f, front - 500f - a * Mathf.Min(1800f, front * .10f));
                        position = Ring(angle, radial, 180f + roll * 700f + b * 300f);
                        size = Mathf.Clamp(front * .05f, 1000f, 2800f) * (.85f + .3f * a);
                    }
                    else if (band == 1)
                    {
                        radial = front * (.72f + .20f * a) - roll * 250f;
                        position = Ring(angle + .008f, Mathf.Max(0f, radial), 220f + roll * 850f + b * 450f);
                        size = Mathf.Clamp(front * .07f, 1500f, 3800f) * (.9f + .3f * roll);
                    }
                    else
                    {
                        radial = Mathf.Sqrt(a) * front * .78f;
                        position = Ring(angle + age * .001f, radial, 100f + roll * 350f + b * 200f);
                        size = Mathf.Clamp(front * .08f, 2400f, 6000f) * (.9f + .25f * b);
                    }
                    color = Color.Lerp(new Color(.52f, .40f, .27f), new Color(.30f, .29f, .27f), Mathf.Clamp01(age / 240f));
                    color.a = (band == 0 ? .78f : band == 1 ? .56f : .32f) * appear * disperse;
                    if (wet) color = new Color(.84f, .87f, .90f, color.a * .40f);
                    else color.a *= Mathf.Lerp(.45f, 1f, Mathf.InverseLerp(1500f, 5500f, radial));
                    break;
                }
                case Kind.Ejecta:
                {
                    float travel = age - a * 2.5f;
                    if (travel <= 0f || travel >= 50f) continue;
                    float horizontal = 250f + b * 550f, vertical = 360f + c * 480f;
                    float aboveGround = vertical * travel - 4.905f * travel * travel;
                    if (aboveGround <= 0f) continue;
                    position = Ring(angle, horizontal * travel, aboveGround);
                    velocity = Ring(angle, horizontal, vertical - 9.81f * travel);
                    size = 110f + a * 240f;
                    color = Color.Lerp(new Color(1f, .94f, .74f), new Color(.55f, .12f, .02f), Mathf.Clamp01(travel / 28f));
                    color.a = .72f * Mathf.Exp(-travel / 10f) *
                        (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(22f, 50f, travel))) * appear;
                    break;
                }
                case Kind.StemDust:
                {
                    float rise = Mathf.Repeat(age / (90f + b * 140f) + c, 1f);
                    float lifeFade = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(rise * 7f)) *
                        (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.78f, 1f, rise)));
                    angle += age * (.015f + b * .008f) + rise * 4f;

                    float radial = (1500f + growth * 9000f) * (1f + rise * .25f) + Mathf.Sin(angle * 4f + age * .08f) * 450f;
                    position = Ring(angle, radial, 250f + rise * height * .46f);
                    size = (1400f + a * 2400f) * (1f + rise * .35f);
                    color = Color.Lerp(new Color(.34f, .29f, .24f), new Color(.36f, .37f, .38f), rise);
                    color.a = .32f * lifeFade * appear * disperse;
                    if (wet) color = Color.Lerp(color, new Color(.80f, .82f, .84f, color.a), .7f);
                    else color.a *= .55f;
                    break;
                }
                default:
                {
                    position = Ring(angle, Mathf.Sqrt(a) * (2000f + growth * 14000f), 300f + b * 900f);
                    size = 6000f + a * 7000f;
                    color = wet ? new Color(.74f, .76f, .78f, .10f * appear * disperse) : new Color(.24f, .22f, .21f, .24f * appear * disperse);
                    break;
                }
            }
            if (color.a <= .001f) continue;
            Vector3 particlePosition = origin + position;
            if (layer.GroundHeight != null) particlePosition = GroundHug(layer, i, particlePosition, position.y);
            if (layer.GroundHeight != null)
            {
                Vector3 half = Vector3.one * (size * .5f);
                minimum = Vector3.Min(minimum, particlePosition - half);
                maximum = Vector3.Max(maximum, particlePosition + half);
            }
            layer.Buffer[count++] = new ParticleSystem.Particle
            {
                position = particlePosition, velocity = velocity, startSize = size,
                startColor = color, rotation = layer.Kind == Kind.PressureShell ? 0f : a * 360f + age * (b - .5f) * 3f,
                startLifetime = 10000f, remainingLifetime = 10000f, randomSeed = seed + 1u
            };
        }
        layer.System.SetParticles(layer.Buffer, count);
        if (layer.GroundHeight != null && count > 0)
        {
            Vector3 center = Datum.origin.TransformPoint((minimum + maximum) * .5f);
            layer.Renderer.localBounds = new Bounds(layer.System.transform.InverseTransformPoint(center), maximum - minimum);
        }
    }

    private static Vector3 GroundHug(Layer layer, int index, Vector3 point, float height)
    {
        Vector2 at = new Vector2(point.x, point.z);

        if (groundQueries > 0 && (float.IsNaN(layer.GroundHeight[index]) || (layer.GroundAt[index] - at).sqrMagnitude > 250f * 250f))
        {
            groundQueries--;
            Vector3 ray = Datum.origin.TransformPoint(new Vector3(point.x, 20000f, point.z));
            bool found = Physics.Raycast(ray, Vector3.down, out RaycastHit hit, 25000f,
                PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
            layer.GroundHeight[index] = found ? Datum.origin.InverseTransformPoint(hit.point).y : 0f;
            layer.GroundAt[index] = at;
        }
        point.y = float.IsNaN(layer.GroundHeight[index]) ? point.y : layer.GroundHeight[index] + height;
        return point;
    }

    private static Mesh MakePressureShell()
    {
        const int sectors = 128, rows = 10;
        var vertices = new Vector3[(sectors + 1) * (rows + 1)];
        var uv = new Vector2[vertices.Length];
        var triangles = new int[sectors * rows * 6];
        for (int row = 0; row <= rows; row++)
            for (int sector = 0; sector <= sectors; sector++)
            {
                float t = row / (float)rows, angle = sector * Mathf.PI * 2f / sectors;

                float edge = 1f + .16f * Mathf.Sin(angle * 7f) + .09f * Mathf.Sin(angle * 13f + .9f);

                float elevation = (t - .18f) * .105f * edge + .007f * Mathf.Sin(angle * 8f);
                int index = row * (sectors + 1) + sector;
                vertices[index] = Ring(angle, Mathf.Cos(elevation), Mathf.Sin(elevation));
                uv[index] = new Vector2(.5f + .25f * Mathf.Sin(angle * 9f + t * 3f), t);
            }
        int triangle = 0;
        for (int row = 0; row < rows; row++)
            for (int sector = 0; sector < sectors; sector++)
            {
                int a = row * (sectors + 1) + sector, b = a + sectors + 1;
                triangles[triangle++] = a; triangles[triangle++] = b; triangles[triangle++] = a + 1;
                triangles[triangle++] = a + 1; triangles[triangle++] = b; triangles[triangle++] = b + 1;
            }
        var mesh = new Mesh { name = "SA-74N continuous pressure hemisphere", vertices = vertices, uv = uv, triangles = triangles };
        mesh.RecalculateNormals(); mesh.RecalculateBounds(); mesh.UploadMeshData(false);
        return mesh;
    }

    private static Vector3 Ring(float angle, float radius, float height) => new Vector3(Mathf.Cos(angle) * radius, height, Mathf.Sin(angle) * radius);

    private static void Bind(Material material, Texture texture, Color color)
    {
        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
        if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color")) material.SetColor("_Color", color);
    }

    private static Texture2D MakeBillow()
    {
        const int side = 128;
        var texture = new Texture2D(side, side, TextureFormat.RGBA32, true, true)
        { name = "SA-74N original billow alpha", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
        var pixels = new Color[side * side];
        for (int y = 0; y < side; y++) for (int x = 0; x < side; x++)
        {
            float u = (x + .5f) / side, v = (y + .5f) / side;
            float radius = new Vector2(u * 2f - 1f, v * 2f - 1f).magnitude;
            float noise = Mathf.PerlinNoise(u * 4.1f + .7f, v * 4.1f + .3f) * .58f +
                Mathf.PerlinNoise(u * 10.7f + .1f, v * 10.7f + .9f) * .28f +
                Mathf.PerlinNoise(u * 23.9f + .4f, v * 23.9f + .2f) * .14f;
            float edge = 1f - radius + (noise - .5f) * .40f;
            float rim = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.72f, 1f, radius));
            float alpha = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(edge / .42f)) *
                Mathf.Lerp(.25f, 1f, noise * noise) * rim;
            pixels[y * side + x] = new Color(1f, 1f, 1f, alpha);
        }
        texture.SetPixels(pixels); texture.Apply(true, true);
        return texture;
    }

    private void Clear()
    {
        foreach (Rig rig in rigs) if (rig.Root != null) Destroy(rig.Root);
        rigs.Clear();
    }
    private void OnDestroy()
    {
        if (instance == this) instance = null;
        Clear();
        if (condensation != null) Destroy(condensation);
        if (dust != null) Destroy(dust);
        if (heat != null) Destroy(heat);
        if (pressure != null) Destroy(pressure);
        if (pressureShell != null) Destroy(pressureShell);
        if (billow != null) Destroy(billow);
        condensation = dust = heat = pressure = null; pressureShell = null; billow = null; Ready = false;
    }
}

[DefaultExecutionOrder(1900)]
internal sealed class Sa74Smolder : MonoBehaviour, ISceneService
{
    private struct Candidate
    {
        internal Vector3 Position;
        internal float Start, Scale;
        internal uint Seed;
    }

    private sealed class BurnSystem
    {
        internal ParticleSystem System;
        internal float BaseRate;
    }

    private sealed class BurnRig
    {
        internal GameObject Root;
        internal readonly List<BurnSystem> Systems = new List<BurnSystem>();
        internal int SiteIndex = -1;
        internal bool NeedsPrewarm;
    }

    // Flame columns only: ground embers and thin smoke are Sa74GroundFx's job.
    private const int Rigs = 12;

    private sealed class Ground
    {
        internal Material Material;
        internal string Property;
        internal Texture Original;
        internal RenderTexture Burned;
        internal bool Cover;
    }

    private static readonly string[] GroundMaps = { "_macro_basecolor", "_macro_ao", "_splat_fields", "_splat_grass", "_splat_lush" };

    private readonly Candidate[] candidates = new Candidate[Sa74Firestorm.CandidateSites];
    private readonly List<BurnRig> pool = new List<BurnRig>(Rigs);
    private readonly List<int> selected = new List<int>(Sa74Firestorm.CandidateSites);
    private readonly List<Ground> grounds = new List<Ground>();

    private Sa74Fallout.Site site;
    private GameObject root;
    private Material charMaterial;
    private GameObject burnTemplate;
    private readonly HashSet<string> burnFlamePaths = new HashSet<string>(StringComparer.Ordinal);
    private bool templatesSearched, flamesOut;
    private int count;
    private int charStep = -1;
    private float lastCharReach = -1f;
    private float lastAge = float.NaN;
    private float nextSelect, nextTick;
    private Vector3 eye;
    private Comparison<int> byDistance;


    public void ResetForScene() => Clear();

    private void LateUpdate()
    {
        if (Application.isBatchMode || Datum.origin == null) return;
        Sa74Fallout.Site newest = Sa74Fallout.Sites.Count > 0 ? Sa74Fallout.Sites[Sa74Fallout.Sites.Count - 1] : null;
        if (!ReferenceEquals(newest, site)) { Clear(); site = newest; }
        if (site == null) return;
        float age = Mathf.Max(0f, Time.time - site.Started);
        if (age < Sa74Burn.StartSeconds || (root == null && !Build())) return;
        root.transform.position = site.Position.ToLocalPosition();
        Char(age);
        TickBurns(age);
    }

    private bool Build()
    {
        ResolveTemplates();
        foreach (BurnRig rig in pool) if (rig.Root != null) Destroy(rig.Root);
        pool.Clear(); selected.Clear();
        root = new GameObject("SA-74N burned land / " + site.Id);
        root.transform.SetParent(Datum.origin, false);
        root.transform.position = site.Position.ToLocalPosition();
        Vector3 centre = site.Position.ToLocalPosition();
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        MapSettings map = level != null ? level.LoadedMapSettings : null;
        Vector2 span = map != null ? map.MapSize : Core.Game.TheaterFrame.Resolve();
        float reach = Sa74Burn.EffectiveRadius(Sa74Firestorm.Reach(span.x, span.y), Sa74Fallout.ShockRadius, site.GroundClearance);
        count = 0;
        if (reach <= 1f) return true;
        if (Physics.Raycast(centre + Vector3.up * 20000f, Vector3.down, out RaycastHit gz, 45000f,
            PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) && gz.point.y > Datum.LocalSeaY + 1f)
        {
            candidates[count++] = new Candidate
            {
                Position = Datum.origin.InverseTransformPoint(gz.point),
                Scale = 4f,
                Start = Sa74BlastShape.ArrivalSeconds(site.GroundClearance) + 1f,
                Seed = unchecked(site.Id * 7919u + 5741u)
            };
        }
        float minR = Mathf.Min(Sa74Fallout.CraterRadius * .6f, reach * .15f), maxR = reach * .92f;
        for (int i = 1; i < Sa74Firestorm.CandidateSites && maxR > minR; i++)
        {
            uint seed = unchecked(site.Id * 7919u + (uint)i * 104729u + 5741u);
            float distance = minR + Sa74Firestorm.Hash(seed) * (maxR - minR);
            float angle = i * 2.39996323f + Sa74Firestorm.Hash(seed + 7u);
            Vector3 above = centre + new Vector3(Mathf.Cos(angle) * distance, 20000f, Mathf.Sin(angle) * distance);

            if (!Physics.Raycast(above, Vector3.down, out RaycastHit hit, 45000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) ||
                hit.point.y <= Datum.LocalSeaY + 1f) continue;
            candidates[count++] = new Candidate
            {
                Position = Datum.origin.InverseTransformPoint(hit.point),
                Scale = Sa74Firestorm.Scale(distance, reach),
                Start = Sa74BlastShape.ArrivalSeconds(distance) + Sa74Firestorm.IgnitionDelay(seed, distance, reach),
                Seed = seed
            };
        }
        return true;
    }

    private void Char(float age)
    {
        if (count == 0) return;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        MapSettings map = level != null ? level.LoadedMapSettings : null;
        Vector2 span = map != null ? map.MapSize : Core.Game.TheaterFrame.Resolve();
        if (span.x <= 0f || span.y <= 0f) return;
        float maxReach = Sa74Burn.Reach(span.x, span.y);
        float reach = Sa74Burn.EffectiveRadius(maxReach, Sa74Fallout.FrontRadius(age), site.GroundClearance);
        float strength = Sa74Burn.Strength(age);
        int step = Sa74Burn.Step(age);
        if (reach <= 1f || (step == charStep && Mathf.Abs(reach - lastCharReach) < 500f)) return;
        Shader shader = Sa74Mushroom.BlastShader();
        if (shader == null || shader.passCount < 3) return;
        if (charMaterial == null) charMaterial = new Material(shader) { name = "SA-74N terrain char" };
        if (grounds.Count == 0)
            foreach (MeshRenderer renderer in FindObjectsOfType<MeshRenderer>())
            {
                Material material = renderer.sharedMaterial;
                if (material == null || !material.HasProperty("_macro_basecolor") || grounds.Exists(ground => ground.Material == material)) continue;

                if (level != null && level.ocean != null && renderer.transform.IsChildOf(level.ocean.transform)) continue;
                if (grounds.Count >= 20) break;
                foreach (string property in GroundMaps)
                {
                    Texture original = material.HasProperty(property) ? material.GetTexture(property) : null;
                    if (original == null || original is RenderTexture || original.width < 16) continue;
                    bool cover = property != "_macro_basecolor" && property != "_macro_ao";

                    int limit = cover || property == "_macro_ao" ? 2048 : 4096;
                    var burned = new RenderTexture(Mathf.Min(limit, original.width), Mathf.Min(limit, original.height), 0, RenderTextureFormat.ARGB32,
                        cover || property == "_macro_ao" ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB)
                    {
                        name = "SA-74N burned " + original.name, useMipMap = true, autoGenerateMips = true,
                        wrapMode = original.wrapMode, filterMode = FilterMode.Trilinear, anisoLevel = Mathf.Max(original.anisoLevel, 4)
                    };
                    if (!burned.Create()) { Destroy(burned); continue; }
                    grounds.Add(new Ground { Material = material, Property = property, Original = original, Burned = burned, Cover = cover });
                }
            }
        if (grounds.Count == 0) return;
        charStep = step;
        lastCharReach = reach;
        GlobalPosition at = site.Position;
        foreach (Ground ground in grounds)
        {
            charMaterial.SetTexture("_Sa74Macro", ground.Original);
            charMaterial.SetFloat("_Sa74CharMode", ground.Cover ? 1f : 0f);
            charMaterial.SetVector("_Sa74Char", new Vector4(at.x / span.x + .5f, at.z / span.y + .5f, reach / span.x, strength));
            charMaterial.SetVector("_Sa74CharSize", new Vector4(1f / ground.Burned.width, 1f / ground.Burned.height, span.y / span.x, 0f));
            var commands = new CommandBuffer { name = "SA-74N terrain char" };
            commands.SetRenderTarget(ground.Burned);
            commands.SetViewport(new Rect(0f, 0f, ground.Burned.width, ground.Burned.height));
            commands.DrawProcedural(Matrix4x4.identity, charMaterial, 2, MeshTopology.Triangles, 3);
            Graphics.ExecuteCommandBuffer(commands);
            commands.Release();
            ground.Material.SetTexture(ground.Property, ground.Burned);
        }
    }

    private void TickBurns(float age)
    {
        if (count == 0 || burnTemplate == null) return;
        float fade = Sa74Firestorm.FlameFade(age);
        if (fade <= 0f)
        {
            if (!flamesOut) foreach (BurnRig rig in pool) ReleaseRig(rig);
            flamesOut = true;
            return;
        }
        flamesOut = false;
        bool ageJumped = !float.IsNaN(lastAge) && Mathf.Abs(age - lastAge) > 5f;
        lastAge = age;
        float now = Time.unscaledTime;
        if (ageJumped || now >= nextSelect)
        {
            nextSelect = now + .5f;
            SelectSites(age);
        }
        bool updateRates = ageJumped || now >= nextTick;
        if (updateRates) nextTick = now + .25f;
        foreach (BurnRig rig in pool)
        {
            if (rig.SiteIndex < 0) continue;
            bool prewarm = rig.NeedsPrewarm || ageJumped;
            if (!updateRates && !prewarm) continue;
            float flameMul = Sa74Firestorm.Growth(age, candidates[rig.SiteIndex].Start) * fade * FxBus.Scales.Particles;
            foreach (BurnSystem s in rig.Systems)
            {
                if (s.System == null) continue;
                var emission = s.System.emission;
                emission.rateOverTimeMultiplier = s.BaseRate * flameMul;
                if (prewarm)
                {
                    s.System.Simulate(6f, true, true, false);
                    s.System.Play(true);
                }
                else if (!s.System.isPlaying) s.System.Play(true);
            }
            rig.NeedsPrewarm = false;
        }
    }

    private void SelectSites(float age)
    {
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Camera camera = cameras != null ? cameras.mainCamera : null;
        if (camera == null) camera = Camera.main;
        eye = camera != null ? camera.transform.position : Vector3.zero;
        float rangeSq = Sa74Firestorm.ActiveRange * Sa74Firestorm.ActiveRange;
        selected.Clear();
        for (int i = 0; i < count; i++)
        {
            if (Sa74Firestorm.Growth(age, candidates[i].Start) <= .001f) continue;
            if (camera != null && (Datum.origin.TransformPoint(candidates[i].Position) - eye).sqrMagnitude > rangeSq) continue;
            selected.Add(i);
        }
        if (camera != null && selected.Count > Rigs)
            selected.Sort(byDistance ?? (byDistance = ByDistance));
        if (selected.Count > Rigs)
            selected.RemoveRange(Rigs, selected.Count - Rigs);

        foreach (BurnRig rig in pool)
            if (rig.SiteIndex >= 0 && !selected.Contains(rig.SiteIndex)) ReleaseRig(rig);
        foreach (int idx in selected)
        {
            if (Assigned(idx)) continue;
            BurnRig rig = AcquireRig();
            if (rig == null) break;
            rig.SiteIndex = idx;
            rig.NeedsPrewarm = true;
            Candidate c = candidates[idx];
            rig.Root.transform.SetPositionAndRotation(Datum.origin.TransformPoint(c.Position), Quaternion.Euler(0f, Sa74Firestorm.Hash(c.Seed + 19u) * 360f, 0f));
            rig.Root.transform.localScale = Vector3.one * (2.5f + 1.5f * c.Scale);
            rig.Root.SetActive(true);
        }
    }

    private int ByDistance(int a, int b) =>
        (Datum.origin.TransformPoint(candidates[a].Position) - eye).sqrMagnitude.CompareTo(
            (Datum.origin.TransformPoint(candidates[b].Position) - eye).sqrMagnitude);

    private bool Assigned(int index)
    {
        foreach (BurnRig rig in pool) if (rig.SiteIndex == index) return true;
        return false;
    }

    private BurnRig AcquireRig()
    {
        foreach (BurnRig existing in pool)
            if (existing.SiteIndex < 0) return existing;
        if (pool.Count >= Rigs) return null;
        BurnRig created = CreateRig();
        if (created != null) pool.Add(created);
        return created;
    }

    private static void ReleaseRig(BurnRig rig)
    {
        rig.SiteIndex = -1;
        rig.NeedsPrewarm = false;
        foreach (BurnSystem s in rig.Systems)
            if (s.System != null) s.System.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        if (rig.Root != null) rig.Root.SetActive(false);
    }

    private BurnRig CreateRig()
    {
        var rigRoot = new GameObject("SA-74N vanilla burn");
        rigRoot.SetActive(false);
        rigRoot.transform.SetParent(root.transform, false);
        var rig = new BurnRig { Root = rigRoot };
        if (burnTemplate != null)
            StripAndCollect(Instantiate(burnTemplate, rigRoot.transform, false), burnFlamePaths, rig.Systems);
        if (rig.Systems.Count == 0) { Destroy(rigRoot); return null; }
        return rig;
    }

    private static void StripAndCollect(GameObject clone, HashSet<string> flamePaths, List<BurnSystem> collected)
    {
        foreach (AudioSource audio in clone.GetComponentsInChildren<AudioSource>(true))
        {
            audio.Stop(); audio.enabled = false; Destroy(audio);
        }
        foreach (Light light in clone.GetComponentsInChildren<Light>(true))
        {
            light.enabled = false;
            if (light.TryGetComponent(out UniversalAdditionalLightData urp)) DestroyImmediate(urp);
            Destroy(light);
        }
        foreach (Collider collider in clone.GetComponentsInChildren<Collider>(true))
        {
            collider.enabled = false; Destroy(collider);
        }
        foreach (Rigidbody rb in clone.GetComponentsInChildren<Rigidbody>(true))
        {
            rb.detectCollisions = false; rb.isKinematic = true; Destroy(rb);
        }
        foreach (Renderer renderer in clone.GetComponentsInChildren<Renderer>(true))
            if (!(renderer is ParticleSystemRenderer)) { renderer.enabled = false; Destroy(renderer); }
        foreach (MonoBehaviour behaviour in clone.GetComponentsInChildren<MonoBehaviour>(true))
            if (behaviour != null) Destroy(behaviour);

        foreach (ParticleSystem system in clone.GetComponentsInChildren<ParticleSystem>(true))
        {
            if (flamePaths == null || !flamePaths.Contains(GetPath(clone.transform, system.transform)))
            {
                var em = system.emission; em.enabled = false;
                system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                if (system.TryGetComponent<ParticleSystemRenderer>(out var r)) { r.enabled = false; Destroy(r); }
                Destroy(system);
                continue;
            }
            var main = system.main;
            main.playOnAwake = false; main.loop = true; main.stopAction = ParticleSystemStopAction.None;
            main.simulationSpace = ParticleSystemSimulationSpace.Custom; main.customSimulationSpace = Datum.origin;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.maxParticles = Mathf.Min(main.maxParticles, 32);
            var emission = system.emission; emission.enabled = true;
            collected.Add(new BurnSystem { System = system, BaseRate = emission.rateOverTimeMultiplier });
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
    }

    private void ResolveTemplates()
    {
        if (templatesSearched) return;
        templatesSearched = true;
        burnFlamePaths.Clear();
        ResolveBurnTemplate();
    }
    private void ResolveBurnTemplate()
    {
        int bestScore = int.MinValue;
        ParticleSystem bestFlame = null;
        foreach (DamageParticles fx in Resources.FindObjectsOfTypeAll<DamageParticles>())
        {
            if (fx == null) continue;
            foreach (ParticleSystem system in fx.GetComponentsInChildren<ParticleSystem>(true))
            {
                string desc = (fx.name + "/" + DescribeLayer(fx.transform, system)).ToLowerInvariant();
                if (!desc.Contains("fire") && !desc.Contains("flame")) continue;
                int score = ScoreFlameSystem(desc);
                if (score > bestScore) { bestScore = score; burnTemplate = fx.gameObject; bestFlame = system; }
            }
        }
        if (burnTemplate == null)
        {
            Encyclopedia e = GameAccess.EncyclopediaOrNull;
            if (e != null && e.aircraft != null)
                foreach (AircraftDefinition ac in e.aircraft)
                {
                    if (ac == null || ac.unitPrefab == null) continue;
                    foreach (FuelTank tank in ac.unitPrefab.GetComponentsInChildren<FuelTank>(true))
                    {
                        GameObject fireFx = tank.fireEffect;
                        if (fireFx == null) continue;
                        foreach (ParticleSystem system in fireFx.GetComponentsInChildren<ParticleSystem>(true))
                        {
                            string desc = (fireFx.name + "/" + DescribeLayer(fireFx.transform, system)).ToLowerInvariant();
                            if (!desc.Contains("fire") && !desc.Contains("flame")) continue;
                            int score = ScoreFlameSystem(desc);
                            if (score > bestScore) { bestScore = score; burnTemplate = fireFx; bestFlame = system; }
                        }
                    }
                }
        }
        if (burnTemplate == null || bestFlame == null) { burnTemplate = null; return; }
        foreach (ParticleSystem system in burnTemplate.GetComponentsInChildren<ParticleSystem>(true))
        {
            string desc = (burnTemplate.name + "/" + DescribeLayer(burnTemplate.transform, system)).ToLowerInvariant();
            if ((desc.Contains("fire") || desc.Contains("flame")) && !IsTransientExplosion(desc))
                burnFlamePaths.Add(GetPath(burnTemplate.transform, system.transform));
        }
        if (burnFlamePaths.Count == 0) burnFlamePaths.Add(GetPath(burnTemplate.transform, bestFlame.transform));
    }

    private static int ScoreFlameSystem(string desc)
    {
        int score = desc.Contains("flame") ? 60 : 40;
        if (desc.Contains("damage") || desc.Contains("burn")) score += 25;
        if (desc.Contains("engine")) score += 8;
        if (IsTransientExplosion(desc) || desc.Contains("explosion") || desc.Contains("impact") || desc.Contains("muzzle"))
            score -= 80;
        return score;
    }

    private static string DescribeLayer(Transform root, ParticleSystem system)
    {
        ParticleSystemRenderer renderer = system.GetComponent<ParticleSystemRenderer>();
        string material = renderer != null && renderer.sharedMaterial != null ? renderer.sharedMaterial.name : string.Empty;
        return (GetPath(root, system.transform) + "/" + material).ToLowerInvariant();
    }

    private static bool IsTransientExplosion(string desc) =>
        desc.Contains("fireball") || desc.Contains("flash") || desc.Contains("spark") ||
        desc.Contains("debris") || desc.Contains("fragment") || desc.Contains("shrapnel");

    private static string GetPath(Transform root, Transform target)
    {
        if (target == root) return string.Empty;
        var names = new List<string>(8);
        Transform current = target;
        while (current != null && current != root) { names.Add(current.name); current = current.parent; }
        names.Reverse();
        return string.Join("/", names.ToArray());
    }

    private void Clear()
    {
        foreach (BurnRig rig in pool) if (rig.Root != null) Destroy(rig.Root);
        pool.Clear(); selected.Clear();
        if (root != null) Destroy(root);
        if (charMaterial != null) Destroy(charMaterial);
        foreach (Ground ground in grounds)
        {
            if (ground.Material != null) ground.Material.SetTexture(ground.Property, ground.Original);
            if (ground.Burned != null) { ground.Burned.Release(); Destroy(ground.Burned); }
        }
        grounds.Clear(); charStep = -1; lastCharReach = -1f; lastAge = float.NaN;
        nextSelect = nextTick = 0f; flamesOut = false;
        root = null; charMaterial = null; site = null;
        burnTemplate = null; templatesSearched = false;
        burnFlamePaths.Clear();
        count = 0;
    }

    private void OnDestroy() => Clear();
}

// Lightweight burn-zone aftermath: noise-clustered ember patches hugging the terrain and a few thin smoke wisps.
// One particle system per layer, fed with SetParticles from fixed arrays: no emission, no per-frame allocation.
[DefaultExecutionOrder(1900)]
internal sealed class Sa74GroundFx : MonoBehaviour, ISceneService
{
    private const int Side = 30, Near = Side * Side, Far = 900, Embers = Near + Far;
    private const int Wisps = 200, NearWisps = 72, Licks = 3, Flames = 2400, CastsPerFrame = 48, Unset = int.MinValue;
    private const float Cell = 40f, NearRange = 2500f;

    private readonly ParticleSystem.Particle[] embers = new ParticleSystem.Particle[Embers];
    private readonly ParticleSystem.Particle[] wisps = new ParticleSystem.Particle[Wisps];
    private readonly ParticleSystem.Particle[] flames = new ParticleSystem.Particle[Flames];
    // Near ring: a camera-centred lattice; a cell is raycast once when the camera brings it into the ring.
    private readonly int[] cellX = new int[Near], cellZ = new int[Near];
    private readonly Vector3[] nearAt = new Vector3[Near], nearTilt = new Vector3[Near];
    private readonly float[] nearNoise = new float[Near], nearHeat = new float[Near];
    // Far glow: sparse fixed points over the whole zone so it reads from altitude, raycast once.
    private readonly Vector3[] farAt = new Vector3[Far], farTilt = new Vector3[Far];
    private readonly float[] farNoise = new float[Far], farHeat = new float[Far];
    private readonly int[] wispCycle = new int[Wisps];
    private readonly Vector3[] wispFrom = new Vector3[Wisps];
    private readonly float[] wispHeat = new float[Wisps];
    private readonly FastNoiseLite patches = new FastNoiseLite(), flicker = new FastNoiseLite();

    private Sa74Fallout.Site site;
    private GameObject root;
    private ParticleSystem emberSystem, smokeSystem, flameSystem;
    private ParticleSystemRenderer emberRenderer, smokeRenderer, flameRenderer;
    private Material emberMaterial, smokeMaterial, flameMaterial;
    private Texture2D emberTexture, smokeTexture;
    private Vector3 centre;
    private float maxReach, zone;
    private int farReady;

    public void ResetForScene() => Clear();

    private void Awake() => Teardown();

    private void LateUpdate()
    {
        if (Application.isBatchMode || Datum.origin == null) return;
        Sa74Fallout.Site newest = Sa74Fallout.Sites.Count > 0 ? Sa74Fallout.Sites[Sa74Fallout.Sites.Count - 1] : null;
        if (!ReferenceEquals(newest, site)) { Clear(); site = newest; }
        if (site == null) return;
        float age = Mathf.Max(0f, Time.time - site.Started);
        float glow = Sa74Firestorm.EmberGlow(age);
        if (glow <= 0f) { if (root != null) Teardown(); return; }
        if (root == null && !Build()) return;

        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Camera camera = cameras != null ? cameras.mainCamera : null;
        if (camera == null) camera = Camera.main;
        if (camera == null) return;

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        float ambient = level != null ? level.GetAmbientLight() * 2.5f : 1f;
        float day = Mathf.Clamp01(ambient), light = Mathf.Clamp(ambient, .22f, 1f);
        Vector3 wind = level != null ? Vector3.ClampMagnitude(level.windVelocity, 14f) : Vector3.zero;
        wind.y = 0f;
        float reach = Sa74Burn.EffectiveRadius(maxReach, Sa74Fallout.FrontRadius(age), site.GroundClearance);
        Vector3 eye = Datum.origin.InverseTransformPoint(camera.transform.position);

        int embersShown = 0, wispsShown = 0, flamesShown = 0;
        if (reach > 1f)
        {
            CastFar();
            float gain = Mathf.Lerp(1f, .3f, day); // bright at night, subtle in daylight
            embersShown = NearEmbers(eye, reach, glow, gain, Time.time);
            embersShown = FarEmbers(eye, reach, glow, gain, Time.time, embersShown);
            wispsShown = Smoke(age, glow, day, light, wind);
            // Open flame through the firestorm, then scattered stragglers for as long as the ground glows.
            flamesShown = Fire(eye, glow * Mathf.Max(Sa74Firestorm.FlameFade(age), .15f) * Mathf.Lerp(1f, .6f, day), wind, Time.time);
        }
        emberSystem.SetParticles(embers, embersShown);
        smokeSystem.SetParticles(wisps, wispsShown);
        flameSystem.SetParticles(flames, flamesShown);
        var bounds = new Bounds(Datum.origin.TransformPoint(centre), new Vector3(zone * 2f + 3000f, 8000f, zone * 2f + 3000f));
        emberRenderer.bounds = bounds;
        smokeRenderer.bounds = bounds;
        flameRenderer.bounds = bounds;
    }

    // Patches shrink toward the zone edge and as the ground cools; noise in about [-1, 1].
    private float Heat(float noise, Vector3 at, float reach, float glow)
    {
        float dx = at.x - centre.x, dz = at.z - centre.z;
        float distance = Mathf.Sqrt(dx * dx + dz * dz);
        if (distance > reach) return 0f;
        // Hot patches over roughly half the cells near ground zero, thinning outward: a burning zone, not a carpet.
        float threshold = Mathf.Lerp(.02f, .40f, distance / Mathf.Max(1f, zone)) + .25f * (1f - glow);
        return Mathf.Clamp01((noise - threshold) / .4f);
    }

    private int NearEmbers(Vector3 eye, float reach, float glow, float gain, float time)
    {
        float gx = eye.x - centre.x, gz = eye.z - centre.z, ring = reach + Side * Cell;
        bool active = eye.y - centre.y < NearRange && gx * gx + gz * gz < ring * ring;
        int ex = Mathf.FloorToInt(eye.x / Cell) - Side / 2, ez = Mathf.FloorToInt(eye.z / Cell) - Side / 2;
        const float half = Side * Cell * .5f;
        int casts = 0, n = 0;
        for (int i = 0; i < Near; i++)
        {
            nearHeat[i] = 0f;
            if (!active) continue;
            int cx = ex + Mod(i % Side - ex, Side), cz = ez + Mod(i / Side - ez, Side);
            if (cellX[i] != cx || cellZ[i] != cz)
            {
                if (casts++ >= CastsPerFrame) continue;
                cellX[i] = cx; cellZ[i] = cz;
                uint key = Key(cx, cz);
                float x = (cx + .15f + .7f * Sa74Firestorm.Hash(key)) * Cell, z = (cz + .15f + .7f * Sa74Firestorm.Hash(key + 1u)) * Cell;
                Ground(x, z, key, .8f, out nearAt[i], out nearTilt[i]);
                nearNoise[i] = patches.GetNoise(x, z);
            }
            Vector3 at = nearAt[i];
            if (float.IsNaN(at.y)) continue;
            float heat = Heat(nearNoise[i], at, reach, glow);
            if (heat <= 0f) continue;
            nearHeat[i] = heat;
            float edge = Mathf.Clamp01((half - Mathf.Max(Mathf.Abs(at.x - eye.x), Mathf.Abs(at.z - eye.z))) / (Cell * 3f));
            float fade = edge * Mathf.Clamp01((NearRange - (at - eye).magnitude) / 800f);
            if (fade <= 0f) continue;
            float flick = .4f + .6f * (flicker.GetNoise(at.x * .03f, at.z * .03f, time * .9f) * .5f + .5f);
            float jitter = Sa74Firestorm.Hash(Key(cx, cz) + 3u);
            embers[n++] = Particle(at, nearTilt[i], (5f + 13f * heat) * (.8f + .4f * jitter),
                EmberColor(heat * glow, heat * glow * flick * gain * fade), (uint)i);
        }
        return n;
    }

    private int FarEmbers(Vector3 eye, float reach, float glow, float gain, float time, int n)
    {
        for (int i = 0; i < farReady; i++)
        {
            farHeat[i] = 0f;
            Vector3 at = farAt[i];
            if (float.IsNaN(at.y)) continue;
            float heat = Heat(farNoise[i], at, reach, glow);
            if (heat <= 0f) continue;
            farHeat[i] = heat;
            // The near ring takes over close to the camera.
            float fade = Mathf.Clamp01(((at - eye).magnitude - 600f) / 1500f);
            if (fade <= 0f) continue;
            float flick = .7f + .3f * (flicker.GetNoise(at.x * .002f, at.z * .002f, time * .25f) * .5f + .5f);
            float size = (300f + 400f * heat) * (.8f + .4f * Sa74Firestorm.Hash((uint)i * 2654435761u));
            embers[n++] = Particle(at, farTilt[i], size, EmberColor(heat * glow * .7f, heat * glow * flick * gain * fade * .45f), (uint)(Near + i));
        }
        return n;
    }

    private int Smoke(float age, float glow, float day, float light, Vector3 wind)
    {
        int n = 0;
        float strength = Mathf.Min(1f, glow * 1.5f);
        for (int i = 0; i < Wisps; i++)
        {
            bool near = i < NearWisps;
            float period = near ? 36f : 70f;
            float clock = age + Sa74Firestorm.Hash((uint)i * 2654435761u + 11u) * period;
            int cycle = Mathf.FloorToInt(clock / period);
            float life = clock - cycle * period;
            // Re-pick an idle wisp early in its cycle: at Build and on entering the ring the cells are not cast yet.
            if (cycle != wispCycle[i] || (wispHeat[i] <= 0f && life < period * .15f)) { wispCycle[i] = cycle; PickSource(i, near, cycle); }
            float heat = wispHeat[i];
            if (heat <= 0f) continue;
            float tau = life / period, envelope = Mathf.Sin(Mathf.PI * tau);
            float alpha = envelope * envelope * (near ? .13f : .16f) * heat * strength;
            if (alpha < .004f) continue;
            float seed = i * 13.37f + cycle * 3.1f;
            var drift = new Vector3(flicker.GetNoise(seed, life * .03f, 0f), 0f, flicker.GetNoise(0f, seed, life * .03f)) * (near ? 18f : 60f);
            Vector3 at = wispFrom[i] + wind * (life * .85f) + drift + Vector3.up * (life * (near ? 1.6f + 1.4f * heat : 3.5f));
            float warm = (1f - tau) * (1f - tau) * glow * (1f - day) * .5f; // ember underglow at night
            float soot = light * (near ? 1f : .5f); // the far columns are whole blocks burning: black smoke
            wisps[n++] = new ParticleSystem.Particle
            {
                position = at,
                rotation = Sa74Firestorm.Hash((uint)i + 97u) * 360f + life * 4f,
                startSize = near ? 14f + 55f * tau : 110f + 420f * tau,
                startColor = new Color(.42f * soot + .3f * warm, .40f * soot + .12f * warm, .38f * soot + .04f * warm, alpha),
                startLifetime = 10000f, remainingLifetime = 10000f, randomSeed = (uint)i * 7919u + 3u
            };
        }
        return n;
    }

    // Fire as additive licks rising on a fixed clock: no emission, the whole life of a lick is a function of time.
    // Near cells burn at wreckage scale; the far points are whole blocks alight, readable from altitude.
    private int Fire(Vector3 eye, float burn, Vector3 wind, float time)
    {
        int n = 0;
        if (burn <= .01f) return 0;
        for (int i = 0; i < Near + farReady && n <= Flames - Licks; i++)
        {
            bool near = i < Near;
            float heat = near ? nearHeat[i] : farHeat[i - Near];
            if (heat < .25f) continue;
            Vector3 at = near ? nearAt[i] : farAt[i - Near];
            float range = (at - eye).magnitude;
            float fade = near ? Mathf.Clamp01((Side * Cell * .5f - range) / (Cell * 3f)) : Mathf.Clamp01((range - 600f) / 1500f);
            if (fade <= 0f) continue;
            float tall = near ? 5f + 11f * heat : 35f + 70f * heat;
            for (int k = 0; k < Licks; k++)
            {
                uint key = unchecked((uint)i * 2654435761u + (uint)k * 40503u + 5u);
                float clock = time / ((near ? .9f : 2.2f) * (.75f + .5f * Sa74Firestorm.Hash(key))) + Sa74Firestorm.Hash(key + 1u);
                float tau = clock - Mathf.Floor(clock);
                float envelope = tau < .15f ? tau / .15f : 1f - (tau - .15f) / .85f;
                var spread = new Vector3(Sa74Firestorm.Hash(key + 2u) - .5f, 0f, Sa74Firestorm.Hash(key + 3u) - .5f);
                flames[n++] = new ParticleSystem.Particle
                {
                    position = at + spread * (tall * 1.2f) + Vector3.up * (tall * (.2f + tau)) + wind * (tau * tall * .04f),
                    rotation = Sa74Firestorm.Hash(key + 4u) * 360f + tau * 40f,
                    startSize = tall * (1.2f - .7f * tau),
                    startColor = new Color(1f, Mathf.Lerp(.72f, .16f, tau), Mathf.Lerp(.30f, .02f, tau), envelope * heat * burn * fade * .55f),
                    startLifetime = 10000f, remainingLifetime = 10000f, randomSeed = key
                };
            }
        }
        return n;
    }

    // Each wisp cycle rises from a hot patch of the current frame; a cold pick leaves the wisp idle for that cycle.
    private void PickSource(int i, bool near, int cycle)
    {
        wispHeat[i] = 0f;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            float pick = Sa74Firestorm.Hash(unchecked((uint)i * 73856093u ^ (uint)cycle * 19349663u ^ (uint)attempt * 83492791u));
            int j = (int)(pick * ((near ? Near : Far) - 1));
            float heat = near ? nearHeat[j] : farHeat[j];
            if (heat < .45f) continue;
            wispFrom[i] = near ? nearAt[j] : farAt[j];
            wispHeat[i] = heat;
            return;
        }
    }

    private void CastFar()
    {
        for (int casts = 0; farReady < Far && casts < 30; casts++, farReady++)
        {
            int i = farReady;
            uint key = unchecked(site.Id * 7919u + (uint)i * 104729u + 31u);
            float distance = Mathf.Sqrt((i + Sa74Firestorm.Hash(key)) / Far) * zone;
            float angle = i * 2.39996323f + Sa74Firestorm.Hash(key + 7u);
            float x = centre.x + Mathf.Cos(angle) * distance, z = centre.z + Mathf.Sin(angle) * distance;
            Ground(x, z, key, 4f, out farAt[i], out farTilt[i]);
            farNoise[i] = patches.GetNoise(x, z);
        }
    }

    // Datum-local ground point lifted along the normal, plus a flat-on-terrain particle rotation; NaN y on water or no hit.
    private static void Ground(float x, float z, uint key, float lift, out Vector3 at, out Vector3 tilt)
    {
        Transform datum = Datum.origin;
        Vector3 above = datum.TransformPoint(new Vector3(x, 0f, z));
        above.y += 20000f;
        if (!Physics.Raycast(above, Vector3.down, out RaycastHit hit, 45000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) ||
            hit.point.y <= Datum.LocalSeaY + 1f)
        {
            at = new Vector3(x, float.NaN, z); tilt = Vector3.zero;
            return;
        }
        Vector3 normal = datum.InverseTransformDirection(hit.normal);
        at = datum.InverseTransformPoint(hit.point) + normal * lift;
        tilt = (Quaternion.FromToRotation(Vector3.forward, normal) * Quaternion.Euler(0f, 0f, Sa74Firestorm.Hash(key + 2u) * 360f)).eulerAngles;
    }

    private static ParticleSystem.Particle Particle(Vector3 at, Vector3 tilt, float size, Color color, uint seed) => new ParticleSystem.Particle
    {
        position = at, rotation3D = tilt, startSize = size, startColor = color,
        startLifetime = 10000f, remainingLifetime = 10000f, randomSeed = seed * 104729u + 74u
    };

    private static Color EmberColor(float hot, float alpha) =>
        new Color(Mathf.Lerp(.55f, 1f, hot), Mathf.Lerp(.06f, .42f, hot * hot), Mathf.Lerp(.02f, .1f, hot * hot), Mathf.Min(.55f, alpha));

    private static uint Key(int cx, int cz) => unchecked((uint)cx * 73856093u ^ (uint)cz * 19349663u);

    private static int Mod(int a, int n) { int m = a % n; return m < 0 ? m + n : m; }

    private bool Build()
    {
        Material glowSource = GlowFx.Glow, smokeSource = SmokeFx.Puff;
        if (glowSource == null || smokeSource == null) return false;
        Teardown(); // a root destroyed from outside leaves materials and caches behind
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        MapSettings map = level != null ? level.LoadedMapSettings : null;
        Vector2 span = map != null ? map.MapSize : TheaterFrame.Resolve();
        maxReach = Sa74Firestorm.Reach(span.x, span.y);
        zone = Sa74Burn.EffectiveRadius(maxReach, Sa74Fallout.ShockRadius, site.GroundClearance);
        centre = Datum.origin.InverseTransformPoint(site.Position.ToLocalPosition());

        int seed = unchecked((int)site.Id * 7919 + 74);
        patches.SetSeed(seed);
        patches.SetNoiseType(FastNoiseLite.NoiseType.OpenSimplex2);
        patches.SetFractalType(FastNoiseLite.FractalType.FBm);
        patches.SetFractalOctaves(3);
        patches.SetFrequency(1f / 900f);
        flicker.SetSeed(seed + 1);
        flicker.SetNoiseType(FastNoiseLite.NoiseType.OpenSimplex2);
        flicker.SetFrequency(1f);

        root = new GameObject("SA-74N ground embers / " + site.Id);
        root.transform.SetParent(Datum.origin, false);
        emberTexture = NoiseTexture("SA-74N ember patch", seed + 2, .09f, 4f);
        smokeTexture = NoiseTexture("SA-74N smoke wisp", seed + 3, .05f, 2.5f);
        emberSystem = CreateSystem("embers", glowSource, emberTexture, Embers, true, out emberMaterial, out emberRenderer);
        smokeSystem = CreateSystem("smoke", smokeSource, smokeTexture, Wisps, false, out smokeMaterial, out smokeRenderer);
        flameSystem = CreateSystem("flames", glowSource, emberTexture, Flames, false, out flameMaterial, out flameRenderer);
        return true;
    }

    private ParticleSystem CreateSystem(string name, Material source, Texture2D texture, int capacity, bool flat,
        out Material material, out ParticleSystemRenderer renderer)
    {
        var host = new GameObject(name);
        host.transform.SetParent(root.transform, false);
        ParticleSystem system = host.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = system.main;
        main.loop = true; main.playOnAwake = false; main.startLifetime = 10000f; main.startSpeed = 0f;
        main.maxParticles = capacity; main.startRotation3D = flat;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom; main.customSimulationSpace = Datum.origin;
        var shape = system.shape; shape.enabled = false;
        var emission = system.emission; emission.enabled = false;
        material = new Material(source) { name = "SA-74N ground " + name };
        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
        if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
        renderer = host.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
        // Embers lie flat on the terrain (rotation3D from the ground normal); smoke faces the camera.
        renderer.alignment = flat ? ParticleSystemRenderSpace.World : ParticleSystemRenderSpace.View;
        renderer.sortMode = flat ? ParticleSystemSortMode.None : ParticleSystemSortMode.Distance;
        renderer.maxParticleSize = flat ? 1f : .6f;
        system.Play();
        return system;
    }

    // Soft radial falloff broken up by fractal noise: mottled embers, ragged wisps.
    private static Texture2D NoiseTexture(string name, int seed, float frequency, float softness)
    {
        const int side = 64;
        var noise = new FastNoiseLite(seed);
        noise.SetNoiseType(FastNoiseLite.NoiseType.OpenSimplex2);
        noise.SetFractalType(FastNoiseLite.FractalType.FBm);
        noise.SetFractalOctaves(4);
        noise.SetFrequency(frequency);
        var texture = new Texture2D(side, side, TextureFormat.RGBA32, true)
        { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
        var pixels = new Color[side * side];
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                float u = (x + .5f) / side * 2f - 1f, v = (y + .5f) / side * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float n = noise.GetNoise(x, y) * .5f + .5f;
                float falloff = Mathf.Exp(-r * r * softness) * (1f - Mathf.SmoothStep(.75f, 1f, r));
                pixels[y * side + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(falloff * (.3f + .9f * n * n)));
            }
        texture.SetPixels(pixels);
        texture.Apply(true, true);
        return texture;
    }

    private void Teardown()
    {
        if (root != null) Destroy(root);
        if (emberMaterial != null) Destroy(emberMaterial);
        if (smokeMaterial != null) Destroy(smokeMaterial);
        if (flameMaterial != null) Destroy(flameMaterial);
        if (emberTexture != null) Destroy(emberTexture);
        if (smokeTexture != null) Destroy(smokeTexture);
        root = null; emberSystem = smokeSystem = flameSystem = null; emberRenderer = smokeRenderer = flameRenderer = null;
        emberMaterial = smokeMaterial = flameMaterial = null; emberTexture = smokeTexture = null;
        farReady = 0;
        Array.Fill(cellX, Unset); Array.Fill(cellZ, Unset); Array.Fill(wispCycle, Unset);
        Array.Clear(nearHeat, 0, Near); Array.Clear(farHeat, 0, Far); Array.Clear(wispHeat, 0, Wisps);
    }

    private void Clear() { Teardown(); site = null; }

    private void OnDestroy() => Clear();
}

[DefaultExecutionOrder(1950)]
internal sealed class Sa74BlastAudio : MonoBehaviour, ISceneService
{
    private const int MaximumVoices = 3, MaximumPending = 32;
    private const float MaximumDistance = 160000f;
    private static readonly float MaximumArrivalAge = ArrivalSeconds(MaximumDistance) + 2f;
    private static Sa74BlastAudio instance;
    private readonly AudioSource[] sources = new AudioSource[MaximumVoices];
    private readonly AudioLowPassFilter[] filters = new AudioLowPassFilter[MaximumVoices];
    private readonly HashSet<uint> seen = new HashSet<uint>();
    private readonly List<Arrival> arrivals = new List<Arrival>();
    private GameObject audioRoot;
    private AudioClip clip;
    private bool audioFailed;
    private uint epoch;

    private sealed class Arrival
    {
        internal Sa74Fallout.Site Site;
        internal float LastAge;
        internal int Voice = -1;
        internal bool Resolved;
    }

    internal static bool Ready => instance != null && instance.clip != null;
    internal static bool OwnsNativeAudio => Ready;
    private void Awake()
    {
        instance = this;
        epoch = Sa74Fallout.Epoch;
        if (Application.isBatchMode) return;
        EnsureAudio();
    }

    internal static void Observe(Sa74Fallout.Site site, bool fresh)
    {
        Sa74BlastAudio owner = instance;
        if (owner == null || Application.isBatchMode || site == null) return;
        if (owner.epoch != Sa74Fallout.Epoch) owner.ResetForScene();
        if (!owner.seen.Add(site.Id)) return;
        float age = Mathf.Max(0f, Time.time - site.Started);
        if (!fresh || age > 2f || owner.audioFailed) { return; }
        owner.arrivals.RemoveAll(a => a.Resolved && a.Voice < 0);
        if (owner.arrivals.Count >= MaximumPending) { return; }
        owner.arrivals.Add(new Arrival { Site = site, LastAge = age });
    }

    internal static float ArrivalSeconds(float distance) => Sa74BlastShape.ArrivalSeconds(distance);

    private void EnsureAudio()
    {
        if (clip != null || audioFailed) return;
        clip = SfxClips.Get("sa74-blast");
        if (clip == null) { audioFailed = true; return; }
        audioRoot = new GameObject("SA-74N pressure arrival voices");
        audioRoot.transform.SetParent(transform, false);
        for (int i = 0; i < MaximumVoices; i++)
        {
            var voice = new GameObject("PressureVoice" + i);
            voice.transform.SetParent(audioRoot.transform, false);
            AudioSource source = sources[i] = voice.AddComponent<AudioSource>();
            source.clip = clip; source.playOnAwake = source.loop = false;
            source.spatialBlend = source.dopplerLevel = source.reverbZoneMix = 0f;
            source.priority = 20; source.volume = 0f;
            filters[i] = voice.AddComponent<AudioLowPassFilter>();
        }
    }

    private void LateUpdate()
    {
        if (Application.isBatchMode) return;
        EnsureAudio();
        if (epoch != Sa74Fallout.Epoch || (!Sa74Fallout.Active && (arrivals.Count != 0 || seen.Count != 0))) ResetForScene();
        if (arrivals.Count == 0) return;
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Camera camera = cameras != null ? cameras.mainCamera : null;
        if (camera == null) camera = Camera.main;
        if (camera == null) return;
        bool cockpit = cameras != null && cameras.currentState == cameras.cockpitState;
        SoundManager sound = SoundManager.i;
        var mixer = sound != null ? sound.EffectsMixer : null;
        foreach (Arrival arrival in arrivals)
        {
            if (arrival.Resolved && arrival.Voice < 0) continue;
            float age = Mathf.Max(0f, Time.time - arrival.Site.Started);
            if (arrival.Voice < 0 && age > MaximumArrivalAge)
            {
                arrival.Resolved = true;
                continue;
            }
            float delta = age - arrival.LastAge;
            arrival.LastAge = age;

            if (delta < -.15f || delta > Mathf.Max(.75f, Time.deltaTime * 2f + .15f))
            {
                if (arrival.Voice >= 0) sources[arrival.Voice].Stop();
                arrival.Voice = -1; arrival.Resolved = true;
                continue;
            }
            Vector3 direction = arrival.Site.Position.ToLocalPosition() - camera.transform.position;
            float distance = direction.magnitude;
            float gain = 1f / Mathf.Sqrt(1f + distance * distance / (100000f * 100000f));
            if (cockpit) gain *= .8f;
            if (arrival.Voice >= 0)
            {
                if (!sources[arrival.Voice].isPlaying) { arrival.Voice = -1; continue; }
                // Seconds of wind follow the front: one kick decayed before the roar did.
                float rumble = gain * Mathf.Exp(-sources[arrival.Voice].time / 3f) * Time.deltaTime;
                if (cameras != null) cameras.ShakeCamera(4f * rumble, 1.5f * rumble);
            }
            else
            {
                if (age < ArrivalSeconds(distance) || clip == null || mixer == null) continue;
                if (distance > MaximumDistance) { arrival.Resolved = true; continue; }
                int free = -1;
                for (int i = 0; i < MaximumVoices && free < 0; i++) if (!sources[i].isPlaying) free = i;
                arrival.Resolved = true;

                if (free < 0) { continue; }
                arrival.Voice = free;
                if (cameras != null) cameras.ShakeCamera(1.2f * gain, .15f * gain);
            }
            AudioSource source = sources[arrival.Voice];
            source.outputAudioMixerGroup = mixer;
            source.volume = gain;
            source.panStereo = distance > 1f ? Mathf.Clamp(Vector3.Dot(camera.transform.right, direction / distance) * .45f, -.45f, .45f) : 0f;
            filters[arrival.Voice].cutoffFrequency = Mathf.Min(cockpit ? 2600f : 9000f, 9000f / (1f + distance / 18000f));
            if (!source.isPlaying) source.Play();
        }
    }

    public void ResetForScene()
    {
        foreach (AudioSource source in sources) if (source != null) source.Stop();
        arrivals.Clear(); seen.Clear(); epoch = Sa74Fallout.Epoch;
    }
    private void OnDestroy()
    {
        ResetForScene();
        if (audioRoot != null) Destroy(audioRoot);
        if (instance == this) instance = null;
    }
}
