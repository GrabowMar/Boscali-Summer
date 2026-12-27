using System;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Cockpit.Domain;

/// <summary>One line being put together: a headline, a detail behind it and how much it matters.</summary>
internal sealed class TaskText
{
    private readonly char[] head = new char[64], detail = new char[64];
    private int headLength, detailLength;

    public ScopeTone Tone;
    public ReadOnlySpan<char> Head => head.AsSpan(0, headLength);
    public ReadOnlySpan<char> Detail => detail.AsSpan(0, detailLength);

    public TaskText Begin(ScopeTone tone = ScopeTone.Hi)
    {
        headLength = detailLength = 0;
        Tone = tone;
        return this;
    }

    public TaskText Say(string words) { headLength = AvNumFormat.Append(head, headLength, words); return this; }
    public TaskText Say(int number) { headLength = AvNumFormat.Write(head, headLength, number, 0); return this; }

    /// <summary>A part of the detail; parts stand two spaces apart.</summary>
    public TaskText Add(string words)
    {
        if (string.IsNullOrEmpty(words)) return this;
        Space();
        detailLength = AvNumFormat.Append(detail, detailLength, words);
        return this;
    }

    public TaskText Add(float metres, AvUnits units, string after = null)
    {
        if (!float.IsFinite(metres)) return this;
        Space();
        detailLength = AvNumFormat.Append(detail, AvUnitTable.DistanceReading(detail, detailLength, metres, units), after);
        return this;
    }

    /// <summary>Cuts both parts to a number of cells; a detail that would be only a stump goes.</summary>
    public void Fit(int headCells, int detailCells)
    {
        headLength = Cut(head, headLength, headCells);
        detailLength = detailCells < 5 ? 0 : Cut(detail, detailLength, detailCells);
    }

    private void Space()
    {
        if (detailLength > 0) detailLength = AvNumFormat.Append(detail, detailLength, "  ");
    }

    private static int Cut(char[] text, int length, int cells)
    {
        if (length <= cells) return length;
        if (cells < 1) return 0;
        int n = cells - 1;
        while (n > 0 && text[n - 1] == ' ') n--;
        text[n] = '…';
        return n + 1;
    }
}

/// <summary>What the pilot is busy with right now, in words: a strike coming down, a landing, a tanker, a drop, a contract.</summary>
internal static class TaskRules
{
    /// <summary>The next strike that comes down next to the pilot; the others are only in the list of strikes.</summary>
    public static bool Danger(in StrikeScope d, TaskText t)
    {
        int next = -1;
        for (int i = 0; i < d.TrackCount; i++)
            if (StrikeMath.InFlight(d.Tracks[i]) && StrikeMath.Close(d.Tracks[i]) && (next < 0 || d.Tracks[i].Eta < d.Tracks[next].Eta)) next = i;
        if (next < 0) return false;
        t.Begin(ScopeTone.Amber).Say(OpsScopeWords.Name(d.Tracks[next].Kind)).Say(MfdStrings.Glass.In).Say(Up(d.Tracks[next].Eta)).Say(MfdStrings.Glass.Seconds).Say(MfdStrings.Glass.DangerClose);
        return true;
    }

    /// <summary>The match: name, phase, score, clock and what the mode says about it. A mode with its own scoreboard keeps this line free.</summary>
    public static bool Mode(in MissionDashboardStatus m, TaskText t)
    {
        t.Begin(m.Ready ? ScopeTone.Ink : ScopeTone.Amber);
        if (m.OwnScoreboard || string.IsNullOrEmpty(m.Name)) return false;
        t.Say(m.Name);
        if (!string.IsNullOrEmpty(m.Phase) && m.Phase != "IN PROGRESS") t.Say("  ").Say(m.Phase);
        if (m.HasScores) t.Say("  ").Say(MfdStrings.Scope.Bdf).Say(" ").Say(m.Score0).Say(" : ").Say(m.Score1).Say(" ").Say(MfdStrings.Scope.Pala);
        if (m.HasTimer) t.Say("  ").Say(OpsScopeWords.Clock(m.RemainingSeconds));
        t.Add(m.Detail);
        return true;
    }

    public static void Approach(in ApproachScope d, AvUnits units, TaskText t)
    {
        t.Begin();
        float over = d.SpeedMps - d.TargetMps;
        bool rolling = d.Stage == ApproachStage.Rollout, inbound = d.Stage <= ApproachStage.Glide;
        // The autopilot lowers the gear itself once it leaves the intercept.
        if (!d.GearDown && !d.GearMoving && !rolling && !(d.Autoland && d.Stage == ApproachStage.Intercept)) Warn(MfdStrings.Glass.GearUp);
        else if (!rolling && d.HasTarget && ApproachMath.SpeedCaution(over)) Warn(over > 0f ? MfdStrings.Hud.FastPlus : MfdStrings.Hud.SlowMinus).Say((int)Math.Round(Math.Abs(AvUnitTable.Speed(over, units))));
        else if (inbound && d.HasIls && ApproachMath.LocCaution(d.LocDeg)) Warn(d.LocDeg > 0f ? MfdStrings.Glass.ComeLeft : MfdStrings.Glass.ComeRight);
        else if (inbound && d.HasIls && ApproachMath.GsCaution(d.GsDeg)) Warn(d.GsDeg > 0f ? MfdStrings.Glass.TooHigh : MfdStrings.Glass.TooLow);
        else t.Say(ApproachWords.Of(d.Stage, d.Pad));

        if (d.Autoland) t.Add(MfdStrings.Glass.Auto);
        t.Add(!string.IsNullOrEmpty(d.Runway) ? d.Runway : d.Field);
        if (rolling && !d.Pad) t.Add(ApproachMath.RemainM(d.AlongM, d.RunwayLength), units, MfdStrings.Glass.RunwayLeft);
        else t.Add(d.DistanceM, units);

        TaskText Warn(string words) { t.Tone = ScopeTone.Amber; return t.Say(words); }
    }

    public static void Dock(in DockScope d, AvUnits units, TaskText t)
    {
        bool fast = DockMath.TooFast(d), off = d.Phase < DockPhase.Transfer && DockMath.OffCentre(d);
        t.Begin(fast || off ? ScopeTone.Amber : ScopeTone.Hi);
        t.Say(fast ? MfdStrings.Scope.TooFast : off ? MfdStrings.Scope.OffCentre
            : d.Phase == DockPhase.Cue ? MfdStrings.Glass.CloseIn
            : d.Phase == DockPhase.Capture ? MfdStrings.Glass.LineUp
            : d.Phase == DockPhase.Engage ? d.ServiceZone ? MfdStrings.Glass.HoldSteady : MfdStrings.Glass.HoldBrake
            : d.Phase == DockPhase.Transfer ? MfdStrings.Hud.DockTransfer : MfdStrings.Hud.DockServed);
        t.Add(!string.IsNullOrEmpty(d.JobName) ? d.JobName : !string.IsNullOrEmpty(d.Tanker) ? d.Tanker : MfdStrings.Scope.Skywell);
        if (d.Phase == DockPhase.Transfer) t.Add(MfdStrings.Hud.Fuel).Add(ScopeStr.Pct((int)Math.Round(d.Fuel * 100f)));
        else if (d.Phase < DockPhase.Transfer) t.Add(d.RangeM, units);
    }

    /// <summary>Only while there is a drop to prepare: a load that is just along for the ride needs no line.</summary>
    public static bool Cargo(in CargoScope d, AvUnits units, TaskText t)
    {
        if (!CargoManifestRules.Present(d) || !d.Selected && !d.HasZone) return false;
        t.Begin(CargoManifestRules.Light(d) == CargoLight.Green ? ScopeTone.Hi : ScopeTone.Amber).Say(CargoManifestRules.Hint(d)).Add(d.Name);
        if (!d.HasZone) return true;
        t.Add(d.DistanceM, units);
        float window = CargoManifestRules.WindowSeconds(d);
        if (!(window > 0f) || CargoManifestRules.LoadCheck(d) != CargoCheck.Pass || CargoManifestRules.SafetyCheck(d) != CargoCheck.Pass) return true;
        t.Add(float.IsPositiveInfinity(window) ? MfdStrings.Scope.NotClosing : OpsScopeWords.Clock(window));
        return true;
    }

    public static bool Objective(in ObjectiveScope d, AvUnits units, TaskText t)
    {
        t.Begin(ScopeTone.Ink);
        if (d.Id == 0) return false;
        bool sam = false, gun = false;
        for (int i = 0; d.Rings != null && i < d.RingCount && i < d.Rings.Length; i++)
        {
            if (!ObjectiveMath.Expose(d.Rings[i], d.OwnX, d.OwnZ, d.OwnAgl).Inside) continue;
            if (ObjectiveMath.Radar(d.Rings[i])) sam = true; else gun = true;
        }
        float away = d.HasMarker ? ObjectiveMath.Distance(d.OwnX, d.OwnZ, d.X, d.Z) - d.Radius : 0f;
        ObjectiveLine line = ObjectiveMath.Line(d);
        // A contract without a place on the map is not a lost contact.
        string warning = sam ? MfdStrings.Glass.SamRange
            : ObjectiveMath.Warns(line) && (line != ObjectiveLine.ContactLost || d.Contact == ObjectiveContact.Lost) ? ObjectiveMath.LineWord(line)
            : gun && away > 0f ? MfdStrings.Glass.GunRange : null;
        if (warning != null || ObjectiveMath.DeadlineLow(d.Left)) t.Tone = ScopeTone.Amber;
        t.Say(warning ?? d.Title);
        if (away > 0f) t.Add(away, units);
        else if (d.HasMarker) t.Add(MfdStrings.Glass.InArea);
        if (d.PhaseCount > 1) t.Add(MfdStrings.Scope.Ph(Math.Min(d.Current + 1, d.PhaseCount), d.PhaseCount));
        if (d.Total > 0f && d.Left > 0f) t.Add(OpsScopeWords.Clock(d.Left));
        if (warning != null) t.Add(d.Title);
        return true;
    }

    /// <summary>The air defence closest to the pilot around a contract, or -1.</summary>
    public static int NearestRing(in ObjectiveScope d)
    {
        int best = -1;
        float nearest = float.MaxValue;
        for (int i = 0; d.Rings != null && i < d.RingCount && i < d.Rings.Length; i++)
        {
            float away = ObjectiveMath.Distance(d.OwnX, d.OwnZ, d.Rings[i].X, d.Rings[i].Z);
            if (away < nearest) { nearest = away; best = i; }
        }
        return best;
    }

    private static int Up(float seconds) => (int)Math.Ceiling(Math.Max(0f, Math.Min(5999f, seconds)));
}
