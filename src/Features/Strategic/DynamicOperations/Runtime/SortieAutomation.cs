#if !PUBLIC_RELEASE
using System;
using System.Collections.Generic;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;

namespace BoscaliSummer.Features.DynamicOperations.Runtime
{
    public static class SortieAutomation
    {
        private static bool InSimRun => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO"));

        public static Dictionary<string, object> Read(Dictionary<string, object> args)
        {
            if (!InSimRun) return Failure("SortieAutomation", "Read", "requires a nomodkit scenario run");
            OperationsManager manager = OperationsManager.Active;
            return manager == null ? Failure("SortieAutomation", "Read", "dynamic operations are not running") : manager.ProofRead();
        }

        public static Dictionary<string, object> SendWing(Dictionary<string, object> args)
        {
            if (!InSimRun) return Failure("SortieAutomation", "SendWing", "requires a nomodkit scenario run");
            OperationsManager manager = OperationsManager.Active;
            return manager == null ? Failure("SortieAutomation", "SendWing", "dynamic operations are not running") : manager.ProofSendWing();
        }

        public static Dictionary<string, object> WingRead(Dictionary<string, object> args)
        {
            if (!InSimRun) return Failure("SortieAutomation", "WingRead", "requires a nomodkit scenario run");
            OperationsManager manager = OperationsManager.Active;
            return manager == null ? Failure("SortieAutomation", "WingRead", "dynamic operations are not running") : manager.ProofWingRead();
        }

        public static Dictionary<string, object> KillTarget(Dictionary<string, object> args)
        {
            if (!InSimRun) return Failure("SortieAutomation", "KillTarget", "requires a nomodkit scenario run");
            OperationsManager manager = OperationsManager.Active;
            return manager == null ? Failure("SortieAutomation", "KillTarget", "dynamic operations are not running") : manager.ProofKillTarget();
        }

        public static Dictionary<string, object> OfferPost(Dictionary<string, object> args)
        {
            if (!InSimRun) return Failure("SortieAutomation", "OfferPost", "requires a nomodkit scenario run");
            OperationsManager manager = OperationsManager.Active;
            return manager == null ? Failure("SortieAutomation", "OfferPost", "dynamic operations are not running") : manager.ProofOfferPost();
        }

        public static Dictionary<string, object> CompleteTied(Dictionary<string, object> args)
        {
            if (!InSimRun) return Failure("SortieAutomation", "CompleteTied", "requires a nomodkit scenario run");
            OperationsManager manager = OperationsManager.Active;
            return manager == null ? Failure("SortieAutomation", "CompleteTied", "dynamic operations are not running") : manager.ProofComplete((int)Number(args, "limit", 3f));
        }
    }
}
#endif
