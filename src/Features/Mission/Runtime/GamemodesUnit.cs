using System;
using Newtonsoft.Json.Linq;
using UnityEngine;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Patches;
using BoscaliSummer.Features.Mission.Presentation;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Installs the WarBox, Fuzzball and Heavyweight game modes: mission list entries, match, network messages, Fuzzball HUD,
/// battle saves and which extensions each mode turns off.
/// </summary>
internal sealed class GamemodesUnit : ExtensionUnit
{
    public override string UnitId => "gamemodes";

    public override Type[] PatchTypes => GamemodePatches.Types;

    public override void Install(ModuleContext ctx)
    {
        var missions = new GamemodeMissions(ctx.Logger);
        ctx.BindState(
            () =>
            {
                MapLoadPatch.BeforeLoad += FuzzballFlight.BeforeMapLoad;
                BoscaliMission.ExtraGroups += missions.Groups;
                BoscaliMission.Labels += missions.Label;
                BoscaliMission.PresetModulesOff = GamemodePreset;
                MissionLaunchPatch.GamemodeResolve = missions.Launch;
            },
            () =>
            {
                MapLoadPatch.BeforeLoad -= FuzzballFlight.BeforeMapLoad;
                BoscaliMission.ExtraGroups -= missions.Groups;
                BoscaliMission.Labels -= missions.Label;
                BoscaliMission.PresetModulesOff = null;
                MissionLaunchPatch.GamemodeResolve = null;
                MissionProfile.SetRequiredDisabled(null);
            });

        var runtime = new GamemodeRuntime();
        var network = new GamemodeNet(runtime);
        runtime.Configure(network);
        ctx.AddRunner(runtime, TickMask.Frame, resetOrder: 94);
        ctx.OnTeardown(runtime.Dispose);
        if (!Application.isBatchMode)
        {
            var fuzzballHud = new FuzzballHud();
            fuzzballHud.Configure(runtime, ctx.RuntimeRoot != null ? ctx.RuntimeRoot.transform : null);
            ctx.AddRunner(fuzzballHud, TickMask.Frame, resetOrder: 96);
            ctx.OnTeardown(fuzzballHud.Dispose);
        }
        ctx.AddNetMessage<GamemodeQuery>(GamemodeNet.WriteQuery, GamemodeNet.ReadQuery, onServer: network.ReceiveQuery);
        ctx.AddNetMessage<GamemodeReply>(GamemodeNet.WriteReply, GamemodeNet.ReadReply, onClient: network.ReceiveReply);
        ctx.BindPeerAuth(network.OnPeerAuthenticated);
        ctx.BindPeerDisconnect(network.OnPeerDisconnected);
        ctx.BindState(BattleSaves.Register("gamemode",
            () => runtime.SaveMatch() is double[] saved ? new JArray(saved) : null,
            saved => runtime.LoadMatch(saved.ToObject<double[]>())));
        ctx.BindState(
            () => MissionState.BindDashboard(runtime.TryRead),
            MissionState.UnbindDashboard);
    }

    private static string[] GamemodePreset(NuclearOption.SavedMission.Mission mission)
    {
        GameModeKind kind = GamemodeRules.DetectMode(mission?.missionSettings?.description);
        if (kind == GameModeKind.None) return null;

        if (kind == GameModeKind.WarBox) return ["combat"];
        return MissionProfile.GetArcadePresetDisabled();
    }
}
