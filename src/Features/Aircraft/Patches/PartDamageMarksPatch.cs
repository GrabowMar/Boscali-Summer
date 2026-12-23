using System;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;

namespace BoscaliSummer.Features.Airframes.Patches;

// The CB-43, RH-68, SV-78 and KR-37 have one plain silhouette and no per-part art, so hits never showed on it.
[HarmonyPatch(typeof(StatusDisplay), nameof(StatusDisplay.Initialize))]
internal static class PartDamageMarksPatch
{
    [HarmonyPrefix]
    private static void Prefix(StatusDisplay __instance, Aircraft aircraft)
    {
        try
        {
            if (__instance == null || aircraft == null || __instance.statusDisplays.Count != 0) return;
            bool front = Sv78Template.Is(aircraft); // its silhouette is drawn from the front, the others from above
            if (front || Cb43Template.Is(aircraft) || Rh68Template.Is(aircraft) || Kr37Template.Is(aircraft))
                __instance.statusDisplays = PartDamageMarks.Build(aircraft, __instance.aircraftBackground, front);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(PartDamageMarksPatch), e);
        }
    }
}
