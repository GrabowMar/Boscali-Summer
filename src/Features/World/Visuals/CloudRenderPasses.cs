using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Features.World.Visuals;

internal sealed class WeatherCloudPass : ScriptableRenderPass, IDisposable
{
    private readonly CloudLowRes targets = new CloudLowRes();
    private Material march, composite;
    private Camera camera;
    private Renderer volume;
    private Action<Camera, Matrix4x4, Matrix4x4, CommandBuffer> beforeRender;
    private bool reduced;
    internal bool Temporal = true;
    private bool hooked;
    private static Camera resolvedCamera;
    private static int resolvedFrame = -1;

    internal static bool HasResolved(Camera view) => resolvedCamera == view && resolvedFrame == Time.frameCount;
    internal int ExecutedFrame { get; private set; } = -1;
    internal int Height => targets.Height;
    internal int Width => targets.Width;
    internal long TargetBytes => targets.TargetBytes;
    internal static bool IsWeatherExcluded(Camera view) => WeatherState.IsCameraExcluded(view);

    internal WeatherCloudPass()
    {
        renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingTransparents - 2);
        ConfigureInput(ScriptableRenderPassInput.Depth);
    }

    internal void Bind(Camera target, Renderer volumeRenderer, Material marchMaterial, Material compositeMaterial,
        bool halfResolution, Action<Camera, Matrix4x4, Matrix4x4, CommandBuffer> onRender)
    {
        if (camera != target || reduced != halfResolution)
        {
            targets.Dispose();
            ExecutedFrame = -1;
        }
        camera = target;
        volume = volumeRenderer;
        march = marchMaterial;
        composite = compositeMaterial;
        reduced = halfResolution;
        beforeRender = onRender;
        if (!hooked && target != null)
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            hooked = true;
        }
    }

    private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
    {
        if (rendering == null)
        {
            Shader.SetGlobalFloat(CloudLowRes.CoverFrameId, 0f);
            resolvedCamera = null; resolvedFrame = -1;
            return;
        }
        UniversalAdditionalCameraData data = rendering.GetUniversalAdditionalCameraData();
        bool isOverlay = data != null && data.renderType == CameraRenderType.Overlay;
        if (!isOverlay)
        {
            Shader.SetGlobalFloat(CloudLowRes.CoverFrameId, 0f);
            resolvedCamera = null; resolvedFrame = -1;
        }
        bool excluded = IsWeatherExcluded(rendering);
        if (volume != null) volume.forceRenderingOff = rendering != camera || excluded;
        if (rendering != camera) return;
        if (excluded) { ExecutedFrame = -1; return; }
        if (!reduced) { beforeRender?.Invoke(rendering, rendering.worldToCameraMatrix, rendering.projectionMatrix, null); return; }

        if (volume != null) volume.transform.position = rendering.worldToCameraMatrix.inverse.GetColumn(3);
        if (march == null || composite == null) return;
        if (data == null || data.renderType != CameraRenderType.Base || data.scriptableRenderer == null) return;
        data.scriptableRenderer.EnqueuePass(this);
    }

    public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
    {
        if (march == null || composite == null || renderingData.cameraData.camera != camera) return;
        if (IsWeatherExcluded(camera))
        {
            if (volume != null) volume.forceRenderingOff = true;
            ExecutedFrame = -1;
            return;
        }
        RenderTextureDescriptor screen = renderingData.cameraData.cameraTargetDescriptor;
        if (!targets.Ensure(screen.width, screen.height)) { ExecutedFrame = -1; return; }

        CommandBuffer cmd = CommandBufferPool.Get("Boscali Clouds");
        try
        {
            cmd.DisableScissorRect();
            beforeRender?.Invoke(camera, camera.worldToCameraMatrix, renderingData.cameraData.GetProjectionMatrix(), cmd);
            targets.Record(cmd, march, composite, Temporal);

            ScriptableRenderer renderer = renderingData.cameraData.renderer;
            cmd.SetRenderTarget(renderer.cameraColorTargetHandle, renderer.cameraDepthTargetHandle);
            cmd.SetViewport(new Rect(0f, 0f, screen.width, screen.height));
            context.ExecuteCommandBuffer(cmd);
            ExecutedFrame = Time.frameCount;
            resolvedCamera = camera; resolvedFrame = Time.frameCount;
        }
        finally { CommandBufferPool.Release(cmd); }
    }

    public void Dispose()
    {
        if (ReferenceEquals(resolvedCamera, camera)) { resolvedCamera = null; resolvedFrame = -1; }
        Shader.SetGlobalFloat(CloudLowRes.CoverFrameId, 0f);
        if (hooked) RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        hooked = false;
        if (volume != null) volume.forceRenderingOff = false;
        camera = null;
        volume = null;
        beforeRender = null;
        march = composite = null;
        targets.Dispose();
        ExecutedFrame = -1;
    }
}

internal sealed class CloudProbePass : ScriptableRenderPass, IDisposable
{
    private static readonly int SizeId = Shader.PropertyToID("_CloudLowResSize");
    private static readonly int CheckerOnId = Shader.PropertyToID("_CloudCheckerOn");
    private static readonly int FrustumId = Shader.PropertyToID("_CloudFrustum");
    private static readonly int CameraPosId = Shader.PropertyToID("_CloudCameraPos");
    private static readonly int ForwardId = Shader.PropertyToID("_CloudCameraForward");
    private static readonly int StepsId = Shader.PropertyToID("_CloudSteps");
    private static readonly int FarStepsId = Shader.PropertyToID("_CloudFarSteps");

    private Material source, probe;
    private readonly MaterialPropertyBlock probeBlock = new MaterialPropertyBlock();
    private int passIndex = -1, copiedFrame = -1;
    private bool hooked;

    private static bool Wanted(Camera camera) => !WeatherCloudPass.IsWeatherExcluded(camera) &&
        (camera.cameraType == CameraType.Reflection || FeedCamera.IsLens(camera));

    internal CloudProbePass()
    {
        renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
        ConfigureInput(ScriptableRenderPassInput.Depth);
    }

    internal void Bind(Material march)
    {
        source = march;
        if (!hooked && march != null)
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            hooked = true;
        }
    }

    private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
    {
        if (source == null || rendering == null || !Wanted(rendering)) return;
        if (probe == null || probe.shader != source.shader)
        {
            if (probe != null) UnityEngine.Object.Destroy(probe);
            probe = new Material(source) { hideFlags = HideFlags.HideAndDontSave };
            passIndex = probe.FindPass("CloudProbe");
        }
        if (passIndex < 0) return;
        ScriptableRenderer renderer = rendering.TryGetComponent(out UniversalAdditionalCameraData data) ? data.scriptableRenderer : UniversalRenderPipeline.asset != null ? UniversalRenderPipeline.asset.scriptableRenderer : null;
        renderer?.EnqueuePass(this);
    }

    public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
    {
        Camera camera = renderingData.cameraData.camera;
        if (source == null || probe == null || passIndex < 0 || !Wanted(camera)) return;
        if (copiedFrame != Time.frameCount)
        {
            copiedFrame = Time.frameCount;
            probe.CopyPropertiesFromMaterial(source);
            probe.SetFloat(CheckerOnId, 0f);
            probe.SetFloat(StepsId, source.GetFloat(StepsId) * 0.5f);
            probe.SetFloat(FarStepsId, source.GetFloat(FarStepsId) * 0.5f);
        }
        RenderTextureDescriptor face = renderingData.cameraData.cameraTargetDescriptor;
        Matrix4x4 inverseView = camera.worldToCameraMatrix.inverse;
        probeBlock.SetVector(SizeId, new Vector4(face.width, face.height, 1f / face.width, 1f / face.height));
        probeBlock.SetVector(ForwardId, inverseView.MultiplyVector(Vector3.back).normalized);
        CommandBuffer cmd = CommandBufferPool.Get("Boscali Cloud Probe");
        try
        {
            cmd.SetGlobalMatrix(FrustumId, VolumeFrustum.Rays(inverseView, renderingData.cameraData.GetProjectionMatrix().inverse));
            cmd.SetGlobalVector(CameraPosId, inverseView.GetColumn(3));
            cmd.DrawProcedural(Matrix4x4.identity, probe, passIndex, MeshTopology.Triangles, 3, 1, probeBlock);
            context.ExecuteCommandBuffer(cmd);
        }
        finally { CommandBufferPool.Release(cmd); }
    }

    public void Dispose()
    {
        if (hooked) RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        hooked = false;
        source = null;
        if (probe != null) UnityEngine.Object.Destroy(probe);
        probe = null;
        passIndex = -1;
    }
}

internal sealed class CloudDressing
{
    private CloudLayer layer;
    private LevelInfo owner;
    private ParticleSystem system;
    private LevelInfo observedOwner;
    private ParticleSystem flyThrough;
    private readonly Renderer[] hiddenRenderers = new Renderer[5];
    private readonly bool[] rendererWasEnabled = new bool[5];
    private CloudLayer hiddenLayer;
    private LevelInfo hiddenOwner;
    private Behaviour hiddenLightning;
    private Light hiddenFlash;
    private bool nativeHidden, layerWasEnabled, lightningWasEnabled;
    private float sizeMin, sizeMax, mapScale, thickness;
    private float writtenSizeMin, writtenSizeMax, writtenMapScale, writtenThickness;
    private int particleLimit;
    private bool applied;

    internal bool Applied => applied;

    internal void Apply(LevelInfo level, float cellCore)
    {
        if (applied && owner == level && layer != null)
        {
            UpdateShape(cellCore);
            return;
        }
        Restore();
        if (level == null) return;

        layer = level.cloudLayer;
        if (layer == null) return;
        system = layer.cloudSystem;
        if (system == null) { layer = null; return; }

        sizeMin = layer.cloudSizeMin;
        sizeMax = layer.cloudSizeMax;
        mapScale = layer.densityMapScale;
        thickness = layer.layerThickness;
        particleLimit = layer.maxParticles;
        if (sizeMin <= 0f || sizeMax < sizeMin || mapScale <= 0f || thickness <= 0f || particleLimit <= 0)
        {
            layer = null;
            system = null;
            return;
        }

        UpdateShape(cellCore);
        layer.maxParticles = Mathf.Max(1, Mathf.RoundToInt(particleLimit * 0.6f));
        owner = level;
        applied = true;

        var main = system.main;
        main.maxParticles = ScaledLimit(layer.maxParticles);
    }

    internal void Restore()
    {
        SetNativeHidden(null, false);
        if (!applied) return;
        applied = false;
        if (layer != null)
        {
            RestoreFloat(ref layer.cloudSizeMin, writtenSizeMin, sizeMin);
            RestoreFloat(ref layer.cloudSizeMax, writtenSizeMax, sizeMax);
            RestoreFloat(ref layer.densityMapScale, writtenMapScale, mapScale);
            RestoreFloat(ref layer.layerThickness, writtenThickness, thickness);
            int reduced = Mathf.Max(1, Mathf.RoundToInt(particleLimit * 0.6f));
            if (layer.maxParticles == reduced)
            {
                layer.maxParticles = particleLimit;
                if (system != null)
                {
                    var main = system.main;
                    if (main.maxParticles == ScaledLimit(reduced))
                        main.maxParticles = ScaledLimit(particleLimit);
                }
            }
        }
        layer = null;
        owner = null;
        system = null;
        writtenSizeMin = writtenSizeMax = writtenMapScale = writtenThickness = 0f;
    }

    internal bool NativeHidden => nativeHidden && hiddenLayer != null;

    internal void SetNativeHidden(LevelInfo level, bool hidden)
    {
        if (nativeHidden && (!hidden || hiddenOwner != level || hiddenLayer == null))
            RestoreNativeVisibility();
        if (!hidden || level == null) return;
        if (!nativeHidden)
        {
            hiddenLayer = level.cloudLayer;
            if (hiddenLayer == null) return;
            hiddenOwner = level;
            layerWasEnabled = hiddenLayer.enabled;
            RememberRenderer(0, ParticleRenderer(hiddenLayer.cloudSystem));
            RememberRenderer(1, ParticleRenderer(hiddenLayer.distantCloudSystem));
            RememberRenderer(2, ParticleRenderer(hiddenLayer.flyThroughSystem));
            RememberRenderer(3, hiddenLayer.cloudRenderer);
            Lightning lightning = hiddenLayer.lightning;
            hiddenLightning = lightning;
            if (lightning != null)
            {
                lightningWasEnabled = lightning.enabled;
                RememberRenderer(4, ParticleRenderer(lightning.lightningSystem));
                hiddenFlash = lightning.flashLight;
            }
            nativeHidden = true;
        }

        hiddenLayer.enabled = false;
        Vector3 position = hiddenLayer.transform.position;
        position.y = Datum.LocalSeaY + level.cloudHeight;
        hiddenLayer.transform.position = position;
        for (int i = 0; i < hiddenRenderers.Length; i++)
            if (hiddenRenderers[i] != null) hiddenRenderers[i].enabled = false;

        if (hiddenLightning != null) hiddenLightning.enabled = false;
        if (hiddenFlash != null) hiddenFlash.enabled = false;
    }

    private void RememberRenderer(int index, Renderer renderer)
    {
        hiddenRenderers[index] = renderer;
        rendererWasEnabled[index] = renderer != null && renderer.enabled;
    }

    private static Renderer ParticleRenderer(ParticleSystem particles)
        => particles != null ? particles.GetComponent<ParticleSystemRenderer>() : null;

    private void RestoreNativeVisibility()
    {
        for (int i = 0; i < hiddenRenderers.Length; i++)
        {
            if (hiddenRenderers[i] != null) hiddenRenderers[i].enabled = rendererWasEnabled[i];
            hiddenRenderers[i] = null;
        }

        if (hiddenLightning != null) hiddenLightning.enabled = lightningWasEnabled;
        if (hiddenLayer != null) hiddenLayer.enabled = layerWasEnabled;
        hiddenLayer = null;
        hiddenOwner = null;
        hiddenLightning = null;
        hiddenFlash = null;
        nativeHidden = false;
    }

    internal bool InCloud(LevelInfo level)
    {
        if (level == null) return false;
        if (observedOwner != level || flyThrough == null)
        {
            observedOwner = level;
            CloudLayer observed = level.cloudLayer;
            flyThrough = observed != null ? observed.flyThroughSystem : null;
        }
        return flyThrough != null && flyThrough.isPlaying;
    }

    private void UpdateShape(float cellCore)
    {
        float core = Mathf.Clamp01(cellCore);
        WriteFloat(ref layer.cloudSizeMin, ref writtenSizeMin, sizeMin * (1.8f + 0.4f * core));
        WriteFloat(ref layer.cloudSizeMax, ref writtenSizeMax, sizeMax * (1.8f + 0.7f * core));
        WriteFloat(ref layer.densityMapScale, ref writtenMapScale, mapScale * 1.65f);
        WriteFloat(ref layer.layerThickness, ref writtenThickness, thickness * (1.35f + 0.55f * core));
    }

    private static void WriteFloat(ref float field, ref float written, float value)
    {
        if (Mathf.Abs(written - value) < 0.01f) return;
        field = value;
        written = value;
    }

    private static void RestoreFloat(ref float field, float written, float original)
    {
        if (Mathf.Approximately(field, written)) field = original;
    }

    private static int ScaledLimit(int limit) => Mathf.Max(1,
        (int)(limit * Mathf.Sqrt(Mathf.Clamp(PlayerSettings.graphics.CloudDetail, 0.1f, 1f))));
}
