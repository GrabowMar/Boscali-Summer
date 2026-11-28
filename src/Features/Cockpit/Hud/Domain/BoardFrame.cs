using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal sealed class BoardFrame
    {
        public SystemStates Systems;

        public ThreatPicture Threat = ThreatPicture.Clear;

        public float Now;

        public float BootAge = -1f;

        public AvUnits Units = AvUnits.Metric;

        public readonly ThreatContact[] Contacts = new ThreatContact[ThreatRank.MaxRows];
        public int ContactCount;

        public byte InboundMask;

        public readonly CmStation[] Cm = new CmStation[HudCm.MaxStations];
        public int CmCount;

        public FuelState Fuel;

        public DamageState Damage;

        public bool HasTicker;
        public TickerLine Ticker;
    }
}
