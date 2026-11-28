using System;

namespace BoscaliSummer.Features.Wing.Domain.Pure
{
    internal static class StationMapMath
    {
        public struct Spot
        {
            public int Station;
            public float X, Y;
        }

        public static int Spots(int[] pylons, float halfW, float halfH, float minDist, Spot[] into, bool[] withPrev = null)
        {
            if (pylons == null || into == null) return 0;
            int wings = 0, centre = 0;
            for (int s = 0; s < pylons.Length; s++)
            {
                if (Mirrors(withPrev, s)) continue;
                if (pylons[s] >= 2 || Mirrors(withPrev, s + 1)) wings++;
                else centre++;
            }
            int n = 0, k = 0, j = 0;
            for (int s = 0; s < pylons.Length && n < into.Length; s++)
            {
                bool splitPair = Mirrors(withPrev, s + 1);
                if (pylons[s] >= 2 || splitPair)
                {
                    float t = wings == 1 ? 0.5f : k / (float)(wings - 1);
                    k++;
                    float x = halfW * (0.30f + 0.62f * t), y = halfH * (0.02f + 0.26f * t);
                    y = Clear(into, n, x, y, halfH, minDist);
                    if (n + 1 >= into.Length) break;
                    into[n++] = new Spot { Station = s, X = splitPair ? -x : x, Y = y };
                    into[n++] = new Spot { Station = splitPair ? s + 1 : s, X = splitPair ? x : -x, Y = y };
                    if (splitPair) s++;
                }
                else
                {
                    float t = centre == 1 ? 0.5f : j / (float)(centre - 1);
                    j++;
                    float y = Clear(into, n, 0f, halfH * (-0.68f + 1.5f * t), halfH, minDist);
                    into[n++] = new Spot { Station = s, X = 0f, Y = y };
                }
            }
            return n;
        }

        private static bool Mirrors(bool[] withPrev, int s) => withPrev != null && s > 0 && s < withPrev.Length && withPrev[s];

        private static float Clear(Spot[] placed, int count, float x, float y, float halfH, float minDist)
        {
            for (int guard = 0; guard < 64; guard++)
            {
                bool clash = false;
                for (int i = 0; i < count && !clash; i++)
                {
                    float dx = placed[i].X - x, dy = placed[i].Y - y;
                    clash = dx * dx + dy * dy < minDist * minDist;
                }
                if (!clash || y + minDist * 0.5f > halfH) return Math.Min(y, halfH);
                y += minDist * 0.5f;
            }
            return Math.Min(y, halfH);
        }
    }
}
