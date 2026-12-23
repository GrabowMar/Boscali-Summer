using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using NuclearOption.NetworkTransforms;

namespace BoscaliSummer.Features.Airframes.Patches;

/// <summary>
/// The host checks a joined pilot's positions and drops the connection over a 900 m/s average; the Nightjar cruises at
/// 1450 m/s and boosts to 2300. Its own average replaces the 900; the 3000 m/s single-step and terrain checks stay.
/// </summary>
[HarmonyPatch(typeof(ClientAuthChecks_Simple))]
internal static class NightjarSpeedCheckPatch
{
    private const float AverageLimit = 2500f;
    private static bool nightjar;

    [HarmonyPrefix]
    [HarmonyPatch(nameof(ClientAuthChecks_Simple.ValidateInternal))]
    private static void Validating(AircraftNetworkTransform ___owner) =>
        nightjar = ___owner != null && ___owner.Aircraft != null && NightjarTemplate.Definition != null &&
                   ___owner.Aircraft.definition == NightjarTemplate.Definition;

    [HarmonyPrefix]
    [HarmonyPatch("TestSpeed")]
    private static void Testing(ref float max)
    {
        if (nightjar && max < AverageLimit) max = AverageLimit;
    }
}
