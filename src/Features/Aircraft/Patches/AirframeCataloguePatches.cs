using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Patches;

[HarmonyPatch]
internal static class BlueprinterEncyclopediaPatch
{
    private static readonly Type Entry = AccessTools.TypeByName("Blueprinter.LoadedBundle");
    private static readonly FieldInfo Asset = Entry?.GetField("AssetBundle");

    internal static MethodBase TargetMethod() => Entry?.Assembly.GetType("Blueprinter.Ops.EncyclopediaLoader")?.GetMethod("Load",
        new[] { typeof(Encyclopedia), typeof(IReadOnlyList<>).MakeGenericType(Entry) });

    internal static bool Available => TargetMethod() != null;

    [HarmonyPrepare]
    private static bool Prepare() => Available && Asset?.FieldType == typeof(AssetBundle);

    [HarmonyPostfix]
    private static void Postfix(Encyclopedia __0, IEnumerable __1)
    {
        try
        {
            if (__1 != null && AircraftModule.HasBlueprinter)
            {
                foreach (object entry in __1)
                {
                    if (entry != null && Asset.GetValue(entry) is AssetBundle pack && pack != null && pack.name == "boscalisummer")
                    {
                        SkylarkTemplate.Register(__0, pack);
                        break;
                    }
                }
            }
        }
        catch (Exception error)
        {
            PatchGuard.Report(nameof(BlueprinterEncyclopediaPatch) + ".Skylark", error);
        }

        // Keep the extension indices in the exact deterministic order on the host and connecting clients.
        MegaplaneTemplate.Register(__0);
        NightjarTemplate.Register(__0);
    }
}

[HarmonyPatch(typeof(Encyclopedia), "AfterLoad", new Type[] { })]
internal static class AirframesEncyclopediaPatch
{
    [HarmonyPrefix]
    private static void Prefix(Encyclopedia __instance)
    {
        try
        {
            if (__instance == null) return;
            __instance.aircraft.RemoveAll(d => d != null && d.jsonKey == SkylarkTemplate.Key);
            __instance.weaponMounts.RemoveAll(m => m != null && m.jsonKey == SkylarkWeapons.TurretKey);

            __instance.aircraft.RemoveAll(d => d != null && d.jsonKey == MegaplaneTemplate.Key);
            __instance.weaponMounts.RemoveAll(MegaplaneStores.IsSpecialMount);

            // Vanilla rebuilds the network index from sorted lists. Re-append our entries after that rebuild.
            if (NightjarTemplate.Definition != null) __instance.aircraft.Remove(NightjarTemplate.Definition);
            __instance.weaponMounts.RemoveAll(m => m != null && m.jsonKey == NightjarBooster.Key);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(AirframesEncyclopediaPatch) + ".Prefix", e);
        }
    }

    [HarmonyPostfix]
    [HarmonyAfter("com.marci.boscalisummer.module.world")]
    private static void Postfix(Encyclopedia __instance)
    {
        try
        {
            if (__instance == null) return;
            if (SkylarkTemplate.Definition != null) SkylarkTemplate.Register(__instance);
            if (MegaplaneTemplate.Definition != null || !BlueprinterEncyclopediaPatch.Available) MegaplaneTemplate.Register(__instance);
            if (NightjarTemplate.Definition != null || !BlueprinterEncyclopediaPatch.Available) NightjarTemplate.Register(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(AirframesEncyclopediaPatch) + ".Postfix", e);
        }
    }
}

[HarmonyPatch]
internal static class AirframesHangarAvailabilityPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        if (GameRefs.TheaterAndAiRefs.HangarGetAvailableAircraft != null)
            yield return GameRefs.TheaterAndAiRefs.HangarGetAvailableAircraft;
        if (GameRefs.TheaterAndAiRefs.HangarCanSpawnAircraft != null)
            yield return GameRefs.TheaterAndAiRefs.HangarCanSpawnAircraft;
    }

    [HarmonyPrepare]
    private static bool Prepare()
    {
        int count = 0;
        foreach (MethodBase _ in TargetMethods()) count++;
        return count == 2;
    }

    [HarmonyPrefix]
    private static void Prefix(Hangar __instance)
    {
        try
        {
            SkylarkHangars.Include(__instance);
            MegaplaneHangars.Include(__instance);
            NightjarTemplate.IncludeInHangar(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(AirframesHangarAvailabilityPatch), e);
        }
    }
}

[HarmonyPatch]
internal static class AirframesSupplyPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.FactionHqOnMissionLoad;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(FactionHQ __instance)
    {
        try
        {
            SkylarkHangars.MatchSupply(__instance);
            NightjarTemplate.MatchSupply(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(AirframesSupplyPatch), e);
        }
    }
}
