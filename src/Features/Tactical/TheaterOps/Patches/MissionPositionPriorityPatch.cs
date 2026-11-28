using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Features.TheaterOps.Domain;
using BoscaliSummer.Features.TheaterOps.Runtime;

namespace BoscaliSummer.Features.TheaterOps.Patches
{
    internal static class MissionPositionPriorityQuery
    {
        internal static bool TryGetDirective(
            TheaterPriorityService service, FactionHQ hq, out PriorityDirective directive)
        {
            directive = default;
            return service != null && hq != null && hq.faction != null &&
                   service.TryGetDirective(hq.faction.factionName, out directive);
        }
    }

    [HarmonyPatch]
    internal static class MissionPositionAdvancePriorityPatch
    {
        [HarmonyTargetMethod]
        private static MethodBase Target() => ResolveOrThrow(
            new[] { typeof(Unit), typeof(GlobalPosition).MakeByRefType() });

        [HarmonyPostfix]
        private static void Postfix(Unit unit, ref GlobalPosition destination, ref bool __result)
        {
            GroundProbe.AdvanceRan++;
            if (!(unit is GroundVehicle vehicle)) return;
            GroundProbe.AdvanceGround++;
            if (!(GroundFrontService.Active is { } front)) return;

            try
            {
                if (!front.TryGetDestination(vehicle, out GlobalPosition frontDestination)) return;
                destination = frontDestination;
                __result = true;
            }
            catch (Exception error) { GroundFrontService.LogFault("destination query", error); }
        }

        private static MethodBase ResolveOrThrow(Type[] parameters)
        {
            MethodInfo target = AccessTools.Method(typeof(MissionPosition), "TryGetClosestPosition", parameters);
            if (target == null)
                throw new MissingMethodException(
                    "MissionPosition.TryGetClosestPosition(Unit, out GlobalPosition)");
            return target;
        }
    }

    [HarmonyPatch]
    internal static class MissionPositionDeliveryPriorityPatch
    {
        [HarmonyTargetMethod]
        private static MethodBase Target() => ResolveOrThrow(
            new[] { typeof(FactionHQ), typeof(Transform), typeof(float).MakeByRefType() });

        [HarmonyPostfix]
        private static void Postfix(
            FactionHQ factionHQ, Transform transform, ref float distance, ref bool __result)
        {
            GroundProbe.DeliveryRan++;
            TheaterPriorityService service = TheaterPriorityService.Active;
            if (transform == null ||
                !MissionPositionPriorityQuery.TryGetDirective(service, factionHQ, out PriorityDirective directive))
                return;

            if (transform.GetComponent<VehicleDepot>() == null) { GroundProbe.AirbaseSkips++; return; }

            distance = FastMath.Distance(
                new GlobalPosition(directive.X, directive.Y, directive.Z), transform.GlobalPosition());
            GroundProbe.DepotRewrites++;
            GroundProbe.DeliveryReplaced++;
            __result = true;
        }

        private static MethodBase ResolveOrThrow(Type[] parameters)
        {
            MethodInfo target = AccessTools.Method(typeof(MissionPosition), "TryGetClosestDistance", parameters);
            if (target == null)
                throw new MissingMethodException(
                    "MissionPosition.TryGetClosestDistance(FactionHQ, Transform, out float)");
            return target;
        }
    }
}
