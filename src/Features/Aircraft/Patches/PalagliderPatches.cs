using System;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.Networking;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Patches;

// Stays one body: the donor's parts must not become a dozen jointed ones.
[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
internal static class PalagliderPhysicsPatch
{
    private static bool Prefix(Aircraft __instance)
    {
        if (!PalagliderTemplate.Is(__instance)) return true;
        try
        {
            __instance.simplePhysics = true;
            if (__instance.TryGetComponent(out PalagliderFlight flight)) flight.SetMass();
        }
        catch (Exception e) { PatchGuard.Report(nameof(PalagliderPhysicsPatch), e); }
        return false;
    }
}

// Whoever jumps off leaves the game's ejection seat behind. There is none on a paramotor.
[HarmonyPatch(typeof(EjectionSeat), nameof(EjectionSeat.BailOut))]
internal static class PalagliderSeatPatch
{
    private static void Postfix(EjectionSeat __instance)
    {
        try { if (PalagliderTemplate.Is(__instance.GetComponentInParent<Aircraft>())) UnityEngine.Object.Destroy(__instance.gameObject); }
        catch (Exception e) { PatchGuard.Report(nameof(PalagliderSeatPatch), e); }
    }
}

// Whoever jumps off in flight has a wingsuit and a canopy, and opens it by hand. The game's parachute stays packed.
[HarmonyPatch(typeof(PilotDismounted), nameof(PilotDismounted.ChuteSequence))]
internal static class PalagliderJumpPatch
{
    private static bool Prefix(PilotDismounted __instance, ref UniTask __result)
    {
        try
        {
            if (!PalagliderJumper.TakeOver(__instance)) return true;
            __result = UniTask.CompletedTask;
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(PalagliderJumpPatch), e);
            if (__instance.TryGetComponent(out PalagliderJumper half)) UnityEngine.Object.Destroy(half);
            return true;
        }
    }
}

// Five seconds after a pilot has left an aircraft the game opens the map. This one is still flying.
[HarmonyPatch(typeof(Player), nameof(Player.ShowMap))]
internal static class PalagliderMapPatch
{
    private static bool Prefix() => PalagliderJumper.Local == null;
}

// A Palaglider given back to the faction would wait in its stock until a computer pilot took it.
[HarmonyPatch(typeof(FactionHQ), nameof(FactionHQ.ModifyUnitSupply))]
internal static class PalagliderStockPatch
{
    private static bool Prefix(UnitDefinition unitDefinition) => !AircraftCapabilityState.PlayersOnly(unitDefinition);
}

// The donor's fly-by-wire would rewrite the stick for a 3 t aeroplane.
[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
internal static class PalagliderFilterPatch
{
    private static bool Prefix(Aircraft __instance) => !PalagliderTemplate.Is(__instance);
}
