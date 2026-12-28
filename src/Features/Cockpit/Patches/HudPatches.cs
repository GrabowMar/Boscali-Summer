using System.Reflection;
using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Presentation;
using BoscaliSummer.Features.Cockpit.Runtime;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption;
using TMPro;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Patches;

[HarmonyPatch(typeof(NuclearOption.PhysicalHUD.PhysicalAirbaseOverlay), "LateUpdate")]
internal static class AirbaseOverlayHidePatch
{
    private static void Postfix(NuclearOption.PhysicalHUD.PhysicalAirbaseOverlay __instance)
    {
        if (PhysicalHudEdges.HideAirbase) __instance.Hide();
    }
}

// The game's helmet start-up animates every app in its list; the mod's blocks join it through proxies added just before it reads the list.
[HarmonyPatch(typeof(NuclearOption.PhysicalHUD.PhysicalLoadingScreen), nameof(NuclearOption.PhysicalHUD.PhysicalLoadingScreen.PlayStartupAnimation))]
internal static class HudBootJoinPatch
{
    private static void Prefix(NuclearOption.PhysicalHUD.PhysicalLoadingScreen __instance)
    {
        try
        {
            if (ModuleServices.TryGet(out HudBoard board) && board != null && board.isActiveAndEnabled) board.JoinGameBoot(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Hud.Boot.Join", e);
        }
    }
}

/// <summary>
/// Copies the game's action, reserve, funds and score messages into the HUD board's cue log, and says which of them the
/// board shows instead of the game.
/// </summary>
internal static class CueFeed
{
    public static readonly CueLog Log = new CueLog();
    public static readonly ShotCallouts Callouts = new ShotCallouts();
    public static int Charge;
    public const float TaskSeconds = 12f;

    // Vanilla+ shows only Action cues (the others would push live Action cues out of the small log); Default keeps the full feed.
    public static Cue Capture(CueSource source, string rich, CueSeverity severity, float seconds) =>
        !HudLooks.Default && source != CueSource.Action && (Charge >> (int)source & 1) == 0 ? null : Log.Add(source, rich, severity, Time.timeSinceLevelLoad, seconds);

    public static bool TakeTask(string text)
    {
        if ((Charge >> (int)CueSource.Action & 1) == 0 || string.IsNullOrEmpty(text)) return false;
        return Log.Add(CueSource.Action, text, CueSeverity.Caution, Time.timeSinceLevelLoad, TaskSeconds, CueClass.Msn) != null;
    }

    public static bool TakeNotice(string text, HudTone tone)
    {
        if ((Charge >> (int)CueSource.Action & 1) == 0 || string.IsNullOrEmpty(text)) return false;
        CueSeverity severity = tone == HudTone.Warning ? CueSeverity.Alert :
            tone == HudTone.Caution ? CueSeverity.Caution : CueSeverity.Normal;
        return Capture(CueSource.Action, text, severity, CueLog.DefaultSeconds) != null;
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
    [HarmonyPostfix]
    private static void Postfix(AircraftActionsReport __instance, string report, float displayTime)
    {
        try
        {
            if (string.IsNullOrEmpty(report)) return;
            TextMeshProUGUI box = __instance.actionsText;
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
    [HarmonyPostfix]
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
    [HarmonyPostfix]
    private static void Postfix(AllocationDisplay __instance, float change)
    {
        try
        {
            if (__instance == null || !__instance.enabled || !__instance.gameObject.activeSelf) return;
            TMP_Text readout = __instance.allocationReadout;
            if (readout != null && !string.IsNullOrEmpty(readout.text))
                CueFeed.Capture(CueSource.Allocation, readout.text, change < 0f ? CueSeverity.Caution : CueSeverity.Normal, 6f);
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
    internal static void Keep(KillDisplay display)
    {
        TextMeshProUGUI text = display != null ? display.killText : null;
        if (text != null && text.enabled && !string.IsNullOrEmpty(text.text)) CueFeed.Capture(CueSource.Score, text.text, CueSeverity.Normal, 5f);
    }

    /// <summary>Kills credited to this pilot since the game started; the landing line reads the difference.</summary>
    internal static int Kills;

    [HarmonyPostfix]
    private static void Postfix(KillDisplay __instance, PersistentUnit killedUnit, FactionHQ.RewardType actionType)
    {
        try
        {
            if (actionType == FactionHQ.RewardType.Kill) Kills++;
            Keep(__instance);
        }
        catch (Exception e) { PatchGuard.Report("Hud.CueFeed.Score", e); }
    }
}

[HarmonyPatch(typeof(KillDisplay), nameof(KillDisplay.DisplayBonus))]
internal static class CueBonusPatch
{
    [HarmonyPostfix]
    private static void Postfix(KillDisplay __instance, float scoreAwarded)
    {
        try { if (scoreAwarded != 0f) CueScorePatch.Keep(__instance); }
        catch (Exception e) { PatchGuard.Report("Hud.CueFeed.Bonus", e); }
    }
}

internal static class EventFeed
{
    public static readonly EventLog Log = new EventLog();
    public static int LineChars = EventParser.MaxChars;

    public static void Capture(string rich, float arrival, float removeAt, string stamp, string ownPlayer, string ownAircraft)
    {
        EventLine line = EventParser.Parse(rich, ownPlayer, ownAircraft, LineChars);
        if (line.Spans.Length > 0) Log.Add(line, rich, stamp, arrival, removeAt);
    }

    public static string OwnPlayer()
    {
        try { return GameManager.GetLocalPlayer<Player>(out Player player) && player != null ? player.GetDisplayName(PlayerNameContext.ChatOrLeaderboard) : null; }
        catch (Exception ex) { ModLog.WarnOnce("Hud.EventFeed.OwnPlayer", ex); return null; }
    }

    public static string OwnAircraft()
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        Aircraft aircraft = hud != null ? hud.aircraft : null;
        return aircraft != null ? aircraft.unitName : null;
    }
}

[HarmonyPatch(typeof(MessageFeed), nameof(MessageFeed.Enqueue))]
internal static class EventFeedPatch
{
    [HarmonyPostfix]
    private static void Postfix(string text, float removeTime)
    {
        try
        {
            if (string.IsNullOrEmpty(text)) return;
            EventFeed.Capture(text, Time.timeSinceLevelLoad, removeTime, EventLog.Stamp(MissionTimeSource.Now()), EventFeed.OwnPlayer(), EventFeed.OwnAircraft());
        }
        catch (Exception e)
        {
            PatchGuard.Report("Hud.EventFeed", e);
        }
    }
}

[HarmonyPatch(typeof(CombatHUD), "UpdateMarkers")]
internal static class MarkerUpdatePatch
{
    [HarmonyPrefix]
    private static void Prefix() => HudLayer.InNativeMarkers = true;

    [HarmonyFinalizer]
    private static void Finalizer() => HudLayer.InNativeMarkers = false;
}

[HarmonyPatch(typeof(HUDUnitMarker), nameof(HUDUnitMarker.UpdatePosition))]
internal static class MarkerPositionPatch
{
    [HarmonyPrefix]
    private static bool Prefix() => !ThirdPersonHudCenter.OwnsMarkers;
}

[HarmonyPatch(typeof(HUDUnitMarker), nameof(HUDUnitMarker.JammingDistortion))]
internal static class MarkerJammingPatch
{
    [HarmonyPrefix]
    private static bool Prefix() => !ThirdPersonHudCenter.OwnsMarkers;
}

[HarmonyPatch]
internal static class TargetSelectExternalMarkersPatch
{
    private static MethodBase TargetMethod() => GameRefs.UiRefs.CombatHudTargetSelect;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null && GameRefs.UiRefs.CombatHudDrawUnitMarkersRef != null;

    [HarmonyPrefix]
    private static void Prefix(CombatHUD __instance, out bool __state)
    {
        __state = false;
        try
        {
            if (!ThirdPersonHudCenter.ShouldBridgeTargetSelect(__instance)) return;
            GameRefs.UiRefs.CombatHudDrawUnitMarkersRef(__instance) = true;
            __state = true;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Hud.TargetSelect.Prefix", e);
        }
    }

    [HarmonyFinalizer]
    private static void Finalizer(CombatHUD __instance, bool __state)
    {
        if (!__state || __instance == null) return;
        try
        {
            GameRefs.UiRefs.CombatHudDrawUnitMarkersRef(__instance) = false;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Hud.TargetSelect.Finalizer", e);
        }
    }
}

[HarmonyPatch(typeof(HUDUnitMarker), "UpdateColor")]
internal static class MarkerColorPatch
{
    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    [HarmonyAfter("com.marci.boscalisummer.module.wing")]
    private static void Postfix(HUDUnitMarker __instance)
    {
        try
        {
            if (__instance != null) MarkerInk.Capture(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Hud.MarkerColor", e);
        }
    }
}

internal static class ShotFeed
{
    public static readonly ShotLedger Ledger = new ShotLedger();

    internal static bool IsOwn(Missile missile)
    {
        Aircraft own = SceneSingleton<CombatHUD>.i != null ? SceneSingleton<CombatHUD>.i.aircraft : null;
        return own != null && missile != null && missile.owner == own;
    }
}

[HarmonyPatch]
internal static class ShotDetonatePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileRpcDetonate;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Missile __instance, bool hitArmor, bool useUnit)
    {
        try
        {
            if (!ShotFeed.IsOwn(__instance)) return;
            GlobalPosition at = __instance.transform.position.ToGlobalPosition();
            ShotFeed.Ledger.Detonate(__instance.GetInstanceID(), ShotRules.Hit(hitArmor, useUnit), Time.unscaledTime, at.x, at.y, at.z);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Hud.ShotDetonate", e);
        }
    }
}

[HarmonyPatch(typeof(CameraOrbitState), nameof(CameraOrbitState.UpdateState))]
internal static class WingviewCameraPatch
{
    [HarmonyPostfix]
    private static void Postfix(CameraOrbitState __instance, CameraStateManager cam,
        ref float ___panView, ref float ___tiltView, float ___viewDistAdjust, float ___lookAtTargetLerp)
    {
        try
        {
            if (UnitControlState.ShouldSuppressWingviewAndRadial) return;
            if (cam.currentState != __instance || !ModuleServices.TryGet(out HudBoard board) ||
                board == null || !board.isActiveAndEnabled) return;
            board.TickWingview(cam, ref ___panView, ref ___tiltView, ___viewDistAdjust, ___lookAtTargetLerp);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Hud.WingviewCamera", e);
        }
    }
}
