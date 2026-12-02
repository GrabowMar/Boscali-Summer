using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Scenario.Domain;
using BoscaliSummer.Features.Scenario.Patches;
using BoscaliSummer.Features.Scenario.Runtime;

namespace BoscaliSummer.Features.Scenario
{
    internal sealed class ScenarioModule : IModule
    {
        private static readonly ModuleMetadata Module = new ModuleMetadata("scenario", "Mission scripts, dialogue and campaigns");

        public ModuleMetadata Metadata => Module;

        public Type[] PatchTypes => new[] { typeof(LaunchMissionPatch), typeof(StopObjectivePatch), typeof(MissileLuckPatch) };

        public void Install(ModuleContext context)
        {
            var library = new ScenarioLibrary(Path.Combine(Paths.ConfigPath, "BoscaliSummer", "scenarios"), context.Logger);
            var missions = new ScenarioMissions(library, context.Logger);
            BoscaliMission.ExtraGroups += missions.Groups;
            BoscaliMission.ScriptedModulesOff = mission => missions.ScriptOf(mission)?.Without.ToArray();
            BoscaliMission.ScriptedPeace = mission => PeaceOf(missions.ScriptOf(mission));
            LaunchMissionPatch.Resolve = missions.Launch;
            context.OnTeardown(() =>
            {
                BoscaliMission.ExtraGroups -= missions.Groups;
                BoscaliMission.ScriptedModulesOff = null;
                BoscaliMission.ScriptedPeace = null;
                LaunchMissionPatch.Resolve = null;
            });

            if (Application.isBatchMode) return;
            ScenarioHost host = context.AddSceneService<ScenarioHost>(95);
            host.Configure(library, missions.ScriptOf, context.Settings.Scenario, context.Logger);
            context.OnTeardown(BattleSaves.Register("scenario",
                () => host.SaveScript() is ScenarioRunner.Saved saved ? Newtonsoft.Json.Linq.JObject.FromObject(saved) : null,
                saved => host.LoadScript(saved.ToObject<ScenarioRunner.Saved>())));
            MissileLuckPatch.Spare = host.Spare;
            context.OnTeardown(() => MissileLuckPatch.Spare = null);
        }

        private static IEnumerable<KeyValuePair<string, string>> PeaceOf(ScenarioDef def)
        {
            if (def == null) yield break;
            foreach (KeyValuePair<ScenarioSide, ScenarioSide> pair in def.Peace)
                yield return new KeyValuePair<string, string>(ScenarioSides.Name(pair.Key), ScenarioSides.Name(pair.Value));
        }
    }
}
