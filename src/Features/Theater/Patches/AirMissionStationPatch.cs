using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.SavedMission;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain;
using BoscaliSummer.Features.Theater.Runtime;

namespace BoscaliSummer.Features.Theater.Patches;

/// <summary>
/// Tells AI jets and helicopters where to fly on the host by changing the game's closest mission position: package route,
/// station over the active attack, or a nearby objective.
/// </summary>
[HarmonyPatch]
internal static class AirMissionStationPatch
{
    [HarmonyTargetMethod]
    private static MethodBase Target() => GameRefs.TheaterAndAiRefs.MissionPositionTryGetClosestPosition;

    [HarmonyPrepare]
    private static bool Prepare() => Target() != null;

    [HarmonyPostfix]
    private static void Postfix(Unit unit, ref GlobalPosition destination, ref bool __result)
    {
        try
        {
            TheaterAirDirector director = TheaterAirDirector.Active;
            bool airSurvivalEnabled = MissionProfile.AllowsModule("air-survival");
            if (director == null && !airSurvivalEnabled)
                return;

            if (!(unit is Aircraft aircraft) || !GameAccess.IsServer() || !aircraft.IsServer ||
                aircraft.disabled || aircraft.Player != null || aircraft.playerRef.Valid() ||
                aircraft.NetworkHQ == null || aircraft.NetworkHQ.faction == null ||
                aircraft.pilots == null || aircraft.pilots.Length == 0)
                return;

            if (UnitControlState.IsUnitPossessed(aircraft.persistentID))
                return;

            Pilot pilot = aircraft.pilots[0];
            if (pilot == null || pilot.dead || pilot.playerControlled ||
                !(pilot.currentState is AIPilotCombatModes || pilot.currentState is AIHeloCombatState))
                return;

            int identity = aircraft.persistentID.GetHashCode();
            if (WingRosterState.IsMember(identity) || WingRosterState.WingOrders.IsMember(aircraft))
                return;

            if (WingRosterState.IsTaskExcluded(identity))
                return;

            // Managed TheaterAirDirector package aircraft (always routed regardless of air-survival module toggle):
            // - Lobotomized wingmen stay cleanly on their formation slots (skip mission station override).
            // - Package leads (and RTB/LZ escort/engaging members) route directly to their WarAirPackage rally/target/orbit.
            if (director != null && AirLobotomyBridge.TryGet(aircraft.persistentID, out AirUnitLobotomyEntry airEntry))
            {
                if (airEntry.Mode == AirWingmanMode.LobotomizedFollow)
                    return;

                if (director.TryGetPackageDestination(aircraft, out GlobalPosition pkgDest))
                {
                    destination = pkgDest;
                    __result = true;
                    return;
                }
            }

            if (!airSurvivalEnabled)
                return;

            if (pilot.flightInfo.EnemyContact)
                return;

            bool rotary = pilot.currentState is AIHeloCombatState;

            if (rotary && __result) return;
            if (!rotary && __result && IsHiddenOriginal(aircraft.NetworkHQ, destination)) return;

            if (WarSpineService.Active != null &&
                WarSpineService.Active.TryGetActiveAirStation(aircraft.NetworkHQ,
                    out float wx, out float wz, out float wradius) &&
                AirStationPolicy.TryOperationFix(identity, wx, wz, wradius, out wx, out wz))
            {
                float altitude = __result ? destination.y : aircraft.GlobalPosition().y;
                destination = new GlobalPosition(wx, altitude, wz);
                __result = true;
                return;
            }

            if (rotary || !__result ||
                !GameAccess.TryGetActiveObjectives(aircraft.NetworkHQ,
                    out List<Objective> objectives))
                return;

            float first = float.PositiveInfinity, second = float.PositiveInfinity,
                  third = float.PositiveInfinity;
            GlobalPosition firstFix = destination, secondFix = destination, thirdFix = destination;
            GlobalPosition from = aircraft.GlobalPosition();
            for (int i = 0; i < objectives.Count && i < AirStationPolicy.MaximumObjectives; i++)
            {
                Objective objective = objectives[i];
                if (objective == null || objective.SavedObjective == null ||
                    !(objective is IObjectiveWithPosition positioned)) continue;

                if (objective.SavedObjective.Hidden) continue;

                for (int j = 0; j < positioned.Positions.Count && j < 4; j++)
                {
                    GlobalPosition fix = positioned.Positions[j].Position;
                    float distance = Scalar.Distance2D(fix.x, fix.z, from.x, from.z);
                    if (float.IsNaN(distance) || float.IsInfinity(distance)) continue;
                    if (distance < first)
                    {
                        third = second; thirdFix = secondFix;
                        second = first; secondFix = firstFix;
                        first = distance; firstFix = fix;
                    }
                    else if (distance < second)
                    {
                        third = second; thirdFix = secondFix;
                        second = distance; secondFix = fix;
                    }
                    else if (distance < third) { third = distance; thirdFix = fix; }
                }
            }

            if (float.IsInfinity(first)) return;
            int rank = AirStationPolicy.ChooseObjectiveRank(identity, first, second, third);
            destination = rank == 2 ? thirdFix : rank == 1 ? secondFix : firstFix;
        }
        catch (Exception e) { PatchGuard.Report("AirSurvival.MissionStation", e); }
    }

    private static bool IsHiddenOriginal(FactionHQ hq, GlobalPosition destination)
    {
        if (!GameAccess.TryGetActiveObjectives(hq, out List<Objective> objectives)) return true;
        if (objectives.Count > AirStationPolicy.MaximumObjectives) return true;
        for (int i = 0; i < objectives.Count && i < AirStationPolicy.MaximumObjectives; i++)
        {
            Objective objective = objectives[i];
            if (objective == null || objective.SavedObjective == null || !objective.SavedObjective.Hidden ||
                !(objective is IObjectiveWithPosition positioned)) continue;
            if (positioned.Positions.Count > 4) return true;
            for (int j = 0; j < positioned.Positions.Count && j < 4; j++)
            {
                GlobalPosition fix = positioned.Positions[j].Position;
                if (Math.Abs(fix.x - destination.x) < 1f &&
                    Math.Abs(fix.z - destination.z) < 1f) return true;
            }
        }
        return false;
    }
}
