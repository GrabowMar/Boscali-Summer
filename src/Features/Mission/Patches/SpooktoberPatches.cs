using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.MissionEditorScripts;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Patches;

/// <summary>
/// The list of game patches for the seasonal bosses: Fallen Ace damage, targets and missiles that veer off it, kaiju
/// network prefabs, Hell's map icon colours, Santa's sleigh and North Pole night.
/// </summary>
internal static class SpooktoberPatches
{
    internal static readonly Type[] All =
    {
        typeof(FallenAcePilotGunPatch), typeof(FallenAcePilotDamagePatch), typeof(FallenAceEjectionPatch),
        typeof(FallenAcePhantomPatch), typeof(FallenAceTargetPatch),
        typeof(KaijuPrefabPatch), typeof(KaijuDrivePatches),
        typeof(HellMapColourPatch), typeof(HellAirbaseMapColourPatch)
    };
}

[HarmonyPatch(typeof(Pilot), nameof(Pilot.ApplyDamage))]
internal static class FallenAcePilotDamagePatch
{
    [HarmonyAfter("com.marci.boscalisummer.module.wing")]
    private static bool Prefix(Pilot __instance, ref float pierceDamage, ref float blastDamage, ref float fireDamage, ref float impactDamage,
        float ___hitPoints)
    {
        Aircraft ace = FallenAce.Current;
        if (ReferenceEquals(ace, null) || ace == null || __instance == null || __instance.aircraft != ace || !ace.IsServer) return true;
        try { return FallenAce.TakePilotHit(__instance, ___hitPoints, ref pierceDamage, ref blastDamage, ref fireDamage, ref impactDamage); }
        catch (Exception e) { PatchGuard.Report("Spooktober.AcePilotDamage", e); }
        return true;
    }
}

[HarmonyPatch(typeof(Pilot), nameof(Pilot.TakeDamage))]
internal static class FallenAcePilotGunPatch
{
    private static void Prefix(Pilot __instance, ref float pierceDamage, ref float blastDamage, ref float fireDamage, ref float impactDamage,
        PersistentID dealerID)
    {
        Aircraft ace = FallenAce.Current;
        if (ReferenceEquals(ace, null) || ace == null || __instance == null || !FallenAce.OwnsId(dealerID) || __instance.aircraft == ace) return;
        try { FallenAce.ScaleGunHit(__instance.GetArmorProperties(), ref pierceDamage, ref blastDamage, ref fireDamage, ref impactDamage); }
        catch (Exception e) { PatchGuard.Report("Spooktober.AcePilotGun", e); }
    }
}

[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.StartEjectionSequence))]
internal static class FallenAceEjectionPatch
{
    private static bool Prefix(Aircraft __instance)
    {
        Aircraft ace = FallenAce.Current;
        if (ReferenceEquals(ace, null) || ace == null || __instance != ace || !ace.IsServer) return true;
        try { return !FallenAce.SkipEjection(ace); }
        catch (Exception e) { PatchGuard.Report("Spooktober.AceEjection", e); }
        return true;
    }
}

[HarmonyPatch(typeof(Missile), nameof(Missile.SetAimpoint))]
internal static class FallenAcePhantomPatch
{
    private static void Prefix(Missile __instance, ref GlobalPosition aimPoint)
    {
        Aircraft ace = FallenAce.Current;
        if (ReferenceEquals(ace, null) || ace == null || __instance == null || __instance.targetID != ace.persistentID) return;
        try { FallenAce.Aim(__instance, ref aimPoint); }
        catch (Exception e) { PatchGuard.Report("Spooktober.AcePhantom", e); }
    }
}

[HarmonyPatch(typeof(CombatAI), nameof(CombatAI.ChooseHQTarget))]
internal static class FallenAceTargetPatch
{
    [HarmonyAfter("com.marci.boscalisummer.module.wing")]
    private static void Postfix(Unit searcher, List<WeaponStation> stationList, ref CombatAI.TargetSearchResults __result)
    {
        Aircraft ace = FallenAce.Current;
        if (ReferenceEquals(ace, null) || searcher != ace) return;
        try { FallenAce.ChooseTarget(ace, stationList, ref __result); }
        catch (Exception e) { PatchGuard.Report("Spooktober.AceTarget", e); }
    }
}

[HarmonyPatch]
internal static class KaijuPrefabPatch
{
    private static bool Prepare() => TargetMethod() != null;

    private static MethodBase TargetMethod() => GameRefs.NativeCore.NetworkManagerRegisterPrefabs;

    private static void Postfix()
    {
        // Always: a joining player only learns the host's event settings after the nodes have been spawned for them.
        if (KaijuDirector.Instance == null) return;
        try { KaijuAssets.EnsureRegistered(force: true); }
        catch (Exception e) { PatchGuard.Report("Kaiju.RegisterPrefabs", e); }
    }
}

[HarmonyPatch]
internal static class KaijuDrivePatches
{
    // The game asks every frame whether somebody is typing. While a player drives the kaiju, its hotkeys must think so.
    [HarmonyPostfix, HarmonyPatch(typeof(InputFieldChecker), nameof(InputFieldChecker.Update))]
    private static void Typing()
    {
        if (KaijuDrive.Driving) InputFieldChecker.InsideInputField = true;
    }

    // A new aircraft or side means the player leaves the beast; the game moves the camera itself then.
    [HarmonyPrefix, HarmonyPatch(typeof(GameplayUI), nameof(GameplayUI.SelectAircraft))]
    private static void SelectAircraft() => Leave(false);

    [HarmonyPrefix, HarmonyPatch(typeof(GameplayUI), nameof(GameplayUI.ShowJoinMenu))]
    private static void JoinMenu() => Leave(false);

    [HarmonyPrefix, HarmonyPatch(typeof(GameplayUI), nameof(GameplayUI.PauseGame))]
    private static void Pause() => Leave(true);

    private static void Leave(bool returnCamera)
    {
        try { KaijuDrive.Leave(returnCamera); }
        catch (Exception e) { PatchGuard.Report("Mission.KaijuLeave", e); }
    }
}

[HarmonyPatch(typeof(UnitMapIcon), "GetColor")]
internal static class HellMapColourPatch
{
    private static void Postfix(UnitMapIcon __instance, ref Color __result, bool ___isSelected)
    {
        if (__instance == null) return;
        try
        {
            if (HellArmy.IsHell(__instance.unit))
                __result = ___isSelected ? HellArmy.MapInkSelected : HellArmy.MapInk;
        }
        catch (Exception e) { PatchGuard.Report("Spooktober.HellMapColour", e); }
    }
}

[HarmonyPatch(typeof(AirbaseMapIcon), "GetColor")]
internal static class HellAirbaseMapColourPatch
{
    private static void Postfix(AirbaseMapIcon __instance, ref Color __result, bool ___isSelected)
    {
        if (!HellSide.Side.Made || __instance == null) return;
        try
        {
            if (__instance.airbase != null && HellSide.Side.Owns(__instance.airbase.CurrentHQ))
                __result = ___isSelected ? HellArmy.MapInkSelected : HellArmy.MapInk;
        }
        catch (Exception e) { PatchGuard.Report("Spooktober.HellAirbaseMapColour", e); }
    }
}
