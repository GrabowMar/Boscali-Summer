using System;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>Top right, quiet: the time of day and what the autopilot flies, the wind against the nose, and the clouds.</summary>
internal sealed class SkyBlock
{
    private const float CalmMps = 3f, GustMps = 5f, Rough = 0.5f, Wet = 0.15f, Pouring = 0.6f;

    private readonly TaskText line = new TaskText();
    private GlassPen pen;
    private ZoneRect zone;

    public void Frame(bool want, in SystemsScope d, AvUnits units)
    {
        want = want && GlassPen.Ready(ref pen, HudLayer.Static, "Sky");
        if (pen != null && pen.Alive) pen.Show(want ? 1f : 0f);
        if (!want) return;
        pen.Begin();
        zone = HudGlass.Zone(HudZone.Info);
        Time(d, Y(0));
        Wind(d, Y(1), units);
        Clouds(d, Y(2), units);
        pen.End();
    }

    private float Y(int row) => zone.Y + (row + 0.5f) * HudZones.Row * pen.K;

    // Right-aligned like the numbers of an instrument, with the glyph at the edge.
    private float Say(ReadOnlySpan<char> words, float right, float y, ScopeTone tone)
    {
        float w = pen.Width(words.Length, GlassType.Label);
        pen.Fill(right - w - 6f, y - 12f * pen.K, w + 12f, 24f * pen.K, ScopeTone.Plate, 0.55f);
        pen.Text(words, right, y, GlassType.Label, tone, GlassAlign.Right);
        return right - w - 2f * pen.Width(1, GlassType.Label);
    }

    private float GlyphX => zone.Right - 12f;
    private float WordsX => zone.Right - 32f;

    private void Time(in SystemsScope d, float y)
    {
        float right = WordsX;
        if (!float.IsNaN(d.TodH))
        {
            int h = (int)d.TodH, m = (int)((d.TodH - h) * 60f);
            pen.Ring(GlyphX, y, 9f, ScopeTone.Dim, 1f, GlassType.Thin);
            GlassPen.Polar((h % 12 + m / 60f) * 30f, 5f, out float hx, out float hy);
            GlassPen.Polar(m * 6f, 8f, out float mx, out float my);
            pen.Line(GlyphX, y, GlyphX + hx, y + hy, ScopeTone.Ink, 1f, GlassType.Thin);
            pen.Line(GlyphX, y, GlyphX + mx, y + my, ScopeTone.Ink, 1f, GlassType.Thin);
            right = Say(ScopeStr.Cat(h < 10 ? "0" : "", h, m < 10 ? ":0" : ":", m, null), right, y, ScopeTone.Ink);
        }
        string pilot = CockpitState.Autopilot.Available && CockpitState.Autopilot.Engaged ? CockpitState.Autopilot.Status : null;
        if (string.IsNullOrEmpty(pilot)) return;
        line.Begin().Say(pilot).Fit((int)((right - zone.X) / pen.Width(1, GlassType.Label)), 0);
        Say(line.Head, right, y, ScopeTone.Hi);
    }

    private void Wind(in SystemsScope d, float y, AvUnits units)
    {
        if (!d.HasWind) return;
        line.Begin();
        if (d.Turb01 >= Rough) line.Say(MfdStrings.Glass.Rough).Say("  ");
        if (d.WindMps < CalmMps) line.Say(MfdStrings.Scope.Calm);
        else
        {
            // The arrow is the wind over the aircraft, nose up.
            pen.Arrow(GlyphX, y, d.WindFromDeg + 180f - d.HeadingDeg, 10f, ScopeTone.Ink, 1f, GlassType.Thin);
            int from = SystemsMath.WindFromDegrees(d.WindFromDeg);
            line.Say(from < 10 ? "00" : from < 100 ? "0" : "").Say(from).Say("° ").Say(Whole(d.WindMps, units));
            if (d.GustMps >= GustMps) line.Say("-").Say(Whole(d.WindMps + d.GustMps, units));
            line.Say(" ").Say(AvUnitTable.SpeedUnit(units));
        }
        Say(line.Head, WordsX, y, d.Turb01 >= Rough ? ScopeTone.Amber : ScopeTone.Ink);
    }

    private static int Whole(float mps, AvUnits units) => (int)Math.Round(AvUnitTable.Speed(mps, units));

    private void Clouds(in SystemsScope d, float y, AvUnits units)
    {
        if (!d.HasCloud) return;
        float cover = d.InCloud ? 1f : Mathf.Round(Mathf.Clamp01(d.Cover) * 4f) / 4f;
        ScopeTone tone = d.InCloud ? ScopeTone.Hi : ScopeTone.Ink;
        pen.Ring(GlyphX, y, 9f, tone, 1f, GlassType.Thin);
        if (cover > 0f) pen.Arc(GlyphX, y, 4.5f, 0f, cover * 360f, tone, 1f, 9f);
        line.Begin();
        if (d.Rain01 >= Wet) line.Say(d.Rain01 >= Pouring ? MfdStrings.Glass.HeavyRain : MfdStrings.Glass.Rain).Say("  ");
        if (d.InCloud) line.Say(MfdStrings.Glass.InCloud);
        else if (cover <= 0f) line.Say(MfdStrings.Glass.ClearSky);
        else line.Say(MfdStrings.Glass.CloudsAt).Say((int)Math.Round(AvUnitTable.Altitude(d.CloudBaseM, units) / 100f) * 100).Say(" ").Say(AvUnitTable.AltitudeUnit(units));
        Say(line.Head, WordsX, y, tone);
    }

    public void Hide()
    {
        if (pen != null && pen.Alive) pen.Show(0f);
    }
}
