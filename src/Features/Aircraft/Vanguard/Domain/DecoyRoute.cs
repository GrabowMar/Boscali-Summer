using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class DecoyRoute
    {
        public const float Length = 80000f;
        public const float WeaveAmplitude = 1500f;
        public const float WeaveWavelength = 12000f;
        public const float Lookahead = 4000f;

        public static bool Outbound(float travelled) => travelled < Length;

        public static float Lateral(float travelled, float seed = 0f) =>
            WeaveAmplitude * (1f + 0.2f * Mathf.Sin(seed * 6.283185f)) *
            Mathf.Sin(2f * Mathf.PI * (travelled + Lookahead) / WeaveWavelength + seed * 6.283185f);
    }
}
