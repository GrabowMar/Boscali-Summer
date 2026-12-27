using System;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Runtime;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// What the pilot just did and what it paid, under the task line. It takes over the game's four places for this (action list, reserve note,
/// allocation, score line) while it shows what they say, and gives each one back as soon as it misses a message.
/// </summary>
internal sealed class ActionRows
{
    private const int Sources = 4;

    private readonly CueLog log = CueFeed.Log;
    private readonly NativeCues native = new NativeCues();
    private readonly Cue[] shown = new Cue[CueLog.MaxShown];
    private GlassPen pen;
    private float nextFind;
    private bool finding = true;

    /// <summary>True while a row slides in or fades, so the rows want more than the calm refresh.</summary>
    public bool Moving { get; private set; }

    public void Frame(bool want, BoardDeclutter level)
    {
        float clock = Time.timeSinceLevelLoad;
        log.Tick(clock);
        if (finding && !native.Complete && Time.unscaledTime >= nextFind)
        {
            nextFind = Time.unscaledTime + 1f;
            try { native.Find(); }
            catch (Exception e) { finding = false; PatchGuard.Report("Hud.Cues.Find", e); }
        }
        want = want && GlassPen.Ready(ref pen, HudLayer.Data, "Actions");
        int charge = 0;
        for (int s = 0; s < Sources; s++)
            if (want && native.Held((CueSource)s) && log.Healthy((CueSource)s, clock, native.Showing((CueSource)s))) charge |= 1 << s;
        Take(charge);

        int n = charge == 0 || level == BoardDeclutter.Minimal ? 0 : Mathf.Min(log.Select(clock, level, charge, shown), level == BoardDeclutter.Full ? CueLog.MaxShown : 1);
        if (pen != null && pen.Alive) pen.Show(n > 0 ? 1f : 0f);
        Moving = false;
        if (n == 0) return;

        pen.Begin();
        ZoneRect zone = HudGlass.Zone(HudZone.Actions);
        float h = HudZones.Row * pen.K, y = zone.Y + h * 0.5f;
        CueFit.MaxChars = (int)((zone.W - 48f) / pen.Width(1, GlassType.Label));
        for (int i = 0; i < n; i++)
        {
            Cue cue = shown[i];
            float age = cue.Age(clock);
            Moving |= CueTimeline.Stage(age, cue.Life) != 0 || CueTimeline.SlideStage(clock - cue.Arrival) != 0;
            pen.Alpha = CueTimeline.Alpha(age, cue.Life);
            Row(cue, zone.MidX, y, h);
            y += h * (AvMotion.ReducedMotion ? 1f : CueTimeline.Slide(clock - cue.Arrival));
        }
        pen.End();
    }

    private void Row(Cue cue, float mid, float y, float h)
    {
        bool plain = cue.Severity == CueSeverity.Normal;
        ScopeTone tone = plain ? ScopeTone.Ink : cue.Severity == CueSeverity.Alert ? ScopeTone.Red : ScopeTone.Amber;
        float mark = plain ? 0f : 22f, w = pen.Width(cue.Text.Length, GlassType.Label) + mark + 24f, x = mid - w * 0.5f;
        pen.Fill(x, y - h * 0.5f, w, h - 2f, ScopeTone.Plate);
        if (!plain) pen.Shape(GlassShapes.Triangle, x + 19f, y, 7f, 7f, 0f, tone, 1f, GlassType.Thin, fill: cue.Severity == CueSeverity.Alert);
        pen.Text(cue.Text, x + 12f + mark, y, GlassType.Label, tone);
    }

    private void Take(int charge)
    {
        CueFeed.Charge = charge;
        for (int s = 0; s < Sources; s++) native.Hide((CueSource)s, (charge >> s & 1) != 0);
        PhysicalHUDRoot glass = SceneSingleton<PhysicalHUDRoot>.i;
        PhysicalAircraftActions list = glass != null ? glass.aircraftActions : null;
        bool free = (charge >> (int)CueSource.Action & 1) == 0;
        if (list != null && list.gameObject.activeSelf != free) list.gameObject.SetActive(free);
    }

    public void Release()
    {
        Take(0);
        Moving = false;
        if (pen != null && pen.Alive) pen.Show(0f);
    }

    public void Destroy()
    {
        Release();
        native.Dispose();
        log.Clear();
        finding = true;
    }
}
