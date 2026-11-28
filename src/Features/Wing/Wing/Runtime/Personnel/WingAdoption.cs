using System.Collections.Generic;
using NuclearOption.Networking;
using BoscaliSummer.Features.Wing.Configuration;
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

namespace BoscaliSummer.Features.Wing.Runtime.Personnel
{
    internal static class WingAdoption
    {
        private static readonly HashSet<PersistentID> paidAircraft = new HashSet<PersistentID>();

        public static CallQuote Quote(Aircraft aircraft, float committed = 0f)
        {
            GameManager.GetLocalPlayer(out Player player);
            return CallCost.Recruit(aircraft != null && aircraft.definition != null ? aircraft.definition.value : 0f,
                WingSettings.Instance.RecruitmentCostRate.Value, (player != null ? player.Allocation : 0f) - committed,
                WingSettings.Instance.SandboxFreeCalls.Value, aircraft != null && paidAircraft.Contains(aircraft.persistentID));
        }

        public static bool TryAdopt(WingService wing, Aircraft aircraft, out WingMember member, out string reason)
        {
            member = null;
            if (wing == null)
            {
                reason = "Wing Command is not ready";
                return false;
            }
            if (!wing.CanRecruit(aircraft, out reason)) return false;
            if (!GameManager.GetLocalPlayer(out Player player) || player == null || !player.IsServer)
            {
                reason = "Host or single-player only";
                return false;
            }
            CallQuote quote = Quote(aircraft);
            if (!quote.Allowed)
            {
                reason = quote.Reason;
                return false;
            }
            member = wing.Recruit(aircraft);
            if (member == null)
            {
                reason = "the wing could not take it over";
                return false;
            }
            if (quote.Charge > 0f) player.AddAllocation(-quote.Charge);
            paidAircraft.Add(aircraft.persistentID);
            WingLog.Logger.LogInfo($"[Adopt] {aircraft.unitName} joined the wing for {CallCost.Money(quote.Charge)}");
            return true;
        }

        public static void Reset() => paidAircraft.Clear();
    }
}
