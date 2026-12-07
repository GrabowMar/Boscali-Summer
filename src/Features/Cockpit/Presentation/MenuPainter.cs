using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain.Menu;

namespace BoscaliSummer.Features.Cockpit.Presentation;
    internal sealed partial class MenuPainter
    {
        public const float CloseSec = 0.09f;
        private const float OpenSec = 0.07f, DockSec = 0.08f, SwapSec = 0.07f;

        private readonly AvQuadBuffer q, qStatic;
        private readonly MenuTextPool text;
        private readonly MenuSpritePool sprites;
        private readonly float[] leaderPts = new float[MenuLeader.MaxPoints * 2];
        private readonly Wrapped emptyWrap = new Wrapped();
        private MenuController c;
        private MenuLayout l;
        private MenuPalette P, D;
        private float H, T;

        private int dockCat = -1;
        private MenuRow dockSub;
        private bool dockWasShown;
        private float dockShownAt, swapAt = -10f;

        public MenuPainter(AvQuadBuffer staticBuffer, AvQuadBuffer motionBuffer, MenuTextPool pool, MenuSpritePool spritePool = null)
        {
            qStatic = staticBuffer;
            q = motionBuffer;
            text = pool;
            sprites = spritePool;
        }

        public void Reset()
        {
            dockWasShown = false;
            dockCat = -1;
            dockSub = null;
            hintValid = false;
            footerValid = false;
            ctxValid = false;
            confirmRow = null;
            confirmLabel = null;
            confirmText = null;
            backFor = backTo = null;
        }

        public bool IsAnimating(MenuController controller, float now)
        {
            if (controller == null) return false;
            if (controller.Hold != null || controller.Denying || controller.Dwell > 0f) return true;
            if (!string.IsNullOrEmpty(controller.ArmedDangerId) || !string.IsNullOrEmpty(controller.FlashId)) return true;
            if (controller.Showing && controller.Toast.Until - now <= 0.27f) return true;
            if (controller.Open && controller.Cat >= 0 && !controller.Wheel)
            {
                if (!dockWasShown || controller.Cat != dockCat || controller.Sub != dockSub) return true;
                if (now - dockShownAt <= DockSec + 0.02f || now - swapAt <= SwapSec + 0.02f) return true;
            }
            return false;
        }

        public void PaintStatic(MenuController controller, MenuLayout layout)
        {
            c = controller; l = layout; H = l.H; T = l.T;
            P = MenuPalette.Get(); D = MenuPalette.Get(true);
            qStatic.Clear();
            if (!c.Open) return;
            if (l.W > 0f && l.H > 0f) AvStrokes.Fill(qStatic, 0f, 0f, l.W, l.H, P.Scrim);
            AvStrokes.Ring(qStatic, l.Cx, H - l.Cy, l.R + l.Rd + 10f * l.Rho, 96, 1f, P.Hair.WithAlpha(0.22f));
            AvStrokes.Ring(qStatic, l.Cx, H - l.Cy, l.R, 96, 1f, P.Hair);
            AvStrokes.Ring(qStatic, l.Cx, H - l.Cy, l.HubR + 10f * l.Rho, 64, 1f, P.Hair.WithAlpha(0.40f));
            for (int i = 0; i < l.Count; i++)
            {
                double th = (c.Model.Categories[i].Angle - l.SectorDeg) * Math.PI / 180.0;
                float sn = (float)Math.Sin(th), cs = (float)Math.Cos(th);
                float r0 = l.R - 6f * l.Rho, r1 = l.R + 6f * l.Rho;
                AvStrokes.Line(qStatic, l.Cx + r0 * sn, H - (l.Cy - r0 * cs), l.Cx + r1 * sn, H - (l.Cy - r1 * cs), 1f, P.Hair);
            }
        }

        public static float OpenProgress(float openedAt, float now) => Ease(Mathf.Clamp01((now - openedAt) / OpenSec));

        private static float Ease(float t) => 1f - (1f - t) * (1f - t) * (1f - t);

        public void Paint(MenuController controller, MenuLayout layout, float now)
        {
            c = controller; l = layout; H = l.H; T = l.T;
            P = MenuPalette.Get(); D = MenuPalette.Get(true);
            q.Clear();
            text.Begin(H);
            if (sprites != null) sprites.Begin(H);
            if (c.Open)
            {
                DockAnimation(now);
                bool wheel = c.Wheel, docked = c.Cat >= 0 && !wheel;
                if (docked) PaintLeaderAndDock(); else dockWasShown = false;
                PaintOrbit();
                if (wheel) PaintWheel(); else PaintRing();
                PaintDwell(wheel ? c.WheelAim : c.Cat);
                PaintHub();
                if (!docked) PaintRootHint();
                if (docked) PaintDock(now);
                PaintPointer();
            }
            if (c.Showing) PaintToast(now);
            text.End();
            if (sprites != null) sprites.End();
        }

        private void Fill(float x, float y, float w, float h, Rgba col) { if (w > 0f && h > 0f) AvStrokes.Fill(q, x, H - y - h, w, h, col); }

        private void Fill(MenuRect r, Rgba col) => Fill(r.L, r.T, r.W, r.H, col);

        private void Frame(MenuRect r, float w, Rgba col)
        {
            Fill(r.L, r.T, r.W, w, col); Fill(r.L, r.B - w, r.W, w, col);
            Fill(r.L, r.T + w, w, r.H - 2f * w, col); Fill(r.R - w, r.T + w, w, r.H - 2f * w, col);
        }

        private void Line(float x0, float y0, float x1, float y1, float w, Rgba col) => AvStrokes.Line(q, x0, H - y0, x1, H - y1, w, col);

        private void Disc(float cx, float cy, float r, Rgba col) => AvStrokes.Ring(q, cx, H - cy, r * 0.5f, 40, r, col);

        private void Ring(float cx, float cy, float r, float w, Rgba col, int segs = 48) => AvStrokes.Ring(q, cx, H - cy, r, segs, w, col);

        private void CornerTicks(MenuRect r, Rgba col)
        {
            float arm = 7f * T, w = 2f;
            Fill(r.L, r.T, arm, w, col); Fill(r.L, r.T, w, arm, col);
            Fill(r.R - arm, r.T, arm, w, col); Fill(r.R - w, r.T, w, arm, col);
            Fill(r.L, r.B - w, arm, w, col); Fill(r.L, r.B - arm, w, arm, col);
            Fill(r.R - arm, r.B - w, arm, w, col); Fill(r.R - w, r.B - arm, w, arm, col);
        }

        private void Glyph(string id, float cx, float cy, float box, Rgba col)
        {
            if (id == null || !MenuIcons.Table.TryGetValue(id, out IconPoly[] polys)) return;
            float k = box / 24f, x0 = cx - box / 2f, y0 = cy - box / 2f, w = MenuIcons.Stroke * k;
            foreach (IconPoly p in polys)
            {
                float[] v = p.Points;
                if (p.Op == IconOp.Ring && v.Length >= 3)
                {
                    AvStrokes.Ring(q, x0 + v[0] * k, H - (y0 + v[1] * k), v[2] * k, 24, w, col);
                    continue;
                }
                if (p.Op == IconOp.Disc && v.Length >= 3)
                {
                    float r = v[2] * k;
                    AvStrokes.Ring(q, x0 + v[0] * k, H - (y0 + v[1] * k), r * 0.5f, 20, r, col);
                    continue;
                }
                if (p.Op == IconOp.Arc && v.Length >= 5)
                {
                    AvStrokes.Arc(q, x0 + v[0] * k, H - (y0 + v[1] * k), v[2] * k, v[3], v[4], 16, w, col);
                    continue;
                }
                int n = v.Length / 2;
                if (n < 2) continue;
                if (p.Op == IconOp.Filled)
                {
                    if (n == 4 && IsAxisAlignedRect(v))
                    {
                        float minX = Math.Min(v[0], v[4]), maxX = Math.Max(v[0], v[4]);
                        float minY = Math.Min(v[1], v[5]), maxY = Math.Max(v[1], v[5]);
                        Fill(x0 + minX * k, y0 + minY * k, (maxX - minX) * k, (maxY - minY) * k, col);
                        continue;
                    }
                    float vx0 = x0 + v[0] * k, vy0 = H - (y0 + v[1] * k);
                    for (int i = 1; i + 1 < n; i++)
                    {
                        float vx1 = x0 + v[2 * i] * k, vy1 = H - (y0 + v[2 * i + 1] * k);
                        float vx2 = x0 + v[2 * (i + 1)] * k, vy2 = H - (y0 + v[2 * (i + 1) + 1] * k);
                        q.Add(vx0, vy0, vx1, vy1, vx2, vy2, vx2, vy2, col, col, col, col);
                    }
                    continue;
                }
                bool closed = p.Op == IconOp.Closed;
                int segs = closed ? n : n - 1;
                for (int i = 0; i < segs; i++)
                {
                    int j = (i + 1) % n;
                    float ax = x0 + v[2 * i] * k, ay = y0 + v[2 * i + 1] * k, bx = x0 + v[2 * j] * k, by = y0 + v[2 * j + 1] * k;
                    float dx = bx - ax, dy = by - ay, len = Mathf.Sqrt(dx * dx + dy * dy);
                    if (len < 0.001f) continue;
                    float ex = dx / len * w * 0.5f, ey = dy / len * w * 0.5f;
                    bool joinA = closed || i > 0, joinB = closed || i < segs - 1;
                    Line(joinA ? ax - ex : ax, joinA ? ay - ey : ay, joinB ? bx + ex : bx, joinB ? by + ey : by, w, col);
                }
            }
        }

        private static bool IsAxisAlignedRect(float[] v) =>
            Math.Abs(v[1] - v[3]) < 0.01f && Math.Abs(v[2] - v[4]) < 0.01f && Math.Abs(v[5] - v[7]) < 0.01f && Math.Abs(v[6] - v[0]) < 0.01f;

        private static Color Col(Rgba c) => MenuPalette.ToColor(c);

        private float DenyK() => c.Denying ? Mathf.Clamp01((c.DenyUntil - c.Now) / MenuController.DenySec) : 0f;

        private static Rgba Mix(Rgba a, Rgba b, float k) => new Rgba(a.R + (b.R - a.R) * k, a.G + (b.G - a.G) * k, a.B + (b.B - a.B) * k, a.A + (b.A - a.A) * k);

        private sealed class Wrapped
        {
            private string text;
            private float width, scale;
            private MenuFont font;
            private bool valid;
            public string Joined = "";
            public int Lines;

            public void Set(string source, float w, IMenuMetrics metrics, MenuFont f, float t)
            {
                if (valid && width == w && scale == t && font == f && string.Equals(text, source)) return;
                var lines = MenuReadoutFit.Wrap(source, w, metrics, f, t);
                Joined = string.Join("\n", lines); Lines = lines.Count;
                text = source; width = w; scale = t; font = f; valid = true;
            }
        }

        private static readonly string[] Digits = { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9" };
        private static readonly string[] Ups = new string[40], Downs = new string[40];

        private static string Chip(string[] cache, char arrow, int n)
        {
            n = Math.Max(0, n);
            if (n >= cache.Length) return arrow + n.ToString();
            return cache[n] ??= arrow + n.ToString();
        }

        private void PaintRing()
        {
            bool dockUp = c.Cat >= 0;
            float deny = DenyK();
            for (int i = 0; i < l.Count; i++)
            {
                MenuCategory cat = c.Model.Categories[i];
                bool sel = i == c.Cat, off = !cat.Available;
                MenuPalette p = (dockUp && !sel) || off ? D : P;
                float x = l.DiscX[i], y = l.DiscY[i], rd = l.Rd;

                Disc(x, y, rd, sel ? P.Hub : p.PlateHi);
                if (sel)
                {
                    Disc(x, y, rd - 3f, P.FocusFill);
                    Ring(x, y, rd + 4f, 5f, P.Glow.WithAlpha(0.12f));
                    Ring(x, y, rd + 8f, 4f, P.Glow.WithAlpha(0.05f));
                }
                if (off) AvStrokes.DashedRing(q, x, H - y, rd, 20, 0.55f, 1.5f, p.Ink2);
                else Ring(x, y, rd, sel ? 2.2f : 1.5f, sel ? P.InkHi : p.Ink);

                float box = rd * 1.15f;
                Glyph(cat.Icon, x, y, box, sel ? P.InkHi : off ? p.Ink2 : p.Ink);

                bool two = sel || cat.BadgeShow;
                MenuRect plate = l.Plate(i, two ? cat.Badge : null);
                Fill(plate, sel ? P.PlateHi : p.Plate);
                Frame(plate, 1f, sel ? P.InkHi : p.Line);
                bool left = l.Side[i] < 0;
                if (sel) Fill(left ? plate.R - 3f : plate.L, plate.T, 3f, plate.H, P.InkHi);

                var align = left ? MenuTextPool.Align.Right : MenuTextPool.Align.Left;
                float padX = 10f * T;
                float lh = 15f * T * MenuFonts.LinePitch, bh = 12.5f * T * MenuFonts.LinePitch;
                Color labelColor = Col(sel ? P.InkHi : off ? p.Ink2 : p.Txt);
                if (two)
                {
                    float top = plate.T + (plate.H - lh - bh) / 2f;
                    text.Draw(cat.Label, MenuFont.Plate, 15f * T, new MenuRect(plate.L + padX, top, plate.R - padX, top + lh), align, labelColor);
                    Rgba badge = cat.BadgeAlert && !sel ? P.Amber : sel ? P.Ink : off ? p.InkDim : p.Ink2;
                    text.Draw(cat.Badge, MenuFont.Badge, 12.5f * T, new MenuRect(plate.L + padX, top + lh, plate.R - padX, top + lh + bh), align, Col(badge));
                }
                else text.Draw(cat.Label, MenuFont.Plate, 15f * T, new MenuRect(plate.L + padX, plate.T, plate.R - padX, plate.B), align, labelColor);

                MenuRect kc = l.KeyCap[i];
                float opacity = dockUp ? (sel ? 0.65f : 0.20f) : 1f;
                Rgba kcInk = sel ? P.InkHi : p.Ink2, kcLine = sel ? P.InkHi : p.Line.WithAlpha(1f);
                if (!dockUp && deny > 0f) { kcInk = Mix(kcInk, P.Amber, deny); kcLine = Mix(kcLine, P.Amber, deny); }
                if (opacity >= 1f) Fill(kc, p.PlateHi);
                Frame(kc, 1f, P.Fade(kcLine, opacity));
                text.Draw(cat.Key, MenuFont.Badge, 12.5f * T, kc, MenuTextPool.Align.Center, Col(P.Fade(kcInk, opacity)));
            }
        }

        private void PaintWheel()
        {
            List<MenuRow> items = c.Items;
            for (int i = 0; i < l.Count; i++)
            {
                int w = c.WheelSlot(i);
                float x = l.DiscX[i], y = l.DiscY[i], rd = l.Rd;
                if (w == MenuController.SlotEmpty) { AvStrokes.DashedRing(q, x, H - y, rd * 0.45f, 8, 0.5f, 1.5f, D.InkDim); continue; }
                MenuRow row = w >= 0 ? items[w] : null;
                bool aim = i == c.WheelAim, blocked = row != null && row.IsBlocked, amber = row != null && (row.Kind == MenuKind.Danger || row.NeedsHold);
                Rgba ink = blocked ? P.InkDim : amber ? P.Red : aim ? P.InkHi : P.Ink;
                Disc(x, y, rd, aim ? P.Hub : P.PlateHi);
                if (aim)
                {
                    Disc(x, y, rd - 3f, amber ? P.DangerFill : P.FocusFill);
                    Ring(x, y, rd + 4f, 5f, (amber ? P.Red : P.Glow).WithAlpha(0.14f));
                }
                Ring(x, y, rd, aim ? 2.2f : 1.5f, ink);
                string icon = w == MenuController.SlotBack ? "back" : w == MenuController.SlotMore ? "station-next" : row.Kind == MenuKind.Danger ? (row.WarnIcon ?? row.Icon) : row.IconNow;
                float iconBox = rd * 1.15f;
                if (row != null && row.NativeIcon is Sprite sp && sp != null && sprites != null)
                    sprites.Draw(sp, MenuRect.Of(x - iconBox / 2f, y - iconBox / 2f, iconBox, iconBox), Col(ink));
                else
                    Glyph(icon, x, y, iconBox, ink);

                string label = w == MenuController.SlotBack ? "BACK" : w == MenuController.SlotMore ? "MORE" : row.Label;
                string state = w == MenuController.SlotBack ? "ONE LEVEL UP" : w == MenuController.SlotMore ? "NEXT PAGE" : row.State;
                MenuRect plate = l.SlotPlate(i, label, state);
                Fill(plate, aim ? (amber ? P.DangerFill : P.PlateHi) : P.Plate);
                Frame(plate, 1f, aim ? ink : P.Line);
                if (aim && amber && c.Hold != null && c.Hold.Row == row) Fill(plate.L + 1f, plate.B - 3f, (plate.W - 2f) * c.Hold.Progress, 2.5f, P.Red);
                var align = l.Side[i] < 0 ? MenuTextPool.Align.Right : MenuTextPool.Align.Left;
                float padX = 10f * T, lh = 15f * T * MenuFonts.LinePitch, bh = 12.5f * T * MenuFonts.LinePitch, top = plate.T + (plate.H - lh - bh) / 2f;
                Rgba stateInk = P.Ink2;
                if (row != null)
                    switch (row.ToneNow)
                    {
                        case MenuTone.Active: stateInk = P.InkHi; break;
                        case MenuTone.Caution: stateInk = P.Amber; break;
                        case MenuTone.Danger: stateInk = P.Red; break;
                    }
                text.Draw(label, MenuFont.Plate, 15f * T, new MenuRect(plate.L + padX, top, plate.R - padX, top + lh), align, Col(blocked ? P.InkDim : amber ? P.Red : aim ? P.InkHi : P.Txt));
                text.Draw(state, MenuFont.Badge, 12.5f * T, new MenuRect(plate.L + padX, top + lh, plate.R - padX, top + lh + bh), align, Col(blocked ? P.InkDim : amber ? P.Amber : stateInk));
            }
        }

        private void PaintDwell(int slot)
        {
            float p = c.Dwell;
            if (p <= 0f || slot < 0 || slot >= l.Count) return;
            float x = l.DiscX[slot], y = l.DiscY[slot], r = l.Rd + 6f;
            Ring(x, y, r, 4f, P.Casing);
            AvStrokes.Arc(q, x, H - y, r, 90f - 360f * p, 90f, 48, 4f, P.InkHi);
        }

        private void PaintOrbit()
        {
            if (c.HoverCategory >= 0) RimArc(c.Model.Categories[c.HoverCategory].Angle, 2f, P.Ink2);
            if (c.Cat >= 0)
            {
                float ang = c.Category.Angle;
                RimArc(ang, 3.5f, P.InkHi);
                double th = ang * Math.PI / 180.0;
                float sn = (float)Math.Sin(th), cs = (float)Math.Cos(th);
                Line(l.Cx + (l.HubR + 12f * l.Rho) * sn, l.Cy - (l.HubR + 12f * l.Rho) * cs,
                     l.Cx + (l.R - l.Rd - 4f * l.Rho) * sn, l.Cy - (l.R - l.Rd - 4f * l.Rho) * cs, 1.5f, P.InkHi.WithAlpha(0.55f));
            }
        }

        private void RimArc(float angle, float width, Rgba col) =>
            AvStrokes.Arc(q, l.Cx, H - l.Cy, l.HubR + 10f * l.Rho, 90f - angle - l.SectorDeg, 90f - angle + l.SectorDeg, 16, width, col);

        private void PaintHub()
        {
            Disc(l.Cx, l.Cy, l.HubR, P.Hub);
            Ring(l.Cx, l.Cy, l.HubR, 1.5f, c.Cat >= 0 ? P.InkHi : P.Ink);
            Ring(l.Cx, l.Cy, l.HubR - 4f * l.Rho, 1f, P.Hair.WithAlpha(0.45f));
            MenuCategory cat = c.Category;
            float lh = 12.5f * T * MenuFonts.LinePitch, box = l.HubR * 0.78f, top = l.Cy - (box + lh) / 2f;
            if (cat == null)
            {
                Glyph("aircraft", l.Cx, top + box / 2f, box, P.InkHi);
                text.Draw(c.Model.AircraftName, MenuFont.Badge, 11.5f * T, MenuRect.Of(l.Cx - l.HubR + 6f * T, top + box, 2f * l.HubR - 12f * T, lh), MenuTextPool.Align.Center, Col(P.Ink2));
                return;
            }
            Glyph(cat.Icon, l.Cx, top + box / 2f, box, P.InkHi);
            text.Draw(cat.Label, MenuFont.Badge, 12.5f * T, MenuRect.Of(l.Cx - l.HubR + 4f * T, top + box, 2f * l.HubR - 8f * T, lh), MenuTextPool.Align.Center, Col(P.InkHi));

            if (cat.Id == "general")
            {
                MenuRow focused = c.FocusedRow;
                string preview = focused != null && !string.IsNullOrEmpty(focused.PreviewNote) ? focused.PreviewNote : cat.HubNote;
                bool warn = focused != null ? focused.PreviewWarn : cat.HubWarn;
                PaintHubPill(preview, warn, l.Cy + l.HubR + 10f * T);
            }
            else if (cat.Id == "support")
            {
                float y = l.Cy + l.HubR + 10f * T;
                if (!string.IsNullOrEmpty(cat.HubNote))
                {
                    PaintHubPill(cat.HubNote, cat.HubWarn, y);
                    y += 26f * T;
                }
                MenuRow focused = c.FocusedRow;
                if (focused != null && !string.IsNullOrEmpty(focused.PreviewNote))
                    PaintHubPill(focused.PreviewNote, focused.PreviewWarn, y);
            }
        }

        private void PaintHubPill(string preview, bool warn, float top)
        {
            if (string.IsNullOrEmpty(preview)) return;
            float pw = Math.Max(130f * T, Math.Min(256f * T, text.Width(preview, MenuFont.Badge) * T + 20f * T));
            float ph = 22f * T;
            MenuRect pr = MenuRect.Of(l.Cx - pw * 0.5f, top, pw, ph);
            Rgba col = warn ? P.Amber : P.InkHi;
            Fill(pr, P.Panel);
            Frame(pr, 1f, col.WithAlpha(0.75f));
            text.Draw(preview, MenuFont.Badge, 11.5f * T, new MenuRect(pr.L + 6f * T, pr.T, pr.R - 6f * T, pr.B), MenuTextPool.Align.Center, Col(col));
        }

        private void PaintRootHint()
        {
            MenuHintParts h = Hint();
            MenuRect r = l.Hint;
            Fill(r, P.Panel); Frame(r, 1f, P.Line);
            CornerTicks(r, P.InkHi);
            float modeW = 92f * T, pad = 10f * T;
            Fill(r.L + modeW, r.T + 6f * T, 1f, r.H - 12f * T, P.Hair);
            text.Draw(h.Mode, MenuFont.Badge, 12.5f * T, MenuRect.Of(r.L + pad, r.T, modeW - 2f * pad, r.H), MenuTextPool.Align.Center, Col(P.InkHi));
            text.Draw(h.Live, MenuFont.Badge, 12.5f * T, MenuRect.Of(r.L + modeW + pad, r.T, r.W - modeW - 2f * pad, r.H), MenuTextPool.Align.Center, Col(P.Txt));
        }

        private MenuHintParts hint;
        private MenuRow hintRow;
        private string hintLabel, hintBlocked, hintVerb, hintKey, hintRefusal, hintArmedId;
        private int hintCat = -1;
        private MenuRow hintSub;
        private MenuMode hintMode;
        private MenuDevice hintDevice;
        private bool hintValid, hintFromPointer, hintHolding, hintLocked, hintRoot, hintNeedsHold;

        private MenuHintParts Hint()
        {
            MenuRow row = c.FocusedRow;
            string label = row?.Label, blocked = row != null && row != MenuRow.BackRow && row.IsBlocked ? row.BlockedText : null;
            bool holding = c.Hold != null, root = c.Cat < 0, needsHold = row != null && row.NeedsHold;
            if (!hintValid || row != hintRow || !ReferenceEquals(label, hintLabel) || !ReferenceEquals(blocked, hintBlocked) || !ReferenceEquals(row?.Verb, hintVerb) ||
                !ReferenceEquals(c.OpenKeyName, hintKey) || c.Mode != hintMode || c.Device != hintDevice || c.FocusFromPointer != hintFromPointer || holding != hintHolding ||
                c.Locked != hintLocked || root != hintRoot || needsHold != hintNeedsHold || c.Cat != hintCat || c.Sub != hintSub ||
                !ReferenceEquals(c.Refusal, hintRefusal) || !ReferenceEquals(c.ArmedDangerId, hintArmedId))
            {
                hint = MenuHint.Parts(c);
                hintRow = row; hintLabel = label; hintBlocked = blocked; hintVerb = row?.Verb; hintKey = c.OpenKeyName; hintMode = c.Mode; hintDevice = c.Device;
                hintFromPointer = c.FocusFromPointer; hintHolding = holding; hintLocked = c.Locked; hintRoot = root; hintNeedsHold = needsHold;
                hintCat = c.Cat; hintSub = c.Sub; hintRefusal = c.Refusal; hintArmedId = c.ArmedDangerId; hintValid = true;
            }
            return hint;
        }

        private void PaintToast(float now)
        {
            MenuToast t = c.Toast;
            float left = Mathf.Clamp01((t.Until - now) / 0.25f);
            float icon = 24f * T, gap = 12f * T;
            float tw = text.Width(t.Text, MenuFont.Row) * T, cw = string.IsNullOrEmpty(t.Context) ? 0f : text.Width(t.Context, MenuFont.Badge) * T;
            float w = 14f * T + icon + gap + tw + (cw > 0f ? gap + 1f + gap + cw : 0f) + 18f * T, h = icon + 16f * T;
            MenuRect r = MenuRect.Of(l.Cx - w / 2f, l.ToastTop, w, h);
            Fill(r, P.Panel.WithAlpha(P.Panel.A * left)); Frame(r, 1f, P.InkHi.WithAlpha(left));
            Fill(r.L, r.T, 3f, r.H, P.InkHi.WithAlpha(left));
            Glyph(t.Icon, r.L + 14f * T + icon / 2f, r.T + h / 2f, icon, P.InkHi.WithAlpha(left));
            float x = r.L + 14f * T + icon + gap;
            text.Draw(t.Text, MenuFont.Row, 16f * T, MenuRect.Of(x, r.T, tw + 2f, h), MenuTextPool.Align.Left, Col(P.InkHi.WithAlpha(left)));
            if (cw > 0f)
            {
                x += tw + gap;
                Fill(x, r.T + 9f * T, 1f, h - 18f * T, P.Line.WithAlpha(left));
                text.Draw(t.Context, MenuFont.Badge, 12.5f * T, MenuRect.Of(x + 1f + gap, r.T, cw + 2f, h), MenuTextPool.Align.Left, Col(P.Ink2.WithAlpha(left)));
            }
        }

        private void PaintPointer()
        {
            if (c.Device != MenuDevice.Pad || c.DockFocus) return;
            float px = c.PtrX, py = c.PtrY, dx = px - l.Cx, dy = py - l.Cy, r = (float)Math.Sqrt(dx * dx + dy * dy);
            if (r > l.HubR + 4f)
            {
                float k = (l.HubR + 3f) / r, x0 = l.Cx + dx * k, y0 = l.Cy + dy * k;
                AvStrokes.DashedLine(q, x0, H - y0, px, H - py, 3f, 4f, 3f, P.Casing);
                AvStrokes.DashedLine(q, x0, H - y0, px, H - py, 3f, 4f, 1f, P.InkHi.WithAlpha(0.6f));
            }
            float u = T;
            for (int pass = 0; pass < 2; pass++)
            {
                Rgba col = pass == 0 ? P.Casing : P.InkHi;
                float w = (pass == 0 ? 4f : 1.8f) * u;
                Line(px - 11f * u, py, px - 4f * u, py, w, col); Line(px + 4f * u, py, px + 11f * u, py, w, col);
                Line(px, py - 11f * u, px, py - 4f * u, w, col); Line(px, py + 4f * u, px, py + 11f * u, w, col);
            }
            Fill(px - 1.2f * u, py - 1.2f * u, 2.4f * u, 2.4f * u, P.InkHi);
        }

        private void PaintLeaderAndDock()
        {
            MenuCategory cat = c.Category;
            int n = MenuLeader.Compute(l, c.Cat, cat, c.Dock, leaderPts);
            for (int i = 0; i + 1 < n; i++) Line(leaderPts[2 * i], leaderPts[2 * i + 1], leaderPts[2 * i + 2], leaderPts[2 * i + 3], 4f, P.Casing);
            for (int i = 0; i + 1 < n; i++) Line(leaderPts[2 * i], leaderPts[2 * i + 1], leaderPts[2 * i + 2], leaderPts[2 * i + 3], 1.5f, P.InkHi);
        }

        private void DockAnimation(float now)
        {
            bool shown = c.Cat >= 0 && !c.Wheel;
            if (shown && !dockWasShown) dockShownAt = now;
            else if (shown && (c.Cat != dockCat || c.Sub != dockSub)) swapAt = now;
            dockWasShown = shown; dockCat = shown ? c.Cat : -1; dockSub = shown ? c.Sub : null;
        }
    }
