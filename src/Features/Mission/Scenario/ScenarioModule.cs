using System;
using System.IO;
using BepInEx;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Scenario;
using BoscaliSummer.Features.Scenario.Patches;
using BoscaliSummer.Features.Scenario.Runtime;

namespace BoscaliSummer.Features.Scenario
{
    internal sealed class ScenarioModule : IModule
    {
        private static readonly ModuleMetadata Module = new ModuleMetadata("scenario", "Mission scripts, dialogue and campaigns");

        public ModuleMetadata Metadata => Module;

        public Type[] PatchTypes => new[] { typeof(LaunchMissionPatch), typeof(StopObjectivePatch) };

        public void Install(ModuleContext context)
        {
            var library = new ScenarioLibrary(Path.Combine(Paths.ConfigPath, "BoscaliSummer", "scenarios"), context.Logger);
            var missions = new ScenarioMissions(library, context.Logger);
            BoscaliMission.ExtraGroups += missions.Groups;
            BoscaliMission.ScriptedModulesOff = mission => missions.ScriptOf(mission)?.Without.ToArray();
            BoscaliMission.ScriptedPeace = mission => FactionPeace.Of(missions.ScriptOf(mission));
            LaunchMissionPatch.Resolve = missions.Launch;
            context.OnTeardown(() =>
            {
                BoscaliMission.ExtraGroups -= missions.Groups;
                BoscaliMission.ScriptedModulesOff = null;
                BoscaliMission.ScriptedPeace = null;
                LaunchMissionPatch.Resolve = null;
            });

            if (Application.isBatchMode) return;
            context.AddSceneService<ScenarioHost>(95).Configure(library, missions.ScriptOf, context.Settings.Scenario, context.Logger);
        }
    }
}
