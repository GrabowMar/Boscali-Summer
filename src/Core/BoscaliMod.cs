using System;
using System.Collections.Generic;
using System.Diagnostics;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core;

/// <summary>
/// Starts, orders, patches and unloads all modules, adds or drops them when the mission's module choice changes, and resets
/// state before each mission load.
/// </summary>
internal sealed class BoscaliMod : IDisposable
{
    private readonly struct LoadedModule
    {
        public readonly ModulePatchEntry Entry;
        public readonly ModuleContext Context;
        public LoadedModule(FeatureModule module, ModuleMetadata metadata, Harmony harmony, ModuleContext context)
        { Entry = new ModulePatchEntry(module, metadata, harmony); Context = context; }
    }

    private readonly ManualLogSource root, logger;
    private readonly SettingsRegistry settings;
    private readonly ConfigEntry<bool> verboseLogging;
    private readonly Func<SettingsRegistry, FeatureModule[]> compose;
    private readonly GameObject runtimeRoot;
    private readonly SceneLifecycle sceneLifecycle;
    private readonly CoreLoop coreLoop;
    private readonly NetHub netHub;
    private readonly ServiceRegistry services = new ServiceRegistry();
    private readonly HostSettingsBoard hostSettings = new HostSettingsBoard();
    private readonly ClientSettingsBoard clientSettings = new ClientSettingsBoard();
    private readonly List<LoadedModule> loadedModules = new List<LoadedModule>();
    private readonly List<FeatureModule> unavailableModules = new List<FeatureModule>();
    private readonly HashSet<string> knownModuleIds = new HashSet<string>(StringComparer.Ordinal);
    private List<FeatureModule> composedModules;
    private CoreShellHost shell;
    private Action releasePanels;
    private long lastValidateOwnMs, lastResetModulesMs, lastReportLandedMs;
    private bool startupFinalized;
    private bool disposed;

    internal CoreLoop Loop => coreLoop;

    private BoscaliMod(ManualLogSource logger, SettingsRegistry settings, Func<SettingsRegistry, FeatureModule[]> compose)
    {
        root = logger ?? throw new ArgumentNullException(nameof(logger));
        this.logger = ModLog.For(root, "core");
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        this.compose = compose;

        runtimeRoot = new GameObject("BoscaliSummer.Core") { hideFlags = HideFlags.HideAndDontSave };
        UnityEngine.Object.DontDestroyOnLoad(runtimeRoot);
        sceneLifecycle = runtimeRoot.AddComponent<SceneLifecycle>();
        sceneLifecycle.AfterResetAll += FxVoiceBus.Clear;
        coreLoop = runtimeRoot.AddComponent<CoreLoop>();
        verboseLogging = settings.Diagnostics?.VerboseLogging;
        coreLoop.ProfileTicks = verboseLogging != null && verboseLogging.Value;
        if (verboseLogging != null) verboseLogging.SettingChanged += OnVerboseLoggingChanged;
        sceneLifecycle.Register("core", coreLoop, 4);
        netHub = runtimeRoot.AddComponent<NetHub>();
        sceneLifecycle.Register("core", netHub, 5);
        ModuleServices.Active = services;
        MissionProfile.Changed += OnMissionProfileChanged;
        MissionProfile.Preparing += ResetForMission;
    }

    private void OnVerboseLoggingChanged(object sender, EventArgs args)
    { if (coreLoop != null && verboseLogging != null) coreLoop.ProfileTicks = verboseLogging.Value; }

    public static BoscaliMod Start(ManualLogSource logger, SettingsRegistry settings, Func<SettingsRegistry, FeatureModule[]> compose = null) =>
        Start(logger, settings, compose, deferReport: false);

    internal static BoscaliMod Start(ManualLogSource logger, SettingsRegistry settings, Func<SettingsRegistry, FeatureModule[]> compose, bool deferReport)
    {
        var bootClock = Stopwatch.StartNew();
        MissionProfile.SetDisabled(MissionProfile.Parse(settings.Core.MissionDisabledModules.Value));
        ExtensionDiagnostics.Reset();
        DiagnosticTimeline.Clear();
        var mod = new BoscaliMod(logger, settings, compose);
        try
        {
            long t0 = bootClock.ElapsedMilliseconds;
            mod.shell = new CoreShellHost(new CoreShellConfig(
                mod.runtimeRoot, mod.sceneLifecycle, mod.coreLoop, settings,
                mod.services, mod.hostSettings, mod.clientSettings, mod.root, mod.logger));
            long shellMs = bootClock.ElapsedMilliseconds - t0; t0 = bootClock.ElapsedMilliseconds;
            FeatureModule[] profileModules = mod.ModulesForProfile();
            long composeMs = bootClock.ElapsedMilliseconds - t0; t0 = bootClock.ElapsedMilliseconds;
            mod.Load(profileModules, reportLanded: !deferReport);
            long loadMs = bootClock.ElapsedMilliseconds - t0; t0 = bootClock.ElapsedMilliseconds;
            mod.releasePanels = mod.shell.Attach(mod.OfferedModules());
            long attachMs = bootClock.ElapsedMilliseconds - t0; t0 = bootClock.ElapsedMilliseconds;
            BoscaliCore.LogEnvironment(mod.logger);
            GameRefs.ValidateStartup();
            long validateRefsMs = bootClock.ElapsedMilliseconds - t0;
            CapabilityReport.Log();
            mod.logger.LogInfo($"Boot phases (ms): total={bootClock.ElapsedMilliseconds}, shell={shellMs}, compose={composeMs}, load={loadMs} " +
                $"(validateOwn={mod.lastValidateOwnMs}, resetMods={mod.lastResetModulesMs}, reportLanded={mod.lastReportLandedMs}), shellAttach={attachMs}, validateRefs={validateRefsMs}.");
            if (!deferReport) { mod.startupFinalized = true; mod.root?.LogInfo(ExtensionDiagnostics.FormatSummaryLine(ExtensionDiagnostics.Capture(mod.coreLoop))); }
            return mod;
        }
        catch { mod.Dispose(); throw; }
    }

    internal bool RegisterExtension(FeatureModule module) =>
        module != null && RegisterExtensions(new[] { module }) > 0;

    internal int RegisterExtensions(IReadOnlyList<FeatureModule> modules)
    {
        if (disposed || modules == null || modules.Count == 0) return 0;
        ComposeAll();
        var toLoad = new List<FeatureModule>(modules.Count);
        int accepted = 0;
        BoscaliCore.WithDeferredConfigSave(settings, () =>
        {
            bool batch = Application.isBatchMode;
            for (int i = 0; i < modules.Count; i++)
            {
                FeatureModule m = modules[i];
                if (m == null) continue;
                if (knownModuleIds.Contains(m.Id)) { logger.LogWarning("Duplicate extension registration ignored: " + m.Id); continue; }
                if (!TryAcceptModule(m, batch)) continue;
                accepted++;
                if (AllowsModule(m)) toLoad.Add(m); else BoscaliCore.RecordDisabled(m.Id, m.DisplayName);
            }
            if (toLoad.Count > 0) Load(toLoad, reportLanded: startupFinalized);
            if (accepted > 0) shell?.UpdateOffered(OfferedModules());
        });
        return accepted;
    }

    internal int ReconcileLateAvailability()
    {
        if (disposed || unavailableModules.Count == 0) return 0;
        var ready = new List<FeatureModule>();
        BoscaliCore.WithDeferredConfigSave(settings, () =>
        {
            for (int i = unavailableModules.Count - 1; i >= 0; i--)
            {
                FeatureModule m = unavailableModules[i];
                if (!m.IsAvailable(settings)) continue;
                unavailableModules.RemoveAt(i);
                composedModules.Add(m);
                if (AllowsModule(m)) ready.Add(m); else BoscaliCore.RecordDisabled(m.Id, m.DisplayName);
            }
            if (ready.Count > 0) { Load(ready, reportLanded: startupFinalized); shell?.UpdateOffered(OfferedModules()); }
        });
        return ready.Count;
    }

    internal void FinalizeModularStartup()
    {
        if (disposed || startupFinalized) return;
        startupFinalized = true;
        ReportLandedPatches();
        root?.LogInfo(ExtensionDiagnostics.FormatSummaryLine(ExtensionDiagnostics.Capture(coreLoop)));
    }

    private List<FeatureModule> ComposeAll()
    {
        if (composedModules != null) return composedModules;
        composedModules = new List<FeatureModule>();
        var candidates = new List<FeatureModule> { new MissionProfileModule() };
        FeatureModule[] coreEffects = CoreEffectsModules.Compose(settings);
        if (coreEffects != null) candidates.AddRange(coreEffects);
        FeatureModule[] features = compose?.Invoke(settings);
        if (features != null) candidates.AddRange(features);
        bool batch = Application.isBatchMode;
        for (int i = 0; i < candidates.Count; i++) TryAcceptModule(candidates[i], batch);
        return composedModules;
    }

    private bool TryAcceptModule(FeatureModule module, bool batch)
    {
        if (module == null || !knownModuleIds.Add(module.Id)) return false;
        if (module.ClientOnly && batch) { BoscaliCore.RecordDisabled(module.Id, module.DisplayName); return false; }
        if (module is BoscaliExtension extension) extension.EnsureSettings(settings);
        if (!module.IsAvailable(settings)) { BoscaliCore.RecordDisabled(module.Id, module.DisplayName); unavailableModules.Add(module); return false; }
        composedModules.Add(module);
        return true;
    }

    private static bool AllowsModule(FeatureModule module) => module != null && MissionProfile.AllowsModule(module.Id);

    private FeatureModule[] ModulesForProfile()
    {
        var modules = new List<FeatureModule>();
        foreach (FeatureModule module in ComposeAll())
            if (AllowsModule(module)) modules.Add(module); else BoscaliCore.RecordDisabled(module.Id, module.DisplayName);
        return modules.ToArray();
    }

    private ModuleMetadata[] OfferedModules()
    {
        var offered = new List<ModuleMetadata>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (FeatureModule module in ComposeAll())
            if (!MissionProfile.IsCore(module.Id) && seenIds.Add(module.Id)) offered.Add(module.Metadata);
        return offered.ToArray();
    }

    private void OnMissionProfileChanged()
    {
        if (disposed) return;
        var keep = new HashSet<string>(StringComparer.Ordinal);
        var loadedMeta = new ModuleMetadata[loadedModules.Count];
        for (int i = 0; i < loadedModules.Count; i++)
        {
            loadedMeta[i] = loadedModules[i].Entry.Metadata;
            if (AllowsModule(loadedModules[i].Entry.Module)) keep.Add(loadedMeta[i].Id);
        }
        BoscaliCore.PruneMissingDependencies(keep, loadedMeta);
        int removed = 0;
        for (int i = loadedModules.Count - 1; i >= 0; i--)
            if (!keep.Contains(loadedModules[i].Entry.Metadata.Id))
                ModulePatcher.Unpatch(loadedModules[i].Entry.Harmony, loadedModules[i].Entry.Metadata, logger);
        for (int i = loadedModules.Count - 1; i >= 0; i--)
        {
            LoadedModule loaded = loadedModules[i];
            ModuleMetadata meta = loaded.Entry.Metadata;
            if (keep.Contains(meta.Id)) continue;
            Rollback(loaded.Context, meta);
            loadedModules.RemoveAt(i);
            removed++;
            BoscaliCore.RecordDisabled(meta.Id, meta.DisplayName);
            DiagnosticTimeline.Record(DiagnosticEventKind.ModuleUnloaded, meta.Id, "profile");
            logger.LogInfo("Module switched off for this mission: " + meta.DisplayName + ".");
        }
        var additions = new List<FeatureModule>();
        foreach (FeatureModule module in ModulesForProfile())
            if (!keep.Contains(module.Id)) additions.Add(module);
        if (additions.Count > 0)
        {
            try { Load(additions); }
            catch (Exception e) { logger.LogError("Module reload failed; the mission continues without them: " + e); }
        }
        DiagnosticTimeline.Record(DiagnosticEventKind.ProfileChanged, "mission-profile",
            additions.Count + " added, " + removed + " removed");
        shell?.ResetPanels();
    }

    private void Rollback(ModuleContext context, ModuleMetadata metadata)
    { try { context?.Rollback(); } catch (Exception e) { logger.LogError("Module failed to roll back: " + metadata.DisplayName + ": " + e); } }

    private void ResetForMission()
    {
        if (disposed) return;
        ModLog.EndMission();
        CoreStateRegistry.ResetAll();
        sceneLifecycle.ResetAll();
        DiagnosticTimeline.Record(DiagnosticEventKind.SceneReset, "mission", "reset");
    }

    private void Load(IReadOnlyList<FeatureModule> modules, bool reportLanded = true)
    {
        if (modules == null) throw new ArgumentNullException(nameof(modules));
        var existing = new HashSet<string>(StringComparer.Ordinal);
        foreach (LoadedModule loaded in loadedModules) existing.Add(loaded.Entry.Metadata.Id);
        modules = BoscaliCore.FilterLoadable(modules, existing, logger);
        var metadata = new ModuleMetadata[modules.Count];
        for (int i = 0; i < modules.Count; i++) metadata[i] = modules[i].Metadata;
        int[] order = ModuleGraph.Sort(metadata, existing);
        var allModules = new List<FeatureModule>(modules);
        foreach (LoadedModule loaded in loadedModules) allModules.Add(loaded.Entry.Module);
        var clock = Stopwatch.StartNew();
        ModulePatcher.ValidateOwnership(allModules);
        lastValidateOwnMs = BoscaliCore.StopMs(clock);

        var installed = new HashSet<string>(existing, StringComparer.Ordinal);
        var candidates = new List<LoadedModule>(modules.Count);
        var bootMs = new Dictionary<string, long>(StringComparer.Ordinal);
        for (int orderIndex = 0; orderIndex < order.Length; orderIndex++)
        {
            FeatureModule module = modules[order[orderIndex]];
            ModuleMetadata meta = module.Metadata;
            if (!BoscaliCore.DependenciesReady(meta, installed))
            {
                BoscaliCore.RecordDisabled(meta.Id, meta.DisplayName);
                logger.LogWarning("Skipped module '" + meta.DisplayName + "' because a required module did not start.");
                continue;
            }
            ModuleContext context = null;
            try
            {
                context = new ModuleContext(meta.Id, runtimeRoot, sceneLifecycle, ModLog.For(root, meta.Id),
                    settings, services, hostSettings, clientSettings, netHub, coreLoop);
                clock.Restart(); module.Install(context); bootMs[meta.Id] = BoscaliCore.StopMs(clock);
                candidates.Add(new LoadedModule(module, meta,
                    new Harmony(Plugin.PluginGuid + ".module." + meta.Id), context));
                installed.Add(meta.Id);
            }
            catch (Exception e)
            {
                clock.Stop();
                Rollback(context, meta);
                BoscaliCore.RecordFailure(meta, ExtensionHealthStatus.FailedInstall, "install", clock.ElapsedMilliseconds, 0L, 0, context, logger, e);
            }
        }

        lastResetModulesMs = 0L;
        if (candidates.Count > 0)
        {
            var addedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (LoadedModule candidate in candidates) addedIds.Add(candidate.Entry.Metadata.Id);
            clock.Restart(); sceneLifecycle.ResetModules(addedIds); lastResetModulesMs = BoscaliCore.StopMs(clock);
        }

        var started = new HashSet<string>(existing, StringComparer.Ordinal);
        long patching = 0;
        for (int i = 0; i < candidates.Count; i++)
        {
            LoadedModule candidate = candidates[i];
            ModuleMetadata meta = candidate.Entry.Metadata;
            bootMs.TryGetValue(meta.Id, out long installMs);
            if (!BoscaliCore.DependenciesReady(meta, started))
            {
                Rollback(candidate.Context, meta);
                ExtensionDiagnostics.MarkExtensionUnits(meta.Id, UnitHealthStatus.Disabled);
                BoscaliCore.RecordHealth(meta, ExtensionHealthStatus.Disabled, installMs, 0L, 0, 0, candidate.Context);
                logger.LogWarning("Skipped module '" + meta.DisplayName + "' because a required module did not finish patching.");
                continue;
            }
            int patchCount = candidate.Entry.Module.PatchTypes?.Length ?? 0;
            try
            {
                clock.Restart(); int skipped = ModulePatcher.Apply(candidate.Entry.Module, candidate.Entry.Harmony, logger); long patchMs = BoscaliCore.StopMs(clock);
                bootMs[meta.Id] = installMs + patchMs;
                patching += patchMs;
                loadedModules.Add(candidate);
                started.Add(meta.Id);
                BoscaliCore.RecordHealth(meta, skipped == 0 ? ExtensionHealthStatus.Loaded : ExtensionHealthStatus.Degraded,
                    installMs, patchMs, patchCount, skipped, candidate.Context);
                if (skipped == 0) { DiagnosticTimeline.Record(DiagnosticEventKind.ModuleLoaded, meta.Id, patchCount + " patches"); logger.LogInfo("Module loaded: " + meta.DisplayName + "."); }
                else { DiagnosticTimeline.Record(DiagnosticEventKind.ModuleDegraded, meta.Id, skipped + " patch class(es) failed"); logger.LogWarning("Module loaded DEGRADED (" + skipped + " patch class(es) failed, see errors above): " + meta.DisplayName + "."); }
            }
            catch (Exception e)
            {
                clock.Stop();
                ModulePatcher.Unpatch(candidate.Entry.Harmony, meta, logger);
                Rollback(candidate.Context, meta);
                BoscaliCore.RecordFailure(meta, ExtensionHealthStatus.FailedPatch, "patch", installMs, clock.ElapsedMilliseconds, patchCount, candidate.Context, logger, e);
            }
        }

        lastReportLandedMs = reportLanded ? ReportLandedPatches() : 0L;
        BoscaliCore.LogStartupTiming(logger, bootMs, patching);
    }

    private long ReportLandedPatches()
    {
        var patchEntries = new ModulePatchEntry[loadedModules.Count];
        for (int i = 0; i < loadedModules.Count; i++) patchEntries[i] = loadedModules[i].Entry;
        var clock = Stopwatch.StartNew();
        ModulePatcher.ReportLanded(patchEntries, logger);
        return BoscaliCore.StopMs(clock);
    }

    // A destroyed screen or failing subscriber must not leave the remaining modules patched after Dispose marks finished.
    private void Cleanup(string stage, Action action)
    { try { action(); } catch (Exception error) { logger.LogError("Shutdown failed at " + stage + ": " + error); } }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (verboseLogging != null) verboseLogging.SettingChanged -= OnVerboseLoggingChanged;
        MissionProfile.Changed -= OnMissionProfileChanged;
        MissionProfile.Preparing -= ResetForMission;
        if (sceneLifecycle != null) sceneLifecycle.AfterResetAll -= FxVoiceBus.Clear;
        if (releasePanels != null) { Action release = releasePanels; releasePanels = null; release(); }
        for (int i = loadedModules.Count - 1; i >= 0; i--)
            ModulePatcher.Unpatch(loadedModules[i].Entry.Harmony, loadedModules[i].Entry.Metadata, logger);
        ModuleContext.ShuttingDown = true;
        for (int i = loadedModules.Count - 1; i >= 0; i--)
        {
            ModuleMetadata meta = loadedModules[i].Entry.Metadata;
            Rollback(loadedModules[i].Context, meta);
            BoscaliCore.RecordDisabled(meta.Id, meta.DisplayName);
            DiagnosticTimeline.Record(DiagnosticEventKind.ModuleUnloaded, meta.Id, "dispose");
        }
        ModuleContext.ShuttingDown = false;
        BoscaliCore.CleanupEffectsAndAssets(Cleanup, logger);
        loadedModules.Clear();
        if (coreLoop != null) { coreLoop.enabled = false; coreLoop.ClearAll(); }
        if (sceneLifecycle != null) sceneLifecycle.enabled = false;
        if (shell != null) { CoreShellHost host = shell; shell = null; host.Dispose(); }
        BoscaliCore.CleanupGlobalState(services, runtimeRoot, Cleanup);
    }
}
