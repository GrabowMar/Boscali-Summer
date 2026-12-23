using System;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Airframes.Patches;

// The CB-43, RH-68, SV-78 and KR-37 have one plain silhouette and no per-part art, so hits never showed on it; the
// Nightjar kept the pictures of the jet it is built on.
[HarmonyPatch(typeof(StatusDisplay), nameof(StatusDisplay.Initialize))]
internal static class PartDamageMarksPatch
{
    [HarmonyPrefix]
    private static void Prefix(StatusDisplay __instance, Aircraft aircraft)
    {
        try
        {
            if (__instance == null || aircraft == null) return;
            Image back = __instance.aircraftBackground;
            if (aircraft.definition.jsonKey == NightjarTemplate.Key && back != null && aircraft.definition.mapIcon != null)
            {
                foreach (PartStatusDisplay donor in __instance.statusDisplays)
                    if (donor.partImage != null && donor.partImage != back) donor.partImage.gameObject.SetActive(false);
                back.sprite = PartDamageMarks.Schematic(aircraft.definition.mapIcon);
                back.type = Image.Type.Simple;
                back.preserveAspect = true;
                __instance.statusDisplays = PartDamageMarks.Build(aircraft, back, false);
                return;
            }
            if (__instance.statusDisplays.Count != 0) return;
            bool front = Sv78Template.Is(aircraft); // its silhouette is drawn from the front, the others from above
            if (front || Cb43Template.Is(aircraft) || Rh68Template.Is(aircraft) || Kr37Template.Is(aircraft) || Vx77Template.Is(aircraft))
                __instance.statusDisplays = PartDamageMarks.Build(aircraft, back, front);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(PartDamageMarksPatch), e);
        }
    }
}
