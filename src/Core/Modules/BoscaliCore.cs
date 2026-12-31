using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Modules;

/// <summary>
/// Public registration seam for modular public-build plugins (feature assemblies and data-pack assemblies)
/// to mount their BSAPACK1 overlays and register extensions into the running Core host, plus core boot helpers.
/// </summary>
public static class BoscaliCore
{
    private static BoscaliMod activeMod;
    private static ManualLogSource logger;

    internal static void Bind(BoscaliMod mod, ManualLogSource log)
    {
        activeMod = mod;
        logger = log;
    }

    internal static void Unbind(BoscaliMod mod)
    {
        if (ReferenceEquals(activeMod, mod))
        {
            activeMod = null;
            logger = null;
        }
    }

    /// <summary>Mounts a data-pack plugin's BSAPACK1 overlay and reconciles extensions waiting on its assets.</summary>
    public static void RegisterPack(Assembly pluginAssembly, string builtVersion = null)
    {
        if (pluginAssembly == null) return;
        WarnVersionMismatch(pluginAssembly, builtVersion);
        MountPluginOverlay(pluginAssembly);
        activeMod?.ReconcileLateAvailability();
    }

    /// <summary>Mounts a feature plugin's BSAPACK1 overlay (if present) and registers its extension with Core.</summary>
    internal static bool RegisterExtension(Assembly pluginAssembly, FeatureModule module, string builtVersion = null) =>
        module != null && RegisterExtensions(pluginAssembly, new[] { module }, builtVersion) > 0;

    /// <summary>Mounts a multi-feature plugin's BSAPACK1 overlay (if present) and registers all its extensions in one config save.</summary>
    internal static int RegisterExtensions(Assembly pluginAssembly, IReadOnlyList<FeatureModule> modules, string builtVersion = null)
    {
        if (pluginAssembly != null)
        {
            WarnVersionMismatch(pluginAssembly, builtVersion);
            MountPluginOverlay(pluginAssembly);
        }
        if (modules == null || modules.Count == 0) return 0;
        if (activeMod == null)
        {
            (logger ?? Plugin.Logger)?.LogError("[Core] Cannot register extension(s): Boscali Summer Core is not started.");
            return 0;
        }
        return activeMod.RegisterExtensions(modules);
    }

    internal static void WithDeferredConfigSave(SettingsRegistry settings, Action work)
    {
        ConfigFile cfg = settings?.File;
        if (cfg == null)
        {
            work();
            return;
        }
        bool saveOnSet = cfg.SaveOnConfigSet;
        cfg.SaveOnConfigSet = false;
        try { work(); }
        finally { cfg.SaveOnConfigSet = saveOnSet; }
        if (saveOnSet) cfg.Save();
    }

    internal static List<FeatureModule> FilterLoadable(
        IReadOnlyList<FeatureModule> modules,
        HashSet<string> existing,
        ManualLogSource log)
    {
        var requested = new ModuleMetadata[modules.Count];
        for (int i = 0; i < modules.Count; i++)
            requested[i] = modules[i]?.Metadata ?? throw new ArgumentException("Module entries cannot be null.", nameof(modules));
        string[] missing = ModuleGraph.MissingDependencies(requested, existing);
        var loadable = new List<FeatureModule>(modules.Count);
        for (int i = 0; i < modules.Count; i++)
        {
            if (missing[i] == null) { loadable.Add(modules[i]); continue; }
            RecordDisabled(requested[i].Id, requested[i].DisplayName);
            log?.LogWarning("Skipped module '" + requested[i].DisplayName +
                "' because it needs module '" + missing[i] + "', which is turned off or skipped.");
        }
        return loadable;
    }

    internal static void RecordDisabled(string id, string displayName)
    {
        ExtensionDiagnostics.RecordExtension(id, displayName, ExtensionHealthStatus.Disabled, 0L, 0L, 0, 0, 0, 0);
        ExtensionDiagnostics.MarkExtensionUnits(id, UnitHealthStatus.Disabled);
    }

    internal static void RecordHealth(ModuleMetadata meta, ExtensionHealthStatus status, long installMs,
        long patchMs, int patchCount, int failedPatches, ModuleContext ctx) =>
        ExtensionDiagnostics.RecordExtension(meta.Id, meta.DisplayName, status, installMs, patchMs,
            patchCount, failedPatches, ctx?.InstalledUnits ?? 0, ctx?.BoundPorts ?? 0);

    internal static void RecordFailure(ModuleMetadata meta, ExtensionHealthStatus status, string stage,
        long installMs, long patchMs, int patchCount, ModuleContext ctx, ManualLogSource log, Exception error)
    {
        ExtensionDiagnostics.MarkExtensionUnits(meta.Id, UnitHealthStatus.Failed);
        RecordHealth(meta, status, installMs, patchMs, patchCount, patchCount, ctx);
        DiagnosticTimeline.Record(DiagnosticEventKind.ModuleFailed, meta.Id, stage);
        log?.LogError("Module failed to " + (stage == "install" ? "start" : "patch") + ": " + meta.DisplayName + ": " + error);
    }

    internal static bool DependenciesReady(ModuleMetadata metadata, HashSet<string> ready)
    {
        for (int i = 0; i < metadata.Dependencies.Length; i++)
            if (!ready.Contains(metadata.Dependencies[i])) return false;
        return true;
    }

    internal static void LogEnvironment(ManualLogSource log) =>
        log?.LogInfo("Environment: Nuclear Option " + Application.version + ", Unity " + Application.unityVersion +
            ", BepInEx " + typeof(BepInEx.Bootstrap.Chainloader).Assembly.GetName().Version +
            (Application.isBatchMode ? ", dedicated server" : "") + ".");

    internal static void LogStartupTiming(ManualLogSource log, Dictionary<string, long> bootMs, long patching)
    {
        var slow = new List<KeyValuePair<string, long>>(bootMs);
        slow.Sort((a, b) => b.Value.CompareTo(a.Value));
        long total = 0;
        foreach (KeyValuePair<string, long> t in slow) total += t.Value;
        var top = new StringBuilder();
        for (int i = 0; i < slow.Count && i < 10; i++)
            top.Append(i == 0 ? "" : ", ").Append(slow[i].Key).Append(' ').Append(slow[i].Value);
        log?.LogInfo("Module startup " + total + " ms, of it patching " + patching + " ms; slowest (install+patch ms): " + top);
    }

    internal static void PruneMissingDependencies(HashSet<string> keep, IReadOnlyList<ModuleMetadata> loaded)
    {
        for (bool changed = true; changed;)
        {
            changed = false;
            for (int i = 0; i < loaded.Count; i++)
                if (keep.Contains(loaded[i].Id) && !keep.IsSupersetOf(loaded[i].Dependencies))
                    changed = keep.Remove(loaded[i].Id);
        }
    }

    internal static void CleanupEffectsAndAssets(Action<string, Action> cleanup, ManualLogSource log)
    {
        cleanup("effects", () => { int fxFailures = FxBus.Shutdown(); if (fxFailures > 0) log?.LogWarning("Client FX teardown failures: " + fxFailures); });
        cleanup("assets", () => AssetStore.ReleaseAll());
    }

    internal static void CleanupGlobalState(ServiceRegistry services, GameObject runtimeRoot, Action<string, Action> cleanup)
    {
        cleanup("state bindings", CoreStateRegistry.ClearAllBindings);
        MiscTabRegistry.Clear();
        RadialPageRegistry.Clear();
        HangarPageRegistry.Clear();
        services.Clear();
        if (ReferenceEquals(ModuleServices.Active, services)) ModuleServices.Active = null;
        if (runtimeRoot != null) UnityEngine.Object.Destroy(runtimeRoot);
        cleanup("mission hooks", BoscaliMission.Unregister);
        cleanup("remote profile", MissionProfile.ClearRemoteBattlefieldOverrides);
        cleanup("required modules", () => MissionProfile.SetRequiredDisabled(null));
        cleanup("mission modules", () => MissionProfile.SetDisabled(null));
        ModLog.EndMission();
    }

    internal static long StopMs(Stopwatch clock) { clock.Stop(); return clock.ElapsedMilliseconds; }

    private static void MountPluginOverlay(Assembly pluginAssembly)
    {
        string location = pluginAssembly.Location;
        if (!string.IsNullOrEmpty(location))
            AssetStore.MountOverlay(location);
    }

    private static void WarnVersionMismatch(Assembly pluginAssembly, string builtVersion)
    {
        if (string.IsNullOrEmpty(builtVersion) || string.Equals(builtVersion, Plugin.PluginVersion, StringComparison.Ordinal))
            return;
        string name = pluginAssembly.GetName().Name ?? "unknown";
        (logger ?? Plugin.Logger)?.LogWarning(
            $"[Core] Module '{name}' was built for Boscali Summer {builtVersion}, but Core is {Plugin.PluginVersion}. Update all Boscali Summer modules to the same version.");
    }
}
