namespace BoscaliSummer.Core.ThreatPicture.Domain
{
    internal static class PreWarRules
    {
        public const float SeedDelaySeconds = 30f;

        public static bool Qualifies(bool missionPlaced, bool isStatic, UnitClass unitClass, bool airDefence) =>
            missionPlaced && isStatic && airDefence &&
            (unitClass == UnitClass.GroundVehicle || unitClass == UnitClass.Building);

        public static bool ShouldDrop(float deadSince, float lastStamp) =>
            !float.IsNaN(deadSince) && !float.IsNaN(lastStamp) && lastStamp > deadSince;
    }
}
