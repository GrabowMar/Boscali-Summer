using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.PostFx;

/// <summary>
/// Render pass that recolours the world camera's image for white phosphor night vision, paints the heat glow and measures
/// scene brightness for the automatic gain.
/// </summary>
internal sealed class NvgPass : ScriptableRenderPass, ICommandBufferPass, IDisposable
{
    internal struct HotRenderer { public Renderer Renderer; public int Submeshes; public float Heat, Size; }

    private const int MeterSize = 16;
    private const float MeterInterval = 0.1f;
    private const int MaxDraws = 600;

    private Material phosphor, heat;
    private Camera camera;
    private RenderTexture meter;
    private RenderTextureDescriptor cameraTarget;
    private readonly AsyncReadbackTickets meterTickets;
    private bool hooked, pending;
    private int meterGeneration;
    private float nextMeter;

    internal readonly List<HotRenderer> Hot = new List<HotRenderer>(256);
    internal bool Active, DrawHeat;
    internal Color Tint, HeatColor;
    internal Vector2 Noise;
    internal float Exposure = 1f;

    internal float Mean { get; private set; }
    internal float Peak { get; private set; }
    internal bool Metered { get; private set; }
    internal int ExecutedFrame { get; private set; } = -1;

    internal NvgPass()
    {
        meterTickets = new AsyncReadbackTickets(OnMeter);
        renderPassEvent = RenderPassEvent.AfterRenderingTransparents;
        requiresIntermediateTexture = true;
    }

    internal void Bind(Camera target, Material phosphorMaterial, Material heatMaterial)
    {
        camera = target;
        phosphor = phosphorMaterial;
        heat = heatMaterial;
        if (!hooked)
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            hooked = true;
        }
    }

    private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
    {
        if (!Active || rendering == null || rendering != camera || phosphor == null) return;
        UniversalAdditionalCameraData data = rendering.GetUniversalAdditionalCameraData();
        if (data == null || data.renderType != CameraRenderType.Base || data.scriptableRenderer == null) return;
        data.scriptableRenderer.EnqueuePass(this);
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
        if (phosphor == null || cameraData.camera != camera) return;
        cameraTarget = cameraData.cameraTargetDescriptor;
        UnsafeFxPass.Record(renderGraph, frameData, "Boscali Night Vision", this);
    }

    void ICommandBufferPass.Draw(CommandBuffer cmd, RTHandle color, RTHandle depth)
    {
        RenderTextureDescriptor frame = cameraTarget;
        frame.depthBufferBits = 0;
        frame.msaaSamples = 1;
        frame.useMipMap = true;
        frame.autoGenerateMips = false;
        bool meterNow = !pending && Time.unscaledTime >= nextMeter && EnsureMeter();

        cmd.GetTemporaryRT(ShaderIds.BoscaliNvgFrame, frame, FilterMode.Bilinear);
        cmd.Blit(color, ShaderIds.BoscaliNvgFrame);
        cmd.GenerateMips(ShaderIds.BoscaliNvgFrame);
        cmd.SetGlobalColor(ShaderIds.NvgTint, Tint);
        cmd.SetGlobalVector(ShaderIds.NvgResponse, new Vector4(Exposure, 0f, 0f, 0f));
        cmd.SetGlobalVector(ShaderIds.NvgNoise, new Vector4(Noise.x, Noise.y, (Time.frameCount & 63) * 7.31f,
            Mathf.Max(0f, Mathf.Round(Mathf.Log(frame.width / (float)MeterSize, 2f)))));
        if (meterNow)
        {
            cmd.Blit(ShaderIds.BoscaliNvgFrame, meter, phosphor, 1);
            cmd.RequestAsyncReadback(meter, meterTickets.Rent(meterGeneration));
            pending = true;
            nextMeter = Time.unscaledTime + MeterInterval;
        }
        int draws = 0;
        bool drawHeat = DrawHeat && heat != null;
        RenderTextureDescriptor mask = cameraTarget;
        if (drawHeat)
        {
            mask.depthBufferBits = 0;
            if (depth.rt != null)
                mask.msaaSamples = depth.rt.antiAliasing;
            mask.colorFormat = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.R8)
                ? RenderTextureFormat.R8 : RenderTextureFormat.ARGB32;
            mask.sRGB = false;
            mask.useMipMap = mask.autoGenerateMips = false;
            mask.bindMS = false;
            if (SystemInfo.GetRenderTextureSupportedMSAASampleCount(mask) != mask.msaaSamples)
                mask.colorFormat = RenderTextureFormat.ARGB32;
            drawHeat = SystemInfo.GetRenderTextureSupportedMSAASampleCount(mask) == mask.msaaSamples;
        }
        if (drawHeat)
        {
            cmd.GetTemporaryRT(ShaderIds.BoscaliNvgHeatMask, mask, FilterMode.Bilinear);
            cmd.SetRenderTarget(new RenderTargetIdentifier(ShaderIds.BoscaliNvgHeatMask), depth);
            cmd.ClearRenderTarget(false, true, Color.clear);
            for (int i = 0; i < Hot.Count && draws < MaxDraws; i++)
            {
                HotRenderer hot = Hot[i];
                if (hot.Renderer == null || !hot.Renderer.enabled || !hot.Renderer.isVisible) continue;
                cmd.SetGlobalFloat(ShaderIds.NvgHeat, hot.Heat);
                for (int s = 0; s < hot.Submeshes && draws < MaxDraws; s++, draws++) cmd.DrawRenderer(hot.Renderer, heat, s, 0);
            }
        }
        else cmd.SetGlobalTexture(ShaderIds.BoscaliNvgHeatMask, Texture2D.blackTexture);
        cmd.SetGlobalColor(ShaderIds.NvgHeatColor, drawHeat ? HeatColor : Color.clear);
        cmd.Blit(ShaderIds.BoscaliNvgFrame, color, phosphor, 0);

        cmd.SetRenderTarget(color, depth);
        if (drawHeat) cmd.ReleaseTemporaryRT(ShaderIds.BoscaliNvgHeatMask);
        cmd.ReleaseTemporaryRT(ShaderIds.BoscaliNvgFrame);
        ExecutedFrame = Time.frameCount;
    }

    private void OnMeter(AsyncGPUReadbackRequest request, int generation)
    {
        if (generation != meterGeneration) return;
        pending = false;
        if (request.hasError) return;
        NativeArray<float> data = request.GetData<float>();
        if (data.Length < MeterSize * MeterSize * 4) return;
        float sum = 0f, peak = 0f;
        for (int i = 0; i < MeterSize * MeterSize; i++)
        {
            float l = 0.2126f * data[i * 4] + 0.7152f * data[i * 4 + 1] + 0.0722f * data[i * 4 + 2];
            if (!(l >= 0f) || float.IsInfinity(l)) continue;
            sum += l;
            if (l > peak) peak = l;
        }
        Mean = sum / (MeterSize * MeterSize);
        Peak = peak;
        Metered = true;
    }

    private bool EnsureMeter()
    {
        if (meter != null) return true;
        meter = new RenderTexture(MeterSize, MeterSize, 0, RenderTextureFormat.ARGBFloat)
        {
            name = "BoscaliNvgMeter", filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave,
        };
        return true;
    }

    internal void Rest()
    {
        Active = false;
        Metered = false;
        pending = false;
        meterGeneration++;
        nextMeter = 0f;
        Hot.Clear();
    }

    public void Dispose()
    {
        if (hooked) RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        hooked = false;
        Rest();
        camera = null;
        phosphor = heat = null;
        if (meter != null)
        {
            meter.Release();
            UnityEngine.Object.Destroy(meter);
        }
        meter = null;
    }
}
