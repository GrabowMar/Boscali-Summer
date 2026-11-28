using System;

namespace BoscaliSummer.Features.UrbanCombat.Runtime
{
    internal static class TroopDeploymentMath
    {
        public const int DefaultSquadSize = 8;

        public static int ComputeDropSize(int ammo, int desiredPerDeploy)
        {
            int desired = Math.Max(1, desiredPerDeploy);
            int available = Math.Max(0, ammo);
            return Math.Min(desired, available);
        }

        public static int ComputeTier(int totalTroops)
        {
            if (totalTroops >= 32) return 4;
            if (totalTroops >= 24) return 3;
            if (totalTroops >= 16) return 2;
            return 1;
        }
    }
}
