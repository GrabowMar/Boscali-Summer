using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
namespace BoscaliSummer.Features.Wing.Domain.Combat
{
    internal static class WeaponsFilter
    {
        public static string Refusal(WeaponsPolicy policy, bool anyGun, bool anyMissile) =>
            policy == WeaponsPolicy.Guns && !anyGun ? "carries no gun"
            : policy == WeaponsPolicy.Missiles && !anyMissile ? "carries no missiles"
            : null;

        public static bool AllowsStation(WeaponsPolicy policy, StoreClass store, bool sarh, bool radarWanted)
        {
            if (store == StoreClass.Ecm) return true;
            if (sarh && !radarWanted) return false;
            switch (policy)
            {
                case WeaponsPolicy.Missiles: return store == StoreClass.AirMissile || store == StoreClass.StrikeMissile;
                case WeaponsPolicy.Guns: return store == StoreClass.Gun;
                default: return true;
            }
        }

        public static bool AllowsTarget(WeaponsPolicy policy, bool air) => policy != WeaponsPolicy.NoAirToGround || air;

        public static bool Restricts(WeaponsPolicy policy, bool radarWanted) => policy != WeaponsPolicy.Auto || !radarWanted;
    }
}
