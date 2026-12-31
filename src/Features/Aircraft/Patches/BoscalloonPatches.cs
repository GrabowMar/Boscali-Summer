using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Patches;

// The game tells what it hits how hard, but not where. A hole needs a place, so BoscalloonCloth hears of every round and blast first.
[HarmonyPatch(typeof(DamageEffects), nameof(DamageEffects.ArmorPenetrate))]
internal static class BoscalloonShotPatch
{
    private static void Prefix(Vector3 position, Vector3 velocity) => BoscalloonCloth.Round(position, velocity);
}

[HarmonyPatch(typeof(DamageEffects), nameof(DamageEffects.BlastFrag))]
internal static class BoscalloonBlastPatch
{
    private static void Prefix(float blastYield, Vector3 blastPosition) => BoscalloonCloth.Blast(blastPosition, blastYield);
}
