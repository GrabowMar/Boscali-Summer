namespace BoscaliSummer.Features.Hud.Domain.Scope
{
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
}
