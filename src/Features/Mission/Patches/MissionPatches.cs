using System;
using System.Reflection;
using HarmonyLib;
using NuclearOption.BuildScripts;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Patches;

[HarmonyPatch(typeof(CommandLineArgParser), nameof(CommandLineArgParser.LoadMission))]
internal static class MissionLaunchPatch
{
    private const string ScenarioScheme = "scenario:";
    private const string GamemodeScheme = "gamemode:";

    internal static Func<string, NuclearOption.SavedMission.Mission> ScenarioResolve;
    internal static Func<string, NuclearOption.SavedMission.Mission> GamemodeResolve;

    [HarmonyPrefix]
    private static bool Prefix(string missionName, ref NuclearOption.SavedMission.Mission __result)
    {
        if (missionName == null) return true;
        if (ScenarioResolve != null && missionName.StartsWith(ScenarioScheme, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                NuclearOption.SavedMission.Mission mission = ScenarioResolve(missionName.Substring(ScenarioScheme.Length));
                if (mission == null) return true;
                __result = mission;
                return false;
            }
            catch (Exception e)
            {
                PatchGuard.Report("ScenarioLaunch", e);
                return true;
            }
        }
        if (GamemodeResolve != null)
        {
            string id = missionName.StartsWith(GamemodeScheme, StringComparison.OrdinalIgnoreCase)
                ? missionName.Substring(GamemodeScheme.Length)
                : missionName;
            if (GamemodeMissionBuilder.FromId(id) == GameModeKind.None) return true;
            try
            {
                NuclearOption.SavedMission.Mission mission = GamemodeResolve(id);
                if (mission == null) return true;
                __result = mission;
                return false;
            }
            catch (Exception e)
            {
                PatchGuard.Report("GamemodeLaunch", e);
                return true;
            }
        }
        return true;
    }
}

[HarmonyPatch(typeof(UnitPart), nameof(UnitPart.TakeDamage))]
internal static class MissionPartDamagePatch
{
    private static bool Prefix(
        UnitPart __instance,
        ref float pierceDamage,
        ref float blastDamage,
        float amountAffected,
        ref float fireDamage,
        ref float impactDamage,
        PersistentID dealerID,
        bool ___criticalPart)
    {
        if (__instance == null) return true;
        if (GamemodeRuntime.Kind == GameModeKind.Heavyweight && __instance.parentUnit is Building &&
            !KaijuBody.IsKaijuNode(__instance.parentUnit))
            return false;
        if (KaijuBody.IsSelfHit(__instance.parentUnit, dealerID)) return false;
        if (AresCheats.Protects(__instance.parentUnit)) return false;
        AresCheats.ApplyOneHit(dealerID, ref pierceDamage, ref blastDamage, ref fireDamage, ref impactDamage);

        Aircraft ace = FallenAce.Current;
        if (!ReferenceEquals(ace, null) && ace != null)
        {
            try
            {
                if (__instance.parentUnit == ace)
                {
                    if (!FallenAce.TakePartHit(__instance, ___criticalPart, ref pierceDamage, ref blastDamage, amountAffected, ref fireDamage, ref impactDamage))
                        return false;
                }
                else if (FallenAce.OwnsId(dealerID))
                {
                    FallenAce.ScaleGunHit(__instance.GetArmorProperties(), ref pierceDamage, ref blastDamage, ref fireDamage, ref impactDamage);
                }
            }
            catch (Exception e) { PatchGuard.Report("Spooktober.AceTakeDamage", e); }
        }

        return true;
    }
}

[HarmonyPatch(typeof(MissionRunner), "RemoveActiveObjective")]
internal static class StopObjectivePatch
{
    [HarmonyPrefix]
    private static bool Before(MissionRunner __instance, Objective obj)
    {
        try
        {
            if (obj == null || obj.FactionHQ == null || __instance.activeByFaction.ContainsKey(obj.FactionHQ)) return true;
            __instance.ActiveObjectives.Remove(obj);
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report("StopObjective", e);
            return true;
        }
    }
}

// A story script's `luck N`: the host decides whether a missile about to go off on the pilot misses instead.
[HarmonyPatch]
internal static class MissileLuckPatch
{
    // True = this detonation does not happen.
    internal static Func<Missile, bool> Spare;

    private static bool Prepare() => TargetMethod() != null;

    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileDetonate;

    [HarmonyPrefix]
    private static bool Before(Missile __instance)
    {
        if (Spare == null) return true;
        try { return !Spare(__instance); }
        catch (Exception e)
        {
            PatchGuard.Report("MissileLuck", e);
            return true;
        }
    }
}
