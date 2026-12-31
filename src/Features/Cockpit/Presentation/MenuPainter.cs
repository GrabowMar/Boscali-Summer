using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Presentation;
    internal sealed class MenuPainter
    {
        public const float CloseSec = 0.07f;
        private const float OpenSec = 0.12f;

        private readonly AvQuadBuffer q;
        private readonly MenuTextPool text;
        private readonly MenuSpritePool sprites;
        private readonly Wrapped[] names = new Wrapped[MenuLayout.Slots], states = new Wrapped[MenuLayout.Slots];
        private readonly Wrapped title = new Wrapped(), about = new Wrapped();
        private MenuController c;
        private MenuLayout l;
        private MenuPalette P;
        private float H, T;

        public MenuPainter(AvQuadBuffer motionBuffer, MenuTextPool pool, MenuSpritePool spritePool = null)
        {
            q = motionBuffer;
            text = pool;
            sprites = spritePool;
            for (int i = 0; i < names.Length; i++) { names[i] = new Wrapped(); states[i] = new Wrapped(); }
        }

        public bool IsAnimating(MenuController controller, float now)
        {
            if (controller == null) return false;
            if (controller.Hold != null || controller.Denying) return true;
            if (!string.IsNullOrEmpty(controller.ArmedDangerId) || !string.IsNullOrEmpty(controller.FlashId)) return true;
            return controller.Showing && controller.Toast.Until - now <= 0.27f;
        }

        public static float OpenProgress(float openedAt, float now) => AvMotion.ReducedMotion ? 1f : AvEase.EaseOutCubic(Mathf.Clamp01((now - openedAt) / OpenSec));

        public void Paint(MenuController controller, MenuLayout layout, float now)
        {
            c = controller; l = layout; H = l.H; T = l.Rho;
            P = MenuPalette.Get();
            q.Clear();
            text.Begin(H);
            if (sprites != null) sprites.Begin(H);
            if (c.Open)
            {
                PaintRim();
                if (c.Entered) PaintActions(now); else PaintAreas();
                PaintReading();
            }
            if (c.Showing) PaintToast(now);
            text.End();
            if (sprites != null) sprites.End();
        }

        private void Fill(float x, float y, float w, float h, Rgba col) { if (w > 0f && h > 0f) AvStrokes.Fill(q, x, H - y - h, w, h, col); }

        private void Line(float x0, float y0, float x1, float y1, float w, Rgba col) => AvStrokes.Line(q, x0, H - y0, x1, H - y1, w, col);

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

        private sealed class Wrapped
        {
            private string text;
            private float width, scale;
            private MenuFont font;
            private bool valid;
            public string Joined = "";
            public int Lines;

            public void Set(string source, float w, IMenuMetrics metrics, MenuFont f, float t, int most = 9)
            {
                if (valid && width == w && scale == t && font == f && string.Equals(text, source)) return;
                var lines = MenuReadoutFit.Wrap(source, w, metrics, f, t);
                if (lines.Count > most) { lines[most - 1] = string.Join(" ", lines.GetRange(most - 1, lines.Count - most + 1)); lines.RemoveRange(most, lines.Count - most); }
                Joined = string.Join("\n", lines); Lines = lines.Count;
                text = source; width = w; scale = t; font = f; valid = true;
            }
        }

        private static readonly string[] Digits = { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9" };

        private float LineOf(MenuFont font) => MenuFonts.Size(font) * T * MenuFonts.LinePitch;

        // Screen degrees: 0 up, clockwise.
        private void Arc(float r, float from, float to, float w, Rgba col)
        {
            if (to - from > 0.1f) AvStrokes.Arc(q, l.Cx, H - l.Cy, r * T, 90f - from, 90f - to, Mathf.Max(2, Mathf.CeilToInt((to - from) / 4f)), w * T, col, 0.8f);
        }

        private void Tick(float deg, float r0, float r1, float w, Rgba col)
        {
            float a = deg * Mathf.Deg2Rad, x = Mathf.Sin(a) * T, y = Mathf.Cos(a) * T;
            AvStrokes.Line(q, l.Cx + x * r0, H - l.Cy + y * r0, l.Cx + x * r1, H - l.Cy + y * r1, w * T, col, 0.8f);
        }

        // The compass tape bent into a circle.
        private void PaintRim()
        {
            Arc(MenuLayout.Ring, 0f, 360f, 1.5f, P.Ink.WithAlpha(0.8f));
            int n = c.Entered ? MenuLayout.Slots : l.Count;
            for (int i = 0; i < n * 4; i++)
                if (i % 4 != 0) Tick(360f * i / (n * 4), MenuLayout.Ring, MenuLayout.Ring + 5f, 1.5f, P.Ink.WithAlpha(0.45f));
        }

        // What is aimed at: a white bar inside the ring, as on the fuel gauge, and the compass's pointer under it. While something runs up, the bar fills.
        private void PaintAim(float deg, float wide, Rgba tone, float fill, bool broken)
        {
            const float r = MenuLayout.Ring - 9f;
            float from = deg - wide * 0.5f + 1.5f, to = deg + wide * 0.5f - 1.5f;
            if (broken) for (float a = from; a < to; a += 6f) Arc(r, a, Mathf.Min(to, a + 3f), 3f, tone);
            else
            {
                Arc(r, from, to, 8f, tone.WithAlpha(fill < 1f ? 0.25f : 1f));
                if (fill < 1f) Arc(r, from, Mathf.Lerp(from, to, fill), 8f, tone);
            }
            Tick(from, r - 7f, MenuLayout.Ring + 9f, 2f, tone);
            Tick(to, r - 7f, MenuLayout.Ring + 9f, 2f, tone);
        }

        // One choice: its sign outside the ring, its words further out, its number key inside like the hour of a clock.
        private void PaintPlace(int i, float deg, string icon, Sprite native, string ping, string name, string state, string key, bool aim, Rgba ink, Rgba signInk, Rgba stateInk)
        {
            float a = deg * Mathf.Deg2Rad, sx = Mathf.Sin(a), up = Mathf.Cos(a), t = T, box = (aim ? 38f : 32f) * t, room = MenuLayout.WordW * t;
            Tick(deg, MenuLayout.Ring, MenuLayout.Ring + 10f, 2f, ink);
            float x = l.Cx + sx * MenuLayout.Signs * t, y = l.Cy - up * MenuLayout.Signs * t;
            if (native != null && sprites != null) sprites.Draw(native, MenuRect.Of(x - box * 0.5f, y - box * 0.5f, box, box), Col(signInk));
            else Glyph(icon, x, y, box, signInk);
            if (ping != null) Glyph(ping, x + box * 0.55f, y - box * 0.5f, 16f * t, stateInk);

            Wrapped first = names[i], second = states[i];
            first.Set(name ?? "", room, text, MenuFont.Row, t, 2);
            second.Set(state ?? "", room, text, MenuFont.State, t, 1);
            float h1 = first.Lines * LineOf(MenuFont.Row), h2 = string.IsNullOrEmpty(state) ? 0f : LineOf(MenuFont.State), high = h1 + h2;
            int side = sx > 0.2f ? 1 : sx < -0.2f ? -1 : 0;
            float wx = side == 0 ? l.Cx : x + side * 28f * t, wy = l.Cy - up * MenuLayout.Words * t;
            float left = side == 0 ? wx - room * 0.5f : side > 0 ? wx : wx - room, top = side != 0 ? wy - high * 0.5f : up > 0f ? wy - high : wy;
            MenuTextPool.Align align = side > 0 ? MenuTextPool.Align.Left : side < 0 ? MenuTextPool.Align.Right : MenuTextPool.Align.Center;
            text.Draw(first.Joined, MenuFont.Row, t, MenuRect.Of(left, top, room, h1), align, Col(ink));
            if (h2 > 0f) text.Draw(second.Joined, MenuFont.State, t, MenuRect.Of(left, top + h1, room, h2), align, Col(stateInk));

            // A gamepad has no number keys.
            if (c.Device == MenuDevice.Pad || key == null) return;
            const float d = MenuLayout.Ring - 28f;
            text.Draw(key, MenuFont.Badge, t, MenuRect.Of(l.Cx + (sx * d - 14f) * t, l.Cy - (up * d + 14f) * t, 28f * t, 28f * t), MenuTextPool.Align.Center, Col(aim ? P.InkHi : P.Ink2));
        }

        private void PaintAreas()
        {
            for (int i = 0; i < l.Count; i++)
            {
                MenuCategory cat = c.Model.Categories[i];
                bool aim = i == c.Cat, off = !cat.Available;
                if (aim) PaintAim(l.Angle(i), l.SectorDeg, c.Denying ? P.Amber : off ? P.InkDim : P.InkHi, 1f, off);
                Rgba ink = off ? P.InkDim : aim ? P.InkHi : P.Txt;
                PaintPlace(i, l.Angle(i), cat.Icon, null, cat.BadgeAlert ? "ping-help" : null, cat.Label, cat.Badge, cat.Key, aim, ink, ink, cat.BadgeAlert ? P.Amber : P.Ink2);
            }
        }

        private void PaintActions(float now)
        {
            string group = null;
            for (int i = 0; i < MenuLayout.Slots; i++)
            {
                int at = c.Slot(i);
                float deg = i * MenuLayout.SlotDeg;
                // A longer stroke where another group begins.
                string g = at >= 0 ? c.Items[at].Group : null;
                if (i > 0 && at != MenuController.SlotEmpty && g != group) Tick(deg - MenuLayout.SlotDeg * 0.5f, MenuLayout.Ring - 4f, MenuLayout.Ring + 22f, 2f, P.Ink);
                group = g;
                if (at == MenuController.SlotEmpty) continue;
                bool aim = i == c.Aim;
                if (at < 0)
                {
                    bool back = at == MenuController.SlotBack;
                    if (aim) PaintAim(deg, MenuLayout.SlotDeg, P.InkHi, 1f, false);
                    PaintPlace(i, deg, back ? "back" : "station-next", null, null, back ? MfdStrings.Hud.Back : MfdStrings.Hud.More, back ? null : Pages(c.Page, c.Pages), Digits[(i + 1) % 10],
                        aim, aim ? P.InkHi : P.Ink2, aim ? P.InkHi : P.Ink2, P.Ink2);
                    continue;
                }

                MenuRow row = c.Items[at];
                bool off = row.IsBlocked, danger = !off && (row.Kind == MenuKind.Danger || row.NeedsHold), armed = c.IsDangerArmed(row), holding = c.Hold != null && c.Hold.Row == row;
                bool on = !off && (row.IsOn || row.Selected || row.ToneNow == MenuTone.Active);
                if (aim)
                {
                    Rgba tone = c.Denying ? P.Amber : off ? P.InkDim : danger ? P.Red : P.InkHi;
                    if (armed) tone = tone.WithAlpha(AvMotion.ReducedMotion ? 1f : 0.7f + 0.3f * Mathf.Sin(now * 14f));
                    PaintAim(deg, MenuLayout.SlotDeg, tone, holding ? c.Hold.Progress : 1f, off);
                }
                // Switched on: its stretch of the ring is lit. What was just done is lit twice.
                if (on) Arc(MenuLayout.Ring + 3f, deg - 11f, deg + 11f, 5f, row.ArmedPip ? P.Amber : P.Ink);
                if (c.FlashId == row.Id) Arc(MenuLayout.Ring - 20f, deg - 16f, deg + 16f, 3f, P.InkHi);
                Rgba ink = off ? P.InkDim : danger ? P.RedText : aim ? P.InkHi : P.Txt;
                string label = row.Kind == MenuKind.Submenu ? row.MoreLabel : row.Label;
                PaintPlace(i, deg, row.Kind == MenuKind.Danger ? row.WarnIcon ?? row.Icon : row.IconNow, row.NativeIcon is Sprite sp && sp != null ? sp : null, c.Sub == null ? row.Ping : null, label, Second(row, aim),
                    Digits[(i + 1) % 10], aim, ink, off ? P.InkDim : danger ? P.Red : ink, off ? P.InkDim : row.ToneNow == MenuTone.Caution ? P.Amber : row.ToneNow == MenuTone.Danger ? P.RedText : aim ? P.InkHi : P.Ink);
            }
        }

        private static readonly string[,] pages = new string[12, 12];

        private static string Pages(int page, int of) =>
            page < 12 && of < 12 ? pages[page, of] ??= page + 1 + "/" + of : page + 1 + "/" + of;

        // The one word under a name: its tag, or else its state where that is short. The reading in the middle says the rest.
        private string Second(MenuRow row, bool aim)
        {
            if (!string.IsNullOrEmpty(row.Pill)) return row.Pill;
            // Why it is dim, where that is short.
            if (row.IsBlocked && !aim) return !string.IsNullOrEmpty(row.BlockedText) && text.Width(row.BlockedText, MenuFont.State) <= MenuLayout.WordW ? row.BlockedText : null;
            if (string.IsNullOrEmpty(row.State)) return null;
            // What the row that led here already said is noise on every one of its children.
            if (c.Sub != null && row.State == c.Sub.State) return null;
            return text.Width(row.State, MenuFont.State) <= MenuLayout.WordW ? row.State : null;
        }

        // The open middle says what is aimed at and what it does; with nothing in hand where you are and how to go on.
        private void PaintReading()
        {
            float room = MenuLayout.Hub * 1.72f * T;
            string over = "", name, words;
            bool warn = false, danger = false;
            MenuRow row = c.FocusedRow;
            MenuCategory cat = c.Category;
            if (cat == null) { name = ""; words = MenuHint.Help(c); }
            else if (!c.Entered)
            {
                name = cat.Label;
                warn = !cat.Available;
                words = warn ? cat.EmptyBody : cat.Context;
            }
            else if (row == null || row == MenuRow.BackRow)
            {
                over = c.Sub != null ? cat.Label : "";
                name = MenuHint.Title(c);
                words = MenuHint.About(c, out warn, out danger);
                if (words.Length == 0) words = MenuHint.Context(c);
            }
            else
            {
                over = row.Group ?? MenuHint.Title(c);
                name = row.Label;
                words = MenuHint.About(c, out warn, out danger);
            }
            if (string.Equals(over, name, StringComparison.OrdinalIgnoreCase)) over = "";
            if (string.Equals(words, name, StringComparison.OrdinalIgnoreCase)) words = "";

            MenuFont big = text.Width(name, MenuFont.Header) * T <= room ? MenuFont.Header : MenuFont.Row;
            title.Set(name, room, text, big, T, 2);
            about.Set(words ?? "", room, text, MenuFont.State, T, 3);
            float h0 = over.Length > 0 ? LineOf(MenuFont.State) : 0f, h1 = name.Length > 0 ? title.Lines * LineOf(big) : 0f, h2 = string.IsNullOrEmpty(words) ? 0f : about.Lines * LineOf(MenuFont.State);
            float gap = h1 > 0f && h2 > 0f ? 14f * T : 0f, left = l.Cx - room * 0.5f, y = l.Cy - (h0 + h1 + gap + h2) * 0.5f;
            Rgba tone = danger ? P.RedText : warn ? P.Amber : P.InkHi;
            if (h0 > 0f) text.Draw(over, MenuFont.State, T, MenuRect.Of(left, y, room, h0), MenuTextPool.Align.Center, Col(P.Ink2));
            if (h1 > 0f) text.Draw(title.Joined, big, T, MenuRect.Of(left, y + h0, room, h1), MenuTextPool.Align.Center, Col(P.InkHi));
            if (gap > 0f)
            {
                float half = Mathf.Min(room * 0.5f, Widest(title.Joined, big) * 0.5f), ly = y + h0 + h1 + 5f * T;
                Line(l.Cx - half, ly, l.Cx + half, ly, 2f * T, tone.WithAlpha(0.9f));
            }
            if (h2 > 0f) text.Draw(about.Joined, MenuFont.State, T, MenuRect.Of(left, y + h0 + h1 + gap, room, h2), MenuTextPool.Align.Center, Col(warn || danger ? tone : P.Txt));

            // The way back is always the same button.
            text.Draw(BackHint(), MenuFont.Badge, T, MenuRect.Of(left, l.Cy + 98f * T, room, 24f * T), MenuTextPool.Align.Center, Col(P.Ink2));
        }

        private string hintGlyph, hintWord, hint;

        private string BackHint()
        {
            // On the first ring the same button closes the menu.
            string glyph = MenuHint.BackGlyph(c), word = c.Entered ? MfdStrings.Hud.Back : MfdStrings.Glass.Close;
            if (!ReferenceEquals(glyph, hintGlyph) || !ReferenceEquals(word, hintWord)) { hintGlyph = glyph; hintWord = word; hint = glyph + " \u00b7 " + word; }
            return hint;
        }

        private float Widest(string lines, MenuFont font)
        {
            int cut = lines.IndexOf('\n');
            return (cut < 0 ? text.Width(lines, font) : Mathf.Max(text.Width(lines.Substring(0, cut), font), text.Width(lines.Substring(cut + 1), font))) * T;
        }

        // What was done, on a line of its own like a reading of the gauges.
        private void PaintToast(float now)
        {
            MenuToast t = c.Toast;
            float left = Mathf.Clamp01((t.Until - now) / 0.25f), icon = 24f * T, gap = 10f * T, wide = icon + gap + text.Width(t.Text, MenuFont.Row) * T, x = l.Cx - wide * 0.5f, y = l.ToastTop;
            Glyph(t.Icon, x + icon * 0.5f, y + icon * 0.5f, icon, P.InkHi.WithAlpha(left));
            text.Draw(t.Text, MenuFont.Row, T, MenuRect.Of(x + icon + gap, y, wide, icon), MenuTextPool.Align.Left, Col(P.InkHi.WithAlpha(left)));
            Line(x, y + icon + 7f * T, x + wide, y + icon + 7f * T, 2f * T, P.Ink.WithAlpha(left));
        }
    }
