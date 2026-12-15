using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Cockpit.Domain.Menu;
    internal enum MenuFont : byte { Plate, Badge, Row, State, Header, Hint, Title, Group }

    internal static class MenuFonts
    {
        public const float LinePitch = 1.2f;

        public static float Size(MenuFont f)
        {
            switch (f)
            {
                case MenuFont.Plate: return 15f;
                case MenuFont.Badge: return 12.5f;
                case MenuFont.Row: return 16f;
                case MenuFont.State: return 12.5f;
                case MenuFont.Header: return 18f;
                case MenuFont.Group: return 12f;
                default: return 14f;
            }
        }

        public static float Tracking(MenuFont f)
        {
            switch (f)
            {
                case MenuFont.Plate: return 0.05f;
                case MenuFont.Badge: return 0.04f;
                case MenuFont.Row: return 0.03f;
                case MenuFont.State: return 0.03f;
                case MenuFont.Header: return 0.08f;
                case MenuFont.Title: return 0.14f;
                case MenuFont.Group: return 0.16f;
                default: return 0.04f;
            }
        }
    }

    internal interface IMenuMetrics
    {
        float Width(string text, MenuFont font);
    }

    internal readonly struct MenuRect
    {
        public MenuRect(float l, float t, float r, float b) { L = l; T = t; R = r; B = b; }
        public float L { get; }
        public float T { get; }
        public float R { get; }
        public float B { get; }
        public float W => R - L;
        public float H => B - T;
        public bool Contains(float x, float y) => x >= L && x < R && y >= T && y < B;
        public static MenuRect Of(float l, float t, float w, float h) => new MenuRect(l, t, l + w, t + h);
    }

    internal struct DockRow { public int Index; public int Digit; public MenuRect Rect; }

    internal struct DockGroup { public string Text; public MenuRect Rect; }

    internal sealed class DockLayout
    {
        public MenuRect Rect, Header, Footer, ChipUp, ChipDown, RailTrack, RailThumb;
        public int Side, Cap, Offset, Count, CapN, NormalCount;
        public bool Overflow, HasFooter, Empty;

        public float RuleY = -1f;
        public readonly List<DockRow> Rows = new List<DockRow>(12);
        public readonly List<DockGroup> Groups = new List<DockGroup>(6);

        public bool HasBack;
    }

    internal sealed class MenuLayout
    {
        public const float HysteresisDeg = 5f, DeadPx = 44f, LockIn = 0.85f, LockOut = 0.6f;
        public const float RowH = 52f, BackH = 44f, HeaderH = 44f, FooterH = 0f, GroupH = 22f, GroupMargin = 3f, ListPad = 6f;
        public const float DiscHitPx = 46f;
        public const int MaxCap = 9, MinCap = 4;

        public const float SlopPx = 24f;
        public const float DiscSlopPx = 28f;
        public const float RingSlopPx = 70f;

        public readonly int W, H, Count;
        public readonly float SectorDeg;
        public readonly float G, Rho, T, Lg;
        public readonly float Cx, Cy, R, Rd, HubR, Gap, TopMargin, BotMargin, DockW, KeyCapSize;
        public readonly float[] DiscX, DiscY, PlateOne, PlateTwo, Anchor;
        public readonly int[] Side;
        public readonly MenuRect[] Widest, KeyCap;
        public readonly float ExtL, ExtR;

        public readonly MenuRect Action, Hint;
        public readonly float ToastTop;

        private readonly IMenuMetrics metrics;
        private readonly string[] labels;
        private readonly float[] angles;

        private MenuLayout(int w, int h, IReadOnlyList<MenuCategory> cats, IMenuMetrics m)
        {
            W = w; H = h; metrics = m; Count = cats.Count;
            SectorDeg = 180f / Math.Max(1, Count);
            G = h / 1080f;
            Rho = Math.Max(G, 0.72f); T = Math.Max(G, 0.93f); Lg = Math.Max(G, 0.8f);
            R = (float)Math.Round(192f * Rho); Rd = (float)Math.Round(30f * Rho); HubR = (float)Math.Round(50f * Rho);
            Cx = w / 2f;
            Cy = (float)Math.Round(Math.Max(0.47 * h, 140f * G + R + Rd));
            TopMargin = (float)Math.Round(110f * G);
            BotMargin = (float)Math.Round(56f * G);
            DockW = (float)Math.Round(396f * T); Gap = (float)Math.Round(34f * Rho);
            KeyCapSize = (float)Math.Round(20f * T);

            DiscX = new float[Count]; DiscY = new float[Count]; PlateOne = new float[Count]; PlateTwo = new float[Count]; Anchor = new float[Count];
            Side = new int[Count]; Widest = new MenuRect[Count]; KeyCap = new MenuRect[Count];
            labels = new string[Count]; angles = new float[Count];
            float extR = 0f, extL = w;
            float badgeMax = m.Width("MMMMMMMM", MenuFont.Badge) * T;
            for (int i = 0; i < Count; i++)
            {
                labels[i] = cats[i].Label; angles[i] = cats[i].Angle;
                double th = cats[i].Angle * Math.PI / 180.0;
                int side = Math.Sin(th) >= 0 ? 1 : -1;
                float x = (float)Math.Round(Cx + R * Math.Sin(th)), y = (float)Math.Round(Cy - R * Math.Cos(th));
                bool up = Math.Cos(th) >= -1e-9;
                float ph1 = 2f * (float)Math.Round(15f * T), ph2 = 2f * (float)Math.Round(21f * T);
                float pw = (float)Math.Ceiling(Math.Max(m.Width(cats[i].Label, MenuFont.Plate) * T, badgeMax) + 20f * T);
                float pad = (float)Math.Round(8f * Rho);
                float anchor = side > 0 ? x + Rd + pad : x - Rd - pad;
                float pl = side > 0 ? anchor : anchor - pw;
                DiscX[i] = x; DiscY[i] = y; Side[i] = side; PlateOne[i] = ph1; PlateTwo[i] = ph2; Anchor[i] = anchor;
                Widest[i] = MenuRect.Of(pl, y - ph2 / 2f, pw, ph2);
                KeyCap[i] = MenuRect.Of((float)Math.Round(x - side * Rd - KeyCapSize / 2f), (float)Math.Round(y + (up ? -1 : 1) * Rd - KeyCapSize / 2f), KeyCapSize, KeyCapSize);
                if (side > 0) extR = Math.Max(extR, pl + pw); else extL = Math.Min(extL, pl);
            }
            ExtR = extR; ExtL = extL;

            float hintW = Math.Min(w - 48f * T, 640f * T), hintH = 32f * T;
            float hintTop = Math.Min(h - hintH - 16f * G, Cy + R + Rd + 44f * Rho);
            Hint = MenuRect.Of(Cx - hintW / 2f, (float)Math.Round(hintTop), hintW, hintH);
            Action = Hint;
            ToastTop = (float)Math.Round(Math.Max(36f * G, Cy - R - Rd - 74f * Rho));
        }

        public static MenuLayout Compute(int w, int h, IReadOnlyList<MenuCategory> cats, IMenuMetrics m) => new MenuLayout(w, h, cats, m);

        public MenuRect Plate(int i, string badge)
        {
            bool two = badge != null;
            float pw = (float)Math.Ceiling(Math.Max(metrics.Width(labels[i], MenuFont.Plate) * T, two ? metrics.Width(badge, MenuFont.Badge) * T : 0f) + 20f * T);
            float ph = two ? PlateTwo[i] : PlateOne[i];
            float l = Side[i] > 0 ? Anchor[i] : Anchor[i] - pw;
            return MenuRect.Of(l, DiscY[i] - ph / 2f, pw, ph);
        }

        public bool PlateContains(int i, string badge, float x, float y) => Plate(i, badge).Contains(x, y);

        public MenuRect SlotPlate(int i, string label, string state)
        {
            float pw = (float)Math.Ceiling(Math.Max(metrics.Width(label, MenuFont.Plate), metrics.Width(state ?? "", MenuFont.Badge)) * T + 20f * T);
            float l = Side[i] > 0 ? Anchor[i] : Anchor[i] - pw;
            return MenuRect.Of(l, DiscY[i] - PlateTwo[i] / 2f, pw, PlateTwo[i]);
        }

        // A disc only owns the pointer within its own reach, never the whole ring annulus.
        public int DiscAt(float x, float y)
        {
            float reach = DiscHitPx * Rho, best2 = reach * reach;
            int best = -1;
            for (int i = 0; i < Count; i++)
            {
                float dx = x - DiscX[i], dy = y - DiscY[i], d2 = dx * dx + dy * dy;
                if (d2 <= best2) { best2 = d2; best = i; }
            }
            return best;
        }

        // Pinned rows (the emergency shelf) sit at the end of a list and never scroll away.
        public static int PinnedTail(IReadOnlyList<MenuRow> list)
        {
            int n = 0;
            for (int i = list.Count - 1; i >= 0 && list[i].Pinned; i--) n++;
            return n;
        }

        public static bool InTriangle(float px, float py, float ax, float ay, float bx, float by, float cx, float cy)
        {
            float d1 = (px - bx) * (ay - by) - (ax - bx) * (py - by);
            float d2 = (px - cx) * (by - cy) - (bx - cx) * (py - cy);
            float d3 = (px - ax) * (cy - ay) - (cx - ax) * (py - ay);
            bool neg = d1 < 0f || d2 < 0f || d3 < 0f, pos = d1 > 0f || d2 > 0f || d3 > 0f;
            return !(neg && pos);
        }

        public static float AngleOf(float dx, float dy) => (float)(((Math.Atan2(dx, -dy) * 180.0 / Math.PI) + 360.0) % 360.0);

        public static float AngleDiff(float a, float b) => (float)((((a - b + 540.0) % 360.0) + 360.0) % 360.0 - 180.0);

        public int SectorPick(float angle, int current)
        {
            if (current >= 0 && current < angles.Length && Math.Abs(AngleDiff(angle, angles[current])) <= SectorDeg + HysteresisDeg) return current;
            int best = -1; float bd = 999f;
            for (int i = 0; i < Count; i++)
            {
                float d = Math.Abs(AngleDiff(angle, angles[i]));
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        public static int DockSide(MenuCategory c) => c.Angle < 180f ? 1 : -1;

        public float DockX(int side) => side > 0 ? Math.Min(ExtR + Gap, W - 18f - DockW) : Math.Max(ExtL - Gap - DockW, 18f);

        private static int HeadersIn(IReadOnlyList<MenuRow> list, int offset, int cap)
        {
            int n = 0; string last = null;
            for (int i = offset; i < Math.Min(list.Count, offset + cap); i++)
            {
                string g = list[i].Group;
                if (g != null && g != last) n++;
                last = g;
            }
            return n;
        }

        private static bool AnyDanger(IReadOnlyList<MenuRow> list, int offset, int cap)
        {
            for (int i = offset; i < Math.Min(list.Count, offset + cap); i++) if (list[i].Kind == MenuKind.Danger) return true;
            return false;
        }

        public int Cap(IReadOnlyList<MenuRow> list, bool withBack)
        {
            int n = list.Count;
            float avail = H - TopMargin - BotMargin;
            float chrome = (HeaderH + 12f + FooterH) * Lg + 2f + (withBack ? BackH * Lg : 0f) + (AnyDanger(list, 0, n) ? 12f * Lg : 0f);
            int pinned = PinnedTail(list);
            for (int c = MaxCap; c > MinCap; c--)
            {
                int hd = 0;
                int cn = Math.Max(1, c - pinned), nn = n - pinned;
                for (int o = 0; o <= Math.Max(0, nn - cn); o++) hd = Math.Max(hd, HeadersIn(list, o, Math.Min(cn, nn - o)) + (pinned > 0 ? 1 : 0));
                if (chrome + hd * (GroupH + GroupMargin) * Lg + Math.Min(n, c) * RowH * Lg <= avail + 0.5f) return c;
            }
            return Math.Max(MinCap, Math.Min(n, pinned + 1));
        }

        public float PillWidth(MenuRow r)
        {
            if (string.IsNullOrEmpty(r.Pill)) return 0f;
            return (float)Math.Ceiling(metrics.Width(r.Pill, MenuFont.Badge) * T + 14f * T);
        }

        public float RowRightWidth(MenuRow r)
        {
            float w = 0f;
            float pw = PillWidth(r);
            if (pw > 0f) w += pw;
            if (r.Ping != null) w += (w > 0f ? 6f * T : 0f) + 18f * T;
            float tail = r.Kind == MenuKind.Submenu ? 14f * T : r.Kind == MenuKind.Picker ? 14f * T
                : r.Kind == MenuKind.Toggle ? (r.ArmedPip ? 14f * T : r.Checkbox ? 18f * T : 0f) : 0f;
            if (tail > 0f) w += (w > 0f ? 8f * T : 0f) + tail;
            return w;
        }

        public void FillDock(DockLayout d, IReadOnlyList<MenuRow> list, bool withBack, int offset, bool footer, int side, bool empty)
        {
            d.Rows.Clear(); d.Groups.Clear();
            d.Side = side; d.HasFooter = footer && FooterH > 0f; d.Empty = empty; d.HasBack = withBack && !empty; d.RuleY = -1f;
            d.Footer = default; d.ChipUp = default; d.ChipDown = default; d.RailTrack = default; d.RailThumb = default;
            int n = empty ? 0 : list.Count;
            int cap = empty ? MinCap : Cap(list, withBack);
            int pinned = empty ? 0 : PinnedTail(list);
            int normalN = n - pinned;
            int normalCap = Math.Max(1, cap - pinned);
            offset = Math.Max(0, Math.Min(offset, Math.Max(0, normalN - normalCap)));
            int normalK = empty ? 0 : Math.Min(normalN - offset, normalCap);
            d.Cap = cap; d.Offset = offset; d.Count = n; d.Overflow = normalN > normalCap;
            int visK = normalK + pinned;

            int hdrs = empty ? 0 : HeadersIn(list, offset, normalK);
            if (pinned > 0 && list[normalN].Group != null && (normalK == 0 || list[normalN].Group != list[offset + normalK - 1].Group))
                hdrs++;
            bool danger = !empty && (AnyDanger(list, offset, normalK) || AnyDanger(list, normalN, pinned));

            float h = 2f + HeaderH * Lg + 2f * ListPad * Lg + (d.HasFooter ? FooterH * Lg : 0f);
            if (empty) h += 96f * T;
            else h += (withBack ? BackH * Lg : 0f) + hdrs * (GroupH + GroupMargin) * Lg + (danger ? 12f * Lg : 0f) + visK * RowH * Lg;

            float left = DockX(side);
            float maxTop = Math.Max(TopMargin, H - BotMargin - h);
            float top = Math.Max(TopMargin, Math.Min(maxTop, (float)Math.Round(Cy - h * 0.5f)));
            d.Rect = MenuRect.Of(left, top, DockW, h);
            d.Header = MenuRect.Of(left + 1f, top + 1f, DockW - 2f, HeaderH * Lg - 1f);
            float innerL = left + 1f + ListPad * Lg, innerW = DockW - 2f - 2f * ListPad * Lg;
            float y = top + 1f + HeaderH * Lg + ListPad * Lg;
            float listTop = y - ListPad * Lg;
            if (!empty)
            {
                if (withBack) { d.Rows.Add(new DockRow { Index = -2, Rect = MenuRect.Of(innerL, y, innerW, BackH * Lg) }); y += BackH * Lg; }
                string last = null; bool ruled = false;
                for (int step = 0; step < visK; step++)
                {
                    int i = step < normalK ? offset + step : normalN + (step - normalK);
                    string g = list[i].Group;
                    if (g != null && g != last)
                    {
                        d.Groups.Add(new DockGroup { Text = g, Rect = MenuRect.Of(innerL, y, innerW, GroupH * Lg) });
                        y += (GroupH + GroupMargin) * Lg;
                    }
                    last = g;
                    if (list[i].Kind == MenuKind.Danger && !ruled) { d.RuleY = y + 6f * Lg; y += 12f * Lg; ruled = true; }
                    d.Rows.Add(new DockRow { Index = i, Digit = step < 9 ? step + 1 : 0, Rect = MenuRect.Of(innerL, y, innerW, RowH * Lg) });
                    y += RowH * Lg;
                }
            }
            else y += 96f * T;
            float listBottom = y + ListPad * Lg;
            if (d.HasFooter) d.Footer = MenuRect.Of(left + 1f, listBottom, DockW - 2f, FooterH * Lg - 1f);
            if (d.Overflow)
            {
                float cw = 6f * T, ch = 22f * T, cy = top + 1f + 10f * Lg;
                float wUp = metrics.Width("↑" + offset, MenuFont.Badge) * T + cw, wDn = metrics.Width("↓" + Math.Max(0, normalN - offset - normalCap), MenuFont.Badge) * T + cw;
                float right = left + DockW - 1f - 14f * T;
                d.ChipDown = MenuRect.Of(right - wDn, cy, wDn, ch);
                d.ChipUp = MenuRect.Of(right - wDn - wUp, cy, wUp, ch);
                float trackT = listTop + ListPad * Lg, trackH = listBottom - ListPad * Lg - trackT;
                d.RailTrack = MenuRect.Of(left + DockW - 1f - 4f, trackT, 2f, trackH);
                d.RailThumb = MenuRect.Of(left + DockW - 1f - 4f, trackT + trackH * offset / normalN, 2f, trackH * normalCap / normalN);
            }
        }

        public MenuRect PointerDock(DockLayout d)
        {
            float room = d.Side > 0 ? d.Rect.L - ExtR : ExtL - d.Rect.R;
            float m = Math.Max(0f, Math.Min(Gap - 10f * Rho, room)), s = SlopPx * Lg;
            return d.Side > 0 ? new MenuRect(d.Rect.L - m, d.Rect.T - s, d.Rect.R + s, d.Rect.B + s) : new MenuRect(d.Rect.L - s, d.Rect.T - s, d.Rect.R + m, d.Rect.B + s);
        }

        public float HintShift(DockLayout d)
        {
            if (d == null || !(d.Rect.T < Hint.B && d.Rect.B > Hint.T)) return 0f;
            return d.Side > 0 ? Math.Min(0f, d.Rect.L - 12f - Hint.R) : Math.Max(0f, d.Rect.R + 12f - Hint.L);
        }
    }
