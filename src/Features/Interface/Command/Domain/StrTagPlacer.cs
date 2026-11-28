namespace BoscaliSummer.Features.Command.Domain
{
    internal struct RectF
    {
        public float X, Y, W, H;

        public RectF(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }

        public bool Overlaps(in RectF o) => X < o.X + o.W && o.X < X + W && Y < o.Y + o.H && o.Y < Y + H;

        public bool Contains(in RectF o) => o.X >= X && o.Y >= Y && o.X + o.W <= X + W && o.Y + o.H <= Y + H;
    }

    internal static class StrTagPlacer
    {
        public const float IconClear = 20f;

        public const int Candidates = 48;

        private const float FarRing = 14f;

        public static RectF Candidate(int index, float ax, float ay, float w, float h)
        {
            float d = IconClear + (index >> 2) * FarRing;
            float x = (index & 1) == 0 ? ax + d : ax - d - w;
            float y = (index & 2) == 0 ? ay + d : ay - d - h;
            return new RectF(x, y, w, h);
        }

        public static void Place(in RectF viewport, float[] ax, float[] ay, float[] w, float[] h, int n, RectF[] placed)
        {
            if (ax == null || ay == null || w == null || h == null || placed == null) return;
            n = System.Math.Min(n, System.Math.Min(System.Math.Min(ax.Length, ay.Length), System.Math.Min(System.Math.Min(w.Length, h.Length), placed.Length)));

            for (int i = 0; i < n; i++)
            {
                if (!float.IsFinite(ax[i]) || !float.IsFinite(ay[i]) || !float.IsFinite(w[i]) || !float.IsFinite(h[i])) { placed[i] = default; continue; }

                bool done = false;
                for (int c = 0; c < Candidates && !done; c++)
                {
                    RectF r = Candidate(c, ax[i], ay[i], w[i], h[i]);
                    if (!viewport.Contains(r) || HitsAnIcon(r, ax, ay, n) || HitsAPlate(r, placed, i)) continue;
                    placed[i] = r;
                    done = true;
                }
                if (!done) placed[i] = Pulled(viewport, Candidate(0, ax[i], ay[i], w[i], h[i]));
            }
        }

        private static bool HitsAnIcon(in RectF r, float[] ax, float[] ay, int n)
        {
            for (int j = 0; j < n; j++)
            {
                var icon = new RectF(ax[j] - IconClear, ay[j] - IconClear, 2f * IconClear, 2f * IconClear);
                if (r.Overlaps(icon)) return true;
            }
            return false;
        }

        private static bool HitsAPlate(in RectF r, RectF[] placed, int count)
        {
            for (int j = 0; j < count; j++)
                if (r.Overlaps(placed[j])) return true;
            return false;
        }

        private static RectF Pulled(in RectF vp, RectF r)
        {
            r.X = System.Math.Max(vp.X, System.Math.Min(r.X, vp.X + vp.W - r.W));
            r.Y = System.Math.Max(vp.Y, System.Math.Min(r.Y, vp.Y + vp.H - r.H));
            return r;
        }
    }
}
