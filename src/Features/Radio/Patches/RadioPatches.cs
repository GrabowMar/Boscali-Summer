using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Features.Radio.Runtime;

namespace BoscaliSummer.Features.Radio.Patches;

#pragma warning disable IDE0051

[HarmonyPatch(typeof(MusicManager), nameof(MusicManager.PlayMusic))]
internal static class VanillaPlayMusicPatch
{
    private static bool Prefix(AudioClip audioClip, bool repeat)
    {
        try
        {
            return !MissionProfile.AllowsModule("radio") || RadioManager.AllowVanillaMusic(audioClip, repeat, 0f, false);
        }
        catch (Exception error)
        {
            PatchGuard.Report("Radio.VanillaPlayMusic", error);
            return true;
        }
    }
}

[HarmonyPatch(typeof(MusicManager), nameof(MusicManager.CrossFadeMusic))]
internal static class VanillaCrossFadeMusicPatch
{
    private static bool Prefix(AudioClip audioClip, bool repeat, float priority)
    {
        try
        {
            return !MissionProfile.AllowsModule("radio") || RadioManager.AllowVanillaMusic(audioClip, repeat, priority, true);
        }
        catch (Exception error)
        {
            PatchGuard.Report("Radio.VanillaCrossFadeMusic", error);
            return true;
        }
    }
}

// 0.35's dynamic music fades out whenever MusicManager reports music playing; while a station or the deck holds the game's
// music it reports so, and the layers come back by themselves once the hold ends.
[HarmonyPatch(typeof(MusicManager), nameof(MusicManager.IsPlaying))]
internal static class VanillaIsPlayingPatch
{
    private static void Postfix(ref bool __result)
    {
        if (!__result && RadioManager.HoldsVanilla) __result = true;
    }
}

// 0.35's map music zones don't start under a station; one already playing was sent out when the hold began.
[HarmonyPatch(typeof(MusicArea), "Update")]
internal static class MusicAreaHoldPatch
{
    private static bool Prefix(MusicArea __instance) => !RadioManager.HoldsVanilla || __instance.playing;
}

[HarmonyPatch(typeof(MusicManager), nameof(MusicManager.QueueMusicClip))]
internal static class VanillaQueueMusicPatch
{
    private static bool Prefix(AudioClip audioClip, float clipPriority)
    {
        try
        {
            return !MissionProfile.AllowsModule("radio") || RadioManager.AllowVanillaMusic(audioClip, false, clipPriority, true);
        }
        catch (Exception error)
        {
            PatchGuard.Report("Radio.VanillaQueueMusic", error);
            return true;
        }
    }
}

/// <summary>
/// Passes each kill message of the game to the radio chatter, so AWACS, allied or enemy pilots can call the splash, the
/// loss or their last words.
/// </summary>
[HarmonyPatch]
internal static class ChatterKillPatch
{
    private static MethodBase TargetMethod() => NativeRpc.KillMessage();
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(PersistentID killerID, PersistentID killedID)
    {
        if (!MissionProfile.AllowsModule("chatter")) return;
        try
        {
            ChatterService host = ChatterService.Instance;
            if (host != null && host.Active) host.Flight?.OnKill(killerID, killedID);
        }
        catch (Exception error) { PatchGuard.Report("Chatter.Kill", error); }
    }
}

[HarmonyPatch]
internal static class ChatterShipPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.ShipUnitDisabled;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(Ship __instance, bool oldState, bool newState)
    {
        if (oldState || !newState || !MissionProfile.AllowsModule("chatter")) return;
        try
        {
            ChatterService host = ChatterService.Instance;
            if (host != null && host.Active) host.Flight?.OnShipDisabled(__instance);
        }
        catch (Exception error) { PatchGuard.Report("Chatter.Ship", error); }
    }
}

[HarmonyPatch]
internal static class ChatterNoticePatch
{
    private static MethodBase TargetMethod() => GameRefs.UiRefs.AircraftActionsReportText;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(string report)
    {
        if (!MissionProfile.AllowsModule("chatter")) return true;
        try
        {
            ChatterService host = ChatterService.Instance;
            return host == null || !host.Active || !(host.Flight?.TakeNotice(report) ?? false);
        }
        catch (Exception error) { PatchGuard.Report("Chatter.Notice", error); return true; }
    }
}

#pragma warning restore IDE0051
