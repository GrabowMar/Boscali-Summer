using System;
using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Chatter.Runtime;

namespace BoscaliSummer.Features.Chatter.Patches
{
#pragma warning disable IDE0051

    [HarmonyPatch]
    internal static class ChatterKillPatch
    {
        private static MethodBase TargetMethod() => NativeRpc.KillMessage();
        private static bool Prepare() => TargetMethod() != null;

        [HarmonyPrefix]
        private static void Prefix(PersistentID killerID, PersistentID killedID)
        {
            try { ChatterHost host = ChatterHost.Instance; if (host != null) host.Flight?.OnKill(killerID, killedID); }
            catch (Exception error) { PatchGuard.Report("Chatter.Kill", error); }
        }
    }

    [HarmonyPatch]
    internal static class ChatterShipPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Ship), "UnitDisabled");
        private static bool Prepare() => TargetMethod() != null;

        [HarmonyPrefix]
        private static void Prefix(Ship __instance, bool oldState, bool newState)
        {
            if (oldState || !newState) return;
            try { ChatterHost host = ChatterHost.Instance; if (host != null) host.Flight?.OnShipDisabled(__instance); }
            catch (Exception error) { PatchGuard.Report("Chatter.Ship", error); }
        }
    }

    [HarmonyPatch]
    internal static class ChatterNoticePatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(AircraftActionsReport), "ReportText");
        private static bool Prepare() => TargetMethod() != null;

        [HarmonyPrefix]
        private static bool Prefix(string report)
        {
            try { ChatterHost host = ChatterHost.Instance; return host == null || !(host.Flight?.TakeNotice(report) ?? false); }
            catch (Exception error) { PatchGuard.Report("Chatter.Notice", error); return true; }
        }
    }
#pragma warning restore IDE0051
}
