using System;
using static BoscaliSummer.Core.Ui.ScopeTone;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The part of the stores bar that reads weapon, countermeasure and capacitor state, notices countermeasures just released
/// and capacitor shots, and decides which blocks get painted.
/// </summary>
internal sealed partial class StoresHeader
{
    private StoresScope d;
    private bool live, primed, capPrimed;
    private float now;
    private readonly int[] cmLast = new int[HudCm.MaxStations], cmFired = new int[HudCm.MaxStations];
    private readonly float[] cmUntil = new float[HudCm.MaxStations];

    private float capLast, capLastAt, shotAt = float.NegativeInfinity, shotFrom;

    public readonly ArtSlot[] Art = new ArtSlot[ArtSlots];
    public const int ArtSlots = CmArtStart + HudCm.MaxStations;
    private const int HeroLit = 0, HeroSpent = 1, CmArtStart = 2;

    // Onset of the IN RNG box and each tile's call box, NaN while not showing: their frames flash only for HudFlash.OnsetS.
    private float rangeAt = float.NaN;
    private readonly float[] callAt = { float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN };

    public bool WeaponDrawn, CmDrawn, CapDrawn;

    public bool Beat { get; private set; }

    public bool HasWeapon => live && StoresMath.HasHero(d);

    public bool HasCm => live && StoresMath.HasExp(d);

    public bool HasCap => live && StoresMath.HasPwr(d);

    // Stations only: the game's own countermeasure block sits right above the strip, and with them the line overflowed.
    public bool HasStrip => live && d.StationCount >= 2;

    public void Poll(float time, byte call)
    {
        now = time;
        live = ScopeBus.TryRead(out d);
        if (!live) { primed = capPrimed = false; return; }
        d.Call |= call;
        for (int i = 0; i < d.CmCount && i < cmLast.Length; i++)
        {
            int ammo = d.Cm[i].Ammo;
            if (primed && ammo < cmLast[i] && !d.Cm[i].Chargeable) { cmFired[i] = cmLast[i] - ammo; cmUntil[i] = now + 0.45f; }
            cmLast[i] = ammo;
        }
        primed = true;
        if (!d.HasCap) { capPrimed = false; return; }
        float max = d.CapMaxKj > 0f ? d.CapMaxKj : Math.Max(1f, d.CapKj);
        if (capPrimed && StoresMath.Shot(capLast, d.CapKj, now - capLastAt, max, out _)) { shotAt = now; shotFrom = capLast / max; }
        capLast = d.CapKj;
        capLastAt = now;
        capPrimed = true;
    }

    public void Clear()
    {
        live = primed = capPrimed = false;
        WeaponDrawn = CmDrawn = CapDrawn = Beat = false;
        shotAt = float.NegativeInfinity;
        rangeAt = float.NaN;
        Array.Fill(callAt, float.NaN);
        for (int i = 0; i < Art.Length; i++) Art[i] = default;
    }

    // Vanilla+ lays out only the strip; Default lays out the hero, the countermeasure tiles and the power bar (BoardBlocks).
    public void Paint(ScopeCanvas g, in BoardGeometry geo, float clock, bool flashOn, bool storesShown)
    {
        WeaponDrawn = CmDrawn = CapDrawn = Beat = false;
        for (int i = 0; i < Art.Length; i++) Art[i] = default;
        if (!live) return;
        now = clock;
        if (geo.Strip.Present) PaintStrip(g, geo.Strip);
        bool beat = false;
        if (HasWeapon && geo.Wpn.Present)
        {
            PaintHero(g, geo.Wpn, flashOn);
            WeaponDrawn = true;
            beat |= Flashing(rangeAt);
        }
        if (HasCm && geo.Cm.Present)
        {
            beat |= PaintExp(g, geo.Cm, flashOn);
            CmDrawn = true;
        }
        if (HasCap && geo.Sys.Present && storesShown)
        {
            beat |= PaintPower(g, geo.Sys);
            CapDrawn = true;
        }
        Beat = beat;
    }

    private float Since(ref float at, bool on)
    {
        if (!on) { at = float.NaN; return float.PositiveInfinity; }
        if (float.IsNaN(at)) at = now;
        return now - at;
    }

    private bool Flashing(float at) => now - at < HudFlash.OnsetS;

    private static int Put(Span<char> buf, int n, ReadOnlySpan<char> s)
    {
        for (int i = 0; i < s.Length && n < buf.Length; i++) buf[n++] = s[i];
        return n;
    }
}

internal sealed partial class StoresHeader
{
    private const string StripSep = " · ";
    private const float StripPad = 12f, StripRuleUp = 6f, StripRuleW = 2f;

    private void PaintStrip(ScopeCanvas g, in BoardRect r)
    {
        g.Plate(r.X, r.Y, r.W, r.H, false, PlateCut.BottomLeft);
        float size = StripLine(g, r, HudType.Body, false) <= r.W - 2f * StripPad ? HudType.Body : HudType.Label;
        StripLine(g, r, size, true);
    }

    private float StripLine(ScopeCanvas g, in BoardRect r, float size, bool draw)
    {
        Span<char> buf = stackalloc char[40];
        float x = r.X + StripPad, right = r.Right - StripPad, cy = r.Y + r.H / 2f, sepW = ScopeCanvas.TextW(StripSep, size);
        int count = d.StationCount;
        for (int k = 0; k < count; k++)
        {
            int n = StripToken(k, buf, out int digits, out ScopeTone tone, out ScopeTone digitTone, out bool selected);
            ReadOnlySpan<char> t = buf.Slice(0, n);
            float lead = k > 0 ? sepW : 0f, w = ScopeCanvas.TextW(t, size), room = right - x - lead;
            if (draw && w > room)
            {
                if (room >= ScopeCanvas.TextW("00", size))
                {
                    if (k > 0) g.Text(StripSep, x, cy, Dim, size);
                    g.FitText(t, x + lead, cy, room, tone, size, size);
                }
                else g.Text("…", x, cy, Dim, size);
                break;
            }
            if (draw)
            {
                if (k > 0) g.Text(StripSep, x, cy, Dim, size);
                float lw = g.Text(t.Slice(0, digits), x + lead, cy, tone, size);
                g.Text(t.Slice(digits), x + lead + lw, cy, digitTone, size);
                if (selected) g.Fill(x + lead, r.Bottom - StripRuleUp, w, StripRuleW, Hi);
            }
            x += lead + w;
        }
        return x - r.X - StripPad;
    }

    // Token k is station k; the digits start at `digits` so they can take their own tone.
    private int StripToken(int k, Span<char> buf, out int digits, out ScopeTone tone, out ScopeTone digitTone, out bool selected)
    {
        StoreStation s = d.Stations[k];
        digits = s.Class == StoreClass.Gun ? Put(buf, 0, "Gun ") : Put(buf, Put(buf, Put(buf, Put(buf, 0, ScopeStr.Int(s.Slot)), " "), StoresMath.ClassWord(s.Class)), " ");
        selected = k == d.Selected;
        tone = s.Ammo <= 0 && !s.Reloading ? Dim : selected ? Hi : Ink;
        digitTone = s.Reloading ? Amber : tone;
        return Put(buf, digits, ScopeStr.Int(Math.Max(0, s.Ammo)));
    }
}

/// <summary>
/// The part of the stores bar that draws the selected weapon: station rail, rounds left, target pips, weapon picture,
/// reload or EMPTY state and the IN RNG box.
/// </summary>
internal sealed partial class StoresHeader
{
    private void PaintHero(ScopeCanvas g, in BoardRect r, bool flashOn)
    {
        StoreStation s = d.Stations[d.Selected];
        StoreClass cls = s.Class;
        StoresMath.Pool(d, d.Selected, out int total, out int max);
        bool empty = StoresMath.Empty(total), low = StoresMath.Low(total, max), rel = s.Reloading;
        float frac = StoresMath.Fraction(total, max);
        StoreState state = StoresMath.StateOf(d);
        float x = r.X, y = r.Y, right = x + r.W;

        float railEnd = PaintRail(g, x, y, r.W - 2f);
        if (cls == StoreClass.Gun)
        {
            float lim = railEnd + StoresLayout.TagGap, tx = right;
            bool trt = d.TurretAuto;
            if (trt)
            {
                tx -= ScopeCanvas.TextW(MfdStrings.Scope.TrtAuto, StoresLayout.WordSize);
                if (tx < lim) trt = false; else g.Text(MfdStrings.Scope.TrtAuto, tx, y + ScopeLayout.ShelfY, Dim, StoresLayout.WordSize);
            }
            if (d.Link)
            {
                float lx = (trt ? tx - StoresLayout.TagGap : right) - ScopeCanvas.TextW(MfdStrings.Scope.Link, StoresLayout.WordSize);
                if (lx >= lim) g.Text(MfdStrings.Scope.Link, lx, y + ScopeLayout.ShelfY, Dim, StoresLayout.WordSize);
            }
        }

        float r1 = y + ScopeLayout.R1;
        string figure = ScopeStr.Int(total);
        Span<char> load = stackalloc char[12];
        int ln = max > 1 ? Put(load, Put(load, 0, "/"), ScopeStr.Int(max)) : 0;
        int maxDigits = max > 1 ? ln - 1 : 0;
        int digits = Math.Max(figure.Length, maxDigits);
        float size = StoresLayout.NumeralSize(digits, maxDigits);
        bool safe = state == StoreState.Safe;
        g.Text(figure, x + StoresLayout.NumeralX, r1, safe ? Dim : StoresMath.RoundsTone(rel, empty, low), size, ScopeAlign.Left, true);
        float loadW = ln > 0 ? ScopeCanvas.TextW(load.Slice(0, ln), StoresLayout.MaxSize) : 0f;
        if (ln > 0) g.Text(load.Slice(0, ln), x + StoresLayout.NumeralX, y + ScopeLayout.R2, Dim, StoresLayout.MaxSize);
        float artX = x + StoresLayout.NumeralX + Math.Max(ScopeCanvas.TextW("00000000".AsSpan(0, Math.Min(8, digits)), size), loadW) + StoresLayout.ArtGap;

        float r2 = y + ScopeLayout.R2, artW = right - artX;
        if (StoresMath.ShowTargets(cls))
        {
            bool pips = StoresMath.ShowPips(cls, max);
            int cued = StoresMath.Cued(total, d.Targets, d.Salvo);
            if (d.Targets <= 0) g.Text(MfdStrings.Scope.NoTgt, right, r2, Dim, HudType.Label, ScopeAlign.Right);
            else if (!pips || d.Targets > cued) g.Text(ScopeStr.Cat("", d.Targets, MfdStrings.Scope.TargetCountSuffix), right, r2, Hi, HudType.Label, ScopeAlign.Right, true);
            artW = right - StoresLayout.TgtW - StoresLayout.ArtGap - artX;
            if (pips)
            {
                float pipRight = right - StoresLayout.TgtW - StoresLayout.PipGap;
                for (int i = 0; i < max; i++)
                {
                    bool loaded = i < total;
                    float ps = loaded ? StoresLayout.PipSize : StoresLayout.SpentPip;
                    g.Marker(pipRight - (max - 1 - i) * StoresLayout.PipPitch - ps / 2f, r2, ps, i < cued ? Hi : loaded ? Ink : Faint, i < cued);
                }
                artW = pipRight - (max - 1) * StoresLayout.PipPitch - StoresLayout.PipSize / 2f - StoresLayout.ArtGap - artX;
            }
        }
        PaintArt(g, s, StoresMath.ArtTone(state, low), frac, StoresMath.Magazine(cls, max), artX, y + StoresLayout.ArtY, artW);

        float ny = y + ScopeLayout.R3;
        bool inRange = state == StoreState.Armed && d.InRange;
        Span<char> tail = stackalloc char[16];
        int tn;
        ScopeTone tailTone;
        if (state == StoreState.Reload) { tn = Put(tail, 0, "RELOAD"); if (!float.IsNaN(s.ReloadLeftS)) tn = Put(tail, tn, ScopeStr.Cat(" ", Math.Max(0f, s.ReloadLeftS), 1, MfdStrings.Scope.S)); tailTone = Amber; }
        else if (state == StoreState.Empty) { tn = Put(tail, 0, "EMPTY"); tailTone = Red; }
        else if (inRange) { tn = Put(tail, 0, "IN RNG"); tailTone = Hi; }
        else { tn = cls == StoreClass.Gun ? 0 : Put(tail, Put(tail, 0, ScopeStr.Cat(MfdStrings.Scope.StationPrefix, s.Slot, " ")), StoresMath.ClassWord(cls)); tailTone = Dim; }
        bool call = tailTone != Dim;
        float tw = tn > 0 ? ScopeCanvas.TextW(tail.Slice(0, tn), StoresLayout.WordSize) : 0f;
        g.FitText(s.Name, x, ny, r.W - (tn > 0 ? StoresLayout.WordGap + tw + (inRange ? 8f : 0f) : 0f), safe ? Dim : Ink, StoresLayout.NameSize, AvTypeScale.Floor, ScopeAlign.Left);
        if (tn > 0) g.Text(tail.Slice(0, tn), right - (inRange ? 4f : 0f), ny, tailTone, StoresLayout.WordSize, ScopeAlign.Right, call);
        float since = Since(ref rangeAt, inRange);
        if (inRange) g.Box(right - tw - 8f, ny - 9f, tw + 8f, 18f, Hi, HudFlash.FrameAlpha(since, float.PositiveInfinity));
    }

    private void PaintArt(ScopeCanvas g, in StoreStation s, ScopeTone tone, float frac, bool magazine, float x, float by, float w)
    {
        ArtKind kind = StoreIcons.Pick(s.Icon, out ArtBounds ink, out float width, out float height);
        if (kind != ArtKind.None)
        {
            ArtPlace place = StoreArt.Fit(ink, width, height, x, by, w, StoresLayout.ArtH);
            if (place.W > 0f && place.W < w - 0.5f) place = StoreArt.Fit(ink, width, height, x, by, place.W, StoresLayout.ArtH);
            if (place.W > 0f)
            {
                bool mask = kind == ArtKind.Mask;
                if (magazine && frac < 0.999f)
                {
                    Art[HeroLit] = new ArtSlot(s.Icon, place.Slice(0f, frac), tone, 1f, mask);
                    Art[HeroSpent] = new ArtSlot(s.Icon, place.Slice(frac, 1f), Ink, StoresMath.SpentArtAlpha, mask);
                }
                else Art[HeroLit] = new ArtSlot(s.Icon, place, tone, 1f, mask);
                return;
            }
        }
        StoreShapes.Draw(g, s.Class, x + w / 2f, by + StoresLayout.ArtH / 2f, Math.Min(StoresLayout.GlyphMaxW, w), StoresLayout.GlyphHalf, tone);
    }

    private float PaintRail(ScopeCanvas g, float x, float y, float width)
    {
        int n = d.StationCount, maxSlot = 0;
        for (int i = 0; i < n; i++) maxSlot = Math.Max(maxSlot, d.Stations[i].Slot);
        float pitch = StoresLayout.RailPitch(n, width), glyph = StoresLayout.RailGlyph(pitch, maxSlot >= 10), cy = y + ScopeLayout.ShelfY;
        for (int i = 0; i < n; i++)
        {
            StoreStation q = d.Stations[i];
            RailMark m = StoresMath.RailMarkOf(q, i == d.Selected);
            float px = x + StoresLayout.RailX + i * pitch;
            bool spent = m.Dashed && !m.Bracketed;
            ScopeTone tone = spent ? Faint : m.Tone;
            float alpha = spent ? 1f : m.Alpha;
            if (glyph > 0f)
                StoreShapes.Draw(g, q.Class, px + 2f + glyph / 2f, cy, q.Class == StoreClass.Gun ? glyph + StoresLayout.RailGunExtra : glyph, StoresLayout.RailGlyphHalf, tone, alpha, true, m.Dashed);
            g.Text(q.Class == StoreClass.Gun ? MfdStrings.Scope.G : ScopeStr.Int(q.Slot), px + StoresLayout.RailTagX(glyph), cy, tone, StoresLayout.WordSize, ScopeAlign.Left, m.Bold, alpha);
            if (m.Bracketed) g.Line(px - 1f, y + ScopeLayout.RuleY, px + pitch - 4f, y + ScopeLayout.RuleY, Hi, 1f, StoresLayout.SelRuleW);
        }
        return x + StoresLayout.RailX + n * pitch;
    }
}

/// <summary>
/// The part of the stores bar that draws the countermeasure tiles: flares, chaff, jammer, smoke and dart pods with counts,
/// charge, selection line and the burst just fired.
/// </summary>
internal sealed partial class StoresHeader
{
    private bool PaintExp(ScopeCanvas g, in BoardRect r, bool flashOn)
    {
        bool beat = false;
        int n = Math.Min(d.CmCount, HudCm.MaxStations);
        if (n <= 0) return false;
        float tw = Mathf.Floor(r.W / n);
        for (int i = 0; i < n; i++) beat |= PaintTile(g, i, r.X + i * tw, r.Y, tw, flashOn);
        return beat;
    }

    private bool PaintTile(ScopeCanvas g, int i, float tx, float y, float tw, bool flashOn)
    {
        CmStation c = d.Cm[i];
        bool selected = c.Selected, powered = c.Chargeable;
        // Default leaves the countermeasure call to the banner; the tile only counts.
        bool call = !HudLooks.Default && StoresMath.Called(c, d.Call), firing = !powered && i < cmUntil.Length && now < cmUntil[i];
        bool empty = !powered && c.Ammo <= 0;
        float mid = tx + (tw - StoresLayout.TileSelInset) / 2f, cy = y + StoresLayout.TileIconY, ny = y + StoresLayout.TileNumY, gx = mid;
        float since = i < callAt.Length ? Since(ref callAt[i], call) : float.PositiveInfinity;
        if (call) g.Box(tx - StoresLayout.TileCallPad, y + StoresLayout.TileCallTop, tw - 3f * StoresLayout.TileCallPad, StoresLayout.TileCallH, Red, HudFlash.FrameAlpha(since, float.PositiveInfinity));
        if (selected) g.Line(tx, y + ScopeLayout.RuleY, tx + tw - StoresLayout.TileSelInset, y + ScopeLayout.RuleY, Hi, 1f, StoresLayout.SelRuleW);

        ScopeTone glyph = empty ? Faint : selected ? Hi : Dim;
        float gs = tw < 60f ? StoresLayout.TileGlyphTight : StoresLayout.TileGlyphScale, nw = tw - StoresLayout.TileSelInset - 2f;
        bool breathing = false;
        if (powered)
        {
            if (c.Tag == "JAM") JamGlyph(g, gx, cy, glyph, gs);
            else DrawCountermeasureIcon(g, i, c.Icon, gx, cy, gs, glyph);
            breathing = c.Active;
            bool full = c.Charge >= 0.98f;
            ScopeTone tone = breathing ? Hi : full ? Ink : Dim;
            // HudFlash: text never blinks, so an active jammer reads bright and steady.
            g.FitText(ScopeStr.Cat("", (int)Math.Round(Math.Max(0f, Math.Min(1f, c.Charge)) * 100f), "%"), mid, ny, nw, tone, HudType.Emphasis, AvTypeScale.Floor, ScopeAlign.Center, true);
        }
        else
        {
            if (c.Tag == "IR") FlareGlyph(g, gx, cy, glyph, gs);
            else if (c.Tag == "RDR") ChaffGlyph(g, gx, cy, glyph, gs);
            else if (c.Tag == "AEG") DartPodGlyph(g, gx, cy, glyph, gs);
            else DrawCountermeasureIcon(g, i, c.Icon, gx, cy, gs, glyph);
            ScopeTone tone = firing ? Hi : StoresMath.CountTone(HudCm.Level(c), selected);
            g.FitText(ScopeStr.Int(c.Ammo), mid, ny, nw, tone, HudType.Emphasis, AvTypeScale.Floor, ScopeAlign.Center, true);
        }

        string name = powered ? (c.Active ? "ON" : c.Tag) : c.Tag == "AEG" ? "AEGIS" : c.Tag == "SMK" ? "VEIL" : HudCm.Word(c);
        if (firing) g.Text(ScopeStr.Cat("-", cmFired[i]), mid, y + ScopeLayout.R3, Hi, HudType.Label, ScopeAlign.Center, true);
        else g.Text(name, mid, y + ScopeLayout.R3, selected || breathing ? Hi : Dim, HudType.Label, ScopeAlign.Center, selected || breathing);
        return (call && since < HudFlash.OnsetS) || firing;
    }

    private void DrawCountermeasureIcon(ScopeCanvas g, int index, int icon, float x, float y, float scale, ScopeTone tone)
    {
        ArtKind kind = StoreIcons.Pick(icon, out ArtBounds ink, out float width, out float height);
        float size = 12f * scale;
        if (kind != ArtKind.None)
        {
            ArtPlace art = StoreArt.Fit(ink, width, height, x - size / 2f, y - size / 2f, size, size);
            Art[CmArtStart + index] = new ArtSlot(icon, art, tone, 1f, kind == ArtKind.Mask);
        }
        else g.Ring(x, y, 3f * scale, tone);
    }

    private static void DartPodGlyph(ScopeCanvas g, float x, float y, ScopeTone tone, float scale)
    {
        for (int i = -1; i <= 1; i++)
        {
            float centre = x + i * 3.5f * scale;
            float tip = y - (i == 0 ? 5.5f : 3.5f) * scale;
            g.Line(centre, tip, centre, y + 5f * scale, tone);
            g.Line(centre - 1.3f * scale, tip + 2f * scale, centre, tip, tone);
            g.Line(centre, tip, centre + 1.3f * scale, tip + 2f * scale, tone);
        }
    }

    internal static void JamGlyph(ScopeCanvas g, float cx, float cy, ScopeTone tone, float s = 1f)
    {
        g.Line(cx, cy - 1f * s, cx, cy + 6f * s, tone);
        g.Line(cx - 2f * s, cy + 6f * s, cx + 2f * s, cy + 6f * s, tone);
        g.Ring(cx, cy - 2f * s, 1.2f * s, tone, 1f, 1f, tone, 1f);
        g.Arc(cx, cy - 2f * s, 3.5f * s, 55f, 125f, tone); g.Arc(cx, cy - 2f * s, 3.5f * s, 235f, 305f, tone);
        g.Arc(cx, cy - 2f * s, 6f * s, 60f, 120f, tone); g.Arc(cx, cy - 2f * s, 6f * s, 240f, 300f, tone);
    }

    internal static void FlareGlyph(ScopeCanvas g, float cx, float cy, ScopeTone tone, float s = 1f)
    {
        g.Ring(cx, cy + 3f * s, 2f * s, tone, 1f, 1f, tone, 1f);
        g.Line(cx, cy + 1f * s, cx, cy - 6f * s, tone);
        g.Line(cx - 1.2f * s, cy + 1.5f * s, cx - 3.5f * s, cy - 1f * s, tone); g.Line(cx - 3.5f * s, cy - 1f * s, cx - 5f * s, cy - 5f * s, tone);
        g.Line(cx + 1.2f * s, cy + 1.5f * s, cx + 3.5f * s, cy - 1f * s, tone); g.Line(cx + 3.5f * s, cy - 1f * s, cx + 5f * s, cy - 5f * s, tone);
    }

    internal static void ChaffGlyph(ScopeCanvas g, float cx, float cy, ScopeTone tone, float s = 1f)
    {
        for (int k = 0; k < ChaffStrips.Length; k += 3)
        {
            float px = cx + ChaffStrips[k] * s, py = cy + ChaffStrips[k + 1] * s;
            ScopeCanvas.Polar(ChaffStrips[k + 2], 1.4f * s, out float dx, out float dy);
            g.Line(px - dx, py - dy, px + dx, py + dy, tone);
        }
    }

    private static readonly float[] ChaffStrips =
    {
        0f, -4.6f, 70f,   -3.8f, -2.6f, 20f,   3.8f, -2.6f, 150f,   -1.4f, -0.6f, 120f,   1.6f, 0.2f, 40f,
        -4.6f, 1.6f, 100f,   4.6f, 1.8f, 80f,   -2.2f, 4.2f, 160f,   2.4f, 4.4f, 15f,
    };
}

internal sealed partial class StoresHeader
{
    private bool PaintPower(ScopeCanvas g, in BoardRect r)
    {
        float x = r.X, cy = r.Y + ScopeLayout.R1;
        bool jamming = false;
        for (int i = 0; i < d.CmCount; i++) jamming |= d.Cm[i].Chargeable && d.Cm[i].Active;
        float max = d.CapMaxKj > 0f ? d.CapMaxKj : Math.Max(1f, d.CapKj), frac = Math.Min(1f, Math.Max(0f, d.CapKj / max));
        bool low = StoresMath.CapLow(d.CapKj, max);
        float shotAge = now - shotAt;
        bool shot = shotAge >= 0f && shotAge < StoresMath.ShotWordS;

        JamGlyph(g, x + StoresLayout.CapGlyphX, cy, jamming ? Hi : Dim, 1f);
        string figure = ScopeStr.Int((int)Math.Round(d.CapKj));
        g.Text(figure, x + StoresLayout.CapNumX, cy, low ? Amber : jamming ? Hi : Ink, HudType.Value, ScopeAlign.Left, true);
        float unitX = x + StoresLayout.CapNumX + ScopeCanvas.TextW(figure, HudType.Value) + StoresLayout.UnitGap;
        g.Text(MfdStrings.Scope.Kj, unitX, cy, Dim, HudType.Label);

        float bx = Math.Max(x + StoresLayout.CapBarX, unitX + ScopeCanvas.TextW(MfdStrings.Scope.Kj) + 8f), bw = x + r.W - bx, by = Mathf.Round(cy) - StoresLayout.CapBarH / 2f;
        const int cells = StoresLayout.CapCells;
        float pitch = (bw + StoresLayout.CapCellGap) / cells, cw = Mathf.Max(1f, Mathf.Floor(pitch - StoresLayout.CapCellGap));
        int lit = (int)Math.Ceiling(frac * cells - 0.001f), spentTo = shot ? Math.Min(cells, (int)Math.Ceiling(shotFrom * cells - 0.001f)) : 0;
        float fade = shot ? StoresLayout.SpentCellAlpha * (1f - shotAge / StoresMath.ShotWordS) : 0f;
        for (int i = 0; i < cells; i++)
        {
            float cx = Mathf.Round(bx + i * pitch);
            if (i < lit) g.Fill(cx, by, cw, StoresLayout.CapBarH, low ? Amber : jamming && i == lit - 1 ? Hi : Ink);
            else if (i < spentTo) g.Fill(cx, by, cw, StoresLayout.CapBarH, Hi, fade);
            else g.Fill(cx, by, cw, StoresLayout.CapBarH, Faint);
        }
        if (jamming && lit > 0) g.Tri(Mathf.Round(bx + (lit - 1) * pitch) + cw / 2f, cy + StoresLayout.JamMarkDy + (int)(now * 4f) % 2, 0f, 3f, Hi);
        return jamming || shot;
    }
}
