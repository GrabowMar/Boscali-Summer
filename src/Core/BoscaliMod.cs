using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Config;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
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

        private readonly ManualLogSource logger;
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
            this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
            runtimeRoot = new GameObject("BoscaliSummer.Core");
            runtimeRoot.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(runtimeRoot);
            sceneLifecycle = runtimeRoot.AddComponent<SceneLifecycle>();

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
            GameAccess.Initialise();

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
#if !PUBLIC_RELEASE

            if (!Application.isBatchMode) modules.Add(new BoscaliSummer.Features.Cinematography.CinematographyModule());
#endif
            if (BoscaliSummer.Features.Vanguard.VanguardModule.Available) modules.Add(new BoscaliSummer.Features.Vanguard.VanguardModule());
            modules.Add(new BoscaliSummer.Features.Skylark.SkylarkModule());

            modules.Add(new BoscaliSummer.Features.Megaplane.MegaplaneModule());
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
                if (!keep.Contains(loadedModules[i].Metadata.Id)) loadedModules[i].Harmony.UnpatchSelf();
            for (int i = loadedModules.Count - 1; i >= 0; i--)
            {
                LoadedModule loaded = loadedModules[i];
                if (keep.Contains(loaded.Metadata.Id)) continue;
                loaded.Context.Rollback();
                loadedModules.RemoveAt(i);
                logger.LogInfo("Module switched off for this mission: " + loaded.Metadata.DisplayName + ".");
            }
            var additions = new List<IModule>();
            foreach (IModule module in ModulesForProfile())
                if (!keep.Contains(module.Metadata.Id)) additions.Add(module);
            if (additions.Count > 0) Load(additions);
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
                        moduleMetadata.Id, runtimeRoot, sceneLifecycle, logger, settings, services,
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
                    InstallPatches(candidate.Module, candidate.Harmony);
                    bootMs.TryGetValue(candidate.Metadata.Id, out long installMs);
                    bootMs[candidate.Metadata.Id] = installMs + clock.ElapsedMilliseconds;
                    loadedModules.Add(candidate);
                    started[candidate.Metadata.Id] = true;
                    logger.LogInfo("Module loaded: " + candidate.Metadata.DisplayName + ".");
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

        private static void InstallPatches(IModule module, Harmony harmony)
        {
            Type[] patchTypes = module.PatchTypes ?? Array.Empty<Type>();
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
                    throw new InvalidOperationException(
                        "Patch installation failed for " + patchType.FullName + ".", e);
                }
            }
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
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            MissionProfile.Changed -= OnMissionProfileChanged;
            MissionProfile.Preparing -= ResetForMission;
            for (int i = loadedModules.Count - 1; i >= 0; i--)
                loadedModules[i].Harmony.UnpatchSelf();
            for (int i = loadedModules.Count - 1; i >= 0; i--)
                loadedModules[i].Context.Rollback();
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
