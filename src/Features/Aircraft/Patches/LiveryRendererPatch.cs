using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

/// <summary>
/// Keeps liveries from failing on renderers with a missing material: removes them from the paint and skin lists before the
/// game colours an aircraft, and logs how many.
/// </summary>
[HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.UpdateColorables))]
internal static class LiveryRendererPatch
{
    private static void Prefix(WeaponManager __instance, LiveryData __0,
        List<Renderer> ___colorables, List<Renderer> ___skinnables)
    {
        if (__0 == null) return;
        try
        {
            int colors = ___colorables.RemoveAll(MissingMaterial);
            int skins = ___skinnables.RemoveAll(MissingMaterial);
            if (colors + skins > 0)
                ModLog.WarnOnce(nameof(LiveryRendererPatch),
                    $"Skipped {colors} paint and {skins} skin entries on {__instance.name} with missing renderers or materials.");
        }
        catch (Exception error) { PatchGuard.Report(nameof(LiveryRendererPatch), error); }
    }

    // sharedMaterial checks the slot without allocating a private material instance.
    private static bool MissingMaterial(Renderer renderer) => renderer == null || renderer.sharedMaterial == null;
}
