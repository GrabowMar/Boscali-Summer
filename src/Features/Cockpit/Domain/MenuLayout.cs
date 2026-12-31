using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Cockpit.Domain;
    internal enum MenuFont : byte { Plate, Badge, Row, State, Header, Hint, Title, Group }

    internal static class MenuFonts
    {
        public const float LinePitch = 1.2f;

        public static float Size(MenuFont f) => f == MenuFont.Header ? 28f : f == MenuFont.Row ? 20f : 18f;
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

    /// <summary>Where things stand: a hairline ring with the signs and words outside it and the reading in its open middle.</summary>
    internal sealed class MenuLayout
    {
        /// <summary>The actions of an area have fixed places, so a hand learns them: ten, clockwise from the top, the last one the way back.</summary>
        public const int Slots = 10;
        public const float SlotDeg = 360f / Slots, HysteresisDeg = 6f, DeadPx = 40f;

        /// <summary>The ring, the middle of the signs, where words begin, and the round room for the reading.</summary>
        public const float Ring = 190f, Signs = 226f, Words = 252f, Hub = 142f, WordW = 230f;

        public readonly int W, H, Count;
        public readonly float SectorDeg, Rho, Cx, Cy, ToastTop;
        private readonly float[] angles;

        private MenuLayout(int w, int h, IReadOnlyList<MenuCategory> cats)
        {
            W = w; H = h; Count = cats.Count;
            SectorDeg = 360f / Math.Max(1, Count);
            // Words stay at 14 px or more on a small screen.
            Rho = Math.Max(h / 1080f, 0.78f);
            angles = new float[Count];
            for (int i = 0; i < Count; i++) angles[i] = cats[i].Angle;
            Cx = w / 2f; Cy = h / 2f;
            ToastTop = (float)Math.Round(Cy + 340f * Rho);
        }

        public static MenuLayout Compute(int w, int h, IReadOnlyList<MenuCategory> cats) => new MenuLayout(w, h, cats);

        public float Angle(int i) => angles[i];

        // Pinned rows (the emergency shelf) sit at the end of a list and stand on every page.
        public static int PinnedTail(IReadOnlyList<MenuRow> list)
        {
            int n = 0;
            for (int i = list.Count - 1; i >= 0 && list[i].Pinned; i--) n++;
            return n;
        }

        public static float AngleOf(float dx, float dy) => (float)(((Math.Atan2(dx, -dy) * 180.0 / Math.PI) + 360.0) % 360.0);

        public static float AngleDiff(float a, float b) => (float)((((a - b + 540.0) % 360.0) + 360.0) % 360.0 - 180.0);

        /// <summary>The area in this direction. The one aimed at holds on a little past its edge.</summary>
        public int SectorPick(float angle, int current)
        {
            if (current >= 0 && current < Count && Math.Abs(AngleDiff(angle, angles[current])) <= SectorDeg * 0.5f + HysteresisDeg) return current;
            int best = -1; float bd = 999f;
            for (int i = 0; i < Count; i++)
            {
                float d = Math.Abs(AngleDiff(angle, angles[i]));
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        /// <summary>The same among the places of the actions.</summary>
        public static int SlotPick(float angle, int current) =>
            current >= 0 && Math.Abs(AngleDiff(angle, current * SlotDeg)) <= SlotDeg * 0.5f + HysteresisDeg ? current : (int)Math.Round(angle / SlotDeg) % Slots;
    }
