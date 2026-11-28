using System;
using HarmonyLib;
using NuclearOption;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Features.Hud.Runtime;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Hud.Patches
{
    internal static class CueFeed
    {
        public static readonly CueLog Log = new CueLog();

        public static readonly ShotCallouts Callouts = new ShotCallouts();

        public static int Charge;

        public static Cue Capture(CueSource source, string rich, CueSeverity severity, float seconds) => Log.Add(source, rich, severity, Time.timeSinceLevelLoad, seconds);

        public const float TaskSeconds = 12f;

        public static bool TakeTask(string text)
        {
            if ((Charge >> (int)CueSource.Action & 1) == 0 || string.IsNullOrEmpty(text)) return false;
            return Log.Add(CueSource.Action, text, CueSeverity.Caution, Time.timeSinceLevelLoad, TaskSeconds, CueClass.Msn) != null;
        }

        public static bool TakeNotice(string text, HudTone tone)
        {
            if ((Charge >> (int)CueSource.Action & 1) == 0 || string.IsNullOrEmpty(text)) return false;
            return Capture(CueSource.Action, text, tone == HudTone.Info ? CueSeverity.Normal : CueSeverity.Alert, CueLog.DefaultSeconds) != null;
        }

        public static string ReserveLine(ReserveEvent outcome, string aircraft, out CueSeverity severity)
        {
            string name = string.IsNullOrEmpty(aircraft) ? "AIRCRAFT" : aircraft;
            severity = CueSeverity.Normal;
            switch (outcome)
            {
                case ReserveEvent.granted: return name + " RESERVE GRANTED";
                case ReserveEvent.cancelledAfford: severity = CueSeverity.Caution; return name + " RESERVE CANCELLED (FUNDS)";
                case ReserveEvent.cancelledRank: severity = CueSeverity.Alert; return name + " RESERVE CANCELLED (RANK)";
                default: return null;
            }
        }
    }

    [HarmonyPatch(typeof(AircraftActionsReport), nameof(AircraftActionsReport.ReportText))]
    internal static class CueReportPatch
    {
        private static readonly AccessTools.FieldRef<AircraftActionsReport, TextMeshProUGUI> TextRef = FieldRefs.OrNull<AircraftActionsReport, TextMeshProUGUI>("actionsText");

        private static void Postfix(AircraftActionsReport __instance, string report, float displayTime)
        {
            try
            {
                if (string.IsNullOrEmpty(report)) return;
                TextMeshProUGUI box = NativeRefs.Get(TextRef, __instance);
                if (box == null || !box.text.EndsWith(report, StringComparison.Ordinal)) return;
                CueFeed.Capture(CueSource.Action, report, CueText.Coloured(report) ? CueSeverity.Alert : CueSeverity.Normal, displayTime);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Hud.CueFeed.Action", e);
            }
        }
    }

    [HarmonyPatch(typeof(ReserveReport), "ReserveReport_OnReserveNotice")]
    internal static class CueReservePatch
    {
        private static void Postfix(ReserveReport __instance, ReserveNotice reserveNotice)
        {
            try
            {
                if (__instance == null || !__instance.gameObject.activeSelf) return;
                string line = CueFeed.ReserveLine(reserveNotice.outcome, reserveNotice.aircraftDefinition != null ? reserveNotice.aircraftDefinition.unitName : null, out CueSeverity severity);
                if (line != null) CueFeed.Capture(CueSource.Reserve, line, severity, 5f);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Hud.CueFeed.Reserve", e);
            }
        }
    }

    [HarmonyPatch(typeof(AllocationDisplay), nameof(AllocationDisplay.Show))]
    internal static class CueAllocationPatch
    {
        private static readonly AccessTools.FieldRef<AllocationDisplay, TMP_Text> ReadoutRef = FieldRefs.OrNull<AllocationDisplay, TMP_Text>("allocationReadout");

        private static void Postfix(AllocationDisplay __instance, float change)
        {
            try
            {
                if (__instance == null || !__instance.enabled || !__instance.gameObject.activeSelf) return;
                TMP_Text readout = NativeRefs.Get(ReadoutRef, __instance);
                if (readout != null && !string.IsNullOrEmpty(readout.text)) CueFeed.Capture(CueSource.Allocation, readout.text, change < 0f ? CueSeverity.Caution : CueSeverity.Normal, 6f);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Hud.CueFeed.Allocation", e);
            }
        }
    }

    [HarmonyPatch(typeof(KillDisplay), nameof(KillDisplay.DisplayKill))]
    internal static class CueScorePatch
    {
        internal static readonly AccessTools.FieldRef<KillDisplay, TextMeshProUGUI> TextRef = FieldRefs.OrNull<KillDisplay, TextMeshProUGUI>("killText");

        internal static void Keep(KillDisplay display)
        {
            TextMeshProUGUI text = NativeRefs.Get(TextRef, display);
            if (text != null && text.enabled && !string.IsNullOrEmpty(text.text)) CueFeed.Capture(CueSource.Score, text.text, CueSeverity.Normal, 5f);
        }

        private static void Postfix(KillDisplay __instance, PersistentUnit killedUnit, FactionHQ.RewardType actionType)
        {
            try
            {
                Keep(__instance);

                if (actionType == FactionHQ.RewardType.Kill && killedUnit != null)
                    CueFeed.Callouts.Push(CalloutKind.Destroyed, string.IsNullOrEmpty(killedUnit.unitName) ? null : killedUnit.unitName.ToUpperInvariant(), Time.unscaledTime);
            }
            catch (Exception e) { PatchGuard.Report("Hud.CueFeed.Score", e); }
        }
    }

    [HarmonyPatch(typeof(KillDisplay), nameof(KillDisplay.DisplayBonus))]
    internal static class CueBonusPatch
    {
        private static void Postfix(KillDisplay __instance, float scoreAwarded)
        {
            try { if (scoreAwarded != 0f) CueScorePatch.Keep(__instance); }
            catch (Exception e) { PatchGuard.Report("Hud.CueFeed.Bonus", e); }
        }
    }
}
