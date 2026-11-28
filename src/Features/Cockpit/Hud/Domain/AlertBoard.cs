using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal enum AlertKind : byte { PullUp, Missile, Fire, EngineOut, Locked, Bingo }

    internal struct AlertInputs
    {
        public int Missiles;
        public string Seeker;
        public float MissileTtiS;

        public bool PullUp;
        public float GroundS;
        public bool Fire;
        public int Engines, EnginesOut;

        public bool Locked;
        public string LockName;

        public bool Bingo;

        public int Raised =>
            (Missiles > 0 ? 1 << (int)AlertKind.Missile : 0) | (PullUp ? 1 << (int)AlertKind.PullUp : 0) | (Fire ? 1 << (int)AlertKind.Fire : 0) |
            (EnginesOut > 0 ? 1 << (int)AlertKind.EngineOut : 0) | (Locked ? 1 << (int)AlertKind.Locked : 0) | (Bingo ? 1 << (int)AlertKind.Bingo : 0);
    }

    internal sealed class AlertBoard
    {
        public const int Count = 6;
        public const float HoldS = 0.8f, SpotlightS = 4f, RearmS = 5f;

        public const float GearDownSinkMps = 10f;

        private readonly float[] since = new float[Count], seen = new float[Count];
        private int active;

        public AlertBoard() => Reset();

        public void Reset()
        {
            for (int k = 0; k < Count; k++) since[k] = seen[k] = float.NegativeInfinity;
            active = 0;
        }

        public bool IsUp(AlertKind kind) => (active >> (int)kind & 1) != 0;

        public float Since(AlertKind kind) => since[(int)kind];

        public static bool IsWarning(AlertKind kind) => kind <= AlertKind.EngineOut;

        public static bool PullUp(TerrainCue cue, float climbMps, bool gearDown) => cue == TerrainCue.PullUp && (!gearDown || -climbMps >= GearDownSinkMps);

        public void Update(int raised, float now)
        {
            for (int k = 0; k < Count; k++)
            {
                int bit = 1 << k;
                if ((raised & bit) != 0)
                {
                    if ((active & bit) == 0 && now - seen[k] > RearmS) since[k] = now;
                    seen[k] = now;
                    active |= bit;
                }
                else if ((active & bit) != 0 && now - seen[k] > HoldS) active &= ~bit;
            }
        }

        public bool Banner(float now, out AlertKind kind)
        {
            for (int k = 0; k < Count; k++)
            {
                kind = (AlertKind)k;
                if ((active >> k & 1) != 0 && (IsWarning(kind) || now - since[k] < SpotlightS)) return true;
            }
            kind = default;
            return false;
        }
    }

    internal static class AlertText
    {
        private static readonly string[] Words = { "PULL UP", "MISSILE", "FIRE", "ENGINE OUT", "LOCKED", "BINGO FUEL" };

        public static string Word(AlertKind kind) => Words[(int)kind];

        public const float CountdownS = 10f;

        public static float Countdown(AlertKind kind, in AlertInputs a)
        {
            float s = kind == AlertKind.Missile ? a.MissileTtiS : kind == AlertKind.PullUp ? a.GroundS : float.NaN;
            return float.IsNaN(s) || float.IsInfinity(s) ? float.NaN : Math.Max(0f, Math.Min(1f, s / CountdownS));
        }

        public static bool Lit(AlertKind kind, float age, float ttiS)
        {
            if (age < TopCentre.OnsetS) return TopCentre.Lit(age, TopCentre.UrgentHz);
            if (kind != AlertKind.Missile) return true;
            return TopCentre.Lit(age, ttiS < 3f ? TopCentre.UrgentHz : TopCentre.BlinkHz);
        }

        public static ThreatCue MissileCall(string seeker, float ttiS)
        {
            ThreatSeeker s = ThreatMath.ClassOf(seeker);
            if (s == ThreatSeeker.Ir) return ThreatCue.Flare;
            if (s != ThreatSeeker.Radar) return ThreatCue.Inbound;
            return !float.IsNaN(ttiS) && ttiS <= ThreatMath.ChaffNowS ? ThreatCue.Chaff : ThreatCue.Beam;
        }

        public static string CallWord(ThreatCue c) => c == ThreatCue.Flare ? "FLARE" : c == ThreatCue.Chaff ? "CHAFF" : c == ThreatCue.Beam ? "BEAM" : "";

        public static int Detail(char[] b, AlertKind kind, in AlertInputs a)
        {
            int n = 0;
            switch (kind)
            {
                case AlertKind.Missile:
                    if (!string.IsNullOrEmpty(a.Seeker)) n = Up(b, n, a.Seeker);
                    break;
                case AlertKind.PullUp:
                    n = AvNumFormat.Append(b, n, "TERRAIN");
                    if (Finite(a.GroundS)) { n = AvNumFormat.Write(b, Sep(b, n), Math.Max(0f, a.GroundS), 0); n = AvNumFormat.Append(b, n, "S"); }
                    break;
                case AlertKind.Fire:
                    n = AvNumFormat.Append(b, n, "AIRFRAME");
                    break;
                case AlertKind.EngineOut:
                    if (a.Engines > 1 && a.EnginesOut < a.Engines)
                    {
                        n = AvNumFormat.Write(b, n, a.EnginesOut, 0);
                        n = AvNumFormat.Append(b, n, " OF ");
                        n = AvNumFormat.Write(b, n, a.Engines, 0);
                        n = AvNumFormat.Append(b, n, " ENGINES");
                    }
                    else n = AvNumFormat.Append(b, n, "NO THRUST");
                    break;
                case AlertKind.Locked:
                    if (!string.IsNullOrEmpty(a.LockName)) n = Up(b, n, a.LockName);
                    break;
            }
            return n;
        }

        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static int Sep(char[] b, int n) => n == 0 ? 0 : AvNumFormat.Append(b, n, " · ");

        private static int Up(char[] b, int n, string s)
        {
            for (int i = 0; i < s.Length && n < b.Length; i++) b[n++] = char.ToUpperInvariant(s[i]);
            return n;
        }
    }

    internal static class ThreatRing
    {
        public const float WidthShare = 0.27f, HeightShare = 0.30f;

        public const float BelowRatio = 0.5f;

        public static bool Place(float x, float y, float z, float sx, float sy, float rx, float ry, float halfW, float halfH, out float angleDeg)
        {
            angleDeg = -90f;
            if (z > 0f)
            {
                float ey = sy < 0f ? ry * BelowRatio : ry;
                if (Math.Abs(sx) <= halfW && Math.Abs(sy) <= halfH && (sx / rx) * (sx / rx) + (sy / ey) * (sy / ey) <= 1f) return false;
                angleDeg = (float)(Math.Atan2(sy, sx) * 180.0 / Math.PI);
                return true;
            }
            if (x * x + y * y > 1e-6f) angleDeg = (float)(Math.Atan2(y, x) * 180.0 / Math.PI);
            return true;
        }

        public static float Reach(float angleDeg, float rx, float ry)
        {
            double a = angleDeg * Math.PI / 180.0, sn = Math.Sin(a), c = Math.Cos(a) / rx, s = sn / (sn < 0.0 ? ry * BelowRatio : ry);
            return (float)(1.0 / Math.Sqrt(c * c + s * s));
        }

        public static float Size(float ttiS) => float.IsNaN(ttiS) ? 14f : 14f + 20f * (1f - Math.Max(0f, Math.Min(1f, (ttiS - 2f) / 10f)));

        public const float EdgeS = 6f, EdgeMax = 0.70f;

        public static float EdgeAlpha(float ttiS) => !(ttiS < EdgeS) ? 0f : EdgeMax * (0.25f + 0.75f * (1f - Math.Max(0f, ttiS) / EdgeS));

        public static bool ExitsSide(float angleDeg, float hw, float hh, out float ex, out float ey)
        {
            double a = angleDeg * Math.PI / 180.0, c = Math.Cos(a), s = Math.Sin(a);
            double tx = Math.Abs(c) > 1e-6 ? hw / Math.Abs(c) : double.MaxValue, ty = Math.Abs(s) > 1e-6 ? hh / Math.Abs(s) : double.MaxValue, t = Math.Min(tx, ty);
            ex = (float)(c * t);
            ey = (float)(s * t);
            return tx <= ty;
        }

        public static bool Lit(float ttiS, float now) => !(ttiS < 3f) || TopCentre.Lit(now, TopCentre.UrgentHz);
    }
}
