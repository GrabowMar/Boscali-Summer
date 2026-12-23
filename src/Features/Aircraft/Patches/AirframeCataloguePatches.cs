using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Patches;

[HarmonyPatch(typeof(Encyclopedia), "AfterLoad", new Type[] { })]
internal static class AirframesEncyclopediaPatch
{
    [HarmonyPrefix]
    private static void Prefix(Encyclopedia __instance)
    {
        try
        {
            if (__instance == null) return;
            ContentPack.Unlist(__instance);
            __instance.aircraft.RemoveAll(d => d != null && d.jsonKey == SkylarkTemplate.Key);
            __instance.weaponMounts.RemoveAll(m => m != null && m.jsonKey == SkylarkWeapons.TurretKey);

            __instance.aircraft.RemoveAll(d => d != null && d.jsonKey == MegaplaneTemplate.Key);
            __instance.weaponMounts.RemoveAll(MegaplaneStores.IsSpecialMount);

            // Vanilla rebuilds the network index from sorted lists. Re-append our entries after that rebuild.
            if (NightjarTemplate.Definition != null) __instance.aircraft.Remove(NightjarTemplate.Definition);
            __instance.weaponMounts.RemoveAll(m => m != null && m.jsonKey == NightjarBooster.Key);
            GigaflyArsenal.Unlist(__instance);
            Sv78Template.Unlist(__instance);
            Rh68Template.Unlist(__instance);
            Kr37Template.Unlist(__instance);
            Hx42Template.Unlist(__instance);
            Cb43Template.Unlist(__instance);
            Vx77Template.Unlist(__instance);
            Ch56Template.Unlist(__instance);
            Fs76Template.Unlist(__instance);
            PalagliderTemplate.Unlist(__instance);
            Vanguard2GroundWiring.Unlist(__instance);
            GroundTemplates.Unlist(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(AirframesEncyclopediaPatch) + ".Prefix", e);
        }
    }

    // The order below is the network index order, identical on host and clients: content pack, Skylark, Groza,
    // Nightjar, Gigafly, SV-78, RH-68, KR-37, HX-42, CB-43, CH-56, FS-76, Palaglider, Vanguard 2.0 ground units, ground vehicles, drone airframes, VX-77. Hardpoint options come last so
    // the templates clone their donors first. A Blueprinter kept for other mods appends its entries after ours.
    [HarmonyPostfix]
    [HarmonyAfter("com.marci.boscalisummer.module.world")]
    [HarmonyBefore("com.nikkorap.blueprinter")]
    private static void Postfix(Encyclopedia __instance)
    {
        try
        {
            if (__instance == null) return;
            ContentPack.Register(__instance, AdaptContentPack);
            GlaiveDispenserStore.RegisterAliases();
            BlackoutStore.RegisterAliases();
            foreach (Action<Encyclopedia> register in new Action<Encyclopedia>[]
                     {
                         SkylarkTemplate.Register, MegaplaneTemplate.Register, NightjarTemplate.Register, GigaflyTemplate.Register,
                         Sv78Template.Register, Rh68Template.Register, Kr37Template.Register, Hx42Template.Register, Cb43Template.Register,
                         Ch56Template.Register, Fs76Template.Register, PalagliderTemplate.Register,
                         Vanguard2GroundWiring.Register, GroundTemplates.Register, DroneAirframeTemplate.Register,
                         Vx77Template.Register,
                     })
            {
                // An aircraft that cannot be put together must not take the ones after it along.
                try { register(__instance); }
                catch (Exception e) { PatchGuard.Report(register.Method.DeclaringType.Name + ".Register", e); }
            }
            ContentPack.ApplyHardpoints(StationFitGate.Admits);
            SkywellCargo.Register(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(AirframesEncyclopediaPatch) + ".Postfix", e);
        }
    }

    private static void AdaptContentPack(List<INetworkDefinition> entries)
    {
        GlaiveDispenserStore.Replace(entries);
        Vanguard2EwWiring.AdaptContentPack(entries);
    }
}

[HarmonyPatch]
internal static class GigaflyPrefabRegistrationPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.NetworkManagerRegisterPrefabs;
    private static bool Prepare() => TargetMethod() != null;

    // Gigafly is absent from the aircraft list that the game registers on each connection.
    private static void Postfix(NetworkManagerNuclearOption __instance)
    {
        try { GigaflyTemplate.RegisterPrefab(__instance.ClientObjectManager); }
        catch (Exception e) { PatchGuard.Report(nameof(GigaflyPrefabRegistrationPatch), e); }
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
            // The mod's own aircraft do not fit this ship's lift (kit docs/design/clause-nine, 4.2).
            if (__instance != null && __instance.attachedUnit != null && __instance.attachedUnit.definition != null &&
                __instance.attachedUnit.definition.jsonKey == "BS_ClauseNine") return;
            SkylarkHangars.Include(__instance);
            MegaplaneHangars.Include(__instance);
            NightjarTemplate.IncludeInHangar(__instance);
            Sv78Hangars.Include(__instance);
            Rh68Hangars.Include(__instance);
            Kr37Hangars.Include(__instance);
            Hx42Hangars.Include(__instance);
            Cb43Hangars.Include(__instance);
            Vx77Hangars.Include(__instance);
            Ch56Hangars.Include(__instance);
            Fs76Hangars.Include(__instance);
            PalagliderTemplate.IncludeInHangar(__instance);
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
            if (!GameAccess.IsServer()) return;
            SkylarkHangars.MatchSupply(__instance);
            NightjarTemplate.MatchSupply(__instance);
            Sv78Hangars.MatchSupply(__instance);
            Rh68Hangars.MatchSupply(__instance);
            Kr37Hangars.MatchSupply(__instance);
            Hx42Hangars.MatchSupply(__instance);
            Cb43Hangars.MatchSupply(__instance);
            Ch56Hangars.MatchSupply(__instance);
            Fs76Hangars.MatchSupply(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(AirframesSupplyPatch), e);
        }
    }
}

// The game lists and admits lobbies on equal Application.version only. The entries appended above shift the network
// index, so players without this exact build must not meet those with it. A Blueprinter kept for other mods adds its own after.
[HarmonyPatch(typeof(Application), nameof(Application.version), MethodType.Getter)]
internal static class AirframesGameVersionPatch
{
    internal const string Suffix = "_boscalisummer-v" + Plugin.PluginVersion;

    private static void Postfix(ref string __result) => __result += Suffix;
}
