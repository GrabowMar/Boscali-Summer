using System;

namespace BoscaliSummer.Features.Wing.Domain.Personnel
{
    internal static class SarRules
    {
        public const float Floor = 10f, Share = 0.5f;

        public static float LocalCost(float value, bool sandbox) => sandbox ? 0f : Bounty(value);

        public static float Bounty(float value) => (float)Math.Round(Math.Max(value, Floor) * Share, MidpointRounding.AwayFromZero);
    }
}
