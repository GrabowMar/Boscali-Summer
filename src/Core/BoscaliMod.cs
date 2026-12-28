using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;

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
    private readonly Func<SettingsRegistry, FeatureModule[]> compose;
    private readonly GameObject runtimeRoot;
    private readonly SceneLifecycle sceneLifecycle;
    private readonly CoreLoop coreLoop;
    private readonly NetHub netHub;
    private readonly ServiceRegistry services = new ServiceRegistry();
    private readonly HostSettingsBoard hostSettings = new HostSettingsBoard();
    private readonly ClientSettingsBoard clientSettings = new ClientSettingsBoard();
    private readonly List<LoadedModule> loadedModules = new List<LoadedModule>();
    private FeatureModule[] composedModules;
    private CoreShellHost shell;
    private Action releasePanels;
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
        coreLoop.ProfileTicks = settings.Diagnostics?.VerboseLogging?.Value == true;
        sceneLifecycle.Register("core", coreLoop, 4);
        netHub = runtimeRoot.AddComponent<NetHub>();
        sceneLifecycle.Register("core", netHub, 5);
        ModuleServices.Active = services;
        MissionProfile.Changed += OnMissionProfileChanged;
        MissionProfile.Preparing += ResetForMission;
    }

    public static BoscaliMod Start(
        ManualLogSource logger, SettingsRegistry settings, Func<SettingsRegistry, FeatureModule[]> compose = null)
    {
        MissionProfile.SetDisabled(MissionProfile.Parse(settings.Core.MissionDisabledModules.Value));
        ExtensionDiagnostics.Reset();
        DiagnosticTimeline.Clear();
        var mod = new BoscaliMod(logger, settings, compose);
        try
        {
            mod.shell = new CoreShellHost(new CoreShellConfig(
                mod.runtimeRoot, mod.sceneLifecycle, mod.coreLoop, settings,
                mod.services, mod.hostSettings, mod.clientSettings, mod.root, mod.logger));
            mod.Load(mod.ModulesForProfile());
            mod.releasePanels = mod.shell.Attach(mod.OfferedModules());
            mod.logger.LogInfo("Environment: Nuclear Option " + Application.version + ", Unity " + Application.unityVersion +
                ", BepInEx " + typeof(BepInEx.Bootstrap.Chainloader).Assembly.GetName().Version +
                (Application.isBatchMode ? ", dedicated server" : "") + ".");
            GameRefs.ValidateStartup();
            CapabilityReport.Log();
            mod.root?.LogInfo(ExtensionDiagnostics.FormatSummaryLine(ExtensionDiagnostics.Capture(mod.coreLoop)));
            return mod;
        }
        catch { mod.Dispose(); throw; }
    }

    private FeatureModule[] ComposeAll()
    {
        if (composedModules != null) return composedModules;
        var modules = new List<FeatureModule> { new MissionProfileModule() };
        FeatureModule[] coreEffects = CoreEffectsModules.Compose(settings);
        if (coreEffects != null) modules.AddRange(coreEffects);
        FeatureModule[] features = compose?.Invoke(settings);
        if (features != null) modules.AddRange(features);
        bool batch = Application.isBatchMode;
        for (int i = modules.Count - 1; i >= 0; i--)
        {
            FeatureModule module = modules[i];
            if (module == null) { modules.RemoveAt(i); continue; }
            if (module.ClientOnly && batch) { RecordDisabled(module.Id, module.DisplayName); modules.RemoveAt(i); continue; }
            if (module is BoscaliExtension extension) extension.EnsureSettings(settings);
            if (!module.IsAvailable(settings)) { RecordDisabled(module.Id, module.DisplayName); modules.RemoveAt(i); }
        }
        return composedModules = modules.ToArray();
    }

    private static bool AllowsModule(FeatureModule module) => module != null && MissionProfile.AllowsModule(module.Id);

    private FeatureModule[] ModulesForProfile()
    {
        var modules = new List<FeatureModule>();
        foreach (FeatureModule module in ComposeAll())
        {
            if (AllowsModule(module)) modules.Add(module);
            else RecordDisabled(module.Id, module.DisplayName);
        }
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
        foreach (LoadedModule loaded in loadedModules)
            if (AllowsModule(loaded.Entry.Module)) keep.Add(loaded.Entry.Metadata.Id);
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (LoadedModule loaded in loadedModules)
                if (keep.Contains(loaded.Entry.Metadata.Id) && !keep.IsSupersetOf(loaded.Entry.Metadata.Dependencies))
                    changed = keep.Remove(loaded.Entry.Metadata.Id);
        }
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
            RecordDisabled(meta.Id, meta.DisplayName);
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
    {
        try { context?.Rollback(); }
        catch (Exception e) { logger.LogError("Module failed to roll back: " + metadata.DisplayName + ": " + e); }
    }

    private void ResetForMission()
    {
        if (disposed) return;
        ModLog.EndMission();
        CoreStateRegistry.ResetAll();
        sceneLifecycle.ResetAll();
        DiagnosticTimeline.Record(DiagnosticEventKind.SceneReset, "mission", "reset");
    }

    private void Load(IReadOnlyList<FeatureModule> modules)
    {
        if (modules == null) throw new ArgumentNullException(nameof(modules));
        var requested = new ModuleMetadata[modules.Count];
        for (int i = 0; i < modules.Count; i++)
            requested[i] = modules[i]?.Metadata ?? throw new ArgumentException("Module entries cannot be null.", nameof(modules));
        var existing = new HashSet<string>(StringComparer.Ordinal);
        foreach (LoadedModule loaded in loadedModules) existing.Add(loaded.Entry.Metadata.Id);
        string[] missing = ModuleGraph.MissingDependencies(requested, existing);
        var loadable = new List<FeatureModule>(modules.Count);
        for (int i = 0; i < modules.Count; i++)
        {
            if (missing[i] == null) { loadable.Add(modules[i]); continue; }
            RecordDisabled(requested[i].Id, requested[i].DisplayName);
            logger.LogWarning("Skipped module '" + requested[i].DisplayName +
                "' because it needs module '" + missing[i] + "', which is turned off or skipped.");
        }
        modules = loadable;
        var metadata = new ModuleMetadata[modules.Count];
        for (int i = 0; i < modules.Count; i++) metadata[i] = modules[i].Metadata;
        int[] order = ModuleGraph.Sort(metadata, existing);
        var allModules = new List<FeatureModule>(modules);
        foreach (LoadedModule loaded in loadedModules) allModules.Add(loaded.Entry.Module);
        ModulePatcher.ValidateOwnership(allModules);

        var installed = new HashSet<string>(existing, StringComparer.Ordinal);
        var candidates = new List<LoadedModule>(modules.Count);
        var bootMs = new Dictionary<string, long>(StringComparer.Ordinal);
        var clock = Stopwatch.StartNew();
        for (int orderIndex = 0; orderIndex < order.Length; orderIndex++)
        {
            FeatureModule module = modules[order[orderIndex]];
            ModuleMetadata meta = module.Metadata;
            if (!DependenciesReady(meta, installed))
            {
                RecordDisabled(meta.Id, meta.DisplayName);
                logger.LogWarning("Skipped module '" + meta.DisplayName + "' because a required module did not start.");
                continue;
            }
            ModuleContext context = null;
            try
            {
                context = new ModuleContext(meta.Id, runtimeRoot, sceneLifecycle, ModLog.For(root, meta.Id),
                    settings, services, hostSettings, clientSettings, netHub, coreLoop);
                clock.Restart();
                module.Install(context);
                clock.Stop();
                bootMs[meta.Id] = clock.ElapsedMilliseconds;
                candidates.Add(new LoadedModule(module, meta,
                    new Harmony(Plugin.PluginGuid + ".module." + meta.Id), context));
                installed.Add(meta.Id);
            }
            catch (Exception e)
            {
                clock.Stop();
                Rollback(context, meta);
                ExtensionDiagnostics.MarkExtensionUnits(meta.Id, UnitHealthStatus.Failed);
                RecordHealth(meta, ExtensionHealthStatus.FailedInstall, clock.ElapsedMilliseconds, 0L, 0, 0, context);
                DiagnosticTimeline.Record(DiagnosticEventKind.ModuleFailed, meta.Id, "install");
                logger.LogError("Module failed to start: " + meta.DisplayName + ": " + e);
            }
        }

        var addedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (LoadedModule candidate in candidates) addedIds.Add(candidate.Entry.Metadata.Id);
        sceneLifecycle.ResetModules(addedIds);

        var started = new HashSet<string>(existing, StringComparer.Ordinal);
        long patching = 0;
        for (int i = 0; i < candidates.Count; i++)
        {
            LoadedModule candidate = candidates[i];
            ModuleMetadata meta = candidate.Entry.Metadata;
            bootMs.TryGetValue(meta.Id, out long installMs);
            if (!DependenciesReady(meta, started))
            {
                Rollback(candidate.Context, meta);
                ExtensionDiagnostics.MarkExtensionUnits(meta.Id, UnitHealthStatus.Disabled);
                RecordHealth(meta, ExtensionHealthStatus.Disabled, installMs, 0L, 0, 0, candidate.Context);
                logger.LogWarning("Skipped module '" + meta.DisplayName + "' because a required module did not finish patching.");
                continue;
            }
            int patchCount = candidate.Entry.Module.PatchTypes?.Length ?? 0;
            try
            {
                clock.Restart();
                int skipped = ModulePatcher.Apply(candidate.Entry.Module, candidate.Entry.Harmony, logger);
                clock.Stop();
                long patchMs = clock.ElapsedMilliseconds;
                bootMs[meta.Id] = installMs + patchMs;
                patching += patchMs;
                loadedModules.Add(candidate);
                started.Add(meta.Id);
                RecordHealth(meta, skipped == 0 ? ExtensionHealthStatus.Loaded : ExtensionHealthStatus.Degraded,
                    installMs, patchMs, patchCount, skipped, candidate.Context);
                if (skipped == 0) { DiagnosticTimeline.Record(DiagnosticEventKind.ModuleLoaded, meta.Id, patchCount + " patches"); logger.LogInfo("Module loaded: " + meta.DisplayName + "."); }
                else { DiagnosticTimeline.Record(DiagnosticEventKind.ModuleDegraded, meta.Id, skipped + " patch class(es) failed"); logger.LogWarning("Module loaded DEGRADED (" + skipped + " patch class(es) failed, see errors above): " + meta.DisplayName + "."); }
            }
            catch (Exception e)
            {
                clock.Stop();
                ModulePatcher.Unpatch(candidate.Entry.Harmony, meta, logger);
                Rollback(candidate.Context, meta);
                ExtensionDiagnostics.MarkExtensionUnits(meta.Id, UnitHealthStatus.Failed);
                RecordHealth(meta, ExtensionHealthStatus.FailedPatch, installMs, clock.ElapsedMilliseconds, patchCount, patchCount, candidate.Context);
                DiagnosticTimeline.Record(DiagnosticEventKind.ModuleFailed, meta.Id, "patch");
                logger.LogError("Module failed to patch: " + meta.DisplayName + ": " + e);
            }
        }

        var patchEntries = new ModulePatchEntry[loadedModules.Count];
        for (int i = 0; i < loadedModules.Count; i++) patchEntries[i] = loadedModules[i].Entry;
        ModulePatcher.ReportLanded(patchEntries, logger);
        LogStartupTiming(bootMs, patching);
    }

    private void LogStartupTiming(Dictionary<string, long> bootMs, long patching)
    {
        var slow = new List<KeyValuePair<string, long>>(bootMs);
        slow.Sort((a, b) => b.Value.CompareTo(a.Value));
        long total = 0;
        foreach (var t in slow) total += t.Value;
        var top = new StringBuilder();
        for (int i = 0; i < slow.Count && i < 10; i++)
            top.Append(i == 0 ? "" : ", ").Append(slow[i].Key).Append(' ').Append(slow[i].Value);
        logger.LogInfo("Module startup " + total + " ms, of it patching " + patching + " ms; slowest (install+patch ms): " + top);
    }

    private static void RecordDisabled(string id, string displayName)
    {
        ExtensionDiagnostics.RecordExtension(id, displayName, ExtensionHealthStatus.Disabled, 0L, 0L, 0, 0, 0, 0);
        ExtensionDiagnostics.MarkExtensionUnits(id, UnitHealthStatus.Disabled);
    }

    private static void RecordHealth(ModuleMetadata meta, ExtensionHealthStatus status, long installMs,
        long patchMs, int patchCount, int failedPatches, ModuleContext ctx) =>
        ExtensionDiagnostics.RecordExtension(meta.Id, meta.DisplayName, status, installMs, patchMs,
            patchCount, failedPatches, ctx?.InstalledUnits ?? 0, ctx?.BoundPorts ?? 0);

    private static bool DependenciesReady(ModuleMetadata metadata, HashSet<string> ready)
    {
        for (int i = 0; i < metadata.Dependencies.Length; i++)
            if (!ready.Contains(metadata.Dependencies[i])) return false;
        return true;
    }

    // A destroyed screen or failing subscriber must not leave the remaining modules patched after Dispose marks finished.
    private void Cleanup(string stage, Action action)
    {
        try { action(); }
        catch (Exception error) { logger.LogError("Shutdown failed at " + stage + ": " + error); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        MissionProfile.Changed -= OnMissionProfileChanged;
        MissionProfile.Preparing -= ResetForMission;
        if (sceneLifecycle != null) sceneLifecycle.AfterResetAll -= FxVoiceBus.Clear;
        if (releasePanels != null) { Action release = releasePanels; releasePanels = null; release(); }
        for (int i = loadedModules.Count - 1; i >= 0; i--)
            ModulePatcher.Unpatch(loadedModules[i].Entry.Harmony, loadedModules[i].Entry.Metadata, logger);
        for (int i = loadedModules.Count - 1; i >= 0; i--)
        {
            ModuleMetadata meta = loadedModules[i].Entry.Metadata;
            Rollback(loadedModules[i].Context, meta);
            RecordDisabled(meta.Id, meta.DisplayName);
            DiagnosticTimeline.Record(DiagnosticEventKind.ModuleUnloaded, meta.Id, "dispose");
        }
        Cleanup("effects", () => { int fxFailures = FxBus.Shutdown(); if (fxFailures > 0) logger.LogWarning("Client FX teardown failures: " + fxFailures); });
        Cleanup("assets", () => AssetStore.ReleaseAll());
        loadedModules.Clear();
        if (coreLoop != null) { coreLoop.enabled = false; coreLoop.ClearAll(); }
        if (sceneLifecycle != null) sceneLifecycle.enabled = false;
        if (shell != null) { CoreShellHost host = shell; shell = null; host.Dispose(); }
        Cleanup("state bindings", CoreStateRegistry.ClearAllBindings);
        MiscTabRegistry.Clear();
        RadialPageRegistry.Clear();
        HangarPageRegistry.Clear();
        services.Clear();
        if (ReferenceEquals(ModuleServices.Active, services)) ModuleServices.Active = null;
        if (runtimeRoot != null) UnityEngine.Object.Destroy(runtimeRoot);
        Cleanup("mission hooks", BoscaliMission.Unregister);
        Cleanup("remote profile", MissionProfile.ClearRemoteBattlefieldOverrides);
        Cleanup("required modules", () => MissionProfile.SetRequiredDisabled(null));
        Cleanup("mission modules", () => MissionProfile.SetDisabled(null));
        ModLog.EndMission();
    }
}
