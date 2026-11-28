using System;
using static BoscaliSummer.Core.Contracts.Scope.ScopeTone;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;

namespace BoscaliSummer.Features.Hud.Presentation.Scope
{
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
                    tx -= ScopeCanvas.TextW("TRT AUTO", StoresLayout.WordSize);
                    if (tx < lim) trt = false; else g.Text("TRT AUTO", tx, y + ScopeLayout.ShelfY, Dim, StoresLayout.WordSize);
                }
                if (d.Link)
                {
                    float lx = (trt ? tx - StoresLayout.TagGap : right) - ScopeCanvas.TextW("LINK", StoresLayout.WordSize);
                    if (lx >= lim) g.Text("LINK", lx, y + ScopeLayout.ShelfY, Dim, StoresLayout.WordSize);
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
                if (d.Targets <= 0) g.Text("NO TGT", right, r2, Dim, HudType.Label, ScopeAlign.Right);
                else if (!pips || d.Targets > cued) g.Text(ScopeStr.Cat("", d.Targets, " TGT"), right, r2, Hi, HudType.Label, ScopeAlign.Right, true);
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
            if (state == StoreState.Reload) { tn = Put(tail, 0, "RELOAD"); if (!float.IsNaN(s.ReloadLeftS)) tn = Put(tail, tn, ScopeStr.Cat(" ", Math.Max(0f, s.ReloadLeftS), 1, "S")); tailTone = Amber; }
            else if (state == StoreState.Empty) { tn = Put(tail, 0, "EMPTY"); tailTone = Red; }
            else if (inRange) { tn = Put(tail, 0, "IN RNG"); tailTone = Hi; }
            else { tn = cls == StoreClass.Gun ? 0 : Put(tail, Put(tail, 0, ScopeStr.Cat("STA ", s.Slot, " ")), StoresMath.ClassWord(cls)); tailTone = Dim; }
            bool call = tailTone != Dim;
            float tw = tn > 0 ? ScopeCanvas.TextW(tail.Slice(0, tn), StoresLayout.WordSize) : 0f;
            g.FitText(s.Name, x, ny, r.W - (tn > 0 ? StoresLayout.WordGap + tw + (inRange ? 8f : 0f) : 0f), safe ? Dim : Ink, StoresLayout.NameSize, StoresLayout.WordSize, ScopeAlign.Left);
            if (tn > 0) g.Text(tail.Slice(0, tn), right - (inRange ? 4f : 0f), ny, tailTone, StoresLayout.WordSize, ScopeAlign.Right, call);
            if (inRange) g.Box(right - tw - 8f, ny - 9f, tw + 8f, 18f, Hi, flashOn ? 1f : 0.4f);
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
                g.Text(q.Class == StoreClass.Gun ? "G" : ScopeStr.Int(q.Slot), px + StoresLayout.RailTagX(glyph), cy, tone, StoresLayout.WordSize, ScopeAlign.Left, m.Bold, alpha);
                if (m.Bracketed) g.Line(px - 1f, y + ScopeLayout.RuleY, px + pitch - 4f, y + ScopeLayout.RuleY, Hi, 1f, StoresLayout.SelRuleW);
            }
            return x + StoresLayout.RailX + n * pitch;
        }
    }
}
