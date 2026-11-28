using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class PodRules
    {
        public const float CapacityShare = 1f, MinExtra = 50f, MaxExtra = 300f;

        public const float ChargeRateScale = 1.5f;

        public const float IrstRangeM = 28000f, IrstConeDeg = 150f, IrstPeriodS = 1f;
        public const float EsmRangeM = 90000f, EsmPeriodS = 2f;

        public const float MawsRangeM = 12000f, RelayScale = 2.5f;

        public static float ExtraCapacity(float baseMax) => Mathf.Clamp(baseMax * CapacityShare, MinExtra, MaxExtra);

        public static bool InIrst(Vector3 forward, Vector3 toTarget, float rangeM) =>
            toTarget.sqrMagnitude <= rangeM * rangeM && Vector3.Angle(forward, toTarget) <= IrstConeDeg * 0.5f;

        public static float MawsRange(float baseM) => Mathf.Max(baseM, MawsRangeM);

        public static float LinkScale(bool relay) => relay ? RelayScale : 1f;
    }
}
