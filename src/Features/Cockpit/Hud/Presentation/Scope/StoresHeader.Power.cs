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
            g.Text(figure, x + StoresLayout.CapNumX, cy, low ? Amber : jamming ? Hi : Ink, HudType.Value, ScopeAlign.Left, true, jamming ? 0.85f + 0.15f * ScopeCanvas.Pulse(now, 1.2f) : 1f);
            float unitX = x + StoresLayout.CapNumX + ScopeCanvas.TextW(figure, HudType.Value) + StoresLayout.UnitGap;
            g.Text("kJ", unitX, cy, Dim, HudType.Label);

            float bx = Math.Max(x + StoresLayout.CapBarX, unitX + ScopeCanvas.TextW("kJ") + 8f), bw = x + r.W - bx, by = Mathf.Round(cy) - StoresLayout.CapBarH / 2f;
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
}
