using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Domain.Scope;

internal enum ThreatSeeker : byte { Other, Radar, Ir }

internal struct ThreatMissile
{
    public int Id;

    public int Number;

    public string Seeker;
    public ThreatSeeker Class;

    public bool Live;

    public bool Locked;

    public float BearingDeg;
    public float RangeM, ClosureMps;

    public float TtiS;
    public float AgeS;

    public float DefeatedS;

    public int BeamSide;

    public float[] Trail;
    public int TrailCount;
}

internal struct ThreatEmitter
{
    public int Id;
    public string Name;
    public bool Lock;
    public float BearingDeg, RangeM;

    public float AgeS;

    public bool Held;
}

internal struct ThreatScope
{
    public int MissileCount;
    public ThreatMissile[] Missiles;
    public int EmitterCount;
    public ThreatEmitter[] Emitters;
    public CmStation[] Cm;
    public int CmCount;

    public bool HasSam;
    public int SamRings;
}

internal enum ThreatCue : byte
{
    Clear,
    Spike,
    Lock,

    Done,

    Inbound,

    Beam,
    Chaff,
    Flare,
}

internal static class ThreatMath
{
    public const float RingSeconds = 20f, RingCap = 22f;

    public const float BeamTolerance = 4f;

    public const float ChaffNowS = 5f;

    public const float WarnS = 7f;

    public const float SideSwitch = 30f;

    public const float GhostS = 2.6f, GhostFadeS = 1.5f;

    public static float Norm180(float deg)
    {
        float d = Scalar.Wrap360(deg);
        return d > 180f ? d - 360f : d;
    }

    public static float RingFrac(float ttiS)
    {
        float v = float.IsNaN(ttiS) ? RingCap : ttiS < 0f ? 0f : ttiS > RingCap ? RingCap : ttiS;
        return (float)Math.Sqrt(v / RingSeconds);
    }

    public static bool Warn(float ttiS) => !float.IsNaN(ttiS) && ttiS <= WarnS;

    public static int BeamSide(float bearingDeg, int previous)
    {
        float b = Scalar.Wrap360(bearingDeg);
        int nearer = b < 180f ? 1 : -1;
        if (previous == 0 || nearer == previous) return previous == 0 ? nearer : previous;
        return Math.Abs(BeamOff(b, previous)) - Math.Abs(BeamOff(b, nearer)) >= SideSwitch ? nearer : previous;
    }

    public static float BeamOff(float bearingDeg, int side) => Norm180((side > 0 ? 90f : 270f) - bearingDeg);

    public static bool Beamed(float off) => Math.Abs(off) <= BeamTolerance;

    public static int Nearest(ThreatMissile[] missiles, int count)
    {
        int best = -1;
        for (int i = 0; i < count; i++)
        {
            if (!missiles[i].Live) continue;
            if (best < 0 || Sooner(missiles[i], missiles[best])) best = i;
        }
        return best;
    }

    private static bool Sooner(in ThreatMissile a, in ThreatMissile b)
    {
        bool ka = !float.IsNaN(a.TtiS), kb = !float.IsNaN(b.TtiS);
        if (ka != kb) return ka;
        if (ka && a.TtiS != b.TtiS) return a.TtiS < b.TtiS;
        if (a.RangeM != b.RangeM) return a.RangeM < b.RangeM;
        return a.Id < b.Id;
    }

    public static ThreatCue Cue(bool hasNear, in ThreatMissile near, bool recentDefeat, bool locked, bool spiked)
    {
        if (hasNear)
        {
            if (near.Class == ThreatSeeker.Ir) return ThreatCue.Flare;
            if (near.Class == ThreatSeeker.Other) return ThreatCue.Inbound;
            float off = BeamOff(near.BearingDeg, near.BeamSide == 0 ? BeamSide(near.BearingDeg, 0) : near.BeamSide);
            bool late = !float.IsNaN(near.TtiS) && near.TtiS <= ChaffNowS;
            return Beamed(off) || late ? ThreatCue.Chaff : ThreatCue.Beam;
        }
        if (recentDefeat) return ThreatCue.Done;
        if (locked) return ThreatCue.Lock;
        return spiked ? ThreatCue.Spike : ThreatCue.Clear;
    }

    public static float GhostFade(float defeatedS) => 1f - Math.Min(1f, Math.Max(0f, (defeatedS - GhostFadeS) / (GhostS - GhostFadeS)));

    public static ThreatSeeker ClassOf(string seeker) =>
        seeker == "IR" ? ThreatSeeker.Ir : seeker == "SARH" || seeker == "ARH" ? ThreatSeeker.Radar : ThreatSeeker.Other;

    public static string RangeDetail(float metres, AvUnits units) => ScopeStr.Distance("RANGE", metres, units, 16).ToString();

    public const int FullTags = 2;

    // Ranks past this keep their spoke and diamond but no tag: eight tags round a 130 px scope buried the ones that matter.
    public const int Tags = 5;

    public const float SpokeNearM = 5000f, SpokeFarM = 60000f;

    public static float SpokeIn(float rangeM)
    {
        float u = float.IsNaN(rangeM) ? 1f : Math.Min(1f, Math.Max(0f, (rangeM - SpokeNearM) / (SpokeFarM - SpokeNearM)));
        return 0.4f + 0.46f * u;
    }

    public static bool Outranks(in ThreatEmitter a, in ThreatEmitter b) => a.Lock != b.Lock ? a.Lock : a.RangeM < b.RangeM;

    public static int Rank(ThreatEmitter[] emitters, int count, int i)
    {
        int rank = 0;
        for (int j = 0; j < count; j++)
            if (j != i && (Outranks(emitters[j], emitters[i]) || (j < i && !Outranks(emitters[i], emitters[j])))) rank++;
        return rank;
    }

    public const int TagChars = 12;

    public static int TagName(string name, Span<char> into) => TagName(name, into, TagChars);

    public static int TagName(string name, Span<char> into, int max)
    {
        if (string.IsNullOrEmpty(name) || max < 1) return 0;
        int a = 0, b = name.Length;
        while (a < b && name[a] == ' ') a++;
        while (b > a && name[b - 1] == ' ') b--;
        int len = b - a;
        if (len > max)
        {
            int cut = max;
            if (name[a + cut] != ' ')
                while (cut > 0 && name[a + cut - 1] != ' ') cut--;
            while (cut > 0 && name[a + cut - 1] == ' ') cut--;
            len = cut > 0 ? cut : max;
        }
        for (int i = 0; i < len; i++) into[i] = name[a + i];
        return len;
    }
}

internal struct GPos
{
    public float X, Y, Z;

    public GPos(float x, float y, float z) { X = x; Y = y; Z = z; }
}

internal enum ShotKind : byte { Missile, Bomb }

internal enum ShotPhase : byte { Boost, Mid, Active, Term, Fall }

internal struct ShotMissile
{
    public int Id;

    public string Short, Full;
    public ShotKind Kind;
    public ShotPhase Phase;

    public bool Arh;
    public bool Pitbull;

    public float PitbullS;

    public bool Ghost;
    public float GhostS;
    public GPos Pos;

    public float HeadingDeg;

    public int Target;

    public bool HasAim;
    public GPos Aim;

    public float RangeM, ClosureMps, TtiS;

    public float Progress;

    public float[] Trail;
    public int TrailCount;
}

internal struct ShotTarget
{
    public int Id;
    public string Name;
    public bool Air;

    public bool Hot;
    public GPos Pos;

    public float VelX, VelZ;
}

internal struct ShotResult
{
    public ShotState State;
    public float AgeS;
    public GPos Pos;
}

internal struct ShotCell
{
    public int Id;
    public string Name;
    public ShotState State;

    public float Frac;

    public float AgeS;
}

internal struct ShotScope
{
    public PlanFrame Frame;
    public float OwnAltM;
    public int MissileCount;
    public ShotMissile[] Missiles;
    public int TargetCount;
    public ShotTarget[] Targets;
    public int ResultCount;
    public ShotResult[] Results;
    public int CellCount;
    public ShotCell[] Cells;

    public float NeedKm;

    public bool HasLead;
    public string LeadName;
    public float LeadBearingDeg, LeadRangeM;
}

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
