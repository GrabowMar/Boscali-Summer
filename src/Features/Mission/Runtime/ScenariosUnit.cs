using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using Newtonsoft.Json.Linq;
using UnityEngine;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Patches;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Switches on scripted story missions: adds them to the mission menu and the -mission command line and, except on a
/// dedicated server, runs their script and keeps its state in battle saves.
/// </summary>
internal sealed class ScenariosUnit : ExtensionUnit
{
    public override string UnitId => "scenarios";

    public override Type[] PatchTypes => new[]
    {
        typeof(MissionLaunchPatch),
        typeof(MissionPartDamagePatch),
        typeof(StopObjectivePatch),
        typeof(MissileLuckPatch),
    };

    public override void Install(ModuleContext ctx)
    {
        SettingsSection sec = ctx.Settings("Scenario");
        ConfigEntry<float> textSpeed = sec.Entry("TextSpeed", 1f,
            "How fast scenario radio and story captions linger (0.5 = slower, 1 = normal, 2 = faster).",
            new AcceptableValueRange<float>(0.5f, 2.5f));

        var library = new ScenarioLibrary(Path.Combine(Paths.ConfigPath, "BoscaliSummer", "scenarios"), ctx.Logger);
        var missions = new ScenarioMissions(library, ctx.Logger);
        ctx.BindState(
            () =>
            {
                BoscaliMission.ExtraGroups += missions.Groups;
                BoscaliMission.ScriptedModulesOff = mission => CopyWithout(missions.ScriptOf(mission));
                BoscaliMission.ScriptedPeace = mission => PeaceOf(missions.ScriptOf(mission));
                MissionLaunchPatch.ScenarioResolve = missions.Launch;
            },
            () =>
            {
                BoscaliMission.ExtraGroups -= missions.Groups;
                BoscaliMission.ScriptedModulesOff = null;
                BoscaliMission.ScriptedPeace = null;
                MissionLaunchPatch.ScenarioResolve = null;
            });

        if (Application.isBatchMode) return;
        ScenarioHost host = ctx.AddSceneService<ScenarioHost>(95);
        host.Configure(library, missions.ScriptOf, textSpeed, ctx.Logger);
        ctx.BindState(BattleSaves.Register("scenario",
            () => host.SaveScript() is ScenarioRunner.Saved saved ? JObject.FromObject(saved) : null,
            saved => host.LoadScript(saved.ToObject<ScenarioRunner.Saved>())));
        ctx.BindState(
            () => MissileLuckPatch.Spare = host.Spare,
            () => MissileLuckPatch.Spare = null);
    }

    private static string[] CopyWithout(ScenarioDef def)
    {
        if (def == null || def.Without == null) return null;
        var arr = new string[def.Without.Count];
        for (int i = 0; i < arr.Length; i++) arr[i] = def.Without[i];
        return arr;
    }

    private static IEnumerable<KeyValuePair<string, string>> PeaceOf(ScenarioDef def)
    {
        if (def == null) yield break;
        foreach (KeyValuePair<ScenarioSide, ScenarioSide> pair in def.Peace)
            yield return new KeyValuePair<string, string>(ScenarioSides.Name(pair.Key), ScenarioSides.Name(pair.Value));
    }
}
