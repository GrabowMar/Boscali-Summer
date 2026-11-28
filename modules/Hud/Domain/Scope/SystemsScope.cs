using BoscaliSummer.Core.Contracts;
using NOAvionics;

namespace BoscaliSummer.Modules.Hud.Domain
{
    internal struct SystemsScope
    {
        public DamageState Damage;
        public FuelState Fuel;

        public float HeadingDeg;

        public bool HasWind;
        public float WindFromDeg, WindMps;

        public float GustMps, Turb01, TempC;

        public float TodH, Cover, CloudBaseM, Rain01;

        public bool HasCloud, InCloud;

        public float ClockS;
        public AvUnits Units;

        public float G, GLimit;

        public float Heat;
        public bool AcesInbound;
    }
}
