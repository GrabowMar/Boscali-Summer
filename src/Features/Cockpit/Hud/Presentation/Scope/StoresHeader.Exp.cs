using System;
using UnityEngine;
using static BoscaliSummer.Core.Contracts.Scope.ScopeTone;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;

namespace BoscaliSummer.Features.Hud.Presentation.Scope
{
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
            bool selected = c.Selected, jammer = c.Chargeable;
            bool call = StoresMath.Called(c, d.Call), firing = !jammer && i < cmUntil.Length && now < cmUntil[i];
            bool empty = !jammer && c.Ammo <= 0, hot = selected || call;
            float mid = tx + (tw - StoresLayout.TileSelInset) / 2f, cy = y + StoresLayout.TileIconY, ny = y + StoresLayout.TileNumY, gx = mid;
            if (call) g.Box(tx - StoresLayout.TileCallPad, y + StoresLayout.TileCallTop, tw - 3f * StoresLayout.TileCallPad, StoresLayout.TileCallH, Hi, flashOn ? 1f : 0.4f);
            if (selected) g.Line(tx, y + ScopeLayout.RuleY, tx + tw - StoresLayout.TileSelInset, y + ScopeLayout.RuleY, Hi, 1f, StoresLayout.SelRuleW);

            ScopeTone glyph = empty ? Faint : hot ? Hi : Dim;
            float gs = tw < 60f ? StoresLayout.TileGlyphTight : StoresLayout.TileGlyphScale, nw = tw - StoresLayout.TileSelInset - 2f;
            bool breathing = false;
            if (jammer)
            {
                JamGlyph(g, gx, cy, glyph, gs);
                breathing = c.Active;
                bool full = c.Charge >= 0.98f;
                ScopeTone tone = breathing ? Hi : full ? Ink : Dim;
                g.FitText(ScopeStr.Cat("", (int)Math.Round(Math.Max(0f, Math.Min(1f, c.Charge)) * 100f), "%"), mid, ny, nw, tone, HudType.Emphasis, HudType.Label, ScopeAlign.Center, true, breathing ? 0.85f + 0.15f * ScopeCanvas.Pulse(now, 1.2f) : 1f);
            }
            else
            {
                if (c.Tag == "IR") FlareGlyph(g, gx, cy, glyph, gs);
                else if (c.Tag == "RDR") ChaffGlyph(g, gx, cy, glyph, gs);
                else if (c.Tag == "AEG") DartPodGlyph(g, gx, cy, glyph, gs);
                else DrawCountermeasureIcon(g, i, c.Icon, gx, cy, gs, glyph);
                ScopeTone tone = firing ? Hi : StoresMath.CountTone(HudCm.Level(c), selected);
                g.FitText(ScopeStr.Int(c.Ammo), mid, ny, nw, tone, HudType.Emphasis, HudType.Label, ScopeAlign.Center, true);
            }

            string name = jammer ? (c.Active ? "ON" : "JAM") : c.Tag == "AEG" ? "AEGIS" : HudCm.Word(c);
            if (firing) g.Text(ScopeStr.Cat("-", cmFired[i]), mid, y + ScopeLayout.R3, Hi, HudType.Label, ScopeAlign.Center, true);
            else g.Text(name, mid, y + ScopeLayout.R3, hot || breathing ? Hi : Dim, HudType.Label, ScopeAlign.Center, hot || breathing);
            return call || firing || breathing;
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
}
