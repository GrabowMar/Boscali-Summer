using System;
using static BoscaliSummer.Core.Ui.ScopeTone;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Words the active contract or objective: headline for SAM or gun range, no line of sight, too low or lost contact, a
/// notice on entering range, and the SPK lamp inside SAM range.
/// </summary>
internal sealed class ObjectivePage : ScopePageBase
{
    private const float EnvelopeFlash = 3f, DoneSeconds = 1.5f;

    private ObjectiveScope d;
    private bool live, strip, primed, inSam, inGun, wasInEnvelope;
    private float now;
    private int lastCurrent;
    private float doneAt = float.NegativeInfinity, samAt = float.NegativeInfinity;
    private string doneWord;

    private string headlineText;
    private int headlineKey = -1;
    private ScopeTone headlineTone;
    private bool headlineFlash;

    public override ScopePage Id => ScopePage.Objective;

    public override string Title => MfdStrings.Scope.ObjectivePageTitle;

    public override string IdleWord => MfdStrings.Scope.ObjectiveIdleStatus;

    public override string IdleHint => MfdStrings.Scope.ObjectiveIdleHint;

    public override bool HasStrip => strip;

    public override bool Poll(in ScopeEnv env)
    {
        now = env.Now;
        if (!ScopeBus.TryRead(out d) || d.Id == 0) { Forget(); return false; }
        live = true;
        strip = d.Phases != null && d.PhaseCount > 0;

        if (!primed) NewContract();
        ReadAir(env);
        Phases();
        ReadHeadline();
        primed = true;
        return true;
    }

    public override bool Lamp(string legend, out LampState state, out bool flash, out string text)
    {
        state = LampState.Caution;
        flash = true;
        text = null;
        if (live && inSam && legend == "SPK") return true;
        state = LampState.Dark;
        flash = false;
        return false;
    }

    private void Forget()
    {
        live = strip = primed = inSam = inGun = wasInEnvelope = false;
    }

    private void NewContract()
    {
        primed = false;
        lastCurrent = d.Current;
        doneAt = samAt = float.NegativeInfinity;
        headlineKey = -1;
        wasInEnvelope = false;
    }

    private void ReadAir(in ScopeEnv env)
    {
        bool sam = false, gun = false;
        int nearest = -1;
        float best = float.MaxValue;
        for (int i = 0; i < d.RingCount; i++)
        {
            SamExposure e = ObjectiveMath.Expose(d.Rings[i], d.OwnX, d.OwnZ, d.OwnAgl);
            if (!e.Inside) continue;
            if (ObjectiveMath.Radar(d.Rings[i])) sam = true; else gun = true;
            if (e.DistanceM < best) { best = e.DistanceM; nearest = i; }
        }
        if ((sam || gun) && !wasInEnvelope && primed)
        {
            SamExposure e = ObjectiveMath.Expose(d.Rings[nearest], d.OwnX, d.OwnZ, d.OwnAgl);
            bool radar = ObjectiveMath.Radar(d.Rings[nearest]);
            env.Notice?.Invoke(radar ? "sam" : "gun", HudTone.Caution, MfdStrings.Hud.EnvelopeWarning(ObjectiveMath.Kind(d.Rings[nearest].Kind), ScopeStr.Distance("", e.DistanceM, env.Units, 12).ToString()),
                radar && e.MaskM > 0f ? MfdStrings.Hud.BelowMasked((int)Math.Ceiling(AvUnitTable.Altitude(e.MaskM, env.Units)), env.Units == AvUnits.Imperial) : null);
        }
        if (sam && !inSam) samAt = now;
        wasInEnvelope = sam || gun;
        inSam = sam;
        inGun = gun;
    }

    private void Phases()
    {
        if (d.Current != lastCurrent)
        {
            if (primed && d.Current > lastCurrent && lastCurrent >= 0 && d.Phases != null && lastCurrent < d.Phases.Length)
            {
                doneAt = now;
                doneWord = MfdStrings.Hud.PhaseDone(d.Phases[lastCurrent].Title);
            }
            lastCurrent = d.Current;
        }
    }

    private void ReadHeadline()
    {
        ObjectiveLine line = ObjectiveMath.Line(d);
        float edge = d.HasMarker ? Math.Max(0f, ObjectiveMath.Distance(d.OwnX, d.OwnZ, d.X, d.Z) - d.Radius) : 0f;
        bool inZone = edge <= 0f;
        string text;
        int key;
        ScopeTone tone = Hi;
        bool flash = false;
        if (inSam) { key = 1; text = MfdStrings.Scope.SamEnv; tone = Amber; flash = now < samAt + EnvelopeFlash; }
        else if (line == ObjectiveLine.NoSightline) { key = 2; text = MfdStrings.Scope.NoLos; tone = Amber; flash = true; }
        else if (line == ObjectiveLine.TooLow) { key = 3; text = MfdStrings.Scope.TooLow; tone = Amber; flash = true; }
        else if (line == ObjectiveLine.NoTrack) { key = 4; text = MfdStrings.Scope.NoTrack; tone = Amber; flash = true; }
        else if (line == ObjectiveLine.ContactLost) { key = 5; text = MfdStrings.Scope.NoContact; tone = Amber; flash = true; }
        else if (inGun && !inZone) { key = 6; text = MfdStrings.Scope.GunEnv; tone = Amber; flash = true; }
        else if (now < doneAt + DoneSeconds) { key = 7; text = doneWord; }
        else
        {
            key = 300000 + d.Current * 1024 + d.PhaseCount;
            text = key == headlineKey ? headlineText : d.PhaseCount > 0 ? MfdStrings.Scope.Ph((d.Current + 1), d.PhaseCount) : null;
            tone = Dim;
        }
        headlineText = text;
        headlineKey = key;
        headlineTone = tone;
        headlineFlash = flash;
    }

    public override ScopeHeadline Headline() => live ? new ScopeHeadline { Text = headlineText, Tone = headlineTone, Flash = headlineFlash } : default;
}
