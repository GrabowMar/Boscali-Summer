using System;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>Where to turn, on the game's own compass: the runway, the tanker, the goal, the landing zone, the hunting ace. It sits on the nose glass, so it stays with the tape.</summary>
internal sealed class CompassMarks
{
    // The game's tape on the nose glass, in pixels from its middle: how wide a degree is and where the ticks end.
    private static readonly TapeFrame Tape = new TapeFrame { CentreX = 0f, PxPerDeg = 5.4f, HalfRangeDeg = 45f, TickY = -295f };
    private const float LabelY = -272f, LowLabelY = -228f, MarkR = 7f;

    private readonly TapeMarkSet marks = new TapeMarkSet();
    private readonly string[] heardLabels = new string[TapeLayout.MaxMarks];
    private Canvas canvas;
    private GlassPen pen;
    private Transform own;
    private int heardCount;
    private bool on, heardPrimed;

    public void Read(bool show, Aircraft aircraft, bool booting)
    {
        on = show && aircraft != null;
        marks.Clear();
        if (!on) { heardPrimed = false; return; }
        own = aircraft.transform;
        float heading = own.eulerAngles.y;
        // No threat marks: missiles and locks have the arrows round the view and the dial, so the tape stays a heading tape.
        if (WingRosterState.RosterAvailable && WingRosterState.HuntActive && WingRosterState.TryAce(out Aircraft ace, out _) && ace != null)
        {
            Vector3 d = ace.transform.position - own.position;
            marks.Add(TapeBearings.CompassBearing(d.x, d.z), TapeTone.Caution, "ACE", 200f);
        }
        if (ScopeBus.TryRead(out DockScope dock)) marks.Add(heading + dock.TankerBearingDeg, TapeTone.Hi, "TKR", 400f);
        if (ScopeBus.TryRead(out ApproachScope approach) && approach.HasBearing) marks.Add(heading + approach.BearingDeg, TapeTone.Hi, approach.Pad ? "PAD" : "RWY", 410f);
        if (ScopeBus.TryRead(out ObjectiveScope objective) && objective.HasMarker)
            marks.Add(TapeBearings.CompassBearing(objective.X - objective.OwnX, objective.Z - objective.OwnZ), TapeTone.Hi, "OBJ", 500f);
        if (LandingZoneState.Available && LandingZoneState.HasLocal && LandingZoneState.TryGetLocal(out GlobalPosition at))
        {
            Vector3 d = at - aircraft.GlobalPosition();
            marks.Add(TapeBearings.CompassBearing(d.x, d.z), TapeTone.Hi, "LZ", 520f);
        }
        marks.Resolve(heading, Tape);
        HearNew(!booting);
    }

    private void HearNew(bool audible)
    {
        bool fresh = false;
        int used = 0;
        for (int i = 0; i < marks.Count && !fresh; i++)
        {
            bool found = false;
            for (int j = 0; j < heardCount && !found; j++)
                if ((used & (1 << j)) == 0 && ReferenceEquals(heardLabels[j], marks[i].Label)) { used |= 1 << j; found = true; }
            fresh = !found;
        }
        for (int i = 0; i < marks.Count; i++) heardLabels[i] = marks[i].Label;
        heardCount = marks.Count;
        if (fresh && heardPrimed && audible) VisorSound.Play(VisorClip.Mark);
        heardPrimed = true;
    }

    /// <summary>Every frame: the marks slide with the tape. Boot is how far the start-up has come; until it ends one mark sweeps along the tape.</summary>
    public void Paint(float boot)
    {
        bool booting = boot < 1f, show = on && own != null && (booting ? boot > 0f : marks.Count > 0) && Ready();
        if (pen != null && pen.Alive) pen.Show(show ? 1f : 0f);
        if (!show) return;
        pen.Begin();
        if (booting) pen.Shape(GlassShapes.Triangle, (boot * 2f - 1f) * Tape.HalfRangeDeg * Tape.PxPerDeg, Tape.TickY + 10f, MarkR, MarkR, 0f, ScopeTone.Hi, 1f, 0f, fill: true);
        float heading = own.eulerAngles.y;
        for (int i = 0; i < marks.Count && !booting; i++)
        {
            TapeMark m = marks[i];
            float x = TapeBearings.X(m.Abs - heading, Tape, out int beyond), y = Tape.TickY + 10f;
            bool caution = m.Tone == TapeTone.Caution;
            ScopeTone tone = caution ? ScopeTone.Amber : ScopeTone.Hi;
            if (beyond != 0) pen.Arrow(x + beyond * 9f, y, beyond * 90f, MarkR, tone, 1f, GlassType.Line);
            else if (caution) pen.Diamond(x, y, MarkR, tone);
            else pen.Shape(GlassShapes.Triangle, x, y, MarkR, MarkR, 0f, tone);
            pen.Text(m.Label, x + m.LabelDx, m.Low ? LowLabelY : LabelY, GlassType.Label, caution ? tone : ScopeTone.Ink, HudAlign.Center);
        }
        pen.End();
    }

    private bool Ready()
    {
        if (pen != null && pen.Alive) return true;
        PhysicalHUDRoot glass = SceneSingleton<PhysicalHUDRoot>.i;
        if (glass == null || glass.HUDCenter == null) return false;
        if (canvas == null) canvas = HudGlass.Create(glass, glass.HUDCenter, "BoscaliCompass", HudGlass.View);
        return GlassPen.Ready(ref pen, (RectTransform)canvas.transform, "Marks");
    }

    public void Hide()
    {
        on = false;
        if (pen != null && pen.Alive) pen.Show(0f);
    }

    public void Destroy()
    {
        Hide();
        own = null;
        heardPrimed = false;
        if (canvas != null) UnityEngine.Object.Destroy(canvas.gameObject);
        canvas = null;
    }
}
