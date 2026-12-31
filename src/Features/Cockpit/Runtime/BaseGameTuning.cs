using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Scripting;
using BoscaliSummer.Core.Effects.Dlss;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// Caps the game's own graphics for more FPS (LOD, shadows, render scale, MSAA, grass, trees), silences far unit sounds,
/// and restores the player's values when off.
/// </summary>
internal sealed class BaseGameTuning : MonoBehaviour, ISceneService
{
    private PerformanceSettings settings;

    private bool lodApplied;
    private float lodOriginal = 1f;
    private float lodCap = ClientTuningMath.LodBiasCap;
    private bool shadowApplied;
    private float shadowOriginal;
    private float shadowCap = ClientTuningMath.ShadowDistanceCapMeters;

    private UniversalRenderPipelineAsset shadowAsset;
    private UniversalRenderPipelineAsset cascadeAsset;
    private int cascadeOriginal;
    private int cascadeCap;
    private UniversalRenderPipelineAsset addLightAsset;
    private int addLightOriginal;
    private UniversalRenderPipelineAsset addLightsCountAsset;
    private int addLightsCountOriginal;
    private FxQualityOverride fxQualityCurrent = FxQualityOverride.Game;
    private FxQualityOverride lastLoggedFxQuality = FxQualityOverride.Game;
    private bool softParticlesApplied, softParticlesOriginal;
    private bool realtimeProbesApplied, realtimeProbesOriginal;
    private bool skinWeightsApplied;
    private SkinWeights skinWeightsOriginal;
    private bool scaleApplied;
    private float scaleOriginal = 1f;
    private UniversalRenderPipelineAsset scaleAsset;
    private float scaleCap = ClientTuningMath.RenderScaleCap;
    private UniversalRenderPipelineAsset upscalerAsset;
    private UpscalingFilterSelection upscalerOriginal;
    private UpscalerFilterCap upscalerWanted;
    private bool upscalerApplied;
    private bool stpChecked;
    private bool stpSupported;
    private bool particleBudgetApplied;
    private int particleBudgetOriginal;
    private bool bgPrioritySaved;
    private ThreadPriority bgPriorityOriginal;
    private bool bgPriorityFlight;
    private bool gcSliceSaved;
    private ulong gcSliceOriginal;
    private bool bgCapEnabled = true;
    private const float CapHoldIntervalSeconds = 1f;
    private bool focusHooked;
    private bool memoryHooked;
    private bool pendingUnloadUnused;
    private bool lowMemoryLogged;
    private bool hasLastMemoryUsage;
    private ApplicationMemoryUsage lastMemoryUsage;
    private int lastResetFrame = -1;
    private float nextCapHoldAt;
    private static bool loggedCapabilities;
    private static bool asyncUploadTuned;
    private static bool audioVoicesConfigured;
    private UniversalRenderPipelineAsset msaaAsset;
    private int msaaOriginal = 1, msaaCap;
    private bool tracesApplied;
    private StackTraceLogType logTraceOriginal, warningTraceOriginal;
    private BepInEx.Configuration.ConfigFile subscribedConfig;
    private bool dirty = true;
    private bool lastDlssActive;
    private readonly DistantAudioCuller audioCuller = new DistantAudioCuller();
    private static BaseGameTuning activeInstance;

    internal static bool ShouldAllowAudioPlay(AudioSource src)
    {
        BaseGameTuning inst = activeInstance;
        return inst == null || !inst.Usable || inst.audioCuller.ShouldAllowPlay(src);
    }

    internal static void OnUnitAudioAwake(Unit unit)
    {
        BaseGameTuning inst = activeInstance;
        if (inst != null && inst.Usable) inst.audioCuller.OnUnitAwake(unit);
    }

    internal static void OnUnitAudioInitialize(Unit unit)
    {
        BaseGameTuning inst = activeInstance;
        if (inst != null && inst.Usable) inst.audioCuller.OnUnitInitialize(unit);
    }

    public void Configure(PerformanceSettings config)
    {
        activeInstance = this;
        if (subscribedConfig != null)
        {
            subscribedConfig.SettingChanged -= OnSettingChanged;
            subscribedConfig = null;
        }
        settings = config;
        subscribedConfig = config?.LodBiasFloor?.ConfigFile;
        if (subscribedConfig != null) subscribedConfig.SettingChanged += OnSettingChanged;
        if (!focusHooked)
        {
            Application.focusChanged += OnFocusChanged;
            focusHooked = true;
        }
        if (!memoryHooked)
        {
            Application.lowMemory += OnLowMemory;
            Application.memoryUsageChanged += OnMemoryUsageChanged;
            memoryHooked = true;
        }
        ApplyGcTimeSlice();
        ApplyAsyncUploadTuningOnce();
        LogCapabilitiesOnce();
        FxBus.ProfileChanged -= OnProfileChanged;
        FxBus.ProfileChanged += OnProfileChanged;
        dirty = true;
        ResetForScene();
    }

    public void ResetForScene()
    {
        int frame = Time.frameCount;
        if (lastResetFrame == frame && !dirty) return;
        lastResetFrame = frame;

        RestoreAll();
        if (ClientTuningMath.ShouldTrimUnusedAssets(pendingUnloadUnused, inMission: false))
        {
            pendingUnloadUnused = false;
            lowMemoryLogged = false;
            try { Resources.UnloadUnusedAssets(); }
            catch (Exception error) { ModLog.WarnOnce("Performance.UnloadUnused", error); }
        }
        dirty = false;
        nextCapHoldAt = 0f;
        ApplyWanted();
        ApplyBackgroundInterval(Application.isFocused);
        EnsureAudioVirtualVoices();
    }

    private static void ApplyAsyncUploadTuningOnce()
    {
        if (asyncUploadTuned || Application.isBatchMode || GameManager.IsHeadless) return;
        asyncUploadTuned = true;
        try
        {
            if (QualitySettings.asyncUploadBufferSize < 64)
                QualitySettings.asyncUploadBufferSize = 64;
            if (!QualitySettings.asyncUploadPersistentBuffer)
                QualitySettings.asyncUploadPersistentBuffer = true;
        }
        catch (Exception error)
        {
            ModLog.WarnOnce("Performance.AsyncUpload", error);
        }
    }

    private void EnsureAudioVirtualVoices()
    {
        if (audioVoicesConfigured || Application.isBatchMode || GameManager.IsHeadless) return;
        try
        {
            AudioConfiguration cfg = AudioSettings.GetConfiguration();
            if (cfg.numRealVoices > 1 && cfg.numVirtualVoices < 2048)
            {
                int prev = cfg.numVirtualVoices;
                cfg.numVirtualVoices = 2048;
                AudioSettings.Reset(cfg);
                AudioConfiguration after = AudioSettings.GetConfiguration();
                Plugin.Logger?.LogInfo($"Audio: scene voice config virtual {prev} -> {after.numVirtualVoices} (real={after.numRealVoices}).");
            }
            audioVoicesConfigured = true;
        }
        catch (Exception error)
        {
            audioVoicesConfigured = true;
            ModLog.WarnOnce("Performance.AudioConfig", error);
        }
    }

    private void OnDisable()
    {
        lastResetFrame = -1;
        RestoreAll();
    }

    private void OnDestroy()
    {
        lastResetFrame = -1;
        if (subscribedConfig != null)
        {
            subscribedConfig.SettingChanged -= OnSettingChanged;
            subscribedConfig = null;
        }
        if (focusHooked)
        {
            Application.focusChanged -= OnFocusChanged;
            focusHooked = false;
        }
        if (memoryHooked)
        {
            Application.lowMemory -= OnLowMemory;
            Application.memoryUsageChanged -= OnMemoryUsageChanged;
            memoryHooked = false;
        }
        RestoreGcTimeSlice();
        RestoreBackgroundPriority();
        FxBus.ProfileChanged -= OnProfileChanged;
        if (ReferenceEquals(activeInstance, this)) activeInstance = null;
        RestoreAll();
    }

    private void OnFocusChanged(bool focused) => ApplyBackgroundInterval(focused);

    private void OnLowMemory()
    {
        pendingUnloadUnused = true;
        if (lowMemoryLogged) return;
        lowMemoryLogged = true;
        LogMemoryPressure("lowMemory");
    }

    private void OnMemoryUsageChanged(in ApplicationMemoryUsageChange change)
    {
        ApplicationMemoryUsage usage = change.memoryUsage;
        if (usage >= ApplicationMemoryUsage.High)
            pendingUnloadUnused = true;
        else
            lowMemoryLogged = false;

        if (hasLastMemoryUsage && usage == lastMemoryUsage) return;
        hasLastMemoryUsage = true;
        lastMemoryUsage = usage;
        LogMemoryPressure("usage=" + usage);
    }

    private static void LogMemoryPressure(string trigger)
    {
        try
        {
            ulong texMb = Texture.currentTextureMemory / (1024UL * 1024UL);
            if (GpuVramProbe.TryQuery(out ulong usedBytes, out ulong budgetBytes) && budgetBytes > 0UL)
            {
                ulong usedMb = usedBytes / (1024UL * 1024UL);
                ulong budgetMb = budgetBytes / (1024UL * 1024UL);
                ulong pct = (usedBytes * 100UL) / budgetBytes;
                Plugin.Logger?.LogWarning(
                    $"Performance: memory pressure ({trigger}) vram={usedMb}/{budgetMb} MB ({pct}%), texMem={texMb} MB.");
            }
            else
            {
                Plugin.Logger?.LogWarning(
                    $"Performance: memory pressure ({trigger}) texMem={texMb} MB.");
            }
        }
        catch (Exception error)
        {
            ModLog.WarnOnce("Performance.MemoryPressureLog", error);
        }
    }

    private void ApplyBackgroundInterval(bool focused)
    {
        if (Application.isBatchMode || GameManager.IsHeadless) return;
        int target = ClientTuningMath.PlanBackgroundFrameInterval(Usable && bgCapEnabled, focused);
        if (OnDemandRendering.renderFrameInterval != target)
            OnDemandRendering.renderFrameInterval = target;
    }

    private void ApplyGcTimeSlice()
    {
        try
        {
            if (!GarbageCollector.isIncremental) return;
            if (!gcSliceSaved)
            {
                gcSliceOriginal = GarbageCollector.incrementalTimeSliceNanoseconds;
                gcSliceSaved = true;
            }
            if (GarbageCollector.incrementalTimeSliceNanoseconds != ClientTuningMath.IncrementalGcSliceNs)
                GarbageCollector.incrementalTimeSliceNanoseconds = ClientTuningMath.IncrementalGcSliceNs;
        }
        catch (Exception error)
        {
            ModLog.WarnOnce("Performance.GcSlice", error);
        }
    }

    private void RestoreGcTimeSlice()
    {
        if (!gcSliceSaved) return;
        gcSliceSaved = false;
        try { GarbageCollector.incrementalTimeSliceNanoseconds = gcSliceOriginal; }
        catch (Exception error) { ModLog.WarnOnce("Performance.GcSliceRestore", error); }
    }

    private void SyncBackgroundPriority()
    {
        bool inFlight = MissionManager.IsRunning;
        if (inFlight == bgPriorityFlight && bgPrioritySaved) return;
        bgPriorityFlight = inFlight;
        try
        {
            if (!bgPrioritySaved)
            {
                bgPriorityOriginal = Application.backgroundLoadingPriority;
                bgPrioritySaved = true;
            }
            ThreadPriority target = inFlight ? ThreadPriority.Low : bgPriorityOriginal;
            if (Application.backgroundLoadingPriority != target)
                Application.backgroundLoadingPriority = target;
        }
        catch (Exception error)
        {
            ModLog.WarnOnce("Performance.BgLoadPriority", error);
        }
    }

    private void RestoreBackgroundPriority()
    {
        if (!bgPrioritySaved) return;
        bgPrioritySaved = false;
        bgPriorityFlight = false;
        try { Application.backgroundLoadingPriority = bgPriorityOriginal; }
        catch (Exception error) { ModLog.WarnOnce("Performance.BgLoadPriorityRestore", error); }
    }

    private static void LogCapabilitiesOnce()
    {
        if (loggedCapabilities) return;
        loggedCapabilities = true;
        try
        {
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            string hdr = urp != null ? urp.hdrColorBufferPrecision.ToString() : "none";
            Plugin.Logger?.LogInfo(
                $"Performance caps: streamingTex={Texture.streamingTextureCount}, nonStreamingTex={Texture.nonStreamingTextureCount}, " +
                $"texMemMB={Texture.currentTextureMemory / (1024 * 1024)}, nonStreamMemMB={Texture.nonStreamingTextureMemory / (1024 * 1024)}, " +
                $"incrementalGC={GarbageCollector.isIncremental}, hdr={hdr}, parallelPSO={SystemInfo.supportsParallelPSOCreation}, stp={IsStpSupported()}, reflex={ReflexNative.DiagnosticState}");
        }
        catch (Exception error)
        {
            ModLog.WarnOnce("Performance.CapabilitiesLog", error);
        }
    }

    private static bool IsStpSupported()
    {
        try { return SystemInfo.supportsComputeShaders && STP.IsSupported(); }
        catch (Exception) { return false; }
    }
    private void OnProfileChanged() => dirty = true;

    private void OnSettingChanged(object sender, BepInEx.Configuration.SettingChangedEventArgs args)
    {
        string section = args?.ChangedSetting?.Definition?.Section;
        if (section == "Performance" || section == "Dlss") dirty = true;
    }

    private void Update()
    {
        if (!Usable) return;
        audioCuller.Tick();
        SyncBackgroundPriority();
        bool dlssActive = DlssService.IsSrActive;
        if (dlssActive != lastDlssActive)
        {
            lastDlssActive = dlssActive;
            dirty = true;
        }
        if (dirty)
        {
            dirty = false;
            ApplyWanted();
            nextCapHoldAt = Time.unscaledTime + CapHoldIntervalSeconds;
            return;
        }
        float now = Time.unscaledTime;
        if (now >= nextCapHoldAt)
        {
            nextCapHoldAt = now + CapHoldIntervalSeconds;
            HoldShadowCap();
            if (!dlssActive) HoldScaleCap();
        }
    }

    private bool Usable =>
        settings != null && isActiveAndEnabled && !Application.isBatchMode && !GameManager.IsHeadless;

    private void ApplyWanted()
    {
        if (settings == null) return;
        bool usable = Usable;
        bool dlssActive = DlssService.IsSrActive;
        lastDlssActive = dlssActive;
        bgCapEnabled = settings.BackgroundFpsCap == null || settings.BackgroundFpsCap.Value;
        ApplyBackgroundInterval(Application.isFocused);
        SyncFxQuality(usable && settings.FxQuality != null ? settings.FxQuality.Value : FxQualityOverride.Game);
        ref readonly VisualProfile profile = ref FxBus.Profile;

        float wantLodCap = profile.LodBiasCap > 0f
            ? profile.LodBiasCap
            : (settings.LodBiasFloor.Value ? ClientTuningMath.LodBiasCap : 0f);
        if (lodApplied && wantLodCap != lodCap) SyncLod(false, lodCap);
        SyncLod(usable && wantLodCap > 0f, wantLodCap > 0f ? wantLodCap : ClientTuningMath.LodBiasCap);

        float wantShadowCap = -1f;
        if (settings.NoShadows.Value) wantShadowCap = 0f;
        else if (profile.ShadowDistanceCapM > 0f) wantShadowCap = profile.ShadowDistanceCapM;
        else if (settings.ShadowDistanceCap.Value) wantShadowCap = ClientTuningMath.ShadowDistanceCapMeters;

        bool wantShadow = usable && wantShadowCap >= 0f;
        if (shadowApplied && (!wantShadow || wantShadowCap != shadowCap)) SyncShadow(false);
        if (wantShadow)
        {
            shadowCap = wantShadowCap;
            SyncShadow(true);
            HoldShadowCap();
        }
        int wantCascades = usable && settings.ShadowCascades != null ? (int)settings.ShadowCascades.Value : 0;
        SyncShadowCascades(wantCascades);
        SyncAdditionalLightShadows(wantShadow || wantCascades > 0);
        SyncAdditionalLightsCount(usable && (settings.NoShadows.Value || wantCascades == (int)ShadowCascadeCap.One));
        SyncScale(usable && !dlssActive && settings.RenderScaleCap.Value);
        if (!dlssActive) HoldScaleCap();
        UpscalerFilterCap wantUpscaler = usable && !dlssActive && settings.RenderScaleCap.Value && settings.UpscalerFilter != null
            ? settings.UpscalerFilter.Value : UpscalerFilterCap.Auto;
        SyncUpscalingFilter(wantUpscaler);
        SyncMsaa(usable && !dlssActive ? (int)settings.AntiAliasingCap.Value : 0);
        if (dlssActive) DlssService.Live?.EnsureMsaaDisabledIfActive();

        bool wantNoGrass = usable && (profile.DisableGrass || settings.DetailCap.Value);
        float wantTreeCap = !usable ? 0f
            : settings.DetailCap.Value ? DetailTreeCap
            : (profile.TreeRangeCap > 0f ? profile.TreeRangeCap : 0f);
        SyncDetail(wantNoGrass, wantTreeCap);
        SyncDetailQualityExtras(usable && settings.DetailCap.Value);
        SyncParticleRaycastBudget(usable && settings.DetailCap.Value);
        SyncLogTraces(usable && settings.QuietUnityLogs.Value);
    }

    private void SyncLod(bool want, float cap = ClientTuningMath.LodBiasCap)
    {
        if (!want && !lodApplied) return;
        try
        {
            float current = QualitySettings.lodBias;
            if (want)
            {
                float capped = ClientTuningMath.PlanLodBias(current, true, cap);
                if (!(capped < current)) return;
                QualitySettings.lodBias = capped;
                lodOriginal = current;
                lodCap = cap;
                if (!lodApplied)
                    Plugin.Logger?.LogInfo("Performance: LOD bias cap on (game " +
                        current.ToString("F2") + " -> " + capped.ToString("F2") + ").");
                lodApplied = true;
            }
            else
            {
                float restored = ClientTuningMath.RestoreLodBias(lodOriginal, current, lodCap);
                if (restored != current) QualitySettings.lodBias = restored;
                lodApplied = false;
                Plugin.Logger?.LogInfo("Performance: LOD bias restored to " + restored.ToString("F2") + ".");
            }
        }
        catch (Exception error)
        {
            ModLog.WarnOnce("Performance.LodBias", error);
        }
    }

    private void SyncShadow(bool want)
    {
        if (want && shadowApplied && (shadowAsset == null || !ReferenceEquals(GraphicsSettings.currentRenderPipeline, shadowAsset)))
            SyncShadow(false);
        if (want == shadowApplied) return;
        try
        {
            if (want)
            {
                var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                if (asset == null) return;
                shadowAsset = asset;
                shadowOriginal = asset.shadowDistance;
                asset.shadowDistance = ClientTuningMath.PlanShadowDistance(shadowOriginal, true, shadowCap);
                shadowApplied = true;
                Plugin.Logger?.LogInfo("Performance: shadow distance cap on (game " +
                    shadowOriginal.ToString("F0") + " m -> " +
                    asset.shadowDistance.ToString("F0") + " m).");
            }
            else
            {
                shadowApplied = false;
                if (shadowAsset == null) return;
                shadowAsset.shadowDistance = ClientTuningMath.RestoreShadowDistance(shadowOriginal, shadowAsset.shadowDistance, shadowCap);
                Plugin.Logger?.LogInfo("Performance: shadow distance restored to " +
                    shadowAsset.shadowDistance.ToString("F0") + " m.");
                shadowAsset = null;
            }
        }
        catch (Exception error)
        {
            ModLog.WarnOnce("Performance.ShadowCap", error);
        }
    }

    private void HoldShadowCap()
    {
        if (!shadowApplied || shadowAsset == null) return;
        if (!ReferenceEquals(GraphicsSettings.currentRenderPipeline, shadowAsset))
        {
            SyncShadow(false);
            dirty = true;
            return;
        }
        float current = shadowAsset.shadowDistance;
        if (current <= shadowCap) return;
        shadowOriginal = current;
        shadowAsset.shadowDistance = shadowCap;
    }

    private void SyncScale(bool want)
    {
        float cap = want ? ClientTuningMath.ClampRenderScale(settings.RenderScale.Value) : scaleCap;

        if (want && scaleApplied && (scaleAsset == null || !ReferenceEquals(GraphicsSettings.currentRenderPipeline, scaleAsset)))
            SyncScale(false);

        try
        {
            if (want && scaleApplied && cap != scaleCap)
            {
                // A preset may have lowered the live scale since the last poll.
                // Only undo the value we installed before applying a different cap.
                float baseline = ClientTuningMath.RestoreRenderScale(scaleOriginal, scaleAsset.renderScale, scaleCap);
                scaleAsset.renderScale = ClientTuningMath.PlanRenderScale(baseline, true, cap);
                scaleOriginal = baseline;
                scaleCap = cap;
                return;
            }
            if (want == scaleApplied) return;
            if (want)
            {
                var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                if (asset == null) return;
                scaleAsset = asset;
                scaleOriginal = asset.renderScale;
                scaleCap = cap;
                asset.renderScale = ClientTuningMath.PlanRenderScale(scaleOriginal, true, cap);
                scaleApplied = true;
                Plugin.Logger?.LogInfo("Performance: render scale cap on (game " +
                    scaleOriginal.ToString("F2") + " -> " + asset.renderScale.ToString("F2") + ").");
            }
            else
            {
                scaleApplied = false;
                if (scaleAsset == null) return;
                scaleAsset.renderScale = ClientTuningMath.RestoreRenderScale(scaleOriginal, scaleAsset.renderScale, scaleCap);
                Plugin.Logger?.LogInfo("Performance: render scale restored to " +
                    scaleAsset.renderScale.ToString("F2") + ".");
                scaleAsset = null;
            }
        }
        catch (Exception error)
        {
            ModLog.WarnOnce("Performance.RenderScale", error);
        }
    }

    private void HoldScaleCap()
    {
        if (!scaleApplied || scaleAsset == null) return;
        if (!ReferenceEquals(GraphicsSettings.currentRenderPipeline, scaleAsset))
        {
            SyncScale(false);
            dirty = true;
            return;
        }
        float current = scaleAsset.renderScale;
        if (current <= scaleCap) return;
        scaleOriginal = current;
        scaleAsset.renderScale = scaleCap;
    }

    private void SyncMsaa(int cap)
    {
        var asset = cap != 0 ? GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset : null;

        if (msaaAsset != null && (cap != msaaCap || !ReferenceEquals(asset, msaaAsset)))
        {
            if (msaaAsset.msaaSampleCount == msaaCap) msaaAsset.msaaSampleCount = msaaOriginal;
            Plugin.Logger?.LogInfo("Performance: MSAA restored to " + msaaAsset.msaaSampleCount + "x.");
            msaaAsset = null;
        }
        if (cap == 0 || asset == null) return;
        int current = asset.msaaSampleCount;
        if (msaaAsset != null)
        {
            if (current > cap) { msaaOriginal = current; asset.msaaSampleCount = cap; }
            return;
        }
        if (current <= cap) return;
        msaaAsset = asset;
        msaaOriginal = current;
        msaaCap = cap;
        asset.msaaSampleCount = cap;
        Plugin.Logger?.LogInfo("Performance: MSAA cap on (game " + msaaOriginal + "x -> " + cap + "x).");
    }

    private const float DetailTreeCap = 0.5f;
    private NuclearOption.Effects.DetailSettings detailOwner;
    private bool grassOriginal;
    private bool grassModified;
    private float treeOriginal;
    private float appliedTreeCap;

    private void SyncDetail(bool disableGrass, float treeCap)
    {
        bool wantAny = disableGrass || treeCap > 0f;
        if (!wantAny && detailOwner == null) return;
        NuclearOption.Effects.DetailSettings detail = PlayerSettings.DetailSettings;
        if (detailOwner != null && (!wantAny || !ReferenceEquals(detail, detailOwner)))
        {
            if (grassModified && !detailOwner._grassEnabled) detailOwner._grassEnabled = grassOriginal;
            if (appliedTreeCap > 0f && Mathf.Approximately(detailOwner._treeRangeMultiplier, appliedTreeCap))
                detailOwner._treeRangeMultiplier = treeOriginal;
            detailOwner = null;
            grassModified = false;
            appliedTreeCap = 0f;
            Plugin.Logger?.LogInfo("Performance: detail cap off (grass " + grassOriginal + ", trees x" + treeOriginal.ToString("F2") + ").");
        }
        if (!wantAny || detail == null) return;
        if (detailOwner == null)
        {
            detailOwner = detail;
            grassOriginal = detail._grassEnabled;
            treeOriginal = detail._treeRangeMultiplier;
        }

        if (disableGrass)
        {
            if (detail._grassEnabled)
            {
                grassOriginal = true;
                detail._grassEnabled = false;
                grassModified = true;
            }
        }
        else if (grassModified)
        {
            if (!detail._grassEnabled) detail._grassEnabled = grassOriginal;
            grassModified = false;
        }

        if (treeCap > 0f)
        {
            if (appliedTreeCap > 0f && !Mathf.Approximately(appliedTreeCap, treeCap))
            {
                if (Mathf.Approximately(detail._treeRangeMultiplier, appliedTreeCap))
                    detail._treeRangeMultiplier = treeOriginal;
                appliedTreeCap = 0f;
            }
            float trees = detail._treeRangeMultiplier;
            if (trees > treeCap)
            {
                treeOriginal = trees;
                detail._treeRangeMultiplier = treeCap;
                appliedTreeCap = treeCap;
            }
        }
        else if (appliedTreeCap > 0f)
        {
            if (Mathf.Approximately(detail._treeRangeMultiplier, appliedTreeCap))
                detail._treeRangeMultiplier = treeOriginal;
            appliedTreeCap = 0f;
        }
    }

    private void SyncLogTraces(bool want)
    {
        if (want == tracesApplied) return;
        if (want)
        {
            logTraceOriginal = Application.GetStackTraceLogType(LogType.Log);
            warningTraceOriginal = Application.GetStackTraceLogType(LogType.Warning);
            tracesApplied = true;
            Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
            Application.SetStackTraceLogType(LogType.Warning, StackTraceLogType.None);
        }
        else
        {
            tracesApplied = false;
            if (Application.GetStackTraceLogType(LogType.Log) == StackTraceLogType.None)
                Application.SetStackTraceLogType(LogType.Log, logTraceOriginal);
            if (Application.GetStackTraceLogType(LogType.Warning) == StackTraceLogType.None)
                Application.SetStackTraceLogType(LogType.Warning, warningTraceOriginal);
        }
    }

    private void SyncShadowCascades(int cap)
    {
        var asset = cap > 0 ? GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset : null;
        if (cascadeAsset != null && (cap != cascadeCap || !ReferenceEquals(asset, cascadeAsset)))
        {
            cascadeAsset.shadowCascadeCount = ClientTuningMath.RestoreShadowCascades(cascadeOriginal, cascadeAsset.shadowCascadeCount, cascadeCap);
            cascadeAsset = null;
            cascadeCap = 0;
        }
        if (cap <= 0 || asset == null) return;
        int current = asset.shadowCascadeCount;
        if (cascadeAsset != null)
        {
            if (current > cap) { cascadeOriginal = current; asset.shadowCascadeCount = cap; }
            return;
        }
        int planned = ClientTuningMath.PlanShadowCascades(current, cap);
        if (planned >= current) return;
        cascadeAsset = asset;
        cascadeOriginal = current;
        cascadeCap = cap;
        asset.shadowCascadeCount = planned;
    }

    private void SyncAdditionalLightShadows(bool want)
    {
        var asset = want ? GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset : null;
        if (addLightAsset != null && (!want || !ReferenceEquals(asset, addLightAsset)))
        {
            addLightAsset.additionalLightsShadowmapResolution =
                ClientTuningMath.RestoreAdditionalLightShadowRes(addLightOriginal, addLightAsset.additionalLightsShadowmapResolution);
            addLightAsset = null;
        }
        if (!want || asset == null) return;
        int current = asset.additionalLightsShadowmapResolution;
        int planned = ClientTuningMath.PlanAdditionalLightShadowRes(current, true);
        if (planned >= current) return;
        addLightAsset = asset;
        addLightOriginal = current;
        asset.additionalLightsShadowmapResolution = planned;
    }

    private void SyncAdditionalLightsCount(bool want)
    {
        var asset = want ? GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset : null;
        if (addLightsCountAsset != null && (!want || !ReferenceEquals(asset, addLightsCountAsset)))
        {
            addLightsCountAsset.maxAdditionalLightsCount =
                ClientTuningMath.RestoreAdditionalLightsCount(addLightsCountOriginal, addLightsCountAsset.maxAdditionalLightsCount);
            addLightsCountAsset = null;
        }
        if (!want || asset == null) return;
        int current = asset.maxAdditionalLightsCount;
        if (addLightsCountAsset != null)
        {
            if (current > ClientTuningMath.AdditionalLightsCountCap)
            {
                addLightsCountOriginal = current;
                asset.maxAdditionalLightsCount = ClientTuningMath.AdditionalLightsCountCap;
            }
            return;
        }
        int planned = ClientTuningMath.PlanAdditionalLightsCount(current, true);
        if (planned >= current) return;
        addLightsCountAsset = asset;
        addLightsCountOriginal = current;
        asset.maxAdditionalLightsCount = planned;
    }

    private void SyncFxQuality(FxQualityOverride want)
    {
        if (want == fxQualityCurrent) return;
        fxQualityCurrent = want;
        FxQuality? mapped = want switch
        {
            FxQualityOverride.High => FxQuality.High,
            FxQualityOverride.Medium => FxQuality.Medium,
            FxQualityOverride.Low => FxQuality.Low,
            _ => null,
        };
        FxBus.SetUserQuality(mapped);
        if (want != lastLoggedFxQuality)
        {
            lastLoggedFxQuality = want;
            Plugin.Logger?.LogInfo("Performance: FX budget -> " + want + ".");
        }
    }

    private void SyncDetailQualityExtras(bool want)
    {
        try
        {
            if (want)
            {
                if (!softParticlesApplied && QualitySettings.softParticles)
                {
                    softParticlesOriginal = true;
                    QualitySettings.softParticles = false;
                    softParticlesApplied = true;
                }
                if (!realtimeProbesApplied && QualitySettings.realtimeReflectionProbes)
                {
                    realtimeProbesOriginal = true;
                    QualitySettings.realtimeReflectionProbes = false;
                    realtimeProbesApplied = true;
                }
                if (!skinWeightsApplied && (int)QualitySettings.skinWeights > (int)SkinWeights.TwoBones)
                {
                    skinWeightsOriginal = QualitySettings.skinWeights;
                    QualitySettings.skinWeights = SkinWeights.TwoBones;
                    skinWeightsApplied = true;
                }
            }
            else
            {
                if (softParticlesApplied)
                {
                    softParticlesApplied = false;
                    if (!QualitySettings.softParticles) QualitySettings.softParticles = softParticlesOriginal;
                }
                if (realtimeProbesApplied)
                {
                    realtimeProbesApplied = false;
                    if (!QualitySettings.realtimeReflectionProbes) QualitySettings.realtimeReflectionProbes = realtimeProbesOriginal;
                }
                if (skinWeightsApplied)
                {
                    skinWeightsApplied = false;
                    if (QualitySettings.skinWeights == SkinWeights.TwoBones) QualitySettings.skinWeights = skinWeightsOriginal;
                }
            }
        }
        catch (Exception error)
        {
            ModLog.WarnOnce("Performance.DetailQualityExtras", error);
        }
    }

    private void SyncUpscalingFilter(UpscalerFilterCap wanted)
    {
        bool want = wanted != UpscalerFilterCap.Auto;
        var asset = want ? GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset : null;
        if (upscalerApplied && (!want || wanted != upscalerWanted || upscalerAsset == null || !ReferenceEquals(asset, upscalerAsset)))
        {
            upscalerApplied = false;
            if (upscalerAsset != null)
            {
                upscalerAsset.upscalingFilter = upscalerOriginal;
                upscalerAsset = null;
            }
        }
        if (!want || asset == null || upscalerApplied) return;
        if (!stpChecked)
        {
            stpChecked = true;
            stpSupported = IsStpSupported();
        }
        upscalerOriginal = asset.upscalingFilter;
        upscalerWanted = wanted;
        upscalerAsset = asset;
        asset.upscalingFilter = (UpscalingFilterSelection)ClientTuningMath.PlanUpscalerFilter((int)upscalerOriginal, wanted, stpSupported);
        upscalerApplied = true;
    }

    private void SyncParticleRaycastBudget(bool want)
    {
        if (want == particleBudgetApplied) return;
        try
        {
            if (want)
            {
                int current = QualitySettings.particleRaycastBudget;
                int planned = ClientTuningMath.PlanParticleRaycastBudget(current, true);
                if (planned >= current) return;
                particleBudgetOriginal = current;
                QualitySettings.particleRaycastBudget = planned;
                particleBudgetApplied = true;
            }
            else
            {
                particleBudgetApplied = false;
                QualitySettings.particleRaycastBudget =
                    ClientTuningMath.RestoreParticleRaycastBudget(particleBudgetOriginal, QualitySettings.particleRaycastBudget);
            }
        }
        catch (Exception error)
        {
            ModLog.WarnOnce("Performance.ParticleBudget", error);
        }
    }

    private void RestoreAll()
    {
        audioCuller.Reset();
        SyncFxQuality(FxQualityOverride.Game);
        SyncLod(false, lodCap);
        SyncShadow(false);
        SyncShadowCascades(0);
        SyncAdditionalLightShadows(false);
        SyncAdditionalLightsCount(false);
        SyncScale(false);
        SyncUpscalingFilter(UpscalerFilterCap.Auto);
        SyncMsaa(0);
        SyncDetail(false, 0f);
        SyncDetailQualityExtras(false);
        SyncParticleRaycastBudget(false);
        SyncLogTraces(false);
        if (OnDemandRendering.renderFrameInterval != 1)
            OnDemandRendering.renderFrameInterval = 1;
    }

    private sealed class DistantAudioCuller
    {
        private const int ChecksPerFrame = 24;
        // However many units there are, a round takes about this long: a closing jet has to wake before it is in earshot.
        private const int MaxRoundFrames = 40;
        private const int PruneFrom = 768;
        private const float SilentRetrySeconds = 10f;
        private const float GroundCullDist = AudioCullingRules.GroundCullDistM;
        private const float GroundWakeDist = AudioCullingRules.GroundWakeDistM;
        private const float AirCullDist = AudioCullingRules.AirCullDistM;
        private const float AirWakeDist = AudioCullingRules.AirWakeDistM;

        private sealed class Entry
        {
            public Unit Unit;
            public AudioSource[] Sources;
            public bool[] IsWeapon;
            public bool[] Culled;
            public bool[] Resume;
            public bool IsCulled;
        }

        private readonly Dictionary<int, Entry> tracked = new Dictionary<int, Entry>(256);
        // Far units with no looping source, and when to look again: walking a hierarchy every round finds nothing new.
        private readonly Dictionary<int, float> silentUntil = new Dictionary<int, float>(256);
        private readonly Stack<Entry> pool = new Stack<Entry>(128);
        private readonly List<int> pruneIds = new List<int>(16);
        private readonly List<AudioSource> scratchSources = new List<AudioSource>(16);
        private int pruneAt = PruneFrom;
        private int silentPruneAt = PruneFrom;
        private int cursor;
        private int camFrame = -1;
        private bool hasCam;
        private Vector3 camPos;
        private Unit followingUnit;

        public void Reset()
        {
            foreach (Entry entry in tracked.Values)
            {
                if (entry.Unit != null && !entry.Unit.disabled)
                    WakeEntry(entry);
                entry.Unit = null;
                entry.Sources = null;
                entry.IsWeapon = null;
                entry.Culled = null;
                entry.Resume = null;
                entry.IsCulled = false;
                if (pool.Count < 256) pool.Push(entry);
            }
            tracked.Clear();
            silentUntil.Clear();
            pruneIds.Clear();
            scratchSources.Clear();
            pruneAt = PruneFrom;
            silentPruneAt = PruneFrom;
            cursor = 0;
            camFrame = -1;
            hasCam = false;
            followingUnit = null;
        }

        private void RefreshCamera()
        {
            int frame = Time.frameCount;
            if (camFrame == frame) return;
            camFrame = frame;
            CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
            if (cams != null && cams.mainCamera != null)
            {
                hasCam = true;
                camPos = cams.mainCamera.transform.position;
                followingUnit = cams.followingUnit;
            }
            else
            {
                hasCam = false;
                followingUnit = null;
            }
        }

        public bool ShouldAllowPlay(AudioSource src)
        {
            if (src == null || !src.enabled) return false;
            bool exemptState = GameManager.gameState == GameState.Encyclopedia || GameManager.gameState == GameState.Editor;
            float spatialBlend = src.spatialBlend;
            bool isLoop = src.loop;
            if (exemptState || spatialBlend < 0.25f || isLoop)
                return true;

            RefreshCamera();
            float distSq = hasCam ? (src.transform.position - camPos).sqrMagnitude : 0f;
            AudioPlayDecision decision = AudioCullingRules.EvaluateSpatialPlay(
                enabled: true,
                exemptGameState: false,
                spatialBlend: spatialBlend,
                hasCamera: hasCam,
                isLoop: false,
                distSq: distSq,
                maxDistance: src.maxDistance);

            if (decision == AudioPlayDecision.Allow) return true;
            if (decision == AudioPlayDecision.Block) return false;
            return src.GetComponentInParent<Missile>() != null;
        }

        public void OnUnitAwake(Unit unit)
        {
            if (unit == null || unit.disabled || unit is Missile) return;
            if (GameManager.gameState == GameState.Encyclopedia || GameManager.gameState == GameState.Editor)
                return;
            bool isAircraft = unit is Aircraft;
            if (!isAircraft && !(unit is GroundVehicle) && !(unit is Ship)) return;
            if (GameManager.IsLocalAircraft(unit)) return;

            RefreshCamera();
            if (followingUnit == unit) return;

            float cullDist = isAircraft ? AirCullDist : GroundCullDist;
            if (!hasCam || (unit.transform.position - camPos).sqrMagnitude >= cullDist * cullDist)
            {
                Entry entry = GetOrCreateEntry(unit);
                if (entry != null) CullEntry(entry);
            }
        }

        public void OnUnitInitialize(Unit unit)
        {
            if (unit == null) return;
            int id = unit.GetInstanceID();
            silentUntil.Remove(id); // a unit that just initialised may only now have its sources
            if (!tracked.TryGetValue(id, out Entry entry) || !entry.IsCulled) return;

            RefreshCamera();
            if (GameManager.IsLocalAircraft(unit) || followingUnit == unit)
            {
                WakeEntry(entry);
                return;
            }

            if (hasCam)
            {
                float wakeDist = unit is Aircraft ? AirWakeDist : GroundWakeDist;
                if ((unit.transform.position - camPos).sqrMagnitude <= wakeDist * wakeDist)
                    WakeEntry(entry);
            }
        }

        public void Tick()
        {
            if (!MissionManager.IsRunning) return;
            if (GameManager.gameState == GameState.Encyclopedia || GameManager.gameState == GameState.Editor)
                return;

            RefreshCamera();
            if (!hasCam) return;

            if (followingUnit != null && tracked.TryGetValue(followingUnit.GetInstanceID(), out Entry followed) && followed.IsCulled)
                WakeEntry(followed);

            List<Unit> units = UnitRegistry.allUnits;
            if (units == null || units.Count == 0) return;

            int total = units.Count;
            int checks = Math.Min(total, Math.Max(ChecksPerFrame, total / MaxRoundFrames));
            float now = Time.unscaledTime;

            for (int i = 0; i < checks; i++)
            {
                if (cursor >= total) cursor = 0;
                Unit unit = units[cursor++];
                if (unit != null) EvaluateUnit(unit, now);
            }

            if (tracked.Count >= pruneAt)
            {
                PruneDeadEntries();
                pruneAt = Math.Max(PruneFrom, tracked.Count * 2);
            }
            if (silentUntil.Count >= silentPruneAt)
            {
                PruneExpiredSilent(now);
                silentPruneAt = Math.Max(PruneFrom, silentUntil.Count * 2);
            }
        }

        private Entry GetOrCreateEntry(Unit unit)
        {
            int id = unit.GetInstanceID();
            if (tracked.TryGetValue(id, out Entry entry))
            {
                if (entry.Unit != unit)
                {
                    if (!PopulateLoopSources(unit, entry))
                    {
                        tracked.Remove(id);
                        return null;
                    }
                }
                return entry;
            }

            scratchSources.Clear();
            unit.GetComponentsInChildren(true, scratchSources);
            if (scratchSources.Count == 0) return null;

            int loopCount = 0;
            for (int i = 0; i < scratchSources.Count; i++)
            {
                AudioSource src = scratchSources[i];
                if (src != null && src.loop) loopCount++;
            }
            if (loopCount == 0)
            {
                scratchSources.Clear();
                return null;
            }

            entry = pool.Count > 0 ? pool.Pop() : new Entry();
            FillEntryFromScratch(unit, entry, loopCount);
            tracked[id] = entry;
            return entry;
        }

        private bool PopulateLoopSources(Unit unit, Entry entry)
        {
            scratchSources.Clear();
            unit.GetComponentsInChildren(true, scratchSources);
            int loopCount = 0;
            for (int i = 0; i < scratchSources.Count; i++)
            {
                AudioSource src = scratchSources[i];
                if (src != null && src.loop) loopCount++;
            }
            if (loopCount == 0)
            {
                scratchSources.Clear();
                entry.Unit = null;
                entry.Sources = null;
                entry.IsWeapon = null;
                entry.Culled = null;
                entry.Resume = null;
                entry.IsCulled = false;
                return false;
            }
            FillEntryFromScratch(unit, entry, loopCount);
            return true;
        }

        private void FillEntryFromScratch(Unit unit, Entry entry, int loopCount)
        {
            var loopSources = new AudioSource[loopCount];
            var isWeapon = new bool[loopCount];
            int idx = 0;
            for (int i = 0; i < scratchSources.Count; i++)
            {
                AudioSource src = scratchSources[i];
                if (src == null || !src.loop) continue;
                loopSources[idx] = src;
                isWeapon[idx] = src.GetComponentInParent<Weapon>() != null;
                idx++;
            }
            scratchSources.Clear();

            entry.Unit = unit;
            entry.Sources = loopSources;
            entry.IsWeapon = isWeapon;
            entry.Culled = new bool[loopCount];
            entry.Resume = new bool[loopCount];
            entry.IsCulled = false;
        }

        private void EvaluateUnit(Unit unit, float now)
        {
            if (unit.disabled || unit is Missile) return;
            bool isAircraft = unit is Aircraft;
            if (!isAircraft && !(unit is GroundVehicle) && !(unit is Ship)) return;

            int id = unit.GetInstanceID();
            bool exempt = unit == followingUnit || GameManager.IsLocalAircraft(unit);
            if (exempt)
            {
                if (tracked.TryGetValue(id, out Entry held) && held.IsCulled)
                    WakeEntry(held);
                return;
            }

            float cullDist = isAircraft ? AirCullDist : GroundCullDist;
            float wakeDist = isAircraft ? AirWakeDist : GroundWakeDist;
            Vector3 delta = unit.transform.position - camPos;
            float distSq = delta.sqrMagnitude;

            if (!tracked.TryGetValue(id, out Entry entry))
            {
                if (distSq < cullDist * cullDist) return;
                if (silentUntil.TryGetValue(id, out float until) && now < until) return;
                entry = GetOrCreateEntry(unit);
                if (entry == null)
                {
                    silentUntil[id] = now + SilentRetrySeconds;
                    return;
                }
            }
            else if (entry.Unit != unit)
            {
                entry = GetOrCreateEntry(unit);
                if (entry == null) return;
            }

            if (distSq >= cullDist * cullDist)
                CullEntry(entry);
            else if (entry.IsCulled && distSq <= wakeDist * wakeDist)
                WakeEntry(entry);
        }

        private static void CullEntry(Entry entry)
        {
            AudioSource[] sources = entry.Sources;
            if (sources == null) return;
            bool[] isWeapon = entry.IsWeapon;
            bool anyCulled = entry.IsCulled;
            for (int i = 0; i < sources.Length; i++)
            {
                AudioSource src = sources[i];
                if (src == null || !src.loop) continue;
                bool wasPlaying = src.isPlaying;
                if (wasPlaying) src.Stop();
                if (src.enabled)
                {
                    src.enabled = false;
                    entry.Culled[i] = true;
                    bool weaponSource = isWeapon != null && i < isWeapon.Length && isWeapon[i];
                    entry.Resume[i] = AudioCullingRules.ResumeOnWake(wasPlaying, src.playOnAwake, weaponSource);
                    anyCulled = true;
                }
            }
            entry.IsCulled = anyCulled;
        }

        private static void WakeEntry(Entry entry)
        {
            AudioSource[] sources = entry.Sources;
            if (sources == null)
            {
                entry.IsCulled = false;
                return;
            }
            for (int i = 0; i < sources.Length; i++)
            {
                if (!entry.Culled[i]) continue;
                entry.Culled[i] = false;
                AudioSource src = sources[i];
                if (src != null)
                {
                    src.enabled = true;
                    if (entry.Resume[i] && src.loop && !src.isPlaying && src.gameObject.activeInHierarchy)
                        src.Play();
                }
            }
            entry.IsCulled = false;
        }

        private void PruneDeadEntries()
        {
            pruneIds.Clear();
            foreach (KeyValuePair<int, Entry> kvp in tracked)
            {
                Unit u = kvp.Value.Unit;
                if (u == null || u.disabled) pruneIds.Add(kvp.Key);
            }
            for (int i = 0; i < pruneIds.Count; i++)
            {
                int id = pruneIds[i];
                if (tracked.TryGetValue(id, out Entry entry))
                {
                    tracked.Remove(id);
                    entry.Unit = null;
                    entry.Sources = null;
                    entry.Culled = null;
                    entry.Resume = null;
                    entry.IsCulled = false;
                    if (pool.Count < 256) pool.Push(entry);
                }
            }
        }

        private void PruneExpiredSilent(float now)
        {
            pruneIds.Clear();
            foreach (KeyValuePair<int, float> kvp in silentUntil)
                if (now >= kvp.Value) pruneIds.Add(kvp.Key);
            for (int i = 0; i < pruneIds.Count; i++)
                silentUntil.Remove(pruneIds[i]);
            pruneIds.Clear();
        }
    }
}
