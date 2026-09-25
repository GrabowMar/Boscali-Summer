using System;

namespace BoscaliSummer.Features.Immersion.Domain
{
    internal enum HitSound { None, Ping, Thud }

    internal static class FoleyMath
    {
        public const float WarheadBlast = 10f;

        public static HitSound Hit(float pierce, float blast) =>
            blast >= WarheadBlast ? HitSound.Thud : pierce > 0f ? HitSound.Ping : HitSound.None;

        public static float PingVolume(float pierce) => .22f + .3f * Math.Max(0f, Math.Min(1f, pierce / 40f));
    }

    internal struct StrainCreak
    {
        private float level, cooldown;

        public bool Step(float g, float dt)
        {
            cooldown -= dt;
            if (!(Math.Abs(g - level) >= 1.5f)) return false;
            bool loaded = Math.Max(g, level) >= 3f;
            level = g;
            if (!loaded || cooldown > 0f) return false;
            cooldown = 1.2f;
            return true;
        }
    }
}
