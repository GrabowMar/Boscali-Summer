using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal readonly struct PlanFrame
    {
        public readonly float OwnX, OwnZ, Sin, Cos, HeadingDeg;

        public PlanFrame(float ownX, float ownZ, float headingDeg)
        {
            OwnX = ownX;
            OwnZ = ownZ;
            HeadingDeg = headingDeg;
            double h = headingDeg * Math.PI / 180.0;
            Sin = (float)Math.Sin(h);
            Cos = (float)Math.Cos(h);
        }

        public void Project(float gx, float gz, out float right, out float forward)
        {
            float dx = gx - OwnX, dz = gz - OwnZ;
            right = dx * Cos - dz * Sin;
            forward = dx * Sin + dz * Cos;
        }

        public void Polar(float gx, float gz, out float bearingDeg, out float rangeM)
        {
            Project(gx, gz, out float r, out float f);
            bearingDeg = Scalar.Wrap360((float)(Math.Atan2(r, f) * 180.0 / Math.PI));
            rangeM = (float)Math.Sqrt(r * r + f * f);
        }
    }

    internal sealed class RangeScale
    {
        public static readonly float[] Steps = { 5f, 10f, 20f, 40f, 80f, 160f, 320f };
        public const float Margin = 1.1f, ShrinkAfterS = 1.5f, SlideS = 1f;

        private int step = -1, want = -1;
        private float from, at, shrinkSince;

        public float Km { get; private set; } = 40f;

        public static int StepFor(float needKm)
        {
            for (int i = 0; i < Steps.Length; i++) if (needKm * Margin <= Steps[i]) return i;
            return Steps.Length - 1;
        }

        public void Update(float needKm, float now)
        {
            int target = StepFor(float.IsNaN(needKm) ? 0f : needKm);
            if (step < 0) { step = want = target; Km = Steps[step]; return; }
            if (target > step) Switch(target, now);
            else if (target < step)
            {
                if (want != target) { want = target; shrinkSince = now; }
                if (now - shrinkSince >= ShrinkAfterS) Switch(target, now);
            }
            else want = step;
            float u = Math.Min(1f, Math.Max(0f, (now - at) / SlideS)), e = u * u * (3f - 2f * u);
            Km = from + (Steps[step] - from) * e;
        }

        private void Switch(int target, float now)
        {
            from = Km;
            at = now;
            step = want = target;
        }

        public void Reset() { step = want = -1; Km = 40f; }
    }

    internal static class ShotMath
    {
        public const float TerminalRangeM = 2500f;

        public const float BoostMaxS = 4f;

        public const float GhostS = 1.6f;

        public const float ResultS = 4.2f;
        public const float Gravity = 9.81f;

        public const float MinClosureMps = 15f;

        public static ShotPhase PhaseOf(bool bomb, bool motorOn, float ageS, bool boosterAttached, bool seekerLocked, float rangeM)
        {
            if (bomb) return ShotPhase.Fall;
            if (boosterAttached || (motorOn && ageS < BoostMaxS)) return ShotPhase.Boost;
            if (!seekerLocked) return ShotPhase.Mid;
            return rangeM <= TerminalRangeM ? ShotPhase.Term : ShotPhase.Active;
        }

        public static bool SeekerLocked(bool radarSeeker, bool modeLocked, bool hasTarget) => hasTarget && (!radarSeeker || modeLocked);

        public static string PhaseWord(ShotPhase phase)
        {
            switch (phase)
            {
                case ShotPhase.Boost: return "BOOST";
                case ShotPhase.Mid: return "MID";
                case ShotPhase.Active: return "ACTIVE";
                case ShotPhase.Term: return "TERM";
                default: return "SPLASH";
            }
        }

        public static float TimeToGo(float rangeM, float closureMps) =>
            closureMps >= MinClosureMps && rangeM >= 0f ? rangeM / closureMps : float.NaN;

        public static float FallTime(float heightM, float climbMps)
        {
            if (heightM <= 0f) return 0f;
            return (climbMps + (float)Math.Sqrt(climbMps * climbMps + 2f * Gravity * heightM)) / Gravity;
        }

        private static readonly float[] RingCandidates = { 1f, 2.5f, 5f, 10f, 20f, 40f, 80f, 160f, 320f };

        public static int RingValues(float scaleKm, float unitsPerKm, float maxRadius, float[] into)
        {
            int n = 0;
            foreach (float v in RingCandidates)
            {
                if (v < scaleKm / 8f - 0.001f || v * unitsPerKm >= maxRadius || n >= into.Length) continue;
                if ((v == 1f && scaleKm > 5f) || (v == 2.5f && scaleKm > 10f)) continue;
                into[n++] = v;
            }
            return n;
        }

        public static int Lead(ShotMissile[] shots, int count)
        {
            int best = -1;
            for (int i = 0; i < count; i++)
            {
                if (shots[i].Ghost) continue;
                if (best < 0 || Sooner(shots[i], shots[best])) best = i;
            }
            return best;
        }

        private static bool Sooner(in ShotMissile a, in ShotMissile b)
        {
            bool ka = !float.IsNaN(a.TtiS), kb = !float.IsNaN(b.TtiS);
            if (ka != kb) return ka;
            if (ka && a.TtiS != b.TtiS) return a.TtiS < b.TtiS;
            return a.RangeM < b.RangeM;
        }

        public static bool LostTarget(bool bomb, bool firstTargetAlive, bool stillOnIt) => !bomb && firstTargetAlive && !stillOnIt;

        public static float Progress(float flownM, float remainingM)
        {
            float total = flownM + remainingM;
            return total < 1f ? 0f : Math.Min(1f, Math.Max(0f, flownM / total));
        }

        public static float TtiRingRadius(float ttiS) => Math.Min(34f, 7f + 3f * (float.IsNaN(ttiS) ? 10f : Math.Max(0f, ttiS)));

        public const int ChipChars = 5;

        public static int ChipName(string name, Span<char> into)
        {
            int n = 0;
            if (name != null)
                foreach (char c in name)
                    if (c != '-' && c != ' ' && n < ChipChars) into[n++] = c;
            return n;
        }
    }
}
