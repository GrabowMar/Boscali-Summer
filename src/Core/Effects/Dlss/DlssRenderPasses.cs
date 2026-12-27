// Adapted from KuanMi/UnityDLSSNR (MIT License, Copyright (c) 2026 KuanMi)
// https://github.com/Kuan-Mi/UnityDLSSNR
// URP 17 RenderGraph passes for DLSS SR, DLSS 5 NR, cockpit native-res world handoff, RCAS sharpen, and DLSS-G.

using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace BoscaliSummer.Core.Effects.Dlss;

internal static class DlssPassHelpers
{
    private sealed class BlitData
    {
        internal TextureHandle Source;
        internal TextureHandle Dest;
        internal Material Material;
        internal MaterialPropertyBlock Mpb;
    }

    internal static Vector4 GetTopLeftScaleBias(in RasterGraphContext context, in TextureHandle source)
    {
        bool flipY = context.GetTextureUVOrigin(in source) == TextureUVOrigin.BottomLeft;
        return flipY ? new Vector4(1f, -1f, 0f, 1f) : new Vector4(1f, 1f, 0f, 0f);
    }

    // NGX outputs (sr.OutputHandle) are always TopLeft; flip when writing to a BottomLeft URP target.
    internal static Vector4 GetFromTopLeftScaleBias(in RasterGraphContext context, in TextureHandle dest)
    {
        bool flipY = context.GetTextureUVOrigin(in dest) == TextureUVOrigin.BottomLeft;
        return flipY ? new Vector4(1f, -1f, 0f, 1f) : new Vector4(1f, 1f, 0f, 0f);
    }

    internal static void BlitFromTopLeft(
        RenderGraph renderGraph,
        DlssService service,
        MaterialPropertyBlock mpb,
        TextureHandle topLeftSrc,
        TextureHandle dest,
        string passName)
    {
        using IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass<BlitData>(passName, out BlitData data);
        data.Source = topLeftSrc;
        data.Dest = dest;
        data.Material = service.SrPrepareMaterial;
        data.Mpb = mpb;
        builder.UseTexture(topLeftSrc, AccessFlags.Read);
        builder.SetRenderAttachment(dest, 0, AccessFlags.WriteAll);
        builder.AllowPassCulling(false);
        builder.SetRenderFunc(static (BlitData d, RasterGraphContext ctx) =>
        {
            d.Mpb.Clear();
            d.Mpb.SetTexture(ShaderIds.DlssCopySource, d.Source);
            d.Mpb.SetVector(ShaderIds.DlssCopyScaleBias, GetFromTopLeftScaleBias(in ctx, in d.Dest));
            ctx.cmd.DrawProcedural(Matrix4x4.identity, d.Material, 1, MeshTopology.Triangles, 3, 1, d.Mpb);
        });
    }
}

internal sealed class DlssWorldPass : ScriptableRenderPass
{
    private readonly DlssService service;
    private readonly MaterialPropertyBlock prepareMpb = new MaterialPropertyBlock();
    private readonly MaterialPropertyBlock nrPrepareMpb = new MaterialPropertyBlock();
    private readonly MaterialPropertyBlock debugMpb = new MaterialPropertyBlock();
    private readonly MaterialPropertyBlock flipMpb = new MaterialPropertyBlock();

    private sealed class PrepareData
    {
        internal TextureHandle Color;
        internal TextureHandle Depth;
        internal TextureHandle Motion;
        internal Material Material;
        internal MaterialPropertyBlock Mpb;
        internal bool SourceIsTopLeft;
    }

    private sealed class NrDispatchData
    {
        internal DlssService Service;
        internal DlssNrContext Context;
        internal float MotionScaleX;
        internal float MotionScaleY;
        internal DlssNrStyleMode Style;
        internal float Intensity;
        internal float LocalTone;
        internal float LocalStructure;
        internal bool Reset;
        internal bool DepthInverted;
    }

    private sealed class SrDispatchData
    {
        internal DlssService Service;
        internal DlssSrContext Context;
        internal float JitterX;
        internal float JitterY;
        internal float MotionScaleX;
        internal float MotionScaleY;
        internal DlssMode Mode;
        internal DlssModelPreset Preset;
        internal bool Reset;
        internal bool DepthInverted;
    }

    private sealed class DebugData
    {
        internal TextureHandle Depth;
        internal TextureHandle Motion;
        internal Material Material;
        internal MaterialPropertyBlock Mpb;
        internal int Mode;
        internal float MotionScaleX;
        internal float MotionScaleY;
    }

    internal DlssWorldPass(DlssService service)
    {
        this.service = service;
        renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
        requiresIntermediateTexture = true;
        ConfigureInput(ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Motion);
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
        UniversalResourceData resources = frameData.Get<UniversalResourceData>();
        if (cameraData.camera == null) return;

        // If URP will invoke RenderSTP during post-processing on this camera, let DlssRenderStpPatch own SR+NR
        // so we never double-dispatch DLSS in the same frame.
        if (cameraData.postProcessEnabled && DlssUrpAccess.IsStpEnabled(cameraData))
            return;

        if (!resources.activeColorTexture.IsValid() ||
            !resources.cameraDepthTexture.IsValid() ||
            !resources.motionVectorColor.IsValid())
            return;

        TextureHandle colorIn = resources.activeColorTexture;
        TextureHandle depthIn = resources.cameraDepthTexture;
        TextureHandle motionIn = resources.motionVectorColor;
        TextureDesc colorDesc = colorIn.GetDescriptor(renderGraph);
        int renderW = colorDesc.width;
        int renderH = colorDesc.height;
        DlssUrpAccess.GetPixelSize(cameraData, cameraData.camera, out int outputW, out int outputH);
        service.NoteWorldPass(renderW, renderH, "WorldPass");

        if (service.RecordWorldPipeline(
                renderGraph,
                cameraData,
                colorIn,
                depthIn,
                motionIn,
                renderW,
                renderH,
                outputW,
                outputH,
                prepareMpb,
                nrPrepareMpb,
                debugMpb,
                out TextureHandle upscaled))
        {
            if (cameraData.resolveFinalTarget)
            {
                TextureDesc outDesc = colorIn.GetDescriptor(renderGraph);
                outDesc.width = outputW;
                outDesc.height = outputH;
                outDesc.clearBuffer = false;
                outDesc.filterMode = FilterMode.Bilinear;
                outDesc.name = "_BoscaliDlssWorldOut";
                TextureHandle worldOut = renderGraph.CreateTexture(in outDesc);
                DlssPassHelpers.BlitFromTopLeft(renderGraph, service, flipMpb, upscaled, worldOut, "Boscali DLSS World Flip");
                resources.cameraColor = worldOut;
            }
            else
            {
                resources.cameraColor = upscaled;
            }
        }
    }

    internal static void RecordNrAndSr(
        DlssService service,
        RenderGraph renderGraph,
        UniversalCameraData cameraData,
        TextureHandle colorIn,
        TextureHandle depthIn,
        TextureHandle motionIn,
        int renderW,
        int renderH,
        int outputW,
        int outputH,
        MaterialPropertyBlock prepareMpb,
        MaterialPropertyBlock nrPrepareMpb,
        MaterialPropertyBlock debugMpb,
        out TextureHandle outHandle)
    {
        outHandle = colorIn;
        TextureHandle srColorSource = colorIn;
        bool depthInverted = SystemInfo.usesReversedZBuffer;

        // 1. Optional DLSS 5 Neural Rendering at render resolution (world only, before SR).
        if (service.ShouldRunNr && service.NrPrepareMaterial != null)
        {
            DlssNrContext nr = service.GetOrCreateNrContext(renderW, renderH);
            if (nr != null)
            {
                TextureHandle nrColor = renderGraph.ImportTexture(nr.ColorHandle);
                TextureHandle nrMotion = renderGraph.ImportTexture(nr.MotionHandle);
                TextureHandle nrDepth = renderGraph.ImportTexture(nr.DepthHandle);
                TextureHandle nrOut = renderGraph.ImportTexture(nr.OutputHandle);

                using (IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass<PrepareData>(
                    "Boscali DLSS-NR Prepare", out PrepareData pData))
                {
                    pData.Color = colorIn;
                    pData.Depth = depthIn;
                    pData.Motion = motionIn;
                    pData.Material = service.NrPrepareMaterial;
                    pData.Mpb = nrPrepareMpb;
                    pData.SourceIsTopLeft = false;
                    builder.UseTexture(colorIn, AccessFlags.Read);
                    builder.UseTexture(depthIn, AccessFlags.Read);
                    builder.UseTexture(motionIn, AccessFlags.Read);
                    builder.SetRenderAttachment(nrColor, 0, AccessFlags.WriteAll);
                    builder.SetRenderAttachment(nrMotion, 1, AccessFlags.WriteAll);
                    builder.SetRenderAttachment(nrDepth, 2, AccessFlags.WriteAll);
                    builder.SetRenderAttachment(nrOut, 3, AccessFlags.WriteAll);
                    builder.AllowPassCulling(false);
                    builder.SetRenderFunc(static (PrepareData d, RasterGraphContext ctx) =>
                    {
                        d.Mpb.Clear();
                        d.Mpb.SetTexture(ShaderIds.DlssNrInputColor, d.Color);
                        d.Mpb.SetTexture(ShaderIds.DlssNrInputDepth, d.Depth);
                        d.Mpb.SetTexture(ShaderIds.DlssNrInputMotion, d.Motion);
                        d.Mpb.SetVector(ShaderIds.DlssNrColorScaleBias, DlssPassHelpers.GetTopLeftScaleBias(in ctx, in d.Color));
                        d.Mpb.SetVector(ShaderIds.DlssNrDepthScaleBias, DlssPassHelpers.GetTopLeftScaleBias(in ctx, in d.Depth));
                        d.Mpb.SetVector(ShaderIds.DlssNrMotionScaleBias, DlssPassHelpers.GetTopLeftScaleBias(in ctx, in d.Motion));
                        ctx.cmd.DrawProcedural(Matrix4x4.identity, d.Material, 0, MeshTopology.Triangles, 3, 1, d.Mpb);
                    });
                }

                bool nrReset = nr.ShouldReset(
                    Time.frameCount,
                    service.NrStyle,
                    service.NrIntensity,
                    service.NrLocalTone,
                    service.NrLocalStructure,
                    service.ConsumeNrReset());

                using (IUnsafeRenderGraphBuilder builder = renderGraph.AddUnsafePass<NrDispatchData>(
                    "Boscali DLSS-NR Dispatch", out NrDispatchData dData))
                {
                    dData.Service = service;
                    dData.Context = nr;
                    dData.MotionScaleX = -renderW;
                    dData.MotionScaleY = -renderH;
                    dData.Style = service.NrStyle;
                    dData.Intensity = service.NrIntensity;
                    dData.LocalTone = service.NrLocalTone;
                    dData.LocalStructure = service.NrLocalStructure;
                    dData.Reset = nrReset;
                    dData.DepthInverted = depthInverted;
                    builder.UseTexture(nrColor, AccessFlags.Read);
                    builder.UseTexture(nrDepth, AccessFlags.Read);
                    builder.UseTexture(nrMotion, AccessFlags.Read);
                    builder.UseTexture(nrOut, AccessFlags.WriteAll);
                    builder.AllowPassCulling(false);
                    builder.AllowGlobalStateModification(true);
                    builder.SetRenderFunc(static (NrDispatchData d, UnsafeGraphContext ctx) =>
                    {
                        try
                        {
                            CommandBuffer cmd = CommandBufferHelpers.GetNativeCommandBuffer(ctx.cmd);
                            d.Context.RecordDispatch(cmd, d.MotionScaleX, d.MotionScaleY,
                                d.Style, d.Intensity, d.LocalTone, d.LocalStructure, d.Reset, d.DepthInverted);
                        }
                        catch (Exception ex)
                        {
                            d.Service.ReportRuntimeError("DLSS-NR dispatch", ex);
                        }
                    });
                }

                srColorSource = nrOut;
                outHandle = nrOut;
            }
        }

        // 2. DLSS Super Resolution / DLAA (world only -> native outputW x outputH).
        if (!service.ShouldRunSr || service.SrPrepareMaterial == null)
            return;

        DlssSrContext sr = service.GetOrCreateSrContext(renderW, renderH, outputW, outputH);
        if (sr == null)
            return;

        TextureHandle srColor = renderGraph.ImportTexture(sr.ColorHandle);
        TextureHandle srMotion = renderGraph.ImportTexture(sr.MotionHandle);
        TextureHandle srDepth = renderGraph.ImportTexture(sr.DepthHandle);
        TextureHandle srOut = renderGraph.ImportTexture(sr.OutputHandle);

        using (IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass<PrepareData>(
            "Boscali DLSS Prepare", out PrepareData pData))
        {
            pData.Color = srColorSource;
            pData.Depth = depthIn;
            pData.Motion = motionIn;
            pData.Material = service.SrPrepareMaterial;
            pData.Mpb = prepareMpb;
            pData.SourceIsTopLeft = srColorSource != colorIn;
            builder.UseTexture(srColorSource, AccessFlags.Read);
            builder.UseTexture(depthIn, AccessFlags.Read);
            builder.UseTexture(motionIn, AccessFlags.Read);
            builder.SetRenderAttachment(srColor, 0, AccessFlags.WriteAll);
            builder.SetRenderAttachment(srMotion, 1, AccessFlags.WriteAll);
            builder.SetRenderAttachment(srDepth, 2, AccessFlags.WriteAll);
            builder.AllowPassCulling(false);
            builder.SetRenderFunc(static (PrepareData d, RasterGraphContext ctx) =>
            {
                d.Mpb.Clear();
                d.Mpb.SetTexture(ShaderIds.DlssInputColor, d.Color);
                d.Mpb.SetTexture(ShaderIds.DlssInputDepth, d.Depth);
                d.Mpb.SetTexture(ShaderIds.DlssInputMotion, d.Motion);
                d.Mpb.SetVector(ShaderIds.DlssColorScaleBias,
                    d.SourceIsTopLeft ? new Vector4(1f, 1f, 0f, 0f) : DlssPassHelpers.GetTopLeftScaleBias(in ctx, in d.Color));
                d.Mpb.SetVector(ShaderIds.DlssDepthScaleBias, DlssPassHelpers.GetTopLeftScaleBias(in ctx, in d.Depth));
                d.Mpb.SetVector(ShaderIds.DlssMotionScaleBias, DlssPassHelpers.GetTopLeftScaleBias(in ctx, in d.Motion));
                ctx.cmd.DrawProcedural(Matrix4x4.identity, d.Material, 0, MeshTopology.Triangles, 3, 1, d.Mpb);
            });
        }

        // Optional motion/depth input debugger overlay.
        DlssDebugOverlay debug = service.DebugOverlay;
        if (debug >= DlssDebugOverlay.MotionVectors && debug <= DlssDebugOverlay.LinearDepth)
        {
            using (IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass<DebugData>(
                "Boscali DLSS Debug", out DebugData dData))
            {
                dData.Depth = srDepth;
                dData.Motion = srMotion;
                dData.Material = service.SrPrepareMaterial;
                dData.Mpb = debugMpb;
                dData.Mode = (int)debug;
                dData.MotionScaleX = -renderW;
                dData.MotionScaleY = -renderH;
                builder.UseTexture(srDepth, AccessFlags.Read);
                builder.UseTexture(srMotion, AccessFlags.Read);
                builder.SetRenderAttachment(srOut, 0, AccessFlags.WriteAll);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (DebugData d, RasterGraphContext ctx) =>
                {
                    d.Mpb.Clear();
                    d.Mpb.SetTexture(ShaderIds.DlssInputDepth, d.Depth);
                    d.Mpb.SetTexture(ShaderIds.DlssInputMotion, d.Motion);
                    d.Mpb.SetInt(ShaderIds.DlssDebugMode, d.Mode);
                    d.Mpb.SetFloat(ShaderIds.DlssDebugMotionScaleX, d.MotionScaleX);
                    d.Mpb.SetFloat(ShaderIds.DlssDebugMotionScaleY, d.MotionScaleY);
                    d.Mpb.SetFloat(ShaderIds.DlssDebugMotionRange, 32f);
                    d.Mpb.SetFloat(ShaderIds.DlssDebugDepthRange, 1000f);
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, d.Material, 3, MeshTopology.Triangles, 3, 1, d.Mpb);
                });
            }
            service.NoteUpscaledFrame(sr.OutputHandle, Time.frameCount, cameraData);
            outHandle = srOut;
            return;
        }

        // Record world camera matrices so FG (if enabled) can validate against unjittered world depth/motion.
        service.CaptureMainCameraMotionInputs(cameraData, depthIn, motionIn, renderW, renderH);

        bool reset = sr.ShouldReset(
            Time.frameCount,
            service.Mode,
            service.Preset,
            service.ConsumeSrReset(cameraData.camera));

        using (IUnsafeRenderGraphBuilder builder = renderGraph.AddUnsafePass<SrDispatchData>(
            "Boscali DLSS Dispatch", out SrDispatchData sData))
        {
            sData.Service = service;
            sData.Context = sr;
            // URP shifts the rasterized image by (+jx,+jy) in its BottomLeft RT; FragPrepare flips Y to
            // TopLeft giving image shift (+jx,-jy). NGX DLSS-SR InJitterOffset matches TopLeft image shift.
            sData.JitterX = service.LastJitterX;
            sData.JitterY = -service.LastJitterY;
            sData.MotionScaleX = -renderW;
            sData.MotionScaleY = -renderH;
            sData.Mode = service.Mode;
            sData.Preset = service.Preset;
            sData.Reset = reset;
            sData.DepthInverted = depthInverted;
            builder.UseTexture(srColor, AccessFlags.Read);
            builder.UseTexture(srDepth, AccessFlags.Read);
            builder.UseTexture(srMotion, AccessFlags.Read);
            builder.UseTexture(srOut, AccessFlags.WriteAll);
            builder.AllowPassCulling(false);
            builder.AllowGlobalStateModification(true);
            builder.SetRenderFunc(static (SrDispatchData d, UnsafeGraphContext ctx) =>
            {
                try
                {
                    CommandBuffer cmd = CommandBufferHelpers.GetNativeCommandBuffer(ctx.cmd);
                    d.Context.RecordDispatch(
                        cmd,
                        d.JitterX,
                        d.JitterY,
                        d.MotionScaleX,
                        d.MotionScaleY,
                        d.Mode,
                        d.Preset,
                        d.Reset,
                        d.DepthInverted);
                }
                catch (Exception ex)
                {
                    d.Service.ReportRuntimeError("DLSS-SR dispatch", ex);
                }
            });
        }

        service.NoteUpscaledFrame(sr.OutputHandle, Time.frameCount, cameraData);
        outHandle = srOut;
    }
}

// Copies the native-resolution upscaled world into cockpitCamRender before CanopySceneCopy and cockpit geometry.
// Ensures 3D cockpit, MFDs, collimated HUD, and canopy render at 100% native resolution with zero jitter.
internal sealed class DlssCockpitWorldCopyPass : ScriptableRenderPass
{
    private readonly DlssService service;
    private readonly MaterialPropertyBlock mpb = new MaterialPropertyBlock();

    private sealed class CopyData
    {
        internal TextureHandle Source;
        internal TextureHandle Dest;
        internal Material Material;
        internal MaterialPropertyBlock Mpb;
    }

    internal DlssCockpitWorldCopyPass(DlssService service)
    {
        this.service = service;
        renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingOpaques - 1);
        requiresIntermediateTexture = true;
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
        UniversalResourceData resources = frameData.Get<UniversalResourceData>();
        if (service.SrPrepareMaterial == null ||
            service.LastUpscaledFrame != Time.frameCount ||
            service.LastUpscaledHandle == null ||
            !resources.activeColorTexture.IsValid())
            return;

        if (!service.TryClaimOverlayCopyForFrame(Time.frameCount, cameraData.camera))
            return;

        TextureHandle src = renderGraph.ImportTexture(service.LastUpscaledHandle);
        TextureHandle dst = resources.activeColorTexture;

        using IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass<CopyData>(
            "Boscali DLSS Cockpit World Copy", out CopyData data);
        data.Source = src;
        data.Dest = dst;
        data.Material = service.SrPrepareMaterial;
        data.Mpb = mpb;
        builder.UseTexture(src, AccessFlags.Read);
        builder.SetRenderAttachment(dst, 0, AccessFlags.WriteAll);
        builder.AllowPassCulling(false);
        builder.SetRenderFunc(static (CopyData d, RasterGraphContext ctx) =>
        {
            d.Mpb.Clear();
            d.Mpb.SetTexture(ShaderIds.DlssCopySource, d.Source);
            d.Mpb.SetVector(ShaderIds.DlssCopyScaleBias, DlssPassHelpers.GetFromTopLeftScaleBias(in ctx, in d.Dest));
            ctx.cmd.DrawProcedural(Matrix4x4.identity, d.Material, 1, MeshTopology.Triangles, 3, 1, d.Mpb);
        });
    }
}

// Lightweight AMD RCAS-style sharpening pass after post-processing and before ScreenSpaceOverlay UI.
internal sealed class DlssSharpenPass : ScriptableRenderPass
{
    private readonly DlssService service;
    private readonly MaterialPropertyBlock mpb = new MaterialPropertyBlock();

    private sealed class SharpenData
    {
        internal TextureHandle Source;
        internal TextureHandle Dest;
        internal Material Material;
        internal MaterialPropertyBlock Mpb;
        internal float Sharpness;
    }

    internal DlssSharpenPass(DlssService service)
    {
        this.service = service;
        renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
        requiresIntermediateTexture = true;
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        UniversalResourceData resources = frameData.Get<UniversalResourceData>();
        if (service.SrPrepareMaterial == null ||
            service.Sharpness <= 0.01f ||
            resources.isActiveTargetBackBuffer ||
            !resources.activeColorTexture.IsValid())
            return;

        TextureHandle src = resources.activeColorTexture;
        TextureDesc desc = src.GetDescriptor(renderGraph);
        desc.name = "_BoscaliDlssRcas";
        desc.clearBuffer = false;
        desc.filterMode = FilterMode.Point;
        TextureHandle dst = renderGraph.CreateTexture(in desc);

        using (IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass<SharpenData>(
            "Boscali DLSS RCAS", out SharpenData data))
        {
            data.Source = src;
            data.Dest = dst;
            data.Material = service.SrPrepareMaterial;
            data.Mpb = mpb;
            data.Sharpness = service.Sharpness;
            builder.UseTexture(src, AccessFlags.Read);
            builder.SetRenderAttachment(dst, 0, AccessFlags.WriteAll);
            builder.AllowPassCulling(false);
            builder.SetRenderFunc(static (SharpenData d, RasterGraphContext ctx) =>
            {
                d.Mpb.Clear();
                d.Mpb.SetTexture(ShaderIds.DlssCopySource, d.Source);
                // VertFullscreen flips V unconditionally on D3D12, so (1,1,0,0) preserves RenderTexture orientation.
                d.Mpb.SetVector(ShaderIds.DlssCopyScaleBias, new Vector4(1f, 1f, 0f, 0f));
                d.Mpb.SetFloat(ShaderIds.DlssSharpness, d.Sharpness);
                ctx.cmd.DrawProcedural(Matrix4x4.identity, d.Material, 2, MeshTopology.Triangles, 3, 1, d.Mpb);
            });
        }

        resources.cameraColor = dst;
    }
}

// Validates world depth/motion/matrices (debug view) and submits DLSS-G inputs when the early proxy swapchain is active.
internal sealed class DlssFgValidateAndSubmitPass : ScriptableRenderPass
{
    private readonly DlssService service;
    private readonly MaterialPropertyBlock prepareMpb = new MaterialPropertyBlock();
    private readonly MaterialPropertyBlock debugMpb = new MaterialPropertyBlock();
    private readonly MaterialPropertyBlock flipMpb = new MaterialPropertyBlock();

    private sealed class PrepareData
    {
        internal TextureHandle Depth;
        internal TextureHandle Motion;
        internal Material Material;
        internal MaterialPropertyBlock Mpb;
    }

    private sealed class DebugData
    {
        internal TextureHandle Depth;
        internal TextureHandle Motion;
        internal TextureHandle Dest;
        internal Material Material;
        internal MaterialPropertyBlock Mpb;
        internal Matrix4x4 ClipToPrevClip;
        internal Vector4 Size;
        internal Vector4 Params;
        internal Vector4 MotionScale;
    }

    private sealed class SubmitData
    {
        internal DlssFgContext Context;
        internal Matrix4x4 ViewToClip;
        internal Matrix4x4 ViewProj;
        internal Matrix4x4 PrevViewProj;
        internal Vector3 Pos, Up, Right, Fwd;
        internal float JitterX, JitterY;
        internal float Near, Far, Fov, Aspect;
        internal int ColorW, ColorH, FrameIndex;
        internal bool Reset, Hdr;
    }

    internal DlssFgValidateAndSubmitPass(DlssService service)
    {
        this.service = service;
        renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingPostProcessing + 1);
        requiresIntermediateTexture = true;
        ConfigureInput(ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Motion);
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        DlssDebugOverlay debug = service.DebugOverlay;
        bool debugFg = debug == DlssDebugOverlay.FgMotionError || debug == DlssDebugOverlay.FgMotionCompare;
        bool submitFg = service.ShouldRunFg;
        if (!debugFg && !submitFg) return;

        UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
        UniversalResourceData resources = frameData.Get<UniversalResourceData>();
        if (service.FgPrepareMaterial == null ||
            cameraData.camera == null ||
            !resources.cameraDepthTexture.IsValid() ||
            !resources.motionVectorColor.IsValid())
            return;

        TextureHandle srcDepth = resources.cameraDepthTexture;
        TextureHandle srcMotion = resources.motionVectorColor;
        TextureDesc depthDesc = srcDepth.GetDescriptor(renderGraph);
        TextureDesc motionDesc = srcMotion.GetDescriptor(renderGraph);
        int width = System.Math.Min(depthDesc.width, motionDesc.width);
        int height = System.Math.Min(depthDesc.height, motionDesc.height);
        if (width <= 0 || height <= 0) return;

        DlssFgContext fg = service.GetOrCreateFgContext(width, height);
        if (fg == null) return;

        Camera cam = cameraData.camera;
        Matrix4x4 view = cameraData.GetViewMatrix();
        Matrix4x4 proj = cam.projectionMatrix;
        Matrix4x4 viewToClip = GL.GetGPUProjectionMatrix(proj, false);
        Matrix4x4 viewProj = viewToClip * view;
        fg.BeginFrame(Time.frameCount, cam.transform.position, cam.transform.rotation, cam.fieldOfView,
            in viewProj, service.ConsumeFgReset(), out Matrix4x4 prevViewProj, out bool reset);

        TextureHandle dstMotion = renderGraph.ImportTexture(fg.MotionHandle);
        TextureHandle dstDepth = renderGraph.ImportTexture(fg.DepthHandle);

        using (IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass<PrepareData>(
            "Boscali DLSS-G Prepare", out PrepareData pData))
        {
            pData.Depth = srcDepth;
            pData.Motion = srcMotion;
            pData.Material = service.FgPrepareMaterial;
            pData.Mpb = prepareMpb;
            builder.UseTexture(srcDepth, AccessFlags.Read);
            builder.UseTexture(srcMotion, AccessFlags.Read);
            builder.SetRenderAttachment(dstMotion, 0, AccessFlags.WriteAll);
            builder.SetRenderAttachment(dstDepth, 1, AccessFlags.WriteAll);
            builder.AllowPassCulling(false);
            builder.SetRenderFunc(static (PrepareData d, RasterGraphContext ctx) =>
            {
                d.Mpb.Clear();
                d.Mpb.SetTexture(ShaderIds.DlssFgInputDepth, d.Depth);
                d.Mpb.SetTexture(ShaderIds.DlssFgInputMotion, d.Motion);
                d.Mpb.SetVector(ShaderIds.DlssFgDepthScaleBias, DlssPassHelpers.GetTopLeftScaleBias(in ctx, in d.Depth));
                d.Mpb.SetVector(ShaderIds.DlssFgMotionScaleBias, DlssPassHelpers.GetTopLeftScaleBias(in ctx, in d.Motion));
                ctx.cmd.DrawProcedural(Matrix4x4.identity, d.Material, 0, MeshTopology.Triangles, 3, 1, d.Mpb);
            });
        }

        if (debugFg && (service.LastUpscaledHandle != null || resources.activeColorTexture.IsValid()))
        {
            bool useLastUpscaled = service.LastUpscaledHandle != null;
            TextureHandle debugDest = useLastUpscaled
                ? renderGraph.ImportTexture(service.LastUpscaledHandle)
                : resources.activeColorTexture;
            Matrix4x4 clipToPrevClip = prevViewProj * viewProj.inverse;
            using (IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass<DebugData>(
                "Boscali DLSS-G Validate", out DebugData dData))
            {
                dData.Depth = dstDepth;
                dData.Motion = dstMotion;
                dData.Dest = debugDest;
                dData.Material = service.FgPrepareMaterial;
                dData.Mpb = debugMpb;
                dData.ClipToPrevClip = clipToPrevClip;
                dData.Size = new Vector4(width, height, 1f / width, 1f / height);
                dData.Params = new Vector4(debug == DlssDebugOverlay.FgMotionError ? 5f : 6f,
                    SystemInfo.usesReversedZBuffer ? 1f : 0f, 32f, Mathf.Max(1e-4f, cam.nearClipPlane));
                dData.MotionScale = new Vector4(-width, -height, 0f, 0f);
                builder.UseTexture(dstDepth, AccessFlags.Read);
                builder.UseTexture(dstMotion, AccessFlags.Read);
                builder.SetRenderAttachment(debugDest, 0, AccessFlags.WriteAll);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (DebugData d, RasterGraphContext ctx) =>
                {
                    d.Mpb.Clear();
                    d.Mpb.SetTexture(ShaderIds.DlssFgDebugDepth, d.Depth);
                    d.Mpb.SetTexture(ShaderIds.DlssFgDebugMotion, d.Motion);
                    d.Mpb.SetMatrix(ShaderIds.DlssFgDebugClipToPrevClip, d.ClipToPrevClip);
                    d.Mpb.SetVector(ShaderIds.DlssFgDebugSize, d.Size);
                    d.Mpb.SetVector(ShaderIds.DlssFgDebugParams, d.Params);
                    d.Mpb.SetVector(ShaderIds.DlssFgDebugMotionScale, d.MotionScale);
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, d.Material, 1, MeshTopology.Triangles, 3, 1, d.Mpb);
                });
            }

            if (useLastUpscaled && cameraData.resolveFinalTarget && resources.activeColorTexture.IsValid())
            {
                DlssPassHelpers.BlitFromTopLeft(
                    renderGraph, service, flipMpb, debugDest, resources.activeColorTexture, "Boscali DLSS-G Debug Flip");
            }
        }

        if (submitFg)
        {
            using IUnsafeRenderGraphBuilder builder = renderGraph.AddUnsafePass<SubmitData>(
                "Boscali DLSS-G Submit", out SubmitData sData);
            sData.Context = fg;
            sData.ViewToClip = viewToClip;
            sData.ViewProj = viewProj;
            sData.PrevViewProj = prevViewProj;
            sData.Pos = cam.transform.position;
            sData.Up = cam.transform.up;
            sData.Right = cam.transform.right;
            sData.Fwd = cam.transform.forward;
            sData.JitterX = -service.LastJitterX;
            sData.JitterY = service.LastJitterY;
            sData.Near = Mathf.Max(1e-4f, cam.nearClipPlane);
            sData.Far = cam.farClipPlane;
            sData.Fov = cam.fieldOfView * Mathf.Deg2Rad;
            sData.Aspect = (float)width / System.Math.Max(1, height);
            sData.ColorW = System.Math.Max(1, Screen.width);
            sData.ColorH = System.Math.Max(1, Screen.height);
            sData.FrameIndex = Time.frameCount;
            sData.Reset = reset;
            sData.Hdr = cameraData.isHDROutputActive;
            builder.UseTexture(dstDepth, AccessFlags.ReadWrite);
            builder.UseTexture(dstMotion, AccessFlags.ReadWrite);
            builder.AllowPassCulling(false);
            builder.SetRenderFunc(static (SubmitData d, UnsafeGraphContext ctx) =>
            {
                IntPtr depthPtr = d.Context.DepthRt.GetNativeTexturePtr();
                IntPtr motionPtr = d.Context.MotionRt.GetNativeTexturePtr();
                if (depthPtr == IntPtr.Zero || motionPtr == IntPtr.Zero) return;

                Matrix4x4 clipToPrevClip = d.PrevViewProj * d.ViewProj.inverse;
                Matrix4x4 prevClipToClip = d.ViewProj * d.PrevViewProj.inverse;
                var inputs = new RhiFrameGenerationInputs
                {
                    Depth = depthPtr,
                    MotionVectors = motionPtr,
                    RenderWidth = (uint)d.Context.Width,
                    RenderHeight = (uint)d.Context.Height,
                    ColorWidth = (uint)d.ColorW,
                    ColorHeight = (uint)d.ColorH,
                    DepthState = RhiFrameGenerationInputs.D3D12ResourceStateNonPixelShaderResource,
                    MotionVectorsState = RhiFrameGenerationInputs.D3D12ResourceStateNonPixelShaderResource,
                    FrameId = unchecked((ulong)System.Math.Max(0, d.FrameIndex)),
                    CameraViewToClip = DlssFgContext.ToRhiMatrix(in d.ViewToClip),
                    ClipToCameraView = DlssFgContext.ToRhiMatrix(d.ViewToClip.inverse),
                    ClipToPrevClip = DlssFgContext.ToRhiMatrix(in clipToPrevClip),
                    PrevClipToClip = DlssFgContext.ToRhiMatrix(in prevClipToClip),
                    CameraPosX = d.Pos.x, CameraPosY = d.Pos.y, CameraPosZ = d.Pos.z,
                    CameraUpX = d.Up.x, CameraUpY = d.Up.y, CameraUpZ = d.Up.z,
                    CameraRightX = d.Right.x, CameraRightY = d.Right.y, CameraRightZ = d.Right.z,
                    CameraFwdX = d.Fwd.x, CameraFwdY = d.Fwd.y, CameraFwdZ = d.Fwd.z,
                    JitterX = d.JitterX, JitterY = d.JitterY,
                    MotionVectorScaleX = -d.Context.Width, MotionVectorScaleY = -d.Context.Height,
                    CameraNear = d.Near, CameraFar = d.Far, CameraFov = d.Fov, CameraAspect = d.Aspect,
                    DepthInverted = SystemInfo.usesReversedZBuffer ? 1u : 0u,
                    CameraMotionIncluded = 1u,
                    Reset = d.Reset ? 1u : 0u,
                    ColorBuffersHdr = d.Hdr ? 1u : 0u,
                };
                UnityRhiBridge.UnityRhiSetFrameGenerationEnabled(1);
                UnityRhiBridge.SubmitFrameGenerationInputs(CommandBufferHelpers.GetNativeCommandBuffer(ctx.cmd), in inputs);
            });
        }
    }
}
