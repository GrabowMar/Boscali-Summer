namespace BoscaliSummer.Features.Command.Domain
{
    internal sealed class TacticalTheaterState
    {
        public int ContestedAirbaseCount;
        public int ActiveClashesCount;

        public float TerritoryControlRatio = float.NaN;
        public float AirSuperiorityRatio = float.NaN;

        public int DefconLevel;
        public string ActiveThreatWarning = "";

        public void Reset()
        {
            ContestedAirbaseCount = 0;
            ActiveClashesCount = 0;
            TerritoryControlRatio = float.NaN;
            AirSuperiorityRatio = float.NaN;
            DefconLevel = 0;
            ActiveThreatWarning = "";
        }
    }
}
