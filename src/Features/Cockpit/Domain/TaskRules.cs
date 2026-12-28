using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Cockpit.Domain;

/// <summary>A few words being put together, and how much they matter.</summary>
internal sealed class TaskText
{
    private readonly char[] words = new char[64];
    private int length;

    public ScopeTone Tone;
    public ReadOnlySpan<char> Words => words.AsSpan(0, length);

    public TaskText Begin(ScopeTone tone = ScopeTone.Hi)
    {
        length = 0;
        Tone = tone;
        return this;
    }

    public TaskText Say(string text) { length = AvNumFormat.Append(words, length, text); return this; }
    public TaskText Say(int number) { length = AvNumFormat.Write(words, length, number, 0); return this; }
}

/// <summary>What to do next in the job at hand, for the header of the route card.</summary>
internal static class TaskRules
{
    public static void Approach(in ApproachScope d, AvUnits units, TaskText t)
    {
        t.Begin();
        float over = d.SpeedMps - d.TargetMps;
        bool rolling = d.Stage == ApproachStage.Rollout, inbound = d.Stage <= ApproachStage.Glide;
        // The autopilot lowers the gear itself once it leaves the intercept.
        if (!d.GearDown && !d.GearMoving && !rolling && !(d.Autoland && d.Stage == ApproachStage.Intercept)) Warn(MfdStrings.Glass.GearUp);
        else if (!rolling && d.HasTarget && ApproachMath.SpeedCaution(over)) Warn(over > 0f ? MfdStrings.Hud.FastPlus : MfdStrings.Hud.SlowMinus).Say((int)Math.Round(Math.Abs(AvUnitTable.Speed(over, units)))).Say(AvUnitTable.SpeedUnit(units));
        else if (inbound && d.HasIls && ApproachMath.LocCaution(d.LocDeg)) Warn(d.LocDeg > 0f ? MfdStrings.Glass.ComeLeft : MfdStrings.Glass.ComeRight);
        else if (inbound && d.HasIls && ApproachMath.GsCaution(d.GsDeg)) Warn(d.GsDeg > 0f ? MfdStrings.Glass.TooHigh : MfdStrings.Glass.TooLow);
        else t.Say(ApproachWords.Of(d.Stage, d.Pad));

        TaskText Warn(string words) { t.Tone = ScopeTone.Amber; return t.Say(words); }
    }

    public static void Dock(in DockScope d, TaskText t)
    {
        bool fast = DockMath.TooFast(d), off = d.Phase < DockPhase.Transfer && DockMath.OffCentre(d);
        t.Begin(fast || off ? ScopeTone.Amber : ScopeTone.Hi);
        t.Say(fast ? MfdStrings.Scope.TooFast : off ? MfdStrings.Scope.OffCentre
            : d.Phase == DockPhase.Cue ? MfdStrings.Glass.CloseIn
            : d.Phase == DockPhase.Capture ? MfdStrings.Glass.LineUp
            : d.Phase == DockPhase.Engage ? d.ServiceZone ? MfdStrings.Glass.HoldSteady : MfdStrings.Glass.HoldBrake
            : d.Phase == DockPhase.Transfer ? MfdStrings.Hud.DockTransfer : MfdStrings.Hud.DockServed);
    }

    /// <summary>What keeps the contract from going on, or null. A contract without a place on the map is not a lost contact.</summary>
    public static string Blocker(in ObjectiveScope d)
    {
        ObjectiveLine line = ObjectiveMath.Line(d);
        return ObjectiveMath.Warns(line) && (line != ObjectiveLine.ContactLost || d.Contact == ObjectiveContact.Lost) ? ObjectiveMath.LineWord(line) : null;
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
}
