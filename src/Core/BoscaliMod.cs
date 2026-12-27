using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core;

internal sealed class BoscaliMod : IDisposable
{
    private sealed class LoadedModule
    {
        public FeatureModule Module;
        public ModuleMetadata Metadata;
        public Harmony Harmony;
        public ModuleContext Context;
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

    internal static BoscaliMod Live { get; private set; }
    internal CoreLoop Loop => coreLoop;

    private BoscaliMod(ManualLogSource logger, SettingsRegistry settings, Func<SettingsRegistry, FeatureModule[]> compose)
    {
        root = logger ?? throw new ArgumentNullException(nameof(logger));
        this.logger = ModLog.For(root, "core");
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        this.compose = compose;

        runtimeRoot = new GameObject("BoscaliSummer.Core");
        runtimeRoot.hideFlags = HideFlags.HideAndDontSave;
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
        Live = this;
    }

    public static BoscaliMod Start(
        ManualLogSource logger,
        SettingsRegistry settings,
        Func<SettingsRegistry, FeatureModule[]> compose = null)
    {
        MissionProfile.SetDisabled(MissionProfile.Parse(settings.Core.MissionDisabledModules.Value));
        ExtensionDiagnostics.Reset();
        var mod = new BoscaliMod(logger, settings, compose);
        try
        {
            mod.shell = new CoreShellHost(
                mod.runtimeRoot,
                mod.sceneLifecycle,
                mod.coreLoop,
                settings,
                mod.services,
                mod.hostSettings,
                mod.clientSettings,
                mod.root,
                mod.logger);
            mod.Load(mod.ModulesForProfile());
            mod.releasePanels = mod.shell.Attach(mod.OfferedModules());

            mod.logger.LogInfo("Environment: Nuclear Option " + Application.version + ", Unity " + Application.unityVersion +
                ", BepInEx " + typeof(BepInEx.Bootstrap.Chainloader).Assembly.GetName().Version +
                (Application.isBatchMode ? ", dedicated server" : "") + ".");
            GameRefs.ValidateStartup();
            CapabilityReport.Log();
            Plugin.Logger?.LogInfo(ExtensionDiagnostics.FormatSummaryLine(ExtensionDiagnostics.Capture(mod.coreLoop)));
            return mod;
        }
        catch
        {
            mod.Dispose();
            throw;
        }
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
            if (module == null)
            {
                modules.RemoveAt(i);
                continue;
            }
            if (module.ClientOnly && batch)
            {
                ExtensionDiagnostics.RecordExtension(
                    module.Id, module.DisplayName, ExtensionHealthStatus.Disabled, 0L, 0L, 0, 0, 0, 0);
                modules.RemoveAt(i);
                continue;
            }
            if (module is BoscaliExtension extension) extension.EnsureSettings(settings);
            if (!module.IsAvailable(settings))
            {
                ExtensionDiagnostics.RecordExtension(
                    module.Id, module.DisplayName, ExtensionHealthStatus.Disabled, 0L, 0L, 0, 0, 0, 0);
                modules.RemoveAt(i);
            }
        }
        return composedModules = modules.ToArray();
    }

    private static bool AllowsModule(FeatureModule module) =>
        module != null && MissionProfile.AllowsModule(module.Id);

    private FeatureModule[] ModulesForProfile()
    {
        var modules = new List<FeatureModule>();
        foreach (FeatureModule module in ComposeAll())
        {
            if (AllowsModule(module))
                modules.Add(module);
            else
                ExtensionDiagnostics.RecordExtension(
                    module.Id, module.DisplayName, ExtensionHealthStatus.Disabled, 0L, 0L, 0, 0, 0, 0);
        }
        return modules.ToArray();
    }

    private ModuleMetadata[] OfferedModules()
    {
        var offered = new List<ModuleMetadata>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (FeatureModule module in ComposeAll())
        {
            if (!MissionProfile.IsCore(module.Id) && seenIds.Add(module.Id))
                offered.Add(module.Metadata);
        }
        return offered.ToArray();
    }

    private void OnMissionProfileChanged()
    {
        if (disposed) return;

        var keep = new HashSet<string>(StringComparer.Ordinal);
        foreach (LoadedModule loaded in loadedModules)
            if (AllowsModule(loaded.Module)) keep.Add(loaded.Metadata.Id);
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (LoadedModule loaded in loadedModules)
                if (keep.Contains(loaded.Metadata.Id) && !keep.IsSupersetOf(loaded.Metadata.Dependencies))
                    changed = keep.Remove(loaded.Metadata.Id);
        }

        for (int i = loadedModules.Count - 1; i >= 0; i--)
            if (!keep.Contains(loadedModules[i].Metadata.Id)) Unpatch(loadedModules[i]);
        for (int i = loadedModules.Count - 1; i >= 0; i--)
        {
            LoadedModule loaded = loadedModules[i];
            if (keep.Contains(loaded.Metadata.Id)) continue;
            Rollback(loaded);
            loadedModules.RemoveAt(i);
            ExtensionDiagnostics.RecordExtension(
                loaded.Metadata.Id, loaded.Metadata.DisplayName, ExtensionHealthStatus.Disabled, 0L, 0L, 0, 0, 0, 0);
            logger.LogInfo("Module switched off for this mission: " + loaded.Metadata.DisplayName + ".");
        }

        var additions = new List<FeatureModule>();
        foreach (FeatureModule module in ModulesForProfile())
            if (!keep.Contains(module.Id)) additions.Add(module);
        if (additions.Count > 0)
        {
            try { Load(additions); }
            catch (Exception e) { logger.LogError("Module reload failed; the mission continues without them: " + e); }
        }

        shell?.ResetPanels();
    }

    private void Unpatch(LoadedModule loaded)
    {
        try { loaded.Harmony.UnpatchSelf(); }
        catch (Exception e) { logger.LogError("Module failed to unpatch: " + loaded.Metadata.DisplayName + ": " + e); }
    }

    private void Rollback(LoadedModule loaded) => Rollback(loaded.Context, loaded.Metadata);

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
    }

    private void Load(IReadOnlyList<FeatureModule> modules)
    {
        if (modules == null) throw new ArgumentNullException(nameof(modules));

        var requested = new ModuleMetadata[modules.Count];
        for (int i = 0; i < modules.Count; i++)
            requested[i] = modules[i]?.Metadata ??
                throw new ArgumentException("Module entries cannot be null.", nameof(modules));

        var existing = new HashSet<string>(StringComparer.Ordinal);
        foreach (LoadedModule loaded in loadedModules) existing.Add(loaded.Metadata.Id);
        string[] missing = ModuleGraph.MissingDependencies(requested, existing);
        var loadable = new List<FeatureModule>(modules.Count);
        for (int i = 0; i < modules.Count; i++)
        {
            if (missing[i] == null) loadable.Add(modules[i]);
            else
            {
                ExtensionDiagnostics.RecordExtension(
                    requested[i].Id, requested[i].DisplayName, ExtensionHealthStatus.Disabled, 0L, 0L, 0, 0, 0, 0);
                logger.LogWarning("Skipped module '" + requested[i].DisplayName +
                    "' because it needs module '" + missing[i] + "', which is turned off or skipped.");
            }
        }
        modules = loadable;

        var metadata = new ModuleMetadata[modules.Count];
        for (int i = 0; i < modules.Count; i++) metadata[i] = modules[i].Metadata;

        int[] order = ModuleGraph.Sort(metadata, existing);
        var allModules = new List<FeatureModule>(modules);
        foreach (LoadedModule loaded in loadedModules) allModules.Add(loaded.Module);
        ValidatePatchOwnership(allModules);

        var installed = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (string id in existing) installed[id] = true;
        var candidates = new List<LoadedModule>(modules.Count);
        var installMsMap = new Dictionary<string, long>(StringComparer.Ordinal);
        var bootMs = new Dictionary<string, long>(StringComparer.Ordinal);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        for (int orderIndex = 0; orderIndex < order.Length; orderIndex++)
        {
            FeatureModule module = modules[order[orderIndex]];
            ModuleMetadata moduleMetadata = module.Metadata;
            if (!DependenciesStarted(moduleMetadata, installed))
            {
                installed[moduleMetadata.Id] = false;
                ExtensionDiagnostics.RecordExtension(
                    moduleMetadata.Id, moduleMetadata.DisplayName, ExtensionHealthStatus.Disabled, 0L, 0L, 0, 0, 0, 0);
                logger.LogWarning("Skipped module '" + moduleMetadata.DisplayName +
                    "' because a required module did not start.");
                continue;
            }

            ModuleContext context = null;
            try
            {
                context = new ModuleContext(
                    moduleMetadata.Id, runtimeRoot, sceneLifecycle, ModLog.For(root, moduleMetadata.Id),
                    settings, services, hostSettings, clientSettings, netHub, coreLoop);
                clock.Restart();
                module.Install(context);
                clock.Stop();
                long installMs = clock.ElapsedMilliseconds;
                installMsMap[moduleMetadata.Id] = installMs;
                bootMs[moduleMetadata.Id] = installMs;
                candidates.Add(new LoadedModule
                {
                    Module = module,
                    Metadata = moduleMetadata,
                    Harmony = new Harmony(Plugin.PluginGuid + ".module." + moduleMetadata.Id),
                    Context = context
                });
                installed[moduleMetadata.Id] = true;
            }
            catch (Exception e)
            {
                clock.Stop();
                long installMs = clock.ElapsedMilliseconds;
                int unitCount = context != null ? context.InstalledUnits : 0;
                int portCount = context != null ? context.BoundPorts : 0;
                Rollback(context, moduleMetadata);
                installed[moduleMetadata.Id] = false;
                ExtensionDiagnostics.RecordExtension(
                    moduleMetadata.Id, moduleMetadata.DisplayName, ExtensionHealthStatus.FailedInstall,
                    installMs, 0L, 0, 0, unitCount, portCount);
                logger.LogError("Module failed to start: " + moduleMetadata.DisplayName + ": " + e);
            }
        }

        var addedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (LoadedModule candidate in candidates) addedIds.Add(candidate.Metadata.Id);
        sceneLifecycle.ResetModules(addedIds);

        var started = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (string id in existing) started[id] = true;
        long patching = 0;
        for (int i = 0; i < candidates.Count; i++)
        {
            LoadedModule candidate = candidates[i];
            installMsMap.TryGetValue(candidate.Metadata.Id, out long installMs);
            int unitCount = candidate.Context != null ? candidate.Context.InstalledUnits : 0;
            int portCount = candidate.Context != null ? candidate.Context.BoundPorts : 0;

            if (!DependenciesStarted(candidate.Metadata, started))
            {
                Rollback(candidate);
                started[candidate.Metadata.Id] = false;
                ExtensionDiagnostics.RecordExtension(
                    candidate.Metadata.Id, candidate.Metadata.DisplayName, ExtensionHealthStatus.Disabled,
                    installMs, 0L, 0, 0, unitCount, portCount);
                logger.LogWarning("Skipped module '" + candidate.Metadata.DisplayName +
                    "' because a required module did not finish patching.");
                continue;
            }

            int patchCount = candidate.Module.PatchTypes?.Length ?? 0;
            try
            {
                clock.Restart();
                int skipped = InstallPatches(candidate.Module, candidate.Harmony);
                clock.Stop();
                long patchMs = clock.ElapsedMilliseconds;
                bootMs[candidate.Metadata.Id] = installMs + patchMs;
                patching += patchMs;
                loadedModules.Add(candidate);
                started[candidate.Metadata.Id] = true;
                ExtensionHealthStatus status = skipped == 0
                    ? ExtensionHealthStatus.Loaded
                    : ExtensionHealthStatus.Degraded;
                ExtensionDiagnostics.RecordExtension(
                    candidate.Metadata.Id, candidate.Metadata.DisplayName, status,
                    installMs, patchMs, patchCount, skipped, unitCount, portCount);
                if (skipped == 0) logger.LogInfo("Module loaded: " + candidate.Metadata.DisplayName + ".");
                else logger.LogWarning("Module loaded DEGRADED (" + skipped + " patch class(es) failed, see errors above): " +
                    candidate.Metadata.DisplayName + ".");
            }
            catch (Exception e)
            {
                clock.Stop();
                long patchMs = clock.ElapsedMilliseconds;
                Unpatch(candidate);
                Rollback(candidate);
                started[candidate.Metadata.Id] = false;
                ExtensionDiagnostics.RecordExtension(
                    candidate.Metadata.Id, candidate.Metadata.DisplayName, ExtensionHealthStatus.FailedPatch,
                    installMs, patchMs, patchCount, patchCount, unitCount, portCount);
                logger.LogError("Module failed to patch: " + candidate.Metadata.DisplayName + ": " + e);
            }
        }

        ReportPatches();
        var slow = new List<KeyValuePair<string, long>>(bootMs);
        slow.Sort((a, b) => b.Value.CompareTo(a.Value));
        long total = 0;
        foreach (var t in slow) total += t.Value;
        var top = new StringBuilder();
        for (int i = 0; i < slow.Count && i < 10; i++) top.Append(i == 0 ? "" : ", ").Append(slow[i].Key).Append(' ').Append(slow[i].Value);
        logger.LogInfo("Module startup " + total + " ms, of it patching " + patching + " ms; slowest (install+patch ms): " + top);
    }

    private static void ValidatePatchOwnership(IReadOnlyList<FeatureModule> modules)
    {
        var claimedPatchTypes = new HashSet<Type>();
        for (int moduleIndex = 0; moduleIndex < modules.Count; moduleIndex++)
        {
            FeatureModule module = modules[moduleIndex];
            Type[] patchTypes = module.PatchTypes ?? Array.Empty<Type>();
            for (int patchIndex = 0; patchIndex < patchTypes.Length; patchIndex++)
            {
                Type patchType = patchTypes[patchIndex];
                if (patchType == null)
                    throw new InvalidOperationException(
                        "Module '" + module.Metadata.Id + "' contains a null patch type.");
                if (!claimedPatchTypes.Add(patchType))
                    throw new InvalidOperationException(
                        "Harmony patch class is owned by more than one module: " + patchType.FullName);
            }
        }
    }

    private int InstallPatches(FeatureModule module, Harmony harmony)
    {
        Type[] patchTypes = module.PatchTypes ?? Array.Empty<Type>();
        int failed = 0;
        for (int i = 0; i < patchTypes.Length; i++)
        {
            Type patchType = patchTypes[i];
            try
            {
                System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(patchType.TypeHandle);
                harmony.PatchAll(patchType);
            }
            catch (Exception e)
            {
                failed++;
                logger.LogError("Patch not applied (game changed?): " + patchType.FullName + ": " +
                    (e.InnerException ?? e).Message);
            }
        }
        return failed;
    }

    private static bool DependenciesStarted(
        ModuleMetadata metadata, Dictionary<string, bool> started)
    {
        for (int i = 0; i < metadata.Dependencies.Length; i++)
            if (!started.TryGetValue(metadata.Dependencies[i], out bool ready) || !ready)
                return false;
        return true;
    }

    // One pass over the patches: Harmony.GetPatchedMethods looks every method up again for each owner it is asked for.
    private void ReportPatches()
    {
        var landed = new Dictionary<string, HashSet<Type>>(StringComparer.Ordinal);
        foreach (LoadedModule loaded in loadedModules) landed[loaded.Harmony.Id] = new HashSet<Type>();
        var names = new List<string>();
        foreach (MethodBase method in Harmony.GetAllPatchedMethods())
        {
            Patches info = Harmony.GetPatchInfo(method);
            if (info == null) continue;
            foreach (string owner in info.Owners)
                if (landed.ContainsKey(owner)) names.Add(method.DeclaringType?.Name + "." + method.Name);
            Note(info.Prefixes, landed);
            Note(info.Postfixes, landed);
            Note(info.Transpilers, landed);
            Note(info.Finalizers, landed);
        }
        names.Sort(StringComparer.Ordinal);
        logger.LogInfo("Harmony patched " + names.Count + " method(s): " +
            string.Join(", ", names.ToArray()));

        var idle = new List<string>();
        foreach (LoadedModule loaded in loadedModules)
            foreach (Type patchType in loaded.Module.PatchTypes ?? Array.Empty<Type>())
                if (!landed[loaded.Harmony.Id].Contains(patchType)) idle.Add(loaded.Metadata.Id + ":" + patchType.Name);
        if (idle.Count > 0)
            logger.LogInfo(idle.Count + " patch class(es) applied nothing (setting off, or the game no longer has the target): " +
                string.Join(", ", idle.ToArray()));
    }

    private static void Note(IEnumerable<Patch> patches, Dictionary<string, HashSet<Type>> landed)
    {
        foreach (Patch patch in patches)
            if (patch.PatchMethod?.DeclaringType != null && landed.TryGetValue(patch.owner, out HashSet<Type> types))
                types.Add(patch.PatchMethod.DeclaringType);
    }

    // A destroyed screen or failing subscriber must not leave the remaining
    // modules patched after Dispose marks this instance as finished.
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

        if (releasePanels != null)
        {
            Action release = releasePanels;
            releasePanels = null;
            release();
        }

        for (int i = loadedModules.Count - 1; i >= 0; i--) Unpatch(loadedModules[i]);
        for (int i = loadedModules.Count - 1; i >= 0; i--) Rollback(loadedModules[i]);
        Cleanup("effects", () =>
        {
            int fxFailures = FxBus.Shutdown();
            if (fxFailures > 0) logger.LogWarning("Client FX teardown failures: " + fxFailures);
        });
        Cleanup("assets", () => AssetStore.ReleaseAll());
        loadedModules.Clear();

        if (coreLoop != null)
        {
            coreLoop.enabled = false;
            coreLoop.ClearAll();
        }
        if (sceneLifecycle != null) sceneLifecycle.enabled = false;
        if (shell != null)
        {
            CoreShellHost host = shell;
            shell = null;
            host.Dispose();
        }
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
        if (ReferenceEquals(Live, this)) Live = null;
    }
}
