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
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Effects.Dlss;

internal sealed class DlssService : ITickRunner, ISceneService, IClientEffect, IDisposable
{
    internal const string BundleName = "BoscaliSummer.Dlss.dlss.bundle";

    private readonly DlssMipBiasController mipBias = new DlssMipBiasController();
    private EffectsSettings settings;
    private DlssMode cachedMode = DlssMode.Off;
    private DlssModelPreset cachedPreset = DlssModelPreset.TransformerK;
    private float cachedSharpness;
    private bool cachedMipBias;
    private bool cachedNrEnabled;
    private DlssNrStyleMode cachedNrStyle = DlssNrStyleMode.Default;
    private float cachedNrIntensity = 0.75f;
    private float cachedNrLocalTone = 1f;
    private float cachedNrLocalStructure = 1f;
    private bool cachedFgEnabled;
    private ReflexMode cachedReflexMode = ReflexMode.Off;
    private Material srPrepareMaterial;
    private Material nrPrepareMaterial;
    private Material fgPrepareMaterial;

    private DlssSrContext srContext;
    private DlssNrContext nrContext;
    private DlssFgContext fgContext;

    private DlssWorldPass worldPass;
    private DlssCockpitWorldCopyPass cockpitCopyPass;
    private DlssFgValidateAndSubmitPass fgPass;

    private bool cameraHooked;
    private bool shadersAttempted;
    private bool msaaOverridden;
    private UniversalRenderPipelineAsset msaaAsset;
    private int savedMsaaSampleCount = 1;
    private bool warnedRuntimeError;

    private int cachedQueryOutW;
    private int cachedQueryOutH;
    private DlssMode cachedQueryMode = (DlssMode)255;
    private bool cachedQueryReady;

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
    internal static bool IsSrActive => Live != null && Live.ShouldRunSr;
    internal static bool HasSrContext => Live != null && Live.srContext != null;
    internal static bool HasNrContext => Live != null && Live.nrContext != null;
    internal static bool HasFgContext => Live != null && Live.fgContext != null;
    internal static bool ShowSrSubSettings =>
        DlssNativeLoader.IsReady && DlssNativeLoader.IsDlssAvailable && Live != null && Live.Mode != DlssMode.Off;
    internal static bool ShowNrToggle =>
        DlssNativeLoader.IsReady && DlssNativeLoader.IsDlssNrAvailable;
    internal static bool ShowNrSubSettings =>
        ShowNrToggle && Live != null && Live.cachedNrEnabled;
    internal static bool ShowFgToggle =>
        DlssNativeLoader.IsReady && DlssNativeLoader.IsFrameGenAvailable && DlssNativeLoader.IsSwapChainProxyActive;

    public string EffectId => "dlss";

    internal Material SrPrepareMaterial => srPrepareMaterial;
    internal Material NrPrepareMaterial => nrPrepareMaterial;
    internal Material FgPrepareMaterial => fgPrepareMaterial;

    internal int RenderWidth { get; private set; } = 1920;
    internal int RenderHeight { get; private set; } = 1080;
    internal int OutputWidth { get; private set; } = 1920;
    internal int OutputHeight { get; private set; } = 1080;
    internal int NgxQueryCount { get; private set; }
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

    internal DlssMode Mode => cachedMode;
    internal DlssModelPreset Preset => cachedPreset;
    internal float Sharpness => cachedSharpness;
    internal bool MipBiasEnabled => cachedMipBias;
    internal DlssNrStyleMode NrStyle => cachedNrStyle;
    internal float NrIntensity => cachedNrIntensity;
    internal float NrLocalTone => cachedNrLocalTone;
    internal float NrLocalStructure => cachedNrLocalStructure;
    internal ReflexMode ReflexMode => cachedReflexMode;

    internal bool ShouldRunSr =>
        cachedMode != DlssMode.Off &&
        DlssNativeLoader.IsReady &&
        DlssNativeLoader.IsDlssAvailable &&
        srPrepareMaterial != null;

    internal bool ShouldRunNr =>
        cachedNrEnabled &&
        DlssNativeLoader.IsReady &&
        DlssNativeLoader.IsDlssNrAvailable &&
        nrPrepareMaterial != null;

    internal bool ShouldRunFg =>
        cachedFgEnabled &&
        DlssNativeLoader.IsReady &&
        DlssNativeLoader.IsFrameGenAvailable &&
        DlssNativeLoader.IsSwapChainProxyActive &&
        fgPrepareMaterial != null;

    internal void Configure(EffectsSettings value)
    {
        BindSettings(settings, subscribe: false);
        settings = value;
        BindSettings(settings, subscribe: true);
        SyncSettingsCache();
        Live = this;
    }

    private void BindSettings(EffectsSettings value, bool subscribe)
    {
        if (value == null) return;
        if (subscribe)
        {
            value.DlssMode.SettingChanged += OnSettingChanged;
            value.DlssModelPreset.SettingChanged += OnSettingChanged;
            value.DlssSharpness.SettingChanged += OnSettingChanged;
            value.DlssMipBias.SettingChanged += OnSettingChanged;
            value.DlssNrEnabled.SettingChanged += OnSettingChanged;
            value.DlssNrStyle.SettingChanged += OnSettingChanged;
            value.DlssNrIntensity.SettingChanged += OnSettingChanged;
            value.DlssNrLocalTone.SettingChanged += OnSettingChanged;
            value.DlssNrLocalStructure.SettingChanged += OnSettingChanged;
            value.DlssFgEnabled.SettingChanged += OnSettingChanged;
            value.ReflexMode.SettingChanged += OnSettingChanged;
        }
        else
        {
            value.DlssMode.SettingChanged -= OnSettingChanged;
            value.DlssModelPreset.SettingChanged -= OnSettingChanged;
            value.DlssSharpness.SettingChanged -= OnSettingChanged;
            value.DlssMipBias.SettingChanged -= OnSettingChanged;
            value.DlssNrEnabled.SettingChanged -= OnSettingChanged;
            value.DlssNrStyle.SettingChanged -= OnSettingChanged;
            value.DlssNrIntensity.SettingChanged -= OnSettingChanged;
            value.DlssNrLocalTone.SettingChanged -= OnSettingChanged;
            value.DlssNrLocalStructure.SettingChanged -= OnSettingChanged;
            value.DlssFgEnabled.SettingChanged -= OnSettingChanged;
            value.ReflexMode.SettingChanged -= OnSettingChanged;
        }
    }

    private void OnSettingChanged(object sender, EventArgs e) => SyncSettingsCache();

    private void SyncSettingsCache()
    {
        if (settings == null)
        {
            cachedMode = DlssMode.Off;
            cachedPreset = DlssModelPreset.TransformerK;
            cachedSharpness = 0f;
            cachedMipBias = false;
            cachedNrEnabled = false;
            cachedNrStyle = DlssNrStyleMode.Default;
            cachedNrIntensity = 0.75f;
            cachedNrLocalTone = 1f;
            cachedNrLocalStructure = 1f;
            cachedFgEnabled = false;
            cachedReflexMode = ReflexMode.Off;
            return;
        }
        cachedMode = settings.DlssMode.Value;
        cachedPreset = settings.DlssModelPreset.Value;
        cachedSharpness = Mathf.Clamp01(settings.DlssSharpness.Value);
        cachedMipBias = settings.DlssMipBias.Value;
        cachedNrEnabled = settings.DlssNrEnabled.Value;
        cachedNrStyle = settings.DlssNrStyle.Value;
        cachedNrIntensity = Mathf.Clamp01(settings.DlssNrIntensity.Value);
        cachedNrLocalTone = Mathf.Clamp01(settings.DlssNrLocalTone.Value);
        cachedNrLocalStructure = Mathf.Clamp01(settings.DlssNrLocalStructure.Value);
        cachedFgEnabled = settings.DlssFgEnabled.Value;
        cachedReflexMode = settings.ReflexMode.Value;
    }

    internal static string GetModeGate()
    {
        if (DlssNativeLoader.IsReady && DlssNativeLoader.IsDlssAvailable) return null;
        if (DlssNativeLoader.Status == DlssNativeStatus.Initializing)
            return "Initializing DLSS runtime...";
        if (DlssNativeLoader.Status == DlssNativeStatus.NotInitialized)
            return SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12
                ? null : $"Requires Direct3D 12 (active: {SystemInfo.graphicsDeviceType}).";
        return DlssNativeLoader.StatusDetail;
    }

    internal static string BuildStatusSummary(out int stateCode)
    {
        if (IsSrActive)
        {
            stateCode = 1;
            string preset = FormatPresetShort(Live.Preset);
            if (Live.Mode == DlssMode.Dlaa)
                return $"Active \u00b7 DLAA ({Live.OutputWidth}x{Live.OutputHeight}) \u00b7 {preset} \u00b7 {MfdStrings.SettingsUi.DlssAttribution}";
            return $"Active \u00b7 {Live.Mode} ({Live.RenderWidth}x{Live.RenderHeight} -> {Live.OutputWidth}x{Live.OutputHeight}) \u00b7 {preset} \u00b7 {MfdStrings.SettingsUi.DlssAttribution}";
        }
        if (DlssNativeLoader.IsReady && DlssNativeLoader.IsDlssAvailable)
        {
            stateCode = 0;
            return $"Ready (D3D12 / RTX) \u00b7 Off \u00b7 {MfdStrings.SettingsUi.DlssAttribution}";
        }
        if (DlssNativeLoader.Status == DlssNativeStatus.NotInitialized)
        {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12)
            {
                stateCode = 2;
                return $"Requires Direct3D 12 (-force-d3d12 in Steam Launch Options) \u00b7 {MfdStrings.SettingsUi.DlssAttribution}";
            }
            stateCode = 0;
            return $"Off (loads when enabled) \u00b7 {MfdStrings.SettingsUi.DlssAttribution}";
        }
        if (DlssNativeLoader.Status == DlssNativeStatus.Initializing)
        {
            stateCode = 0;
            return $"Initializing UnityRHI / NGX... \u00b7 {MfdStrings.SettingsUi.DlssAttribution}";
        }
        if (DlssNativeLoader.Status == DlssNativeStatus.NotD3D12)
        {
            stateCode = 2;
            return $"Requires Direct3D 12 (-force-d3d12 in Steam Launch Options) \u00b7 {MfdStrings.SettingsUi.DlssAttribution}";
        }
        stateCode = 2;
        return $"Unavailable ({DlssNativeLoader.StatusDetail}) \u00b7 {MfdStrings.SettingsUi.DlssAttribution}";
    }

    private static string FormatPresetShort(DlssModelPreset preset) => preset switch
    {
        DlssModelPreset.TransformerK => "Transformer K",
        DlssModelPreset.TransformerJ => "Transformer J",
        _ => "Driver default",
    };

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

        // Run Reflex independently of Dlss.Mode so users can enable low latency without triggering DlssNativeLoader.
        ReflexNative.ApplyAndSleep(cachedReflexMode, ShouldRunFg);

        bool wantsAny = cachedMode != DlssMode.Off ||
                        cachedNrEnabled ||
                        cachedFgEnabled ||
                        DebugOverlay != DlssDebugOverlay.Off;

        // Defer native DLL unpacking / UnityRHI / NGX init until a DLSS feature is enabled
        // (avoids the transient boot VRAM spike measured in #122 even with Mode=Off).
        if (wantsAny)
        {
            DlssNativeLoader.BeginPreload();
            DlssNativeLoader.PollLoad();
        }
        else if (DlssNativeLoader.Status == DlssNativeStatus.Initializing)
        {
            DlssNativeLoader.PollLoad();
        }

        if (wantsAny && !shadersAttempted && DlssNativeLoader.IsReady)
        {
            shadersAttempted = true;
            EnsureMaterials();
        }

        bool srActive = ShouldRunSr;
        bool nrActive = ShouldRunNr;
        bool fgActive = ShouldRunFg;
        bool debugFg = DebugOverlay == DlssDebugOverlay.FgMotionError || DebugOverlay == DlssDebugOverlay.FgMotionCompare;
        bool active = srActive || nrActive || fgActive || DebugOverlay != DlssDebugOverlay.Off;

        SetCameraHook(active);

        if (!srActive && srContext != null)
        {
            srContext.Dispose();
            srContext = null;
            LastUpscaledHandle = null;
            LastUpscaledFrame = -1;
            lastOverlayCopyFrame = -1;
            LastWorldPassPath = "None";
            lastCamRef = null;
        }
        if (!nrActive && nrContext != null)
        {
            nrContext.Dispose();
            nrContext = null;
        }
        if (!fgActive && !debugFg && fgContext != null)
        {
            if (DlssNativeLoader.IsReady && DlssNativeLoader.IsSwapChainProxyActive)
                UnityRhiBridge.UnityRhiSetFrameGenerationEnabled(0);
            fgContext.Dispose();
            fgContext = null;
        }

        UpdateMsaaGuard(srActive);
        UpdateWaterPlaneMotionMode(active);

        if (srActive && MipBiasEnabled)
            mipBias.Update(DlssMath.ComputeNegativeMipBias(RenderWidth, OutputWidth));
        else
            mipBias.Update(0f);
    }

    internal void UpdateResolution(int outputW, int outputH)
    {
        if (outputW <= 0 || outputH <= 0) return;

        DlssMode mode = Mode;
        bool ready = DlssNativeLoader.IsReady && DlssNativeLoader.IsDlssAvailable;
        if (outputW == cachedQueryOutW && outputH == cachedQueryOutH && mode == cachedQueryMode && ready == cachedQueryReady)
            return;

        cachedQueryOutW = outputW;
        cachedQueryOutH = outputH;
        cachedQueryMode = mode;
        cachedQueryReady = ready;
        OutputWidth = outputW;
        OutputHeight = outputH;

        if (mode == DlssMode.Off || mode == DlssMode.Dlaa)
        {
            RenderWidth = outputW;
            RenderHeight = outputH;
            return;
        }

        if (ready)
        {
            NgxQueryCount++;
            if (UnityRhiBridge.UnityRhiQueryDlssOptimalSettings(
                    (uint)outputW, (uint)outputH, (byte)DlssMath.ToRhiMode(mode),
                    out uint rw, out uint rh) != 0 &&
                rw > 0 && rh > 0)
            {
                RenderWidth = (int)rw;
                RenderHeight = (int)rh;
                return;
            }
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

    internal static Camera ResolvePrimaryWorldCamera()
    {
        CameraStateManager mgr = SceneSingleton<CameraStateManager>.i;
        if (mgr != null && mgr.mainCamera != null)
            return mgr.mainCamera;
        return Camera.main;
    }

    internal bool IsPrimaryWorldCamera(Camera camera, UniversalCameraData cameraData)
    {
        if (camera == null || cameraData == null) return false;
        if (cameraData.cameraType != CameraType.Game || cameraData.targetTexture != null || cameraData.xrRendering)
            return false;
        if (cameraData.renderType != CameraRenderType.Base || !cameraData.isDefaultViewport)
            return false;
        if (camera.pixelWidth < 320 || camera.pixelHeight < 180)
            return false;

        Camera primary = ResolvePrimaryWorldCamera();
        return primary != null && ReferenceEquals(camera, primary);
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

    internal void EnsureMsaaDisabledIfActive()
    {
        if (ShouldRunSr)
            UpdateMsaaGuard(true);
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
        if (ShouldRunSr)
            UpdateMsaaGuard(true);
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

        Camera main = ResolvePrimaryWorldCamera();
        if (main == null) return;

        bool debugFg = DebugOverlay == DlssDebugOverlay.FgMotionError || DebugOverlay == DlssDebugOverlay.FgMotionCompare;

        if (ReferenceEquals(rendering, main))
        {
            if (data.renderType != CameraRenderType.Base || rendering.pixelWidth < 320 || rendering.pixelHeight < 180)
                return;
            EnsurePasses();
            if (ShouldRunSr || ShouldRunNr)
                data.scriptableRenderer.EnqueuePass(worldPass);
            if (ShouldRunFg || debugFg)
                data.scriptableRenderer.EnqueuePass(fgPass);
        }
        else if (data.renderType == CameraRenderType.Overlay)
        {
            Camera firstOverlay = GetMainFirstActiveOverlay(main);
            if (firstOverlay != null && ReferenceEquals(rendering, firstOverlay) && (ShouldRunSr || ShouldRunNr))
            {
                EnsurePasses();
                data.scriptableRenderer.EnqueuePass(cockpitCopyPass);
            }
        }
    }

    private static Camera GetMainFirstActiveOverlay(Camera main)
    {
        if (main == null) return null;
        UniversalAdditionalCameraData mainData = main.GetUniversalAdditionalCameraData();
        if (mainData == null || mainData.cameraStack == null) return null;

        List<Camera> stack = mainData.cameraStack;
        for (int i = 0; i < stack.Count; i++)
        {
            Camera cam = stack[i];
            if (cam != null && cam.isActiveAndEnabled)
                return cam;
        }
        return null;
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
        if (active)
        {
            if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)) return;
            if (msaaOverridden && msaaAsset != null && !ReferenceEquals(msaaAsset, urp))
            {
                msaaAsset.msaaSampleCount = savedMsaaSampleCount;
                msaaAsset = null;
                msaaOverridden = false;
            }
            if (!msaaOverridden)
            {
                msaaAsset = urp;
                savedMsaaSampleCount = urp.msaaSampleCount;
                msaaOverridden = true;
            }
            else if (urp.msaaSampleCount > 1)
            {
                savedMsaaSampleCount = urp.msaaSampleCount;
            }
            if (urp.msaaSampleCount != 1)
                urp.msaaSampleCount = 1;
        }
        else if (msaaOverridden)
        {
            if (msaaAsset != null)
                msaaAsset.msaaSampleCount = savedMsaaSampleCount;
            msaaAsset = null;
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
        state["dlss.hasSrContext"] = srContext != null;
        state["dlss.ngxQueries"] = NgxQueryCount;
        state["dlss.nrAvailable"] = DlssNativeLoader.IsDlssNrAvailable;
        state["dlss.nrActive"] = ShouldRunNr;
        state["dlss.fgAvailable"] = DlssNativeLoader.IsFrameGenAvailable;
        state["dlss.fgProxy"] = DlssNativeLoader.IsSwapChainProxyActive;
        state["dlss.reflexMode"] = ReflexMode.ToString();
        state["dlss.reflexState"] = ReflexNative.DiagnosticState;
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
        mipBias.ScheduleSceneCatchup();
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
        BindSettings(settings, subscribe: false);
        settings = null;
        SyncSettingsCache();
        ReleaseFx();
        ReflexNative.Shutdown();
        if (srPrepareMaterial != null) { CoreUtils.Destroy(srPrepareMaterial); srPrepareMaterial = null; }
        if (nrPrepareMaterial != null) { CoreUtils.Destroy(nrPrepareMaterial); nrPrepareMaterial = null; }
        if (fgPrepareMaterial != null) { CoreUtils.Destroy(fgPrepareMaterial); fgPrepareMaterial = null; }
        AssetStore.ReleaseBundle(BundleName, true);
        shadersAttempted = false;
        if (ReferenceEquals(Live, this)) Live = null;
    }
}
