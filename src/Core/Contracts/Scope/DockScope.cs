namespace BoscaliSummer.Core.Contracts.Scope
{
    internal enum DockPhase : byte { Cue, Capture, Engage, Transfer, Served }

    internal struct DockScope
    {
        public DockPhase Phase;

        public bool ServiceZone, ZoneReady;
        public string JobName;
        public int StockRounds;

        public bool Docked;

        public string Tanker;

        public float RelX, RelY, RelZ;

        public float RangeM, ClosureMps;

        public float CueM, CaptureM, EngageM, MaxClosingMps;

        public float Fuel, FuelTarget, FuelNeedKg;
        public int Ammo, AmmoFull;

        public float TransferT;

        public bool HasMoved;
        public float MovedFuelKg;
        public int MovedRounds;

        public bool HasStock;
        public float StockFuelKg, StockFuelMaxKg;

        public float TankerBearingDeg;
    }
}
