using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>What the target camera and the newest missile see, bottom right: a picture with its name over it and range, closure and aspect under it.</summary>
internal sealed class CameraCards
{
    private const float W = HudZones.CardW, H = HudZones.CardH, Head = 32f, Foot = 38f, Rim = 3f, Pad = 12f;
    private const float PicW = W - 2f * Rim, PicH = H - Head - Foot;

    private sealed class Card
    {
        public GlassPen Pen;
        public RawImage Image;
    }

    private readonly Card target = new Card(), missile = new Card();
    private readonly char[] buf = new char[64];
    private readonly int[] starts = new int[4];
    private int cells, end;

    public bool TargetShown { get; private set; }
    public bool MissileShown { get; private set; }
    public bool Any => TargetShown || MissileShown;

    public void Target(Texture picture, string name, float rangeM, float closureMps, float aspectDeg, AvUnits units, float alpha)
    {
        TargetShown = Open(target, picture, 0, "TargetCard", alpha);
        if (!TargetShown) return;
        GlassPen pen = target.Pen;
        bool locked = float.IsFinite(rangeM);
        float room = W - 2f * Pad;
        if (locked) room -= pen.Text(MfdStrings.Glass.Lock, W - Pad - 4f, 16f, GlassType.Label, ScopeTone.White, HudAlign.Right) + 10f;
        if (locked && float.IsFinite(aspectDeg))
        {
            int at = AvNumFormat.Append(buf, 0, "ASP "), a = Mathf.RoundToInt(aspectDeg), mag = Mathf.Abs(a);
            at = AvNumFormat.Write(buf, at, mag, 0);
            if (mag != 0 && mag != 180) buf[at++] = a > 0 ? 'R' : 'L';
            room = Tab(pen, buf.AsSpan(0, at), room, ScopeTone.White);
        }
        pen.Fit(name, Pad, 16f, room, GlassType.Label, ScopeTone.White);

        float cx = W * 0.5f, cy = Head + PicH * 0.5f;
        pen.Halo = true;
        pen.Line(cx, Head + 6f, cx, Head + 16f, ScopeTone.Hi, 0.8f, GlassType.Thin);
        pen.Line(cx, H - Foot - 16f, cx, H - Foot - 6f, ScopeTone.Hi, 0.8f, GlassType.Thin);
        pen.Line(W * 0.2f, cy, W * 0.2f + 10f, cy, ScopeTone.Hi, 0.8f, GlassType.Thin);
        pen.Line(W * 0.8f - 10f, cy, W * 0.8f, cy, ScopeTone.Hi, 0.8f, GlassType.Thin);
        if (locked) pen.Brackets(cx - PicH * 0.4f, cy - PicH * 0.3f, PicH * 0.8f, PicH * 0.6f, 12f, ScopeTone.White);
        pen.Halo = false;

        Begin();
        if (locked) Cell("RNG ", AvUnitTable.DistanceReading(buf, Label("RNG "), rangeM, units));
        if (float.IsFinite(closureMps)) Cell("CLS ", Closure(closureMps, units, unit: false));
        Strip(pen);
        pen.End();
    }

    public void Missile(Texture picture, string name, float rangeM, bool lost, float closureMps, float ttiS, AvUnits units, float alpha)
    {
        MissileShown = Open(missile, picture, TargetShown ? 1 : 0, "MissileCard", alpha);
        if (!MissileShown) return;
        GlassPen pen = missile.Pen;
        float room = W - 2f * Pad;
        if (lost) room = Tab(pen, MfdStrings.Radio.SignalLost, room, ScopeTone.Amber);
        else if (float.IsFinite(ttiS))
        {
            int n = AvNumFormat.Append(buf, 0, "TTI ");
            n = AvNumFormat.Write(buf, n, Mathf.Clamp(Mathf.CeilToInt(ttiS), 0, 999), 0);
            n = AvNumFormat.Append(buf, n, MfdStrings.Glass.Seconds);
            room = Tab(pen, buf.AsSpan(0, n), room, ScopeTone.White);
        }
        pen.Fit(string.IsNullOrEmpty(name) ? "--" : name, Pad, 16f, room, GlassType.Label, ScopeTone.White);

        // The seeker's ring tells this picture from the target camera's before a word is read.
        float cx = W * 0.5f, cy = Head + PicH * 0.5f, r = PicH * 0.34f;
        pen.Halo = true;
        for (int i = 0; i < 12; i++) pen.Arc(cx, cy, r, i * 30f + 5f, i * 30f + 23f, ScopeTone.Hi, 0.9f, GlassType.Thin);
        pen.Fill(cx - 1.5f, cy - 1.5f, 3f, 3f, ScopeTone.Hi);
        pen.Halo = false;

        Begin();
        if (float.IsFinite(rangeM)) Cell("RNG ", AvUnitTable.DistanceReading(buf, Label("RNG "), rangeM, units));
        if (float.IsFinite(closureMps)) Cell("CLS ", Closure(closureMps, units, unit: true));
        Strip(pen);
        pen.End();
    }

    // A reading at the end of the name's line: on a bright picture white words would be lost. Returns the room left before it.
    private static float Tab(GlassPen pen, ReadOnlySpan<char> words, float room, ScopeTone tone) =>
        room - pen.Text(words, Pad + room - 4f, 16f, GlassType.Label, tone, HudAlign.Right) - 14f;

    private bool Open(Card card, Texture picture, int place, string name, float alpha)
    {
        bool show = picture != null && GlassPen.Ready(ref card.Pen, HudLayer.Data, name);
        if (card.Pen != null && card.Pen.Alive) card.Pen.Show(show ? alpha : 0f);
        if (!show)
        {
            if (card.Image != null && card.Image.texture != null) card.Image.texture = null;
            return false;
        }
        if (card.Image == null) card.Image = card.Pen.Picture("Feed");
        HudPlan plan = HudGlass.Plan;
        ZoneRect at = plan.Card(place);
        GlassPen pen = card.Pen;
        pen.Place(at.X, at.Y, plan.CardK);
        pen.Begin();
        if (!ReferenceEquals(card.Image.texture, picture)) card.Image.texture = picture;
        float shape = picture.height > 0 ? (float)picture.width / picture.height : 16f / 9f, frame = PicW / PicH;
        Rect part = frame > shape ? new Rect(0f, (1f - shape / frame) * 0.5f, 1f, shape / frame) : new Rect((1f - frame / shape) * 0.5f, 0f, frame / shape, 1f);
        if (card.Image.uvRect != part) card.Image.uvRect = part;
        pen.Put(card.Image, Rim, Head, PicW, PicH, Color.white);
        pen.Halo = false;
        // Words on shade, the picture in corner marks: no box round either.
        pen.Soft(0f, 0f, W, Head, 0.9f);
        pen.Soft(0f, H - Foot, W, Foot, 0.9f);
        // Dark under the whole picture too: the glass only adds light, so a bright sky would shine through it.
        pen.Strip(Rim, Head, PicW, PicH, 1.2f);
        pen.Brackets(Rim, Head, PicW, PicH, 16f, ScopeTone.Ink);
        return true;
    }

    // ---- the row of readings: up to three, the gaps between them equal ----

    private void Begin() => cells = end = 0;

    private int Label(string label) => AvNumFormat.Append(buf, end, label);

    private int Closure(float mps, AvUnits units, bool unit)
    {
        int at = Label("CLS ");
        buf[at++] = mps >= 0f ? '+' : '-';
        // The aspect needs the room of the unit, which the speed readout shows too.
        return unit ? AvUnitTable.SpeedReading(buf, at, Mathf.Abs(mps), units) : AvNumFormat.Write(buf, at, Mathf.Round(AvUnitTable.Speed(Mathf.Abs(mps), units)), 0);
    }

    private void Cell(string label, int upTo)
    {
        starts[cells++] = end;
        starts[cells] = end = upTo;
    }

    private void Strip(GlassPen pen)
    {
        if (cells == 0) return;
        const int labelled = 4;
        float free = W - 2f * Pad - 4f - pen.Width(end, GlassType.Label), gap = cells > 1 ? Mathf.Max(6f, free / (cells - 1)) : 0f, x = Pad + 4f;
        for (int i = 0; i < cells; i++)
        {
            int from = starts[i], length = starts[i + 1] - from;
            x += pen.Text(buf.AsSpan(from, labelled), x, H - Foot * 0.5f, GlassType.Label, ScopeTone.Dim);
            x += pen.Text(buf.AsSpan(from + labelled, length - labelled), x, H - Foot * 0.5f, GlassType.Label, ScopeTone.White) + gap;
        }
    }

    public void Hide()
    {
        TargetShown = MissileShown = false;
        Close(target);
        Close(missile);
    }

    // A hidden card must not keep a camera's picture alive.
    private static void Close(Card card)
    {
        if (card.Image != null && card.Image.texture != null) card.Image.texture = null;
        if (card.Pen != null && card.Pen.Alive) card.Pen.Show(0f);
    }
}
