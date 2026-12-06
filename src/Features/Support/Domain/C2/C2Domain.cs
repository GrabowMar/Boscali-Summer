using System;
using System.Globalization;
using BoscaliSummer.Features.Support.Domain.Calls;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Domain.C2;

internal enum C2Tone : byte { Info, Warn, Danger }

internal enum C2HudKind : byte { Tasked, Inbound, Intent, CyberHeld, CyberTraced, SofPinned, SofLost, SofDone, OpsExecute, OpsBroken, OpsDone, OpsPing, FrontUp, FrontFailed, FrontLost }

internal static class C2Words
{
    public static string Fit(string text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || maxChars <= 0) return "";
        if (text.Length <= maxChars) return text;
        return maxChars == 1 ? "\u2026" : text.Substring(0, maxChars - 1) + "\u2026";
    }

    public static string Clock(float seconds)
    {
        if (!float.IsFinite(seconds) || seconds < 0f) return "\u2014";
        int s = (int)Math.Floor(seconds);
        return (s / 60).ToString(CultureInfo.InvariantCulture) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    public static string HudStrip(C2HudKind kind) =>
        kind == C2HudKind.Tasked ? "C2 // TASKED // NEW POST" : kind == C2HudKind.Inbound ? "C2 // INBOUND" :
        kind == C2HudKind.CyberHeld ? "C2 // CYBER // NODE HELD" : kind == C2HudKind.CyberTraced ? "C2 // CYBER // TRACED" :
        kind == C2HudKind.SofPinned ? "C2 // SOF // TEAM PINNED" : kind == C2HudKind.SofLost ? "C2 // SOF // TEAM LOST" : kind == C2HudKind.SofDone ? "C2 // SOF // MISSION COMPLETE" :
        kind == C2HudKind.OpsExecute ? "C2 // OPERATION // EXECUTE T-60" : kind == C2HudKind.OpsBroken ? "C2 // OPERATION // BROKEN" :
        kind == C2HudKind.OpsDone ? "C2 // OPERATION // EXECUTED" : kind == C2HudKind.OpsPing ? "C2 // OPERATION // ENEMY" :
        kind == C2HudKind.FrontUp ? "C2 // FRONT // DONE" : kind == C2HudKind.FrontFailed ? "C2 // FRONT // FAILED" : kind == C2HudKind.FrontLost ? "C2 // FRONT // ASSET LOST" : "C2 // INT";

    public static C2Tone HudStripTone(C2HudKind kind) =>
        kind == C2HudKind.Tasked || kind == C2HudKind.CyberHeld || kind == C2HudKind.SofPinned || kind == C2HudKind.OpsExecute || kind == C2HudKind.FrontFailed ? C2Tone.Warn :
        kind == C2HudKind.Inbound || kind == C2HudKind.CyberTraced || kind == C2HudKind.SofLost || kind == C2HudKind.OpsBroken || kind == C2HudKind.OpsPing || kind == C2HudKind.FrontLost ? C2Tone.Danger : C2Tone.Info;
}

internal static class C2Cap
{
    public static string StateWord(in CallTile t)
    {
        switch (t.State)
        {
            case CallState.Ready: return "READY";
            case CallState.Armed: return "ARMED";
            case CallState.Pending: return "PENDING";
            case CallState.Locked: return "LOCKED";
            case CallState.LowCredit: return "LOW ALLOC";
            case CallState.Offline: return "OFFLINE";
            default:
                return TryCooldownSeconds(t.StateWord, out int s) ? "COOL " + C2Words.Clock(s) : "COOL";
        }
    }

    public static bool StartsNegative(string words) =>
        words != null && words.StartsWith("NEGATIVE", StringComparison.Ordinal);

    private static bool TryCooldownSeconds(string word, out int seconds)
    {
        seconds = 0;
        if (string.IsNullOrEmpty(word) || word[word.Length - 1] != 's') return false;
        return int.TryParse(word.AsSpan(0, word.Length - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds);
    }
}

internal static class C2Orbit
{
    public static string TrackId(int id) => "T" + id.ToString(CultureInfo.InvariantCulture);

    public static string BirdState(BirdKind bird, bool linked, bool hasBird, SpaceFamilyState family, int radarSeconds, bool radarUnavailable, out C2Tone tone)
    {
        tone = C2Tone.Danger;
        if (!linked) return "NO LINK";
        if (!hasBird) return "NO BIRD";
        if (family == SpaceFamilyState.Dark) return "OFFLINE";
        tone = C2Tone.Warn;
        if (bird == BirdKind.Radar)
        {
            if (radarUnavailable) return "UNAVAIL";
            if (radarSeconds > 0) return C2Words.Clock(radarSeconds);
        }
        if (family == SpaceFamilyState.Degraded) return "DEGRADED";
        tone = C2Tone.Info;
        return "READY";
    }

    public static string ConstellationMeta(bool known, bool active, int live, SpaceFamilyState family)
    {
        if (!known) return "NO HOST LINK";
        if (!active) return "NO SPACE LINK";
        return "PADS " + live.ToString(CultureInfo.InvariantCulture) + "/" + FrontRules.PadCap.ToString(CultureInfo.InvariantCulture) + " · " +
            (family == SpaceFamilyState.Normal ? "NORMAL" : family == SpaceFamilyState.Degraded ? "DEGRADED" : "OFFLINE");
    }
}

internal static class C2Tabs
{
    public static bool KeyAllowed(bool pointerOverPage, bool fullScreenOpen, bool textFieldFocused) =>
        (pointerOverPage || fullScreenOpen) && !textFieldFocused;
}

internal static class TheaterGrid
{
    public static string Kilometres(double x, double z) => Km(x) + " / " + Km(z) + " KM";

    public static string Km(double metres)
    {
        if (!double.IsFinite(metres)) return "—";
        double km = metres / 1000.0;
        return Math.Abs(km) >= 100.0
            ? Math.Round(km).ToString("0", CultureInfo.InvariantCulture)
            : km.ToString("0.0", CultureInfo.InvariantCulture);
    }
}
