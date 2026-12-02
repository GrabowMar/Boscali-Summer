using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Gamemodes.Domain;
using BoscaliSummer.Features.Gamemodes.Networking;
using BoscaliSummer.Features.Gamemodes.Patches;
using BoscaliSummer.Features.Gamemodes.Runtime;

namespace BoscaliSummer.Features.Gamemodes
{
    internal sealed class GamemodesModule : IModule
    {
        public ModuleMetadata Metadata => new ModuleMetadata("gamemodes", "WarBox missions; runs Fuzzball and Heavyweight on the desert map");
        public Type[] PatchTypes => [.. GamemodePatches.Types, .. FuzzballFlight.PatchTypes];

        public void Install(ModuleContext context)
        {
            var missions = new GamemodeMissions(context.Logger);
            MapLoadPatch.BeforeLoad += FuzzballFlight.BeforeMapLoad;
            context.OnTeardown(() => MapLoadPatch.BeforeLoad -= FuzzballFlight.BeforeMapLoad);
            BoscaliMission.ExtraGroups += missions.Groups;
            BoscaliMission.Labels += missions.Label;
            BoscaliMission.PresetModulesOff = Preset;
            GamemodeLaunchPatch.Resolve = missions.Launch;
            var runtime = context.AddSceneService<GamemodeRuntime>(94);
            var network = context.AddComponent<GamemodeNet>();
            runtime.Configure(network);
            context.OnTeardown(BattleSaves.Register("gamemode",
                () => runtime.SaveMatch() is double[] saved ? new Newtonsoft.Json.Linq.JArray(saved) : null,
                saved => runtime.LoadMatch(saved.ToObject<double[]>())));
            network.Configure(runtime);
            context.AddService<IMissionDashboardView>(runtime);
            if (!Application.isBatchMode) context.AddSceneService<GamemodeHud>(96).Configure(runtime);
            context.OnTeardown(() =>
            {
                BoscaliMission.ExtraGroups -= missions.Groups;
                BoscaliMission.Labels -= missions.Label;
                BoscaliMission.PresetModulesOff = null;
                GamemodeLaunchPatch.Resolve = null;
                MissionProfile.SetRequiredDisabled(null);
            });
        }

        private static string[] Preset(NuclearOption.SavedMission.Mission mission)
        {
            GameModeKind kind = GamemodeRules.DetectMode(mission?.missionSettings?.description);
            if (kind == GameModeKind.None) return null;

            if (kind == GameModeKind.WarBox) return ["combat"];
            var off = new List<string>(MissionProfile.BattlefieldModules)
                { "wing", "skylark" };
            return off.ToArray();
        }
    }
}
