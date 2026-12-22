using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

// AirframeHitboxes.Balance marks where each part of a rebuilt aircraft balances inside a merged body. A part that gets a body of its own keeps the
// centre Unity finds, which counts the stores on it too.
[HarmonyPatch(typeof(AeroPart), nameof(AeroPart.CreateRB))]
internal static class PartBodyCentrePatch
{
    [HarmonyPostfix]
    private static void Postfix(AeroPart __instance)
    {
        if (AirframeHitboxes.Marked(__instance)) __instance.rb.ResetCenterOfMass();
    }
}

// A part with its own body is lifted at that body's centre, plus a torque for the lever arm that the job has copied by now. A merged part is lifted at
// LiftNormal.TransformPoint(centerOfLift), and ours have LiftNormal on a hinge: point it at the same place.
[HarmonyPatch(typeof(AeroPart), "AeroPart_OnInitialize")]
internal static class MergedLiftPointPatch
{
    [HarmonyPostfix]
    private static void Postfix(AeroPart __instance)
    {
        if (!AirframeHitboxes.Marked(__instance)) return;
        Transform lift = __instance.LiftNormal;
        __instance.centerOfLift = lift.InverseTransformPoint(AirframeHitboxes.Centre(__instance) + lift.rotation * __instance.centerOfLift);
    }
}
