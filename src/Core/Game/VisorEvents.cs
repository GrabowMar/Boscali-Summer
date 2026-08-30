namespace BoscaliSummer.Core.Game
{
    internal static class VisorEvents
    {
        public static int HitSerial;
        public static float HitWeight;

        public static float EmpUntil;

        public static void Hit(float pierceDamage, float blastDamage)
        {
            HitWeight = blastDamage > pierceDamage ? 1f : 0.5f;
            HitSerial++;
        }
    }
}
