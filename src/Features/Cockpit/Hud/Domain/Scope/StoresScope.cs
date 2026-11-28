namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal enum StoreClass : byte { Gun, Aam, Agm, Bomb, Pod, Rail, Kit }

    internal struct WeaponFlags
    {
        public bool Gun, Energy, Bomb, Missile, Jammer, Cargo, Launcher;

        public float AntiAir, AntiSurface;
    }

    internal struct StoreStation
    {
        public StoreClass Class;

        public string Name;

        public int Ammo, Max;

        public int Slot;
        public bool Reloading;

        public float ReloadElapsed;

        public float ReloadLeftS;

        public float FiredAgeS;

        public int Icon;
    }

    internal struct StoresScope
    {
        public const int MaxStations = 12;

        public StoreStation[] Stations;
        public int StationCount;

        public int Selected;

        public bool Safe;

        public bool Link, TurretAuto;

        public int Targets;
        public bool Salvo, InRange;

        public CmStation[] Cm;
        public int CmCount;

        public byte Call;

        public bool HasCap;
        public float CapKj, CapMaxKj;

        public float CapRate;
    }
}
