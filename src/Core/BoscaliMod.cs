using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Config;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.ThreatPicture;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.AirSurvival;
using BoscaliSummer.Features.Autopilot;
using BoscaliSummer.Features.Command;
using BoscaliSummer.Features.Comms;
using BoscaliSummer.Features.DynamicOperations;
using BoscaliSummer.Features.Events;
using BoscaliSummer.Features.FireAndDestruction;
using BoscaliSummer.Features.HighCommand;
using BoscaliSummer.Features.Hud;
using BoscaliSummer.Features.Immersion;
using BoscaliSummer.Features.Performance;
using BoscaliSummer.Features.PlayerSpawnPriority;
using BoscaliSummer.Features.Progression;
using BoscaliSummer.Features.QoL;
using BoscaliSummer.Features.Radio;
using BoscaliSummer.Features.Session;
using BoscaliSummer.Features.Squad;
using BoscaliSummer.Features.Strategic;
using BoscaliSummer.Features.Support;
using BoscaliSummer.Features.TheaterOps;
using BoscaliSummer.Features.Trenches;
using BoscaliSummer.Features.UrbanCombat;
using BoscaliSummer.Features.Weather;
using BoscaliSummer.Features.Wing;

namespace BoscaliSummer.Core
{
    internal sealed class BoscaliMod : IDisposable
    {
        private sealed class LoadedModule
        {
            public IModule Module;
            public ModuleMetadata Metadata;
            public Harmony Harmony;
            public ModuleContext Context;
        }

        private readonly ManualLogSource root, logger;
        private readonly ModConfiguration settings;
        private readonly GameObject runtimeRoot;
        private readonly SceneLifecycle sceneLifecycle;
        private readonly ServiceRegistry services = new ServiceRegistry();
        private readonly HostSettingsBoard hostSettings = new HostSettingsBoard();
        private readonly ClientSettingsBoard clientSettings = new ClientSettingsBoard();
        private readonly List<LoadedModule> loadedModules = new List<LoadedModule>();
        private bool disposed;

        private BoscaliMod(ManualLogSource logger, ModConfiguration settings)
        {
            root = logger ?? throw new ArgumentNullException(nameof(logger));
            this.logger = ModLog.For(root, "core");
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
            runtimeRoot = new GameObject("BoscaliSummer.Core");
            runtimeRoot.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(runtimeRoot);
            sceneLifecycle = runtimeRoot.AddComponent<SceneLifecycle>();
            sceneLifecycle.Register("core", runtimeRoot.AddComponent<MfdPageHost>(), 58);

            if (!Application.isBatchMode)
            {
                services.Add<ICanopyGlassView>(new BoscaliSummer.Features.Weather.Visuals.CanopyGlassView());
                services.Add<ICloudVolumeView>(new BoscaliSummer.Features.Weather.Visuals.CloudVolumeView());
            }
            if (settings.Intel.Enabled.Value)
            {
                ThreatPictureService picture = runtimeRoot.AddComponent<ThreatPictureService>();
                picture.Configure(settings.Intel);
                sceneLifecycle.Register("core", picture, 49); // resets before TheaterOps (50), whose director reads it
                services.Add<IThreatPicture>(picture);
                logger.LogInfo("Intel: threat picture installed (PreWarIntel=" + settings.Intel.PreWarIntel.Value + ").");
            }
            ModuleServices.Active = services;
            MissionProfile.Changed += OnMissionProfileChanged;
            MissionProfile.Preparing += ResetForMission;
        }

        public static BoscaliMod Start(ManualLogSource logger, ModConfiguration settings)
        {
            MissionProfile.SetDisabled(MissionProfile.Parse(settings.MissionDisabledModules.Value));
            var mod = new BoscaliMod(logger, settings);
            try
            {
                mod.Load(mod.ModulesForProfile());
                if (!Application.isBatchMode)
                {
                    mod.clientSettings.AddKey("MISC MENU KEY",
                        "Toggle the MISC (ARES / EXTRAS) window directly, including when AVIONICS (tactical map extension) is turned off.",
                        settings.MiscMenuKey, onPrompt: true);
                    MiscWindow miscWindow = mod.runtimeRoot.AddComponent<MiscWindow>();
                    miscWindow.Configure(settings.MiscMenuKey);
                    mod.sceneLifecycle.Register("core", miscWindow, 59);

                    var offered = new List<ModuleMetadata>();
                    foreach (IModule module in Compose(settings))
                        if (!MissionProfile.IsCore(module.Metadata.Id)) offered.Add(module.Metadata);
                    MissionPrompt prompt = mod.runtimeRoot.AddComponent<MissionPrompt>();
                    prompt.Offered = offered.ToArray();
                    prompt.Board = mod.clientSettings;
                }
                // First line anyone needs after a game update: what this build is actually running on.
                mod.logger.LogInfo("Environment: Nuclear Option " + Application.version + ", Unity " + Application.unityVersion +
                    ", BepInEx " + typeof(BepInEx.Bootstrap.Chainloader).Assembly.GetName().Version +
                    (Application.isBatchMode ? ", dedicated server" : "") + ".");
                CapabilityReport.Log();
                return mod;
            }
            catch
            {
                mod.Dispose();
                throw;
            }
        }

        private static IModule[] Compose(ModConfiguration settings)
        {
            var modules = new List<IModule>
            {
                new MissionProfileModule(),

                new BoscaliSummer.Features.Pmc.PmcModule(),
                new BoscaliSummer.Features.Scenario.ScenarioModule(),
                new BoscaliSummer.Features.Gamemodes.GamemodesModule(),
                new SessionModule(),
                new FireAndDestructionModule(),
                new UrbanCombatModule(),
                new HudModule(),
                new PlayerSpawnPriorityModule(),
                new RadioModule()
            };

            if (!Application.isBatchMode)
            {
                modules.Add(new PerformanceModule());

                modules.Add(new ImmersionModule());

                modules.Add(new BoscaliSummer.Features.Effects.EffectsModule());

                modules.Add(new BoscaliSummer.Features.Compatibility.CompatibilityModule());
            }
            if (settings.QoL.Enabled.Value && !Application.isBatchMode)
                modules.Add(new QoLModule());
            if (!Application.isBatchMode)
                modules.Add(new BoscaliSummer.Features.CockpitControls.CockpitControlsModule());
            if (settings.Autopilot.Enabled.Value && !Application.isBatchMode)
                modules.Add(new AutopilotModule());

            modules.Add(new BoscaliSummer.Features.Chatter.ChatterModule());

            modules.Add(new WingModule());
            if (settings.Progression.Enabled.Value)
            {
                modules.Add(new SquadModule());
                modules.Add(new ProgressionModule());
            }

            if (settings.Support.Enabled.Value) modules.Add(new SupportModule());
            if (settings.Command.Enabled.Value) modules.Add(new CommandModule());
            if (settings.Command.Enabled.Value) modules.Add(new StrategicCommandModule());
            if (settings.DynamicOperations.Enabled.Value) modules.Add(new DynamicOperationsModule());
            if (settings.HighCommand.Enabled.Value) modules.Add(new HighCommandModule());

            modules.Add(new StrategicModule());

            if (settings.TheaterOps.Enabled.Value)
            {
                modules.Add(new TheaterOpsModule());
                modules.Add(new AirSurvivalModule());
            }
            if (settings.Trenches.Enabled.Value) modules.Add(new TrenchesModule());
            if (settings.Spooktober.Enabled.Value) modules.Add(new BoscaliSummer.Features.Spooktober.SpooktoberModule());
            if (settings.Ares.Enabled.Value) modules.Add(new BoscaliSummer.Features.Ares.AresModule());
            if (settings.Events.Enabled.Value) modules.Add(new EventsModule());
            if (settings.Comms.Enabled.Value) modules.Add(new CommsModule());
            if (settings.CombatAdjust.Enabled.Value) modules.Add(new BoscaliSummer.Features.CombatAdjust.CombatAdjustModule());

            modules.Add(new BoscaliSummer.Features.SeaStructures.SeaStructureContentModule());

            modules.Add(new BoscaliSummer.Features.Maps.MapsModule());
            if (settings.SeaStructures.Enabled.Value) modules.Add(new BoscaliSummer.Features.SeaStructures.SeaStructuresModule());
            if (settings.Weather.Enabled.Value) modules.Add(new WeatherModule());
            if (BoscaliSummer.Features.Vanguard.VanguardModule.Available) modules.Add(new BoscaliSummer.Features.Vanguard.VanguardModule());
            modules.Add(new BoscaliSummer.Features.Skylark.SkylarkModule());

            modules.Add(new BoscaliSummer.Features.Megaplane.MegaplaneModule());
            modules.Add(new BoscaliSummer.Features.Nightjar.NightjarModule());
            return modules.ToArray();
        }

        private IModule[] ModulesForProfile()
        {
            var modules = new List<IModule>();
            foreach (IModule module in Compose(settings))
                if (MissionProfile.AllowsModule(module.Metadata.Id))
                    modules.Add(module);
            return modules.ToArray();
        }

        private void OnMissionProfileChanged()
        {
            if (disposed) return;

            var keep = new HashSet<string>(StringComparer.Ordinal);
            foreach (LoadedModule loaded in loadedModules)
                if (MissionProfile.AllowsModule(loaded.Metadata.Id)) keep.Add(loaded.Metadata.Id);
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
                logger.LogInfo("Module switched off for this mission: " + loaded.Metadata.DisplayName + ".");
            }
            var additions = new List<IModule>();
            foreach (IModule module in ModulesForProfile())
                if (!keep.Contains(module.Metadata.Id)) additions.Add(module);
            if (additions.Count == 0) return;
            // Runs inside the mission prompt's event: a bad roster must not take the prompt down with it.
            try { Load(additions); }
            catch (Exception e) { logger.LogError("Module reload failed; the mission continues without them: " + e); }
        }

        // One module failing to unload must not strand the patches and components of the others.
        private void Unpatch(LoadedModule loaded)
        {
            try { loaded.Harmony.UnpatchSelf(); }
            catch (Exception e) { logger.LogError("Module failed to unpatch: " + loaded.Metadata.DisplayName + ": " + e); }
        }

        private void Rollback(LoadedModule loaded)
        {
            try { loaded.Context.Rollback(); }
            catch (Exception e) { logger.LogError("Module failed to roll back: " + loaded.Metadata.DisplayName + ": " + e); }
        }

        private void ResetForMission()
        {
            if (!disposed) sceneLifecycle.ResetAll();
        }

        private void Load(IReadOnlyList<IModule> modules)
        {
            if (modules == null) throw new ArgumentNullException(nameof(modules));

            var requested = new ModuleMetadata[modules.Count];
            for (int i = 0; i < modules.Count; i++)
                requested[i] = modules[i]?.Metadata ??
                    throw new ArgumentException("Module entries cannot be null.", nameof(modules));

            var existing = new HashSet<string>(StringComparer.Ordinal);
            foreach (LoadedModule loaded in loadedModules) existing.Add(loaded.Metadata.Id);
            string[] missing = ModuleGraph.MissingDependencies(requested, existing);
            var loadable = new List<IModule>(modules.Count);
            for (int i = 0; i < modules.Count; i++)
            {
                if (missing[i] == null) loadable.Add(modules[i]);
                else logger.LogWarning("Skipped module '" + requested[i].DisplayName +
                    "' because it needs module '" + missing[i] + "', which is turned off or skipped.");
            }
            modules = loadable;
            var metadata = new ModuleMetadata[modules.Count];
            for (int i = 0; i < modules.Count; i++) metadata[i] = modules[i].Metadata;

            int[] order = ModuleGraph.Sort(metadata, existing);
            var allModules = new List<IModule>(modules);
            foreach (LoadedModule loaded in loadedModules) allModules.Add(loaded.Module);
            ValidatePatchOwnership(allModules);
            var installed = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (string id in existing) installed[id] = true;
            var candidates = new List<LoadedModule>(modules.Count);
            var bootMs = new Dictionary<string, long>(StringComparer.Ordinal);
            var clock = System.Diagnostics.Stopwatch.StartNew();

            for (int orderIndex = 0; orderIndex < order.Length; orderIndex++)
            {
                IModule module = modules[order[orderIndex]];
                ModuleMetadata moduleMetadata = module.Metadata;
                if (!DependenciesStarted(moduleMetadata, installed))
                {
                    installed[moduleMetadata.Id] = false;
                    logger.LogWarning("Skipped module '" + moduleMetadata.DisplayName +
                        "' because a required module did not start.");
                    continue;
                }

                ModuleContext context = null;
                try
                {
                    context = new ModuleContext(
                        moduleMetadata.Id, runtimeRoot, sceneLifecycle, ModLog.For(root, moduleMetadata.Id), settings, services,
                        hostSettings, clientSettings);
                    clock.Restart();
                    module.Install(context);
                    bootMs[moduleMetadata.Id] = clock.ElapsedMilliseconds;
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
                    context?.Rollback();
                    installed[moduleMetadata.Id] = false;
                    logger.LogError("Module failed to start: " + moduleMetadata.DisplayName + ": " + e);
                }
            }

            var addedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (LoadedModule candidate in candidates) addedIds.Add(candidate.Metadata.Id);
            sceneLifecycle.ResetModules(addedIds);
            var started = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (string id in existing) started[id] = true;
            for (int i = 0; i < candidates.Count; i++)
            {
                LoadedModule candidate = candidates[i];
                if (!DependenciesStarted(candidate.Metadata, started))
                {
                    candidate.Context.Rollback();
                    started[candidate.Metadata.Id] = false;
                    logger.LogWarning("Skipped module '" + candidate.Metadata.DisplayName +
                        "' because a required module did not finish patching.");
                    continue;
                }

                try
                {
                    clock.Restart();
                    int skipped = InstallPatches(candidate.Module, candidate.Harmony);
                    bootMs.TryGetValue(candidate.Metadata.Id, out long installMs);
                    bootMs[candidate.Metadata.Id] = installMs + clock.ElapsedMilliseconds;
                    loadedModules.Add(candidate);
                    started[candidate.Metadata.Id] = true;
                    if (skipped == 0) logger.LogInfo("Module loaded: " + candidate.Metadata.DisplayName + ".");
                    else logger.LogWarning("Module loaded DEGRADED (" + skipped + " patch class(es) failed, see errors above): " +
                        candidate.Metadata.DisplayName + ".");
                }
                catch (Exception e)
                {
                    candidate.Harmony.UnpatchSelf();
                    candidate.Context.Rollback();
                    started[candidate.Metadata.Id] = false;
                    logger.LogError("Module failed to patch: " + candidate.Metadata.DisplayName + ": " + e);
                }
            }

            ReportPatches();
            var slow = new List<KeyValuePair<string, long>>(bootMs);
            slow.Sort((a, b) => b.Value.CompareTo(a.Value));
            long total = 0;
            foreach (var t in slow) total += t.Value;
            var top = new System.Text.StringBuilder();
            for (int i = 0; i < slow.Count && i < 10; i++) top.Append(i == 0 ? "" : ", ").Append(slow[i].Key).Append(' ').Append(slow[i].Value);
            logger.LogInfo("Module startup " + total + " ms; slowest (install+patch ms): " + top);
        }

        private static void ValidatePatchOwnership(IReadOnlyList<IModule> modules)
        {
            var claimedPatchTypes = new HashSet<Type>();
            for (int moduleIndex = 0; moduleIndex < modules.Count; moduleIndex++)
            {
                IModule module = modules[moduleIndex];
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

        // One patch class per try: a game member an update removed costs that one feature, not the module
        // and everything that depends on it. Returns how many classes failed.
        private int InstallPatches(IModule module, Harmony harmony)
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

        private void ReportPatches()
        {
            var names = new List<string>();
            for (int i = 0; i < loadedModules.Count; i++)
            {
                foreach (MethodBase method in loadedModules[i].Harmony.GetPatchedMethods())
                    names.Add(method.DeclaringType?.Name + "." + method.Name);
            }
            names.Sort(StringComparer.Ordinal);
            logger.LogInfo("Harmony patched " + names.Count + " method(s): " +
                string.Join(", ", names.ToArray()));

            // PatchAll skips a class in silence when its Prepare() stands down or its target is gone:
            // read the table back and name every class that landed nothing.
            var landed = new HashSet<Type>();
            var idle = new List<string>();
            for (int i = 0; i < loadedModules.Count; i++)
            {
                Harmony harmony = loadedModules[i].Harmony;
                landed.Clear();
                foreach (MethodBase method in harmony.GetPatchedMethods())
                {
                    Patches info = Harmony.GetPatchInfo(method);
                    if (info == null) continue;
                    Note(info.Prefixes, harmony.Id, landed);
                    Note(info.Postfixes, harmony.Id, landed);
                    Note(info.Transpilers, harmony.Id, landed);
                    Note(info.Finalizers, harmony.Id, landed);
                }
                foreach (Type patchType in loadedModules[i].Module.PatchTypes ?? Array.Empty<Type>())
                    if (!landed.Contains(patchType)) idle.Add(loadedModules[i].Metadata.Id + ":" + patchType.Name);
            }
            if (idle.Count > 0)
                logger.LogInfo(idle.Count + " patch class(es) applied nothing (setting off, or the game no longer has the target): " +
                    string.Join(", ", idle.ToArray()));
        }

        private static void Note(IEnumerable<Patch> patches, string owner, HashSet<Type> landed)
        {
            foreach (Patch patch in patches)
                if (patch.owner == owner && patch.PatchMethod?.DeclaringType != null) landed.Add(patch.PatchMethod.DeclaringType);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            MissionProfile.Changed -= OnMissionProfileChanged;
            MissionProfile.Preparing -= ResetForMission;
            for (int i = loadedModules.Count - 1; i >= 0; i--) Unpatch(loadedModules[i]);
            for (int i = loadedModules.Count - 1; i >= 0; i--) Rollback(loadedModules[i]);
            int fxFailures = FxBus.Shutdown();
            if (fxFailures > 0) logger.LogWarning("Client FX teardown failures: " + fxFailures);
            loadedModules.Clear();
            if (sceneLifecycle != null) sceneLifecycle.enabled = false;
            services.Clear();
            if (ReferenceEquals(ModuleServices.Active, services)) ModuleServices.Active = null;
            if (runtimeRoot != null) UnityEngine.Object.Destroy(runtimeRoot);
            BoscaliMission.Unregister();
            MissionProfile.SetDisabled(null);
        }
    }
}
