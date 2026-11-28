#if !PUBLIC_RELEASE
using System;
using System.Collections.Generic;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;

namespace BoscaliSummer.Features.HighCommand.Runtime
{
    public static class HighCommandAutomation
    {
        private static bool InSimRun => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO"));

        public static Dictionary<string, object> Read(Dictionary<string, object> args)
        {
            if (!InSimRun) return Failure("HighCommandAutomation", "Read", "requires a nomodkit scenario run");
            HighCommandManager manager = HighCommandManager.Active;
            return manager == null ? Failure("HighCommandAutomation", "Read", "high command is not running") : manager.ProofRead();
        }

        public static Dictionary<string, object> ConvoyDamage(Dictionary<string, object> args)
        {
            if (!InSimRun || GameManager.gameState != GameState.SinglePlayer || !BoscaliSummer.Core.Game.GameAccess.IsServer())
                return Failure("HighCommandAutomation", "ConvoyDamage", "requires a hosted single-player nomodkit scenario");
            HighCommandManager manager = HighCommandManager.Active;
            return manager == null ? Failure("HighCommandAutomation", "ConvoyDamage", "high command is not running") :
                manager.ProofConvoyDamage(Bool(args, "after"));
        }

        public static Dictionary<string, object> Confirm(Dictionary<string, object> args)
        {
            if (!InSimRun) return Failure("HighCommandAutomation", "Confirm", "requires a nomodkit scenario run");
            HighCommandManager manager = HighCommandManager.Active;
            if (manager == null) return Failure("HighCommandAutomation", "Confirm", "high command is not running");
            int n = manager.ProofConfirm();
            return new Dictionary<string, object> { { "ok", n >= 0 }, { "confirmed", n } };
        }

        public static Dictionary<string, object> Kill(Dictionary<string, object> args)
        {
            if (!InSimRun) return Failure("HighCommandAutomation", "Kill", "requires a nomodkit scenario run");
            HighCommandManager manager = HighCommandManager.Active;
            return manager == null ? Failure("HighCommandAutomation", "Kill", "high command is not running") : manager.ProofKill((int)Number(args, "office", -1f), Bool(args, "away"));
        }

        public static Dictionary<string, object> Treasury(Dictionary<string, object> args)
        {
            if (!InSimRun) return Failure("HighCommandAutomation", "Treasury", "requires a nomodkit scenario run");
            if (!GameManager.GetLocalPlayer(out NuclearOption.Networking.Player player) || player == null || player.HQ == null)
                return Failure("HighCommandAutomation", "Treasury", "no local player with a faction");
            return new Dictionary<string, object>
            {
                { "ok", true }, { "funds", player.HQ.factionFunds }, { "threshold", player.HQ.excessFundsThreshold }, { "allocation", player.Allocation },
            };
        }
    }
}
#endif
