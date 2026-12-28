using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Theater.Domain;
using BoscaliSummer.Features.Theater.Runtime;

namespace BoscaliSummer.Features.Theater.Patches;

[HarmonyPatch]
internal static class UrbanDefensePatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.AirbaseCaptureDefenseGetter;

    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Airbase __instance, ref float __result)
    {
        try
        {
            if (__instance == null || __instance.CurrentHQ == null) return;
            int tier = ZoneGarrisonManager.TierFor(__instance);
            int nests = ZoneGarrisonManager.IntactNestsFor(__instance);
            if (tier < 1 && nests < 1) return;
            __result = SiegeMath.ApplyDefense(__result, tier, nests, ZoneGarrisonManager.SiegeScale);
            if (GameAccess.IsServer() && ZoneGarrisonManager.SuppressionActive)
                __result *= SuppressionMath.DefenseRelief(StrikeSuppression.AverageFor(__instance));
        }
        catch (Exception e) { PatchGuard.Report("UrbanCombat.Defense", e); }
    }
}

/// <summary>
/// Stops attackers from draining the owner's control of a city airbase below the strongpoint floor while rooftop nests
/// stand, and reports once per stall that the strongpoints hold.
/// </summary>
[HarmonyPatch]
internal static class SiegeFloorPatch
{
    private const float StallQuietS = 60f;
    private static readonly Dictionary<int, float> floorHeldAt = new Dictionary<int, float>();

    internal static void Reset() => floorHeldAt.Clear();

    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.CaptureApplyChange;
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(Capture __instance, ref float change, ICapturable ___target)
    {
        try
        {
            if (__instance == null || change >= 0f || !ZoneGarrisonManager.SiegeActive) return;
            if (!(___target is Airbase airbase) || airbase == null) return;
            if (airbase.CurrentHQ == null) return;
            int nests = ZoneGarrisonManager.IntactNestsFor(airbase);
            int initial = ZoneGarrisonManager.InitialNestsFor(airbase);
            float floor = SiegeMath.SiegeFloor(ZoneGarrisonManager.TierFor(airbase),
                nests, initial, ZoneGarrisonManager.SiegeScale);
            if (GameAccess.IsServer() && ZoneGarrisonManager.SuppressionActive)
                floor *= SuppressionMath.FloorRelief(StrikeSuppression.AverageFor(airbase));
            if (floor <= 0f) return;
            float balance = __instance.controlBalance;
            float original = change;
            if (balance <= floor) change = 0f;
            else if (balance + change < floor) change = floor - balance;
            if (change == original) return;
            int key = airbase.GetInstanceID();
            float now = Time.unscaledTime;
            // Once per stall: every held tick renews it, so only a minute without one makes it news again.
            bool known = floorHeldAt.TryGetValue(key, out float heldAt) && now - heldAt < StallQuietS;
            if (floorHeldAt.Count >= 64) floorHeldAt.Clear();
            floorHeldAt[key] = now;
            if (known) return;
            string stronghold = !string.IsNullOrEmpty(airbase.NetworknetworkUniqueName)
                ? airbase.NetworknetworkUniqueName
                : airbase.name;
            ZoneGarrisonManager.NotifyFloorHeld(stronghold, nests, airbase.CurrentHQ);
            Plugin.Logger.LogInfo($"[SIEGE] Strongpoints hold {stronghold} at {balance:P0} ({nests} nests stand).");
        }
        catch (Exception e) { PatchGuard.Report("UrbanCombat.SiegeFloor", e); }
    }
}

[HarmonyPatch]
internal static class UrbanArmorPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitGetCaptureStrength;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Unit __instance, ref float __result)
    {
        try
        {
            if (__result <= 0f || !ZoneGarrisonManager.CachedArmorActive ||
                !(__instance is GroundVehicle gv) || gv == null)
                return;
            int tier = ZoneGarrisonManager.TierForVehicle(gv);
            if (tier < 1) return;
            __result *= SiegeMath.ArmorMultiplier(tier, ZoneGarrisonManager.CachedSiegeScale);
        }
        catch (Exception e) { PatchGuard.Report("UrbanCombat.Armor", e); }
    }
}
