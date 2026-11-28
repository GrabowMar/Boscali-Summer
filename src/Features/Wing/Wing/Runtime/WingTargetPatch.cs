using System.Collections.Generic;
using HarmonyLib;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;

namespace BoscaliSummer.Features.Wing.Runtime
{
    [HarmonyPatch(typeof(CombatAI), nameof(CombatAI.ChooseHQTarget))]
    internal static class WingTargetPatch
    {
        private static readonly List<WeaponStation> filtered = new List<WeaponStation>(16);
        private static bool confirmed;

        private static void Prefix(Unit searcher, ref List<WeaponStation> stationList)
        {
            if (searcher is Aircraft a && WingService.Instance != null && WingService.Instance.FilterStations(a, stationList, filtered))
                stationList = filtered;
        }

        private static void Postfix(Unit searcher, List<WeaponStation> stationList, ref CombatAI.TargetSearchResults __result)
        {
            if (!(searcher is Aircraft a) || stationList == null || WingService.Instance == null) return;
            WingService wing = WingService.Instance;
            if (!confirmed && ReferenceEquals(stationList, filtered))
            {
                confirmed = true;
                WingLog.Verbose("[Wing] target choice: the filtered station list reaches the postfix");
            }
            Unit target = wing.AssignedTarget(a);
            if (target == null)
            {
                if (__result.target != null) wing.Spread(a, stationList, ref __result);
                wing.Veto(a, ref __result);
                return;
            }
            WingMember m = wing.MemberOf(a);
            if (target.disabled || a.NetworkHQ == null || m == null || !wing.AllowsTarget(m, target))
            {
                wing.Veto(a, ref __result);
                return;
            }
            WingDoctrine doctrine = wing.DoctrineFor(m);
            TrackingInfo tracking = a.NetworkHQ.GetTrackingData(target.persistentID);

            if (tracking == null || !a.NetworkHQ.IsTargetPositionAccurate(target, WingService.TargetAccuracyMetres))
            {
                wing.Veto(a, ref __result);
                return;
            }
            WeaponStation best = null;
            float opportunity = 0f;
            for (int i = 0; i < stationList.Count; i++)
            {
                WeaponStation w = stationList[i];
                if (!WingService.UsableBy(m, doctrine, w)) continue;
                float value = CombatAI.AnalyzeTarget(w, a, tracking, 0f, -1f, 100f).opportunity;
                if (value <= opportunity) continue;
                opportunity = value;
                best = w;
            }
            if (best != null) __result = new CombatAI.TargetSearchResults(target, best, opportunity, __result.outOfAmmo);
            wing.Veto(a, ref __result);
        }
    }
}
