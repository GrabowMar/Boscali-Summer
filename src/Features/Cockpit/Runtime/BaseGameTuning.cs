using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects.Dlss;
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
        dirty = true;
        ResetForScene();
    }

    public void ResetForScene()
    {
        RestoreAll();
        dirty = false;
        ApplyWanted();
        EnsureAudioVirtualVoices();
    }

    private void EnsureAudioVirtualVoices()
    {
        if (Application.isBatchMode || GameManager.IsHeadless) return;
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
        }
        catch (Exception error)
        {
            ModLog.WarnOnce("Performance.AudioConfig", error);
        }
    }

    private void OnDisable() => RestoreAll();

    private void OnDestroy()
    {
        if (subscribedConfig != null)
        {
            subscribedConfig.SettingChanged -= OnSettingChanged;
            subscribedConfig = null;
        }
        if (ReferenceEquals(activeInstance, this)) activeInstance = null;
        RestoreAll();
    }

    private void OnSettingChanged(object sender, BepInEx.Configuration.SettingChangedEventArgs args)
    {
        string section = args?.ChangedSetting?.Definition?.Section;
        if (section == "Performance" || section == "Dlss") dirty = true;
    }

    private void Update()
    {
        if (!Usable) return;
        audioCuller.Tick();
        bool dlssActive = DlssService.IsSrActive;
        if (dlssActive != lastDlssActive)
        {
            lastDlssActive = dlssActive;
            dirty = true;
        }
        if (!dirty) return;
        dirty = false;
        ApplyWanted();
    }

    private bool Usable =>
        settings != null && isActiveAndEnabled && !Application.isBatchMode && !GameManager.IsHeadless;

    private void ApplyWanted()
    {
        if (settings == null) return;
        bool usable = Usable;
        bool dlssActive = DlssService.IsSrActive;
        lastDlssActive = dlssActive;
        SyncLod(usable && settings.LodBiasFloor.Value);

        float wantCap = settings.NoShadows.Value ? 0f : ClientTuningMath.ShadowDistanceCapMeters;
        if (shadowApplied && wantCap != shadowCap) SyncShadow(false);
        shadowCap = wantCap;
        SyncShadow(usable && (settings.ShadowDistanceCap.Value || settings.NoShadows.Value));
        HoldShadowCap();
        SyncScale(usable && !dlssActive && settings.RenderScaleCap.Value);
        if (!dlssActive) HoldScaleCap();
        SyncMsaa(usable && !dlssActive ? (int)settings.AntiAliasingCap.Value : 0);
        if (dlssActive) DlssService.Live?.EnsureMsaaDisabledIfActive();
        SyncDetail(usable && settings.DetailCap.Value);
        SyncLogTraces(usable && settings.QuietUnityLogs.Value);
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

    private void RestoreAll()
    {
        audioCuller.Reset();
        SyncLod(false);
        SyncShadow(false);
        SyncScale(false);
        SyncMsaa(0);
        SyncDetail(false);
        SyncLogTraces(false);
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

            for (int i = 0; i < checks; i++)
            {
                if (cursor >= total) cursor = 0;
                Unit unit = units[cursor++];
                if (unit != null) EvaluateUnit(unit);
            }

            if (tracked.Count >= pruneAt)
            {
                PruneDeadEntries();
                pruneAt = Math.Max(PruneFrom, tracked.Count * 2);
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

        private void EvaluateUnit(Unit unit)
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
                float now = Time.unscaledTime;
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
    }
}
