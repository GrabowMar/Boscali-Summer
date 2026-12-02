using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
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
            if (ModuleServices.TryGet(out ICloudVolumeView clouds)) clouds.GetNoise(out _);
            RenderPipelineManager.beginCameraRendering += BeginCamera;
        }

        internal static Shader BlastShader() { LoadShader(); return shader; }
        private static void LoadShader()
        {
            if (!loaded)
            {
                loaded = true;
                AssetBundle bundle = ModAssets.Bundle(Resource, 4 * 1024 * 1024);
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
                if (!ModuleServices.TryGet(out ICloudVolumeView clouds)) return false;
                byte[] data = clouds.GetNoise(out int size);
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
                (ModuleServices.TryGet(out IWeatherCameraExclusion exclusion) && exclusion.Contains(camera))) return;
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
            if (!ModuleServices.TryGet(out ICloudVolumeView clouds) || !clouds.TryGetLight(out CloudLight light))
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
                    deferComposite = ModuleServices.TryGet(out ICloudVolumeView clouds) && clouds.HasResolved(camera);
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
}
