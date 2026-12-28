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
/// What the pilot just did and what it paid, on the left under the radio. It takes over the game's four places for this (action list, reserve
/// note, allocation, score line) while it shows what they say, and gives each one back as soon as it misses a message.
/// </summary>
internal sealed class ActionRows
{
    private const int Sources = 4;
    private const float RowH = 31f, TextX = 16f;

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

        int n = charge == 0 || level == BoardDeclutter.Minimal || LeftColumn.Covered ? 0 : Mathf.Min(log.Select(clock, level, charge, shown), level == BoardDeclutter.Full ? CueLog.MaxShown : 1);
        if (pen != null && pen.Alive) pen.Show(n > 0 ? LeftColumn.BootAlpha : 0f);
        Moving = false;
        if (n == 0)
        {
            LeftColumn.Set(LeftBlock.Cue, 0f);
            return;
        }

        HudPlan plan = HudGlass.Plan;
        float top = LeftColumn.Top(LeftBlock.Cue), y = 0f;
        pen.Place(plan.Left, top, plan.LeftK);
        pen.Begin();
        CueFit.MaxChars = Mathf.Max(16, pen.Cells((HudZones.KeepLeft(plan.Width) - plan.Left) / plan.LeftK - 60f, GlassType.Body));
        for (int i = 0; i < n; i++)
        {
            Cue cue = shown[i];
            float age = cue.Age(clock), since = clock - cue.Arrival;
            Moving |= CueTimeline.Stage(age, cue.Life) != 0 || CueTimeline.SlideStage(since) != 0;
            pen.Alpha = CueTimeline.Alpha(age, cue.Life);
            Row(cue, y + RowH * 0.5f);
            y += RowH * (AvMotion.ReducedMotion ? 1f : CueTimeline.Slide(since));
        }
        pen.End();
        LeftColumn.Set(LeftBlock.Cue, top + y * plan.LeftK);
    }

    private void Row(Cue cue, float y)
    {
        pen.Halo = true;
        if (cue.Severity == CueSeverity.Normal)
        {
            // "Boltstrike +12.4": what it paid stands in front, where a glance finds it.
            int paid = cue.Source == CueSource.Score ? cue.Text.LastIndexOf('+') : -1;
            if (paid < 0)
            {
                pen.Fill(0f, y - 12f, 5f, 24f, ScopeTone.Dim);
                pen.Text(cue.Text, TextX, y, GlassType.Body);
                return;
            }
            float w = pen.Chip(cue.Text.AsSpan(paid), 0f, y, ScopeTone.Hi, false, GlassAlign.Left, GlassType.Body, 26f);
            pen.Text(cue.Text.AsSpan(0, paid).TrimEnd(), w + 10f, y, GlassType.Body, ScopeTone.Hi);
            return;
        }
        // Amber words get lost on a cloud without something dark behind them.
        bool alert = cue.Severity == CueSeverity.Alert;
        ScopeTone tone = alert ? ScopeTone.Red : ScopeTone.Amber;
        pen.Halo = false;
        pen.Strip(0f, y - 14f, 38f + pen.Width(cue.Text.Length, GlassType.Body) + 12f, 28f, 0.8f);
        pen.Fill(0f, y - 14f, 5f, 28f, tone);
        pen.Shape(GlassShapes.Triangle, 21f, y + 1f, 8f, 8f, 0f, tone, 1f, GlassType.Line, fill: alert);
        pen.Text(cue.Text, 38f, y, GlassType.Body, tone);
    }

    private void Take(int charge)
    {
        CueFeed.Charge = charge;
        // Under the full map the game's own lists must not flash up while the glass is away.
        for (int s = 0; s < Sources; s++)
            if ((charge >> s & 1) != 0 || !DynamicMap.mapMaximized) native.Hide((CueSource)s, (charge >> s & 1) != 0);
        PhysicalHUDRoot glass = SceneSingleton<PhysicalHUDRoot>.i;
        PhysicalAircraftActions list = glass != null ? glass.aircraftActions : null;
        bool free = (charge >> (int)CueSource.Action & 1) == 0;
        if (list != null && list.gameObject.activeSelf != free) list.gameObject.SetActive(free);
    }

    public void Release()
    {
        Take(0);
        Moving = false;
        LeftColumn.Set(LeftBlock.Cue, 0f);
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
