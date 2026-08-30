namespace BoscaliSummer.Core.Math
{
    internal static class FlightLoad
    {
        public const float DefaultLimit = 9f;

        public const float CautionShare = 0.8f;

        public static float Factor(float ax, float ay, float az, float upX, float upY, float upZ) =>
            ax * upX + (ay + 1f) * upY + az * upZ;

        public const float AoaMinSpeed = 10f;

        public static float AngleOfAttackDeg(float velocityUp, float velocityForward) =>
            -(float)(System.Math.Atan2(velocityUp, velocityForward) * 180.0 / System.Math.PI);

        public static float CautionAt(float limit) => (limit > 1f ? limit : DefaultLimit) * CautionShare;
    }
}
