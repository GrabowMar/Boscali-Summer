namespace BoscaliSummer.Core.Contracts.Scope
{
    internal enum StrikeKind : byte { Rod, Prsm, Cruise, Emp, Decoy }

    internal enum PerkFront : byte { Space, Cyber, Sof }

    internal enum PerkPhase : byte { Cooling, Ready, Armed }

    internal enum ChainNodeKind : byte { Radar, SamC2, Relay, Uplink, DataCenter }

    internal struct StrikeTrack
    {
        public int Id;
        public StrikeKind Kind;

        public float Eta;

        public float Lead;

        public float Linger;

        public float RangeM, BearingDeg;

        public int Legs;

        public float RadiusM;

        public string Target;
    }

    internal struct PerkTile
    {
        public string Name;
        public PerkFront Front;
        public PerkPhase State;

        public float Cooldown, Total;
    }

    internal struct StrikeScope
    {
        public int TrackCount;
        public StrikeTrack[] Tracks;
        public int PerkCount;
        public PerkTile[] Perks;

        public bool SatOpen, SatCamera;
        public float SatLeft, SatTotal;
        public int SatContacts;

        public bool CyberLive, CyberHopping;
        public int ChainCount, ChainHeld;
        public ChainNodeKind[] Chain;
        public float HopProgress, HopLeft;

        public float Trace, TraceRate;

        public bool HasAlloc;
        public float Alloc;
        public int RodCost;
        public float[] AllocCosts;
        public int AllocCostCount;

        public bool HasBird;
        public float BirdFuel;

        public bool HasSof;
        public float SofLeft, SofTotal;
        public string SofName, SofMission;
    }
}
