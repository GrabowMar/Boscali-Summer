using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Domain.Scope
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
