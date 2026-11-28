namespace BoscaliSummer.Core.Contracts
{
    internal sealed class ClimateProfile
    {
        public string profile = "";
        public byte id = 0;
        public float seaLevelTempC = 21f, diurnalC = 5f, hazeScale = 1f;
    }

    internal static class MapClimate
    {
        internal static System.Func<ClimateProfile> Current = () => null;
    }
}
