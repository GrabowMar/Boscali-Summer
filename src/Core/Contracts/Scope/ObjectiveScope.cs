namespace BoscaliSummer.Core.Contracts.Scope
{
    internal struct ObjectiveScope
    {
        public int Id;

        public string Title, Target;
        public ObjectiveContact Contact;

        public bool HasMarker;

        public float X, Z, Radius;

        public float OwnX, OwnZ, OwnHeading, OwnAgl;

        public float Left, Total;
        public int Money, Xp;

        public float Multiplier;

        public ObjectivePhase[] Phases;
        public int PhaseCount, Current;

        public string NextAction, Blocker;

        public bool HasGates, GateRange, GateAlt, GateLos, GateTrack;

        public int RingCount;
        public AirDefenceRing[] Rings;
    }
}
