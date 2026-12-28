// Adapted from KuanMi/UnityDLSSNR (MIT License, Copyright (c) 2026 KuanMi)
// https://github.com/Kuan-Mi/UnityDLSSNR
// Persistent RenderTexture / RTHandle / UnityRHI wrapper contexts for DLSS SR, NR, and FG.

using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace BoscaliSummer.Core.Effects.Dlss;

internal sealed class DlssSrContext : IDisposable
{
    internal int RenderWidth { get; }
    internal int RenderHeight { get; }
    internal int OutputWidth { get; }
    internal int OutputHeight { get; }

    internal RenderTexture ColorRt { get; private set; }
    internal RenderTexture MotionRt { get; private set; }
    internal RenderTexture DepthRt { get; private set; }
    internal RenderTexture OutputRt { get; private set; }

    internal RTHandle ColorHandle { get; private set; }
    internal RTHandle MotionHandle { get; private set; }
    internal RTHandle DepthHandle { get; private set; }
    internal RTHandle OutputHandle { get; private set; }

    private RhiTextureHandle rhiColor;
    private RhiTextureHandle rhiMotion;
    private RhiTextureHandle rhiDepth;
    private RhiTextureHandle rhiOutput;
    private RhiSingleDispatchStream stream;
    private int instanceId;

    private int lastFrame = int.MinValue;
    private DlssMode lastMode;
    private DlssModelPreset lastPreset;
    private bool hasHistory;
    private bool disposed;

    internal DlssSrContext(int renderWidth, int renderHeight, int outputWidth, int outputHeight)
    {
        if (renderWidth <= 0 || renderHeight <= 0 || outputWidth <= 0 || outputHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(renderWidth), "DLSS dimensions must be positive.");

        RenderWidth = renderWidth;
        RenderHeight = renderHeight;
        OutputWidth = outputWidth;
        OutputHeight = outputHeight;

        try
        {
            ColorRt = CreateRt("BoscaliDlss.Color", renderWidth, renderHeight, GraphicsFormat.R16G16B16A16_SFloat, enableUav: false);
            MotionRt = CreateRt("BoscaliDlss.Motion", renderWidth, renderHeight, GraphicsFormat.R16G16_SFloat, enableUav: false);
            DepthRt = CreateRt("BoscaliDlss.Depth", renderWidth, renderHeight, GraphicsFormat.R32_SFloat, enableUav: false);
            OutputRt = CreateRt("BoscaliDlss.Output", outputWidth, outputHeight, GraphicsFormat.R16G16B16A16_SFloat, enableUav: true);

            ColorHandle = RTHandles.Alloc(ColorRt);
            MotionHandle = RTHandles.Alloc(MotionRt);
            DepthHandle = RTHandles.Alloc(DepthRt);
            OutputHandle = RTHandles.Alloc(OutputRt);

            rhiColor = RhiTextureHandle.Wrap(ColorRt, RhiFormat.Rgba16Float, RhiResourceStates.RenderTarget, "BoscaliDlss.Color");
            rhiMotion = RhiTextureHandle.Wrap(MotionRt, RhiFormat.Rg16Float, RhiResourceStates.RenderTarget, "BoscaliDlss.Motion");
            rhiDepth = RhiTextureHandle.Wrap(DepthRt, RhiFormat.R32Float, RhiResourceStates.RenderTarget, "BoscaliDlss.Depth");
            rhiOutput = RhiTextureHandle.Wrap(OutputRt, RhiFormat.Rgba16Float, RhiResourceStates.UnorderedAccess, "BoscaliDlss.Output");

            instanceId = UnityRhiBridge.UnityRhiCreateDlssInstance();
            if (instanceId <= 0)
                throw new InvalidOperationException("UnityRHI could not create DLSS SuperSampling instance.");

            stream = new RhiSingleDispatchStream();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal bool Matches(int renderWidth, int renderHeight, int outputWidth, int outputHeight) =>
        RenderWidth == renderWidth && RenderHeight == renderHeight &&
        OutputWidth == outputWidth && OutputHeight == outputHeight;

    internal void ResetHistory() => hasHistory = false;

    internal bool ShouldReset(int frameIndex, DlssMode mode, DlssModelPreset preset, bool forceReset)
    {
        bool reset = forceReset || !hasHistory || frameIndex != lastFrame + 1 ||
                     mode != lastMode || preset != lastPreset;
        lastFrame = frameIndex;
        lastMode = mode;
        lastPreset = preset;
        hasHistory = true;
        return reset;
    }

    internal void RecordDispatch(
        CommandBuffer cmd,
        float jitterX,
        float jitterY,
        float motionScaleX,
        float motionScaleY,
        DlssMode mode,
        DlssModelPreset preset,
        bool reset,
        bool depthInverted)
    {
        if (disposed || instanceId <= 0 || stream == null) return;
        UnityRhiBridge.UnityRhiGarbageCollect();

        var payload = new RhiDlssDispatchPayload
        {
            Input = rhiColor.OpaqueIdentity,
            Output = rhiOutput.OpaqueIdentity,
            MotionVectors = rhiMotion.OpaqueIdentity,
            Depth = rhiDepth.OpaqueIdentity,
            OutputWidth = checked((ushort)OutputWidth),
            OutputHeight = checked((ushort)OutputHeight),
            CurrentWidth = checked((ushort)RenderWidth),
            CurrentHeight = checked((ushort)RenderHeight),
            CameraJitterX = jitterX,
            CameraJitterY = jitterY,
            MotionVectorScaleX = motionScaleX,
            MotionVectorScaleY = motionScaleY,
            InstanceId = instanceId,
            Reset = reset ? (byte)1 : (byte)0,
            DepthInverted = depthInverted ? (byte)1 : (byte)0,
            UpscalerMode = (byte)DlssMath.ToRhiMode(mode),
            Preset = (byte)DlssMath.ToRhiPreset(preset),
        };
        stream.SubmitDlss(cmd, in payload, rhiColor, rhiOutput, rhiMotion, rhiDepth);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;

        // Ensure D3D12 finished reading/writing wrapped native textures before releasing them.
        UnityRhiBridge.WaitForGpuIdle();

        stream?.Dispose();
        stream = null;
        if (instanceId > 0)
        {
            UnityRhiBridge.UnityRhiDestroyDlssInstance(instanceId);
            instanceId = 0;
        }
        rhiOutput?.Dispose(); rhiOutput = null;
        rhiDepth?.Dispose(); rhiDepth = null;
        rhiMotion?.Dispose(); rhiMotion = null;
        rhiColor?.Dispose(); rhiColor = null;

        OutputHandle?.Release(); OutputHandle = null;
        DepthHandle?.Release(); DepthHandle = null;
        MotionHandle?.Release(); MotionHandle = null;
        ColorHandle?.Release(); ColorHandle = null;

        DestroyRt(OutputRt); OutputRt = null;
        DestroyRt(DepthRt); DepthRt = null;
        DestroyRt(MotionRt); MotionRt = null;
        DestroyRt(ColorRt); ColorRt = null;
    }

    internal static RenderTexture CreateRt(string name, int width, int height, GraphicsFormat format, bool enableUav)
    {
        var desc = new RenderTextureDescriptor(width, height)
        {
            graphicsFormat = format,
            depthStencilFormat = GraphicsFormat.None,
            msaaSamples = 1,
            volumeDepth = 1,
            dimension = TextureDimension.Tex2D,
            enableRandomWrite = enableUav,
            sRGB = false,
            useMipMap = false,
            autoGenerateMips = false,
        };
        var rt = new RenderTexture(desc)
        {
            name = name,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };
        if (!rt.Create())
            throw new InvalidOperationException($"Could not create DLSS RenderTexture '{name}' ({width}x{height}).");
        return rt;
    }

    internal static void DestroyRt(RenderTexture rt)
    {
        if (rt == null) return;
        rt.Release();
        UnityEngine.Object.Destroy(rt);
    }
}

internal sealed class DlssNrContext : IDisposable
{
    internal int Width { get; }
    internal int Height { get; }

    internal RenderTexture ColorRt { get; private set; }
    internal RenderTexture MotionRt { get; private set; }
    internal RenderTexture DepthRt { get; private set; }
    internal RenderTexture OutputRt { get; private set; }

    internal RTHandle ColorHandle { get; private set; }
    internal RTHandle MotionHandle { get; private set; }
    internal RTHandle DepthHandle { get; private set; }
    internal RTHandle OutputHandle { get; private set; }

    private RhiTextureHandle rhiColor;
    private RhiTextureHandle rhiMotion;
    private RhiTextureHandle rhiDepth;
    private RhiTextureHandle rhiOutput;
    private RhiSingleDispatchStream stream;
    private int instanceId;

    private int lastFrame = int.MinValue;
    private int lastSettingsHash;
    private bool hasHistory;
    private bool disposed;

    internal DlssNrContext(int width, int height)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "DLSS-NR dimensions must be positive.");
        Width = width;
        Height = height;

        try
        {
            ColorRt = DlssSrContext.CreateRt("BoscaliDlssNr.Color", width, height, GraphicsFormat.R16G16B16A16_SFloat, enableUav: true);
            MotionRt = DlssSrContext.CreateRt("BoscaliDlssNr.Motion", width, height, GraphicsFormat.R16G16_SFloat, enableUav: true);
            DepthRt = DlssSrContext.CreateRt("BoscaliDlssNr.Depth", width, height, GraphicsFormat.R32_SFloat, enableUav: true);
            OutputRt = DlssSrContext.CreateRt("BoscaliDlssNr.Output", width, height, GraphicsFormat.R16G16B16A16_SFloat, enableUav: true);

            ColorHandle = RTHandles.Alloc(ColorRt);
            MotionHandle = RTHandles.Alloc(MotionRt);
            DepthHandle = RTHandles.Alloc(DepthRt);
            OutputHandle = RTHandles.Alloc(OutputRt);

            rhiColor = RhiTextureHandle.Wrap(ColorRt, RhiFormat.Rgba16Float, RhiResourceStates.RenderTarget, "BoscaliDlssNr.Color");
            rhiMotion = RhiTextureHandle.Wrap(MotionRt, RhiFormat.Rg16Float, RhiResourceStates.RenderTarget, "BoscaliDlssNr.Motion");
            rhiDepth = RhiTextureHandle.Wrap(DepthRt, RhiFormat.R32Float, RhiResourceStates.RenderTarget, "BoscaliDlssNr.Depth");
            rhiOutput = RhiTextureHandle.Wrap(OutputRt, RhiFormat.Rgba16Float, RhiResourceStates.UnorderedAccess, "BoscaliDlssNr.Output");

            instanceId = UnityRhiBridge.UnityRhiCreateDlssNrInstance();
            if (instanceId <= 0)
                throw new InvalidOperationException("UnityRHI could not create DLSS-NR instance.");

            stream = new RhiSingleDispatchStream();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal bool Matches(int width, int height) => Width == width && Height == height;

    internal void ResetHistory() => hasHistory = false;

    internal bool ShouldReset(int frameIndex, DlssNrStyleMode style, float intensity, float localTone, float localStructure, bool forceReset)
    {
        int hash = DlssMath.ComputeDlssNrSettingsHash(style, intensity, localTone, localStructure);
        bool reset = forceReset || !hasHistory || frameIndex != lastFrame + 1 || hash != lastSettingsHash;
        lastFrame = frameIndex;
        lastSettingsHash = hash;
        hasHistory = true;
        return reset;
    }

    internal void RecordDispatch(
        CommandBuffer cmd,
        float motionScaleX,
        float motionScaleY,
        DlssNrStyleMode style,
        float intensity,
        float localTone,
        float localStructure,
        bool reset,
        bool depthInverted)
    {
        if (disposed || instanceId <= 0 || stream == null) return;
        var payload = new RhiDlssNrDispatchPayload
        {
            Color = rhiColor.OpaqueIdentity,
            Output = rhiOutput.OpaqueIdentity,
            MotionVectors = rhiMotion.OpaqueIdentity,
            Depth = rhiDepth.OpaqueIdentity,
            InputWidth = checked((ushort)Width),
            InputHeight = checked((ushort)Height),
            OutputWidth = checked((ushort)Width),
            OutputHeight = checked((ushort)Height),
            MotionVectorScaleX = motionScaleX,
            MotionVectorScaleY = motionScaleY,
            Intensity = intensity,
            LocalToneStrength = localTone,
            LocalStructureStrength = localStructure,
            SkinStructureStrength = -1f,
            InstanceId = instanceId,
            DepthInverted = depthInverted ? (byte)1 : (byte)0,
            Reset = reset ? (byte)1 : (byte)0,
            UseAutoMask = 1,
            UiCorrection = 0, // World-only pass; UI renders cleanly afterward at native res.
            Upscaling = 0,
            Preset = 0,
            Style = (byte)style,
        };
        stream.SubmitDlssNr(cmd, in payload, rhiColor, rhiOutput, rhiMotion, rhiDepth);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        UnityRhiBridge.WaitForGpuIdle();

        stream?.Dispose();
        stream = null;
        if (instanceId > 0)
        {
            UnityRhiBridge.UnityRhiDestroyDlssNrInstance(instanceId);
            instanceId = 0;
        }
        rhiOutput?.Dispose(); rhiOutput = null;
        rhiDepth?.Dispose(); rhiDepth = null;
        rhiMotion?.Dispose(); rhiMotion = null;
        rhiColor?.Dispose(); rhiColor = null;

        OutputHandle?.Release(); OutputHandle = null;
        DepthHandle?.Release(); DepthHandle = null;
        MotionHandle?.Release(); MotionHandle = null;
        ColorHandle?.Release(); ColorHandle = null;

        DlssSrContext.DestroyRt(OutputRt); OutputRt = null;
        DlssSrContext.DestroyRt(DepthRt); DepthRt = null;
        DlssSrContext.DestroyRt(MotionRt); MotionRt = null;
        DlssSrContext.DestroyRt(ColorRt); ColorRt = null;
    }
}

internal sealed class DlssFgContext : IDisposable
{
    internal int Width { get; }
    internal int Height { get; }
    internal RenderTexture MotionRt { get; private set; }
    internal RenderTexture DepthRt { get; private set; }
    internal RTHandle MotionHandle { get; private set; }
    internal RTHandle DepthHandle { get; private set; }

    private Matrix4x4 prevViewProj = Matrix4x4.identity;
    private Vector3 lastPos;
    private Quaternion lastRot = Quaternion.identity;
    private float lastFov;
    private int lastFrame = int.MinValue;
    private bool hasHistory;
    private bool disposed;

    internal DlssFgContext(int width, int height)
    {
        Width = width;
        Height = height;
        try
        {
            MotionRt = DlssSrContext.CreateRt("BoscaliDlssFg.Motion", width, height, GraphicsFormat.R16G16_SFloat, enableUav: false);
            DepthRt = DlssSrContext.CreateRt("BoscaliDlssFg.Depth", width, height, GraphicsFormat.R32_SFloat, enableUav: false);
            MotionHandle = RTHandles.Alloc(MotionRt);
            DepthHandle = RTHandles.Alloc(DepthRt);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal bool Matches(int width, int height) => Width == width && Height == height;

    internal void ResetHistory() => hasHistory = false;

    internal void BeginFrame(
        int frameIndex,
        Vector3 position,
        Quaternion rotation,
        float fov,
        in Matrix4x4 viewProj,
        bool forceReset,
        out Matrix4x4 previousViewProj,
        out bool reset)
    {
        reset = forceReset || !hasHistory || frameIndex != lastFrame + 1 ||
                DlssMath.IsCameraCut(
                    lastPos.x, lastPos.y, lastPos.z,
                    position.x, position.y, position.z,
                    lastRot.x, lastRot.y, lastRot.z, lastRot.w,
                    rotation.x, rotation.y, rotation.z, rotation.w,
                    lastFov, fov);

        previousViewProj = hasHistory ? prevViewProj : viewProj;
        prevViewProj = viewProj;
        lastPos = position;
        lastRot = rotation;
        lastFov = fov;
        lastFrame = frameIndex;
        hasHistory = true;
    }

    internal static RhiMatrix4x4 ToRhiMatrix(in Matrix4x4 m) => new RhiMatrix4x4
    {
        C0X = m.m00, C0Y = m.m10, C0Z = m.m20, C0W = m.m30,
        C1X = m.m01, C1Y = m.m11, C1Z = m.m21, C1W = m.m31,
        C2X = m.m02, C2Y = m.m12, C2Z = m.m22, C2W = m.m32,
        C3X = m.m03, C3Y = m.m13, C3Z = m.m23, C3W = m.m33,
    };

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        UnityRhiBridge.WaitForGpuIdle();
        DepthHandle?.Release(); DepthHandle = null;
        MotionHandle?.Release(); MotionHandle = null;
        DlssSrContext.DestroyRt(DepthRt); DepthRt = null;
        DlssSrContext.DestroyRt(MotionRt); MotionRt = null;
    }
}
