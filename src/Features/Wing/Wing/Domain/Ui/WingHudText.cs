using System;
using System.Globalization;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Ground;

namespace BoscaliSummer.Features.Wing.Domain.Ui
{
    internal static class WingHudText
    {
        public static string Phase(BehaviourId behaviour, bool fallingBehind)
        {
            if (fallingBehind && behaviour != BehaviourId.Defend && behaviour != BehaviourId.React) return "BEHIND";
            switch (behaviour)
            {
                case BehaviourId.StationKeep: return "SLOT";
                case BehaviourId.HoldOverhead: return "HOLD";
                case BehaviourId.Trail: return "TRAIL";
                case BehaviourId.Defend: return "DEFEND";
                case BehaviourId.React: return "MNVR";
                default: return "JOIN";
            }
        }

        public static string Binding(in BindingReport r)
        {
            if (r.GcasActive) return "GCAS";
            if (r.CollisionActive) return "COLL";
            if (r.BankBy != ConstraintId.None) return "BANK " + Short(r.BankBy);
            if (r.NzBy != ConstraintId.None) return "NZ " + Short(r.NzBy);
            if (r.VerticalBy != ConstraintId.None) return "VERT " + Short(r.VerticalBy);
            if (r.SpeedBy != ConstraintId.None) return "SPD " + Short(r.SpeedBy);
            return "";
        }

        public static float BingoShowSeconds = 600f;

        public static string Settle(SettlePhase phase) =>
            phase == SettlePhase.Approach || phase == SettlePhase.Descend ? "LAND"
            : phase == SettlePhase.Down ? "DOWN"
            : phase == SettlePhase.LiftOff ? "LIFT"
            : null;

        public static string Duty(bool engaged, bool recovering, RecoveryIntent intent) =>
            engaged ? "FIGHT" : recovering ? (intent == RecoveryIntent.Refit ? "REFIT" : "RTB") : null;

        public static string BingoTime(float seconds)
        {
            if (!(seconds < BingoShowSeconds)) return "";
            int s = Math.Max(0, (int)seconds);
            return string.Format(CultureInfo.InvariantCulture, "B {0}:{1:00}", s / 60, s % 60);
        }

        public static string Member(int slot, string phase, float slotErrorM, string binding, string bingo) =>
            Member(slot, phase, slotErrorM, string.IsNullOrEmpty(bingo) ? binding : string.IsNullOrEmpty(binding) ? bingo : bingo + " " + binding);

        public static string Member(int slot, string phase, float slotErrorM, string binding) =>
            string.Format(CultureInfo.InvariantCulture, "{0}  {1,-6} {2,5:0}m  {3}", slot + 2, phase, slotErrorM, binding)
                .TrimEnd();

        private static string Short(ConstraintId id)
        {
            switch (id)
            {
                case ConstraintId.Collision: return "COLL";
                case ConstraintId.Terrain: return "TERR";
                case ConstraintId.Envelope: return "ENV";
                case ConstraintId.Gcas: return "GCAS";
                case ConstraintId.Authority: return "AUTH";
                default: return "";
            }
        }
    }
}
