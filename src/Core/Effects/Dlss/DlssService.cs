// Adapted from KuanMi/UnityDLSSNR (MIT License, Copyright (c) 2026 KuanMi)
// https://github.com/Kuan-Mi/UnityDLSSNR
// Orchestrates DLSS SR/DLAA, DLSS 5 NR, DLSS-G, cockpit native-res handoff, MSAA guard, and mip bias.

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects.PostFx;

namespace BoscaliSummer.Core.Effects.Dlss;

internal sealed class DlssService : ITickRunner, ISceneService, IClientEffect, IDisposable
{
    internal const string BundleName = "BoscaliSummer.Dlss.dlss.bundle";

    private readonly DlssMipBiasController mipBias = new DlssMipBiasController();
    private EffectsSettings settings;
    private Material srPrepareMaterial;
    private Material nrPrepareMaterial;
    private Material fgPrepareMaterial;

    private DlssSrContext srContext;
    private DlssNrContext nrContext;
    private DlssFgContext fgContext;

    private DlssWorldPass worldPass;
    private DlssCockpitWorldCopyPass cockpitCopyPass;
    private DlssSharpenPass sharpenPass;
    private DlssFgValidateAndSubmitPass fgPass;

    private bool cameraHooked;
    private bool shadersAttempted;
    private bool nativeAttempted;
    private bool msaaOverridden;
    private int savedMsaaSampleCount = 1;
    private bool warnedRuntimeError;

    private bool pendingSrReset = true;
    private bool pendingNrReset = true;
    private bool pendingFgReset = true;
    private Vector3 lastCamPos;
    private Quaternion lastCamRot = Quaternion.identity;
    private float lastCamFov;
    private int lastOverlayCopyFrame = -1;
    private Camera lastCamRef;
    private Transform trackedWaterPlane;
    private readonly List<Renderer> waterRenderers = new List<Renderer>(4);
    private readonly List<MotionVectorGenerationMode> savedWaterMvModes = new List<MotionVectorGenerationMode>(4);

    internal static DlssService Live { get; private set; }
    public string EffectId => "dlss";

    internal Material SrPrepareMaterial => srPrepareMaterial;
    internal Material NrPrepareMaterial => nrPrepareMaterial;
    internal Material FgPrepareMaterial => fgPrepareMaterial;

    internal int RenderWidth { get; private set; } = 1920;
    internal int RenderHeight { get; private set; } = 1080;
    internal int OutputWidth { get; private set; } = 1920;
    internal int OutputHeight { get; private set; } = 1080;
    internal float LastJitterX { get; private set; }
    internal float LastJitterY { get; private set; }
    internal RTHandle LastUpscaledHandle { get; private set; }
    internal int LastUpscaledFrame { get; private set; } = -1;
    internal string LastCopiedCam { get; private set; } = string.Empty;
    internal string LastWorldPassPath { get; private set; } = "None";
    internal int LastSrcWidth { get; private set; }
    internal int LastSrcHeight { get; private set; }
    internal int SrResetCount { get; private set; }
    internal int SrEvalCount { get; private set; }
    internal bool LastSrReset { get; private set; }
    internal DlssDebugOverlay DebugOverlay { get; set; } = DlssDebugOverlay.Off;

    internal DlssMode Mode => settings != null ? settings.DlssMode.Value : DlssMode.Off;
    internal DlssModelPreset Preset => settings != null ? settings.DlssModelPreset.Value : DlssModelPreset.TransformerK;
    internal float Sharpness => settings != null ? Mathf.Clamp01(settings.DlssSharpness.Value) : 0f;
    internal bool MipBiasEnabled => settings != null && settings.DlssMipBias.Value;
    internal DlssNrStyleMode NrStyle => settings != null ? settings.DlssNrStyle.Value : DlssNrStyleMode.Default;
    internal float NrIntensity => settings != null ? Mathf.Clamp01(settings.DlssNrIntensity.Value) : 0.75f;
    internal float NrLocalTone => settings != null ? Mathf.Clamp01(settings.DlssNrLocalTone.Value) : 1f;
    internal float NrLocalStructure => settings != null ? Mathf.Clamp01(settings.DlssNrLocalStructure.Value) : 1f;

    internal bool ShouldRunSr =>
        settings != null &&
        settings.DlssMode.Value != DlssMode.Off &&
        DlssNativeLoader.IsReady &&
        DlssNativeLoader.IsDlssAvailable &&
        srPrepareMaterial != null;

    internal bool ShouldRunNr =>
        settings != null &&
        settings.DlssNrEnabled.Value &&
        DlssNativeLoader.IsReady &&
        DlssNativeLoader.IsDlssNrAvailable &&
        nrPrepareMaterial != null;

    internal bool ShouldRunFg =>
        settings != null &&
        settings.DlssFgEnabled.Value &&
        DlssNativeLoader.IsReady &&
        DlssNativeLoader.IsFrameGenAvailable &&
        DlssNativeLoader.IsSwapChainProxyActive &&
        fgPrepareMaterial != null;

    internal void Configure(EffectsSettings value)
    {
        settings = value;
        Live = this;
    }

    internal static string GetModeGate()
    {
        if (DlssNativeLoader.IsReady && DlssNativeLoader.IsDlssAvailable) return null;
        if (DlssNativeLoader.Status == DlssNativeStatus.NotInitialized)
            return SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12
                ? null : $"Requires Direct3D 12 (active: {SystemInfo.graphicsDeviceType}).";
        return DlssNativeLoader.StatusDetail;
    }

    internal static string GetNrGate()
    {
        if (DlssNativeLoader.IsReady && DlssNativeLoader.IsDlssNrAvailable) return null;
        return "Place NVIDIA-signed nvngx_dlssnr.dll in BepInEx/plugins/BoscaliSummer/dlss/ and restart.";
    }

    internal static string GetFgGate()
    {
        if (!DlssNativeLoader.IsReady || !DlssNativeLoader.IsFrameGenAvailable)
            return "Requires RTX 40+ GPU with DLSS-G support.";
        if (!DlssNativeLoader.IsSwapChainProxyActive)
            return "Requires early DXGI swapchain proxy preload (late BepInEx load uses SR/DLAA only).";
        return null;
    }

    public void Tick(float dt)
    {
        if (settings == null) return;

        bool wantsAny = settings.DlssMode.Value != DlssMode.Off ||
                        settings.DlssNrEnabled.Value ||
                        settings.DlssFgEnabled.Value ||
                        DebugOverlay != DlssDebugOverlay.Off;

        if (wantsAny)
        {
            if (!nativeAttempted)
            {
                nativeAttempted = true;
                DlssNativeLoader.EnsureLoaded();
            }
            if (!shadersAttempted && DlssNativeLoader.IsReady)
            {
                shadersAttempted = true;
                EnsureMaterials();
            }
        }

        bool active = ShouldRunSr || ShouldRunNr || ShouldRunFg || DebugOverlay != DlssDebugOverlay.Off;
        SetCameraHook(active);
        UpdateMsaaGuard(ShouldRunSr);
        UpdateWaterPlaneMotionMode(active);

        if (ShouldRunSr && MipBiasEnabled)
            mipBias.Update(DlssMath.ComputeNegativeMipBias(RenderWidth, OutputWidth));
        else
            mipBias.Update(0f);
    }

    internal void UpdateResolution(int outputW, int outputH)
    {
        if (outputW <= 0 || outputH <= 0) return;
        OutputWidth = outputW;
        OutputHeight = outputH;

        DlssMode mode = Mode;
        if (mode == DlssMode.Off || mode == DlssMode.Dlaa)
        {
            RenderWidth = outputW;
            RenderHeight = outputH;
            return;
        }

        if (DlssNativeLoader.IsReady && DlssNativeLoader.IsDlssAvailable &&
            UnityRhiBridge.UnityRhiQueryDlssOptimalSettings(
                (uint)outputW, (uint)outputH, (byte)DlssMath.ToRhiMode(mode),
                out uint rw, out uint rh) != 0 &&
            rw > 0 && rh > 0)
        {
            RenderWidth = (int)rw;
            RenderHeight = (int)rh;
            return;
        }

        DlssMath.ComputeScaledDimensions(outputW, outputH, mode, out int fallbackW, out int fallbackH);
        RenderWidth = fallbackW;
        RenderHeight = fallbackH;
    }

    internal void RecordJitter(float jx, float jy)
    {
        LastJitterX = jx;
        LastJitterY = jy;
    }

    internal void NoteUpscaledFrame(RTHandle handle, int frame, UniversalCameraData cameraData)
    {
        LastUpscaledHandle = handle;
        LastUpscaledFrame = frame;
    }

    internal void NoteWorldPass(int srcW, int srcH, string path)
    {
        LastSrcWidth = srcW;
        LastSrcHeight = srcH;
        LastWorldPassPath = path;
    }

    internal bool TryClaimOverlayCopyForFrame(int frame, Camera cam)
    {
        if (lastOverlayCopyFrame == frame) return false;
        lastOverlayCopyFrame = frame;
        LastCopiedCam = cam != null ? cam.name : string.Empty;
        return true;
    }

    internal void CaptureMainCameraMotionInputs(
        UniversalCameraData cameraData,
        TextureHandle depthIn,
        TextureHandle motionIn,
        int renderW,
        int renderH)
    {
        // Reserved for cross-pass metadata verification when FG is active.
        _ = cameraData;
        _ = depthIn;
        _ = motionIn;
        _ = renderW;
        _ = renderH;
    }

    internal bool IsPrimaryWorldCamera(Camera camera, UniversalCameraData cameraData)
    {
        if (camera == null || cameraData == null) return false;
        if (cameraData.cameraType != CameraType.Game || cameraData.targetTexture != null || cameraData.xrRendering)
            return false;
        if (cameraData.renderType != CameraRenderType.Base)
            return false;

        CameraStateManager mgr = SceneSingleton<CameraStateManager>.i;
        if (mgr != null && mgr.mainCamera != null)
            return ReferenceEquals(camera, mgr.mainCamera);
        return true;
    }

    internal bool IsCockpitOverlayCamera(Camera camera, UniversalCameraData cameraData)
    {
        if (camera == null) return false;
        CameraStateManager mgr = SceneSingleton<CameraStateManager>.i;
        if (mgr != null && mgr.cockpitCamRender != null && ReferenceEquals(camera, mgr.cockpitCamRender))
            return true;
        return cameraData != null && cameraData.renderType == CameraRenderType.Overlay && cameraData.targetTexture == null;
    }

    internal bool RecordWorldPipeline(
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
        if (renderW <= 0 || renderH <= 0 || outputW <= 0 || outputH <= 0)
            return false;

        DlssWorldPass.RecordNrAndSr(
            this, renderGraph, cameraData,
            colorIn, depthIn, motionIn,
            renderW, renderH, outputW, outputH,
            prepareMpb, nrPrepareMpb, debugMpb,
            out outHandle);

        return outHandle.IsValid() && outHandle != colorIn;
    }

    internal DlssSrContext GetOrCreateSrContext(int renderW, int renderH, int outputW, int outputH)
    {
        if (srContext != null && srContext.Matches(renderW, renderH, outputW, outputH))
            return srContext;

        srContext?.Dispose();
        srContext = null;
        try
        {
            srContext = new DlssSrContext(renderW, renderH, outputW, outputH);
            pendingSrReset = true;
            return srContext;
        }
        catch (Exception ex)
        {
            ReportRuntimeError("DLSS-SR context init", ex);
            return null;
        }
    }

    internal DlssNrContext GetOrCreateNrContext(int width, int height)
    {
        if (nrContext != null && nrContext.Matches(width, height))
            return nrContext;

        nrContext?.Dispose();
        nrContext = null;
        try
        {
            nrContext = new DlssNrContext(width, height);
            pendingNrReset = true;
            return nrContext;
        }
        catch (Exception ex)
        {
            ReportRuntimeError("DLSS-NR context init", ex);
            return null;
        }
    }

    internal DlssFgContext GetOrCreateFgContext(int width, int height)
    {
        if (fgContext != null && fgContext.Matches(width, height))
            return fgContext;

        fgContext?.Dispose();
        fgContext = null;
        try
        {
            fgContext = new DlssFgContext(width, height);
            pendingFgReset = true;
            return fgContext;
        }
        catch (Exception ex)
        {
            ReportRuntimeError("DLSS-FG context init", ex);
            return null;
        }
    }

    internal void NotifyOriginShift()
    {
        pendingSrReset = true;
        pendingNrReset = true;
        pendingFgReset = true;
    }

    internal bool ConsumeSrReset(Camera cam)
    {
        bool reset = pendingSrReset;
        pendingSrReset = false;

        if (cam != null)
        {
            Vector3 pos = cam.transform.position;
            Quaternion rot = cam.transform.rotation;
            float fov = cam.fieldOfView;
            if (!ReferenceEquals(lastCamRef, cam) ||
                DlssMath.IsCameraCut(
                    lastCamPos.x, lastCamPos.y, lastCamPos.z, pos.x, pos.y, pos.z,
                    lastCamRot.x, lastCamRot.y, lastCamRot.z, lastCamRot.w, rot.x, rot.y, rot.z, rot.w,
                    lastCamFov, fov))
            {
                reset = true;
            }
            lastCamRef = cam;
            lastCamPos = pos;
            lastCamRot = rot;
            lastCamFov = fov;
        }
        LastSrReset = reset;
        SrEvalCount++;
        if (reset) SrResetCount++;
        return reset;
    }

    internal bool ConsumeNrReset()
    {
        bool reset = pendingNrReset;
        pendingNrReset = false;
        return reset;
    }

    internal bool ConsumeFgReset()
    {
        bool reset = pendingFgReset;
        pendingFgReset = false;
        return reset;
    }

    internal void OnGameAntiAliasingChanged(int dropdownIndex)
    {
        savedMsaaSampleCount = dropdownIndex switch
        {
            1 => 2,
            2 => 4,
            3 => 8,
            _ => 1,
        };
        if (ShouldRunSr && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
        {
            urp.msaaSampleCount = 1;
            msaaOverridden = true;
        }
    }

    internal void ReportRuntimeError(string stage, Exception ex)
    {
        if (warnedRuntimeError) return;
        warnedRuntimeError = true;
        ModLog.WarnOnce("DLSS." + stage, ex);
    }

    private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
    {
        if (rendering == null || rendering.cameraType != CameraType.Game || rendering.targetTexture != null)
            return;

        UniversalAdditionalCameraData data = rendering.GetUniversalAdditionalCameraData();
        if (data == null || data.scriptableRenderer == null)
            return;

        CameraStateManager mgr = SceneSingleton<CameraStateManager>.i;
        Camera main = mgr != null && mgr.mainCamera != null ? mgr.mainCamera : null;
        bool isMain = main == null || ReferenceEquals(rendering, main);

        GetMainActiveOverlayBounds(main, rendering, out Camera firstOverlay, out Camera lastOverlay, out bool inMainStack);

        if (isMain)
        {
            EnsurePasses();
            if (ShouldRunSr || ShouldRunNr)
                data.scriptableRenderer.EnqueuePass(worldPass);
            if (ShouldRunFg || DebugOverlay == DlssDebugOverlay.FgMotionError || DebugOverlay == DlssDebugOverlay.FgMotionCompare)
                data.scriptableRenderer.EnqueuePass(fgPass);
            if (firstOverlay == null && ShouldRunSr && Sharpness > 0.01f)
                data.scriptableRenderer.EnqueuePass(sharpenPass);
        }
        else if (main != null && data.renderType == CameraRenderType.Overlay && inMainStack)
        {
            EnsurePasses();
            if (ReferenceEquals(rendering, firstOverlay) && (ShouldRunSr || ShouldRunNr))
                data.scriptableRenderer.EnqueuePass(cockpitCopyPass);
            if (ReferenceEquals(rendering, lastOverlay) && ShouldRunSr && Sharpness > 0.01f)
                data.scriptableRenderer.EnqueuePass(sharpenPass);
        }
    }

    private static void GetMainActiveOverlayBounds(
        Camera main,
        Camera rendering,
        out Camera firstOverlay,
        out Camera lastOverlay,
        out bool inMainStack)
    {
        firstOverlay = null;
        lastOverlay = null;
        inMainStack = false;
        if (main == null) return;

        UniversalAdditionalCameraData mainData = main.GetUniversalAdditionalCameraData();
        if (mainData == null || mainData.cameraStack == null) return;

        List<Camera> stack = mainData.cameraStack;
        for (int i = 0; i < stack.Count; i++)
        {
            Camera cam = stack[i];
            if (cam == null || !cam.isActiveAndEnabled) continue;
            if (firstOverlay == null) firstOverlay = cam;
            lastOverlay = cam;
            if (ReferenceEquals(cam, rendering)) inMainStack = true;
        }
    }

    private void EnsureMaterials()
    {
        if (srPrepareMaterial == null)
        {
            Shader s = AssetStore.Shader(BundleName, "Boscali/DlssPrepareInputs");
            if (s != null) srPrepareMaterial = CoreUtils.CreateEngineMaterial(s);
        }
        if (nrPrepareMaterial == null)
        {
            Shader s = AssetStore.Shader(BundleName, "Boscali/DlssNrPrepareInputs");
            if (s != null) nrPrepareMaterial = CoreUtils.CreateEngineMaterial(s);
        }
        if (fgPrepareMaterial == null)
        {
            Shader s = AssetStore.Shader(BundleName, "Boscali/DlssFgPrepareInputs");
            if (s != null) fgPrepareMaterial = CoreUtils.CreateEngineMaterial(s);
        }
        if (srPrepareMaterial == null)
            Plugin.Logger?.LogWarning("[DLSS] Missing Boscali/DlssPrepareInputs shader in core-dlss.bsa.");
    }

    private void EnsurePasses()
    {
        if (worldPass == null) worldPass = new DlssWorldPass(this);
        if (cockpitCopyPass == null) cockpitCopyPass = new DlssCockpitWorldCopyPass(this);
        if (sharpenPass == null) sharpenPass = new DlssSharpenPass(this);
        if (fgPass == null) fgPass = new DlssFgValidateAndSubmitPass(this);
    }

    private void SetCameraHook(bool enable)
    {
        if (enable == cameraHooked) return;
        cameraHooked = enable;
        if (enable) RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        else RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
    }

    private void UpdateWaterPlaneMotionMode(bool active)
    {
        if (!active)
        {
            RestoreWaterPlaneMotionMode();
            return;
        }

        LevelInfo info = NetworkSceneSingleton<LevelInfo>.i;
        Transform wp = info != null ? info.waterPlane : null;
        if (wp == null)
        {
            RestoreWaterPlaneMotionMode();
            return;
        }

        if (!ReferenceEquals(wp, trackedWaterPlane))
        {
            RestoreWaterPlaneMotionMode();
            trackedWaterPlane = wp;
            wp.GetComponentsInChildren(true, waterRenderers);
            savedWaterMvModes.Clear();
            for (int i = 0; i < waterRenderers.Count; i++)
            {
                Renderer r = waterRenderers[i];
                savedWaterMvModes.Add(r != null ? r.motionVectorGenerationMode : MotionVectorGenerationMode.Object);
            }
        }

        for (int i = 0; i < waterRenderers.Count; i++)
        {
            Renderer r = waterRenderers[i];
            if (r != null && r.motionVectorGenerationMode != MotionVectorGenerationMode.Camera)
                r.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
        }
    }

    private void RestoreWaterPlaneMotionMode()
    {
        for (int i = 0; i < waterRenderers.Count; i++)
        {
            Renderer r = waterRenderers[i];
            if (r != null && i < savedWaterMvModes.Count)
                r.motionVectorGenerationMode = savedWaterMvModes[i];
        }
        waterRenderers.Clear();
        savedWaterMvModes.Clear();
        trackedWaterPlane = null;
    }

    private void UpdateMsaaGuard(bool active)
    {
        if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)) return;
        if (active)
        {
            if (!msaaOverridden)
            {
                savedMsaaSampleCount = urp.msaaSampleCount;
                msaaOverridden = true;
            }
            if (urp.msaaSampleCount != 1)
                urp.msaaSampleCount = 1;
        }
        else if (msaaOverridden)
        {
            urp.msaaSampleCount = savedMsaaSampleCount;
            msaaOverridden = false;
        }
    }

    public void DescribeFx(IDictionary<string, object> state)
    {
        if (state == null) return;
        state["dlss.status"] = DlssNativeLoader.Status.ToString();
        state["dlss.detail"] = DlssNativeLoader.StatusDetail;
        state["dlss.mode"] = Mode.ToString();
        state["dlss.preset"] = Preset.ToString();
        state["dlss.renderRes"] = $"{RenderWidth}x{RenderHeight}";
        state["dlss.outputRes"] = $"{OutputWidth}x{OutputHeight}";
        state["dlss.mipBias"] = mipBias.ActiveBias;
        state["dlss.srActive"] = ShouldRunSr;
        state["dlss.nrAvailable"] = DlssNativeLoader.IsDlssNrAvailable;
        state["dlss.nrActive"] = ShouldRunNr;
        state["dlss.fgAvailable"] = DlssNativeLoader.IsFrameGenAvailable;
        state["dlss.fgProxy"] = DlssNativeLoader.IsSwapChainProxyActive;
        if (DlssNativeLoader.IsReady)
        {
            state["dlss.events"] = UnityRhiBridge.UnityRhiGetCommandStreamEventCount();
            state["dlss.dropped"] = UnityRhiBridge.UnityRhiGetDroppedCommandStreamCount();
            state["dlss.deviceRemoved"] = UnityRhiBridge.UnityRhiGetDeviceRemovedReason();
            state["dlss.lastCreate"] = UnityRhiBridge.UnityRhiGetDlssLastCreateResult();
            state["dlss.lastEval"] = UnityRhiBridge.UnityRhiGetDlssLastEvaluateResult();
        }
    }

    public void ResetForScene()
    {
        LastUpscaledHandle = null;
        LastUpscaledFrame = -1;
        lastOverlayCopyFrame = -1;
        SrResetCount = 0;
        SrEvalCount = 0;
        LastSrReset = false;
        lastCamRef = null;
        NotifyOriginShift();
        srContext?.ResetHistory();
        nrContext?.ResetHistory();
        fgContext?.ResetHistory();
        mipBias.RestoreAll();
        RestoreWaterPlaneMotionMode();
    }

    public void ReleaseFx()
    {
        SetCameraHook(false);
        UpdateMsaaGuard(false);
        RestoreWaterPlaneMotionMode();
        mipBias.RestoreAll();
        LastUpscaledHandle = null;
        LastUpscaledFrame = -1;
        lastOverlayCopyFrame = -1;

        srContext?.Dispose(); srContext = null;
        nrContext?.Dispose(); nrContext = null;
        fgContext?.Dispose(); fgContext = null;
        UnityRhiBridge.ResetCachedPointers();
    }

    public void Dispose()
    {
        ReleaseFx();
        if (srPrepareMaterial != null) { CoreUtils.Destroy(srPrepareMaterial); srPrepareMaterial = null; }
        if (nrPrepareMaterial != null) { CoreUtils.Destroy(nrPrepareMaterial); nrPrepareMaterial = null; }
        if (fgPrepareMaterial != null) { CoreUtils.Destroy(fgPrepareMaterial); fgPrepareMaterial = null; }
        if (ReferenceEquals(Live, this)) Live = null;
    }
}
