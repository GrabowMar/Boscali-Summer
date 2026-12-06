using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Domain.Calls;

internal readonly struct CallRow
{
    public readonly SupportActionId Id;
    public readonly Front Front;
    public readonly int Grade;
    public readonly int Tier;
    public readonly string Label;

    public CallRow(SupportActionId id, Front front, int grade, int tier, string label)
    {
        Id = id;
        Front = front;
        Grade = grade;
        Tier = tier;
        Label = label;
    }

    public string FrontWord => Front == Front.Space ? "SPACE" : Front == Front.Cyber ? "CYBER" : "SOF";

    public string GradeWord => Grade > 0 ? FrontWord + " " + Grade : FrontWord;
}

internal static class CallGate
{
    public static bool Open(in CallRow row, int grade) => row.Grade == 0 || grade >= row.Grade;

    public static string LockWord(in CallRow row) => "NEEDS " + row.FrontWord + " SKILL " + row.Grade;
}

internal static class CallSheet
{
    public const int MaxTier = 5, MaxGrade = 6;
    private static readonly int[] prices = { 4, 6, 10, 16, 30 };
    private static readonly float[] cooldowns = { 30f, 45f, 60f, 120f, 300f };

    private static readonly CallRow[] rows =
    {
        new CallRow(SupportActionId.Recon, Front.Space, 0, 1, "RECON SWEEP"),
        new CallRow(SupportActionId.SatCamera, Front.Space, 0, 2, "LIVE CAMERA"),
        new CallRow(SupportActionId.Overwatch, Front.Space, 0, 2, "GMTI OVERWATCH"),
        new CallRow(SupportActionId.Starfall, Front.Space, 0, 4, "STARFALL SALVO"),
        new CallRow(SupportActionId.Artillery, Front.Space, 0, 5, "ORBITAL ROD"),
        new CallRow(SupportActionId.ElintSweep, Front.Cyber, 1, 1, "ELINT SWEEP"),
        new CallRow(SupportActionId.FlareMissile, Front.Cyber, 2, 2, "DECOY BARRAGE"),
        new CallRow(SupportActionId.RadarBlind, Front.Cyber, 3, 3, "RADAR BLIND"),
        new CallRow(SupportActionId.Siphon, Front.Cyber, 4, 3, "SIPHON"),
        new CallRow(SupportActionId.SamNetDown, Front.Cyber, 5, 4, "SAM NET DOWN"),
        new CallRow(SupportActionId.Emp, Front.Cyber, 6, 5, "EMP"),
        new CallRow(SupportActionId.Cruise, Front.Cyber, 0, 4, "CRUISE SALVO"),
        new CallRow(SupportActionId.JtacMark, Front.Sof, 1, 1, "JTAC LASE"),
        new CallRow(SupportActionId.ReconTeam, Front.Sof, 2, 2, "RECON TEAM"),
        new CallRow(SupportActionId.Fortify, Front.Sof, 3, 3, "FORTIFY"),
        new CallRow(SupportActionId.SabotageStrike, Front.Sof, 4, 4, "SABOTAGE STRIKE"),
        new CallRow(SupportActionId.DirectAction, Front.Sof, 5, 5, "DIRECT ACTION"),
        new CallRow(SupportActionId.Prsm, Front.Sof, 0, 3, "PRSM"),
    };

    public static IReadOnlyList<CallRow> Rows => rows;

    public static bool NeedsAim(SupportActionId id) => id != SupportActionId.Siphon;

    public static bool IsSatelliteNative(SupportActionId id) => TryGet(id, out CallRow r) && r.Front == Front.Space;

    public static int PerkBird(SupportActionId id) =>
        id == SupportActionId.SatCamera ? 0 :
        id == SupportActionId.Recon || id == SupportActionId.Overwatch ? 1 :
        id == SupportActionId.Artillery || id == SupportActionId.Starfall ? 2 : -1;

    public static int BasePrice(int tier) => prices[Math.Clamp(tier, 1, MaxTier) - 1];

    public static float Cooldown(int tier) => cooldowns[Math.Clamp(tier, 1, MaxTier) - 1];

    public static bool TryGet(SupportActionId id, out CallRow row)
    {
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i].Id != id) continue;
            row = rows[i];
            return true;
        }
        row = default;
        return false;
    }
}

internal enum CallState : byte { Ready, Armed, Pending, Cooldown, Locked, LowCredit, Offline }

internal readonly struct CallTile
{
    public readonly SupportActionId Id;
    public readonly string Label, GradeWord, CostText, Reason, StateWord;
    public readonly CallState State;
    public readonly bool Enabled;

    public CallTile(SupportActionId id, string label, string gradeWord, string costText, string reason,
        CallState state, string stateWord, bool enabled)
    {
        Id = id;
        Label = label;
        GradeWord = gradeWord;
        CostText = costText;
        Reason = reason;
        State = state;
        StateWord = stateWord;
        Enabled = enabled;
    }
}

internal static class CallsView
{
    public static string RowWord(string word)
    {
        if (string.IsNullOrEmpty(word) || word.Length <= 20) return word ?? "";
        return word.Replace(" · LAUNCH ONE", "").Replace(" · RELAUNCH IT", "").Replace("NEED ", "");
    }

    public static CallTile Tile(in CallRow row, in CallQuote quote, string lockedReason, float balance,
        float cooldownLeft, bool armed, bool pending, bool offline)
    {
        CallState state;
        string word;
        if (offline) { state = CallState.Offline; word = "OFFLINE"; }
        else if (pending) { state = CallState.Pending; word = "PENDING"; }
        else if (armed) { state = CallState.Armed; word = "ARMED — PRESS AGAIN"; }
        else if (!string.IsNullOrEmpty(lockedReason)) { state = CallState.Locked; word = lockedReason; }
        else if (cooldownLeft > 0.05f) { state = CallState.Cooldown; word = (int)Math.Ceiling(cooldownLeft) + "s"; }
        else if (balance + 0.001f < quote.Cost) { state = CallState.LowCredit; word = "NEED " + quote.Cost + " ALLOC"; }
        else { state = CallState.Ready; word = "READY"; }

        return new CallTile(row.Id, row.Label, row.GradeWord, quote.Cost + " ALLOC", quote.Reason ?? "",
            state, word, state == CallState.Ready || state == CallState.Armed);
    }
}
