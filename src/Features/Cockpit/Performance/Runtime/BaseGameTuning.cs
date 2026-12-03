using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Performance.Configuration;
using BoscaliSummer.Features.Performance.Domain;

namespace BoscaliSummer.Features.Performance.Runtime
{
    internal sealed class BaseGameTuning : MonoBehaviour, ISceneService
    {
        private PerformanceSettings settings;

        private bool lodApplied;
        private float lodOriginal = 1f;
        private bool shadowApplied;
        private float shadowOriginal;
        private float shadowCap = ClientTuningMath.ShadowDistanceCapMeters;

        private UniversalRenderPipelineAsset shadowAsset;
        private bool scaleApplied;
        private float scaleOriginal = 1f;
        private UniversalRenderPipelineAsset scaleAsset;
        private float scaleCap = ClientTuningMath.RenderScaleCap;
        private UniversalRenderPipelineAsset msaaAsset;
        private int msaaOriginal = 1, msaaCap;
        private float lastCleanup = -CleanupSpacingSeconds;
        private const float CleanupSpacingSeconds = 30f;
        private bool tracesApplied;
        private StackTraceLogType logTraceOriginal, warningTraceOriginal;
        private bool streamingApplied;
        private bool streamingOriginal, streamingCamerasOriginal;
        private float streamingBudgetOriginal, streamingBudgetApplied;
        private bool uploadApplied;
        private int uploadOriginal, uploadSizeApplied;
        private BepInEx.Configuration.ConfigFile subscribedConfig;
        private bool dirty = true;
        private float nextPoll;

        public void Configure(PerformanceSettings config)
        {
            if (subscribedConfig != null)
            {
                subscribedConfig.SettingChanged -= OnSettingChanged;
                subscribedConfig = null;
            }
            settings = config;
            subscribedConfig = config?.LodBiasFloor?.ConfigFile;
            if (subscribedConfig != null) subscribedConfig.SettingChanged += OnSettingChanged;
            dirty = true;
            ResetForScene();
        }

        public void ResetForScene()
        {
            RestoreAll();
            dirty = false;
            nextPoll = Time.unscaledTime + 0.25f;
            ApplyWanted();
            if (settings != null && settings.CleanupOnSceneChange.Value && Usable)
                RunCleanup();
        }

        private void OnDisable() => RestoreAll();

        private void OnDestroy()
        {
            if (subscribedConfig != null)
            {
                subscribedConfig.SettingChanged -= OnSettingChanged;
                subscribedConfig = null;
            }
            RestoreAll();
        }

        private void OnSettingChanged(object sender, BepInEx.Configuration.SettingChangedEventArgs args)
        {
            if (args?.ChangedSetting?.Definition?.Section == "Performance") dirty = true;
        }

        private void Update()
        {
            if (!dirty && Time.unscaledTime < nextPoll) return;
            dirty = false;
            nextPoll = Time.unscaledTime + 0.25f;
            ApplyWanted();
        }

        private bool Usable =>
            settings != null && isActiveAndEnabled && !Application.isBatchMode && !GameManager.IsHeadless;

        private void ApplyWanted()
        {
            if (settings == null) return;
            bool usable = Usable;
            SyncLod(usable && settings.LodBiasFloor.Value);

            float wantCap = settings.NoShadows.Value ? 0f : ClientTuningMath.ShadowDistanceCapMeters;
            if (shadowApplied && wantCap != shadowCap) SyncShadow(false);
            shadowCap = wantCap;
            SyncShadow(usable && (settings.ShadowDistanceCap.Value || settings.NoShadows.Value));
            HoldShadowCap();
            SyncScale(usable && settings.RenderScaleCap.Value);
            HoldScaleCap();
            SyncMsaa(usable ? (int)settings.AntiAliasingCap.Value : 0);
            SyncDetail(usable && settings.DetailCap.Value);
            SyncLogTraces(usable && settings.QuietUnityLogs.Value);
            SyncStreaming(usable && settings.TextureStreaming.Value);
            SyncUploadBuffer(usable && settings.PreallocateUploadBuffer.Value);
        }

        private void SyncLod(bool want)
        {
            if (!want && !lodApplied) return;
            try
            {
                float current = QualitySettings.lodBias;
                if (want)
                {
                    float capped = ClientTuningMath.PlanLodBias(current, true);
                    if (!(capped < current)) return;
                    QualitySettings.lodBias = capped;
                    lodOriginal = current;
                    if (!lodApplied)
                        Plugin.Logger?.LogInfo("Performance: LOD bias cap on (game " +
                            current.ToString("F2") + " -> " + capped.ToString("F2") + ").");
                    lodApplied = true;
                }
                else
                {
                    float restored = ClientTuningMath.RestoreLodBias(lodOriginal, current);
                    if (restored != current) QualitySettings.lodBias = restored;
                    lodApplied = false;
                    Plugin.Logger?.LogInfo("Performance: LOD bias restored to " + restored.ToString("F2") + ".");
                }
            }
            catch (Exception error)
            {
                Plugin.Logger?.LogWarning("Performance: LOD bias tuning failed: " + error.Message);
            }
        }

        private void SyncShadow(bool want)
        {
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
                Plugin.Logger?.LogWarning("Performance: shadow cap tuning failed: " + error.Message);
            }
        }

        private void HoldShadowCap()
        {
            if (!shadowApplied || shadowAsset == null) return;
            if (!ReferenceEquals(GraphicsSettings.currentRenderPipeline, shadowAsset))
            {
                SyncShadow(false);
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

            if (want && scaleApplied && cap != scaleCap)
            {
                if (!ReferenceEquals(GraphicsSettings.currentRenderPipeline, scaleAsset))
                {
                    SyncScale(false);
                }
                else
                {
                    scaleCap = cap;
                    scaleAsset.renderScale = ClientTuningMath.PlanRenderScale(scaleOriginal, true, cap);
                    return;
                }
            }
            if (want == scaleApplied) return;
            try
            {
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
                Plugin.Logger?.LogWarning("Performance: render scale tuning failed: " + error.Message);
            }
        }

        private void HoldScaleCap()
        {
            if (!scaleApplied || scaleAsset == null) return;
            if (!ReferenceEquals(GraphicsSettings.currentRenderPipeline, scaleAsset))
            {
                SyncScale(false);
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
        private float treeOriginal;

        private void SyncDetail(bool want)
        {
            if (!want && detailOwner == null) return;
            NuclearOption.Effects.DetailSettings detail = PlayerSettings.DetailSettings;
            if (detailOwner != null && (!want || !ReferenceEquals(detail, detailOwner)))
            {
                if (!detailOwner._grassEnabled) detailOwner._grassEnabled = grassOriginal;
                if (detailOwner._treeRangeMultiplier == DetailTreeCap) detailOwner._treeRangeMultiplier = treeOriginal;
                detailOwner = null;
                Plugin.Logger?.LogInfo("Performance: detail cap off (grass " + grassOriginal + ", trees x" + treeOriginal.ToString("F2") + ").");
            }
            if (!want || detail == null) return;
            if (detailOwner == null)
            {
                detailOwner = detail;
                grassOriginal = detail._grassEnabled;
                treeOriginal = detail._treeRangeMultiplier;
                Plugin.Logger?.LogInfo("Performance: detail cap on (grass off, trees x" + treeOriginal.ToString("F2") + " -> x" + DetailTreeCap.ToString("F2") + ").");
            }
            if (detail._grassEnabled) { grassOriginal = true; detail._grassEnabled = false; }
            float trees = detail._treeRangeMultiplier;
            if (trees > DetailTreeCap) { treeOriginal = trees; detail._treeRangeMultiplier = DetailTreeCap; }
        }

        private void RunCleanup()
        {
            if (Time.realtimeSinceStartup - lastCleanup < CleanupSpacingSeconds) return;
            lastCleanup = Time.realtimeSinceStartup;
            try
            {
                Resources.UnloadUnusedAssets();
                GC.Collect();
                Plugin.Logger?.LogInfo("Performance: scene-transition cleanup ran.");
            }
            catch (Exception error)
            {
                Plugin.Logger?.LogWarning("Performance: scene cleanup failed: " + error.Message);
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

        private void SyncStreaming(bool want)
        {
            want = want && SystemInfo.supportsMipStreaming;
            float budget = want
                ? FiniteRange(settings.TextureStreamingBudgetMb.Value, 128f, 8192f, 1024f)
                : streamingBudgetApplied;
            // Budget change while on: retune in place; an off/on cycle per slider step hitches the game.
            if (want && streamingApplied && budget != streamingBudgetApplied)
            {
                streamingBudgetApplied = budget;
                QualitySettings.streamingMipmapsMemoryBudget = budget;
                return;
            }
            if (want == streamingApplied) return;
            if (want)
            {
                streamingOriginal = QualitySettings.streamingMipmapsActive;
                streamingBudgetOriginal = QualitySettings.streamingMipmapsMemoryBudget;
                streamingCamerasOriginal = QualitySettings.streamingMipmapsAddAllCameras;
                streamingBudgetApplied = budget;
                streamingApplied = true;
                QualitySettings.streamingMipmapsMemoryBudget = budget;

                QualitySettings.streamingMipmapsAddAllCameras = true;
                QualitySettings.streamingMipmapsActive = true;
                Plugin.Logger?.LogInfo("Performance: texture streaming on; " + Texture.streamingTextureCount +
                    " streamable textures currently loaded. Only textures built for streaming can benefit.");
            }
            else
            {
                streamingApplied = false;
                if (QualitySettings.streamingMipmapsActive)
                    QualitySettings.streamingMipmapsActive = streamingOriginal;
                if (QualitySettings.streamingMipmapsMemoryBudget == streamingBudgetApplied)
                    QualitySettings.streamingMipmapsMemoryBudget = streamingBudgetOriginal;
                if (QualitySettings.streamingMipmapsAddAllCameras)
                    QualitySettings.streamingMipmapsAddAllCameras = streamingCamerasOriginal;
            }
        }

        private void SyncUploadBuffer(bool want)
        {
            int size = want
                ? Mathf.RoundToInt(FiniteRange(settings.UploadBufferMb.Value, 16f, 256f, 64f))
                : uploadSizeApplied;
            if (want && uploadApplied && Math.Max(uploadOriginal, size) != uploadSizeApplied) SyncUploadBuffer(false);
            if (want == uploadApplied) return;
            if (want)
            {
                uploadOriginal = QualitySettings.asyncUploadBufferSize;
                uploadSizeApplied = Math.Max(uploadOriginal, size);
                uploadApplied = true;
                QualitySettings.asyncUploadBufferSize = uploadSizeApplied;
            }
            else
            {
                uploadApplied = false;
                if (QualitySettings.asyncUploadBufferSize == uploadSizeApplied)
                    QualitySettings.asyncUploadBufferSize = uploadOriginal;
            }
        }

        private static float FiniteRange(float value, float min, float max, float fallback) =>
            float.IsNaN(value) || float.IsInfinity(value) ? fallback : Mathf.Clamp(value, min, max);

        private void RestoreAll()
        {
            SyncLod(false);
            SyncShadow(false);
            SyncScale(false);
            SyncMsaa(0);
            SyncDetail(false);
            SyncLogTraces(false);
            SyncStreaming(false);
            SyncUploadBuffer(false);
        }
    }
}
