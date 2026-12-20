using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RoadPathfinding;
using UnityEngine;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Support.Patches;

/// <summary>
/// Scoped direct-drive bypass for FOB construction trucks only: bypasses RoadNetwork hijacking and the
/// 10 m cached-target ignore inside PathfindingAgent.Pathfind so trucks follow validated open-camp dirt legs straight.
/// </summary>
[HarmonyPatch]
internal static class OpsTruckDrivePatch
{
    private static readonly HashSet<int> DirectUnits = new HashSet<int>();

    internal static bool ActiveFor(GroundVehicle unit) => unit != null && DirectUnits.Contains(unit.GetInstanceID());

    internal static void Register(GroundVehicle unit)
    {
        if (unit != null) DirectUnits.Add(unit.GetInstanceID());
    }

    internal static void Unregister(GroundVehicle unit)
    {
        if (unit != null) DirectUnits.Remove(unit.GetInstanceID());
    }

    internal static void Clear() => DirectUnits.Clear();

    private static MethodBase TargetMethod() => GameRefs.NativeCore.PathfindingAgentPathfind;

    private static bool Prepare() => TargetMethod() != null && GameRefs.NativeCore.PathfindingAgentUnit != null;

    private static bool Prefix(PathfindingAgent __instance, GlobalPosition targetPos)
    {
        if (DirectUnits.Count == 0 || __instance == null || GameRefs.NativeCore.PathfindingAgentUnit == null) return true;
        try
        {
            if (GameRefs.NativeCore.PathfindingAgentUnit.GetValue(__instance) is not GroundVehicle gv || gv == null) return true;
            if (!DirectUnits.Contains(gv.GetInstanceID())) return true;
            __instance.Shortcut(targetPos);
            return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report("Support.OpsTruckDrive", ex);
            return true;
        }
    }
}
