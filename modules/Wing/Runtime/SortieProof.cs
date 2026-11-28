#if !PUBLIC_RELEASE
using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Modules.Wing.Domain;
using BoscaliSummer.Modules.Wing.Domain.Pure;
using BoscaliSummer.Modules.Wing.Presentation;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;

namespace BoscaliSummer.Modules.Wing.Runtime
{
    public static class SortieProof
    {
        private static bool InSimRun => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO"));

        public static Dictionary<string, object> Read(Dictionary<string, object> args)
        {
            if (!InSimRun) return Failure("SortieProof", "Read", "requires a nomodkit scenario run");
            WingService w = WingService.Instance;
            WingSortieOrders orders = WingSortieOrders.Current;
            if (w == null || orders == null) return Failure("SortieProof", "Read", "the wing is not active");
            int sendable = 0, ground = 0, engaged = 0;
            foreach (WingMember m in w.Members)
            {
                if (m.Sendable) sendable++;
                if (m.OnGround) ground++;
                if (m.Engaged) engaged++;
            }
            var tasking = new Dictionary<string, object> { { "id", orders.LastSortieId }, { "state", 0 }, { "wingmen", -1 }, { "targetDown", 0 }, { "words", "" }, { "wordsLen", 0 } };
            if (orders.TryGetStatus(orders.LastSortieId, out WingSortieStatus s))
            {
                tasking["state"] = (int)s.State; tasking["wingmen"] = s.Wingmen; tasking["targetDown"] = s.TargetDown ? 1 : 0;
                tasking["words"] = s.Words; tasking["wordsLen"] = s.Words.Length;
            }
            tasking["autoFormUps"] = orders.AutoFormUps;
            tasking["orbitMaxMetres"] = orders.OrbitMax;
            return new Dictionary<string, object>
            {
                { "ok", true },
                { "wing", new Dictionary<string, object> { { "members", w.Members.Count }, { "sendable", sendable }, { "onGround", ground }, { "assigned", w.AssignedCount }, { "engaged", engaged } } },
                { "tasking", tasking },
                { "rules", new Dictionary<string, object> {
                    { "coverRadiusOk", AreaGuard.Clamp(WingSortieRules.CoverRadius) == WingSortieRules.CoverRadius ? 1 : 0 },
                    { "reachOk", WingSortieRules.AttackReach(CombatSupervisor.LeashMetres) <= CombatSupervisor.LeashMetres ? 1 : 0 } } },
            };
        }

        public static Dictionary<string, object> Leash(Dictionary<string, object> args)
        {
            if (!InSimRun) return Failure("SortieProof", "Leash", "requires a nomodkit scenario run");
            float before = CombatSupervisor.LeashMetres;
            CombatSupervisor.LeashMetres = Number(args, "metres", before);
            return new Dictionary<string, object> { { "ok", true }, { "before", before }, { "after", CombatSupervisor.LeashMetres } };
        }

        public static Dictionary<string, object> Funnel(Dictionary<string, object> args)
        {
            if (!InSimRun) return Failure("SortieProof", "Funnel", "requires a nomodkit scenario run");
            if (WingService.Instance == null) return Failure("SortieProof", "Funnel", "the wing is not active");
            WingCommands.FormUp(WingScope.Wing);
            return new Dictionary<string, object> { { "ok", true } };
        }
    }
}
#endif
