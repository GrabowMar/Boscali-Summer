namespace BoscaliSummer.Features.Hud.Domain.Scope
{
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
}
