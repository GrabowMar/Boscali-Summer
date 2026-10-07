namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class SunspearProfile
    {
        public const string Info = "WI_VG_Sunspear";
        public const string Name = "HEL-60 Sunspear", ShortName = "LASER 60KW";
        public const float Power = 160f;
        public const float MaxAngleDeg = 60f;
        public const float FireDamage = 45f;
        public const float RangeM = 12000f;
        public const float MassKg = 420f;
        public const float Cost = 1.5f;
        public const float AntiMissile = 0.45f;
        public const float AntiAir = 0.08f;
        public const float MinBodyM = 2f;

        public static bool NeedsShell(bool hasBody, float bodyLengthM) => !hasBody || bodyLengthM < MinBodyM;
    }
}
