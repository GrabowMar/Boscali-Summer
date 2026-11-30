using System;

namespace BoscaliSummer.Features.Support.Domain.Fronts
{
    internal struct FrontSides
    {
        // Distinct linked payload kinds, 0..3.
        public int BirdsUp;

        public int UplinksLive, UplinksTotal;

        // No longer scored (design §3); kept for the chip "ENEMY JAMMING".
        public bool JamsOpponent;

        public int HeldEnemyNodes;

        public int AnchorsLive;

        public float Trace;

        public int TeamsAfield, HeldBuildings, CampsLive;
    }

    internal static class FrontSuperiority
    {
        public static int Compute(Front front, in FrontSides own, in FrontSides enemy)
        {
            float sum;
            switch (front)
            {
                case Front.Space:
                    sum = SpaceKinds(own, enemy) + SpacePads(own, enemy);
                    break;
                case Front.Cyber:
                    sum = Clamp(50f * (own.HeldEnemyNodes - enemy.HeldEnemyNodes) / 4f, 50f) +
                          Clamp(30f * (own.AnchorsLive - enemy.AnchorsLive) / 4f, 30f) +
                          Clamp(20f * (enemy.Trace - own.Trace), 20f);
                    break;
                default:
                    sum = Clamp(40f * (own.TeamsAfield - enemy.TeamsAfield) / 4f, 40f) +
                          Clamp(40f * (own.HeldBuildings - enemy.HeldBuildings) / 4f, 40f) +
                          Clamp(20f * (own.CampsLive - enemy.CampsLive) / 2f, 20f);
                    break;
            }
            return (int)Math.Round(Clamp(sum, 100f), MidpointRounding.AwayFromZero);
        }

        public static byte Terms(Front front, in FrontSides own, in FrontSides enemy)
        {
            float a, b, c;
            switch (front)
            {
                case Front.Space:
                    a = SpaceKinds(own, enemy); b = SpacePads(own, enemy); c = 0f;
                    break;
                case Front.Cyber:
                    a = Clamp(50f * (own.HeldEnemyNodes - enemy.HeldEnemyNodes) / 4f, 50f);
                    b = Clamp(30f * (own.AnchorsLive - enemy.AnchorsLive) / 4f, 30f);
                    c = Clamp(20f * (enemy.Trace - own.Trace), 20f);
                    break;
                default:
                    a = Clamp(40f * (own.TeamsAfield - enemy.TeamsAfield) / 4f, 40f);
                    b = Clamp(40f * (own.HeldBuildings - enemy.HeldBuildings) / 4f, 40f);
                    c = Clamp(20f * (own.CampsLive - enemy.CampsLive) / 2f, 20f);
                    break;
            }
            return (byte)(Term(a) | (Term(b) << 2) | (Term(c) << 4));
        }

        // Space (design §3): distinct linked payload kinds (0..3) and live pads over the pad cap; CYBER jam no longer counts.
        private static float SpaceKinds(in FrontSides own, in FrontSides enemy) => Clamp(60f * (own.BirdsUp - enemy.BirdsUp) / 3f, 60f);

        private static float SpacePads(in FrontSides own, in FrontSides enemy) =>
            Clamp(40f * (Frac(own.UplinksLive, own.UplinksTotal) - Frac(enemy.UplinksLive, enemy.UplinksTotal)), 40f);

        private static int Term(float v) => v > 0.5f ? 1 : v < -0.5f ? 2 : 0;

        public static float Strength(Front front, in FrontSides s) =>
            front == Front.Space ? s.BirdsUp * 10f + s.UplinksLive :
            front == Front.Cyber ? s.HeldEnemyNodes * 10f + s.AnchorsLive : s.TeamsAfield * 10f + s.HeldBuildings * 3f + s.CampsLive;

        private static float Frac(int live, int total) =>total <= 0 ? 0f : Math.Clamp((float)live / total, 0f, 1f);

        private static float Clamp(float v, float limit) => float.IsNaN(v) ? 0f : Math.Max(-limit, Math.Min(limit, v));

        public static float Power(int s)
        {
            float v = Math.Clamp(s, -100, 100);
            if (v <= -40f) return 0.6f + 0.2f * (v + 100f) / 60f;
            if (v <= 0f) return 0.8f + 0.2f * (v + 40f) / 40f;
            if (v <= 40f) return 1f + 0.25f * v / 40f;
            return 1.25f + 0.25f * (v - 40f) / 60f;
        }

        public static string PowerLine(int s) => PowerWord(s) + " · " + Word(s);

        public static string PowerWord(int s) => "POWER ×" + Power(s).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

        public static string Word(int s) => s >= 60 ? "DOMINANT" : s >= 20 ? "AHEAD" : s > -20 ? "CONTESTED" : s > -60 ? "BEHIND" : "LOST";

        public static bool CounterActive(int s) => s >= 40;
    }
}
