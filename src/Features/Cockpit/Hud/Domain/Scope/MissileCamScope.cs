using System;

namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal enum CamMode : byte { DataLink, Locked, Search, Blind, Lost }

    internal struct MissileCamScope
    {
        public int Index, Count;
        public string Weapon, Full, Seeker, Target, Next;
        public CamMode Mode;
        public bool HasTarget, HasLast;

        public float ErrXDeg, ErrYDeg, ConeDeg;

        public float PitchDeg, RollDeg, HeadingDeg;
        public float RangeM, ClosureMps, TtiS;

        public float TapeTopM, ActiveAtM;
        public bool ActivePassed;
        public ShotPhase Phase;

        public float BurnLeftS, BurnTotalS;

        public int PathCount;
        public float[] PathD, PathA;
        public float NowD, NowA;
        public bool HasTargetPlace;
        public float TargetD, TargetA;

        public bool Lost;
        public float LostS;
        public ShotState Result;
    }

    internal static class MissileCamMath
    {
        public const float LostSeconds = 3.2f;

        public const float PxPerDeg = 3.3f;

        public static CamMode ModeOf(bool arh, bool everPitbull, bool locked, bool hasTarget)
        {
            if (!hasTarget) return CamMode.Blind;
            if (locked) return CamMode.Locked;
            if (arh) return everPitbull ? CamMode.Blind : CamMode.DataLink;
            return CamMode.Search;
        }

        public static string ModeWord(CamMode mode, bool hadTarget)
        {
            switch (mode)
            {
                case CamMode.DataLink: return "DLINK";
                case CamMode.Locked: return "LOCKED";
                case CamMode.Search: return "SEARCH";
                case CamMode.Blind: return hadTarget ? "BLIND" : "NO TGT";
                default: return "LOST";
            }
        }

        public static bool Caution(CamMode mode, bool hadTarget) => hadTarget && (mode == CamMode.Blind || mode == CamMode.Search);

        public static string ResultWord(ShotState result) =>
            result == ShotState.Hit ? "HIT" : result == ShotState.Miss ? "MISS" : result == ShotState.Defeated ? "DEFEATED" : "LOST";

        public static float TapeStep(float topM, float unitM)
        {
            float step = unitM * 0.1f;
            for (int i = 0; topM / step > 14f && i < 15; i++) step *= i % 3 == 1 ? 2.5f : 2f;
            return step;
        }

        public static float OffBoresight(float exDeg, float eyDeg) => (float)Math.Sqrt(exDeg * exDeg + eyDeg * eyDeg);

        public static void Error(float x, float y, float z, out float exDeg, out float eyDeg)
        {
            exDeg = (float)(Math.Atan2(x, z) * 180.0 / Math.PI);
            eyDeg = (float)(-Math.Atan2(y, Math.Sqrt(x * x + z * z)) * 180.0 / Math.PI);
        }

        public static float Strength(CamMode mode, float offDeg, float coneDeg)
        {
            if (mode != CamMode.Locked) return 0f;
            if (coneDeg <= 0f) return 1f;
            float v = 1f - offDeg / (coneDeg * 1.15f);
            return v < 0.15f ? 0.15f : v > 1f ? 1f : v;
        }

        public static float TapeFrac(float rangeM, float topM) => topM <= 1f || !(rangeM > 0f) ? 0f : rangeM >= topM ? 1f : rangeM / topM;

        public static int ChainIndex(ShotPhase phase) => phase == ShotPhase.Fall ? -1 : (int)phase;

        public static float BoxHalf(float rangeM) => !(rangeM > 0f) ? 16f : Math.Max(16f, Math.Min(60f, 36000f / rangeM) + 9f);

        public static bool ClipLine(ref float x0, ref float y0, ref float x1, ref float y1, float xMin, float yMin, float xMax, float yMax)
        {
            float dx = x1 - x0, dy = y1 - y0, t0 = 0f, t1 = 1f;
            if (!ClipEdge(-dx, x0 - xMin, ref t0, ref t1) || !ClipEdge(dx, xMax - x0, ref t0, ref t1) ||
                !ClipEdge(-dy, y0 - yMin, ref t0, ref t1) || !ClipEdge(dy, yMax - y0, ref t0, ref t1)) return false;
            x1 = x0 + dx * t1; y1 = y0 + dy * t1;
            x0 += dx * t0; y0 += dy * t0;
            return true;
        }

        public static int ClipOut(float x0, float y0, float x1, float y1, float xMin, float yMin, float xMax, float yMax, float[] pieces)
        {
            float ax = x0, ay = y0, bx = x1, by = y1;
            if (!ClipLine(ref ax, ref ay, ref bx, ref by, xMin, yMin, xMax, yMax)) return -1;
            int n = 0;
            if ((ax - x0) * (ax - x0) + (ay - y0) * (ay - y0) > 0.25f) { pieces[n * 4] = x0; pieces[n * 4 + 1] = y0; pieces[n * 4 + 2] = ax; pieces[n * 4 + 3] = ay; n++; }
            if ((x1 - bx) * (x1 - bx) + (y1 - by) * (y1 - by) > 0.25f) { pieces[n * 4] = bx; pieces[n * 4 + 1] = by; pieces[n * 4 + 2] = x1; pieces[n * 4 + 3] = y1; n++; }
            return n;
        }

        private static bool ClipEdge(float p, float q, ref float t0, ref float t1)
        {
            if (p == 0f) return q >= 0f;
            float r = q / p;
            if (p < 0f) { if (r > t1) return false; if (r > t0) t0 = r; }
            else { if (r < t0) return false; if (r < t1) t1 = r; }
            return true;
        }

        public static int Apex(float[] altitude, int count, out float apexM)
        {
            int at = -1;
            apexM = 0f;
            for (int i = 0; i < count; i++)
                if (at < 0 || altitude[i] > apexM) { at = i; apexM = altitude[i]; }
            return at;
        }
    }
}
