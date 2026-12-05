using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.UrbanCombat.Domain;
using BoscaliSummer.Features.UrbanCombat.Runtime;

namespace BoscaliSummer.Features.UrbanCombat.Patches
{
    [HarmonyPatch]
    internal static class UrbanDefensePatch
    {
        private static MethodBase TargetMethod()
        {
            MethodBase direct = AccessTools.Method(typeof(Airbase), "ICapturable.get_CaptureDefense");
            if (direct != null) return direct;
            foreach (MethodInfo candidate in typeof(Airbase).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic))
                if (candidate.Name.EndsWith(".get_CaptureDefense", StringComparison.Ordinal))
                    return candidate;
            return null;
        }

        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(Airbase __instance, ref float __result)
        {
            if (__instance == null || __instance.CurrentHQ == null) return;
            int tier = ZoneGarrisonManager.TierFor(__instance);
            int nests = ZoneGarrisonManager.IntactNestsFor(__instance);
            if (tier < 1 && nests < 1) return;
            __result = SiegeMath.ApplyDefense(__result, tier, nests, ZoneGarrisonManager.SiegeScale);
            if (GameAccess.IsServer() && ZoneGarrisonManager.SuppressionActive)
                __result *= SuppressionMath.DefenseRelief(StrikeSuppression.AverageFor(__instance));
        }
    }

    [HarmonyPatch]
    internal static class SiegeFloorPatch
    {
        private static readonly Dictionary<int, float> floorLogAt = new Dictionary<int, float>();

        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Capture), "ApplyChange");
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(Capture __instance, ref float change, ICapturable ___target)
        {
            if (__instance == null || change >= 0f || !ZoneGarrisonManager.SiegeActive) return;
            if (!(___target is Airbase airbase)) return;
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
            if (floorLogAt.TryGetValue(key, out float nextAllowed) && now < nextAllowed) return;
            if (floorLogAt.Count >= 64) floorLogAt.Clear();
            floorLogAt[key] = now + 30f;
            string stronghold = !string.IsNullOrEmpty(airbase.NetworknetworkUniqueName)
                ? airbase.NetworknetworkUniqueName
                : airbase.name;
            ZoneGarrisonManager.NotifyFloorHeld(stronghold, nests);
            Plugin.Logger.LogInfo($"[SIEGE] Strongpoints hold {stronghold} at {balance:P0} ({nests} nests stand).");
        }
    }

    [HarmonyPatch]
    internal static class UrbanArmorPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Unit), "get_CaptureStrength");
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(Unit __instance, ref float __result)
        {
            if (__instance == null || __result <= 0f || !(__instance is GroundVehicle)) return;
            int tier = ZoneGarrisonManager.TierAt(__instance.transform.position);
            if (tier < 1) return;
            __result *= SiegeMath.ArmorMultiplier(tier, ZoneGarrisonManager.SiegeScale);
        }
    }
}
