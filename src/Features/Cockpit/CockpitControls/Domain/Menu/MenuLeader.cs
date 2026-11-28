using System;

namespace BoscaliSummer.Features.CockpitControls.Domain.Menu
{
    internal static class MenuLeader
    {
        public const int MaxPoints = 6;

        public static int Compute(MenuLayout l, int cat, MenuCategory c, DockLayout dock, float[] pts)
        {
            float t = l.T, rho = l.Rho;
            int side = MenuLayout.DockSide(c);
            float x = l.DiscX[cat], y = l.DiscY[cat];
            MenuRect plate = l.Plate(cat, c.Badge);
            float yAtt = Math.Max(dock.Rect.T + 6f * t, Math.Min(dock.Rect.B - 6f * t, y));
            float xe = side > 0 ? dock.Rect.L : dock.Rect.R;
            float xp = side > 0 ? plate.R : plate.L;
            float exitY = Math.Max(y - plate.H / 2f + 4f * t, Math.Min(y + plate.H / 2f - 4f * t, yAtt));
            float dy = Math.Abs(yAtt - exitY), stub = 16f * rho;
            int n = 0;
            n = Add(pts, n, l.Cx, l.Cy);
            n = Add(pts, n, x, y);
            n = Add(pts, n, xp, exitY);
            if (dy > 0.5f)
            {
                float x1 = xp + side * stub, x2 = xe - side * stub, dxj = Math.Min(dy, Math.Max(0f, Math.Abs(x2 - x1)));
                n = Add(pts, n, x1, exitY);
                n = Add(pts, n, x1 + side * dxj, yAtt);
            }
            return Add(pts, n, xe, yAtt);
        }

        private static int Add(float[] pts, int n, float x, float y) { pts[n * 2] = x; pts[n * 2 + 1] = y; return n + 1; }
    }
}
