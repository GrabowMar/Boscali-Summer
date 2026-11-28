namespace BoscaliSummer.Features.Wing.Domain.Ui.Wmc
{
    internal enum StoreClass : byte { Other, AirMissile, StrikeMissile, Bomb, Gun, Ecm }

    internal static class StoreClasses
    {
        public static StoreClass Of(bool gun, bool jammer, bool missile, bool bomb, float antiAir, float antiSurface)
        {
            if (gun) return StoreClass.Gun;
            if (jammer) return StoreClass.Ecm;
            if (missile) return antiAir >= antiSurface ? StoreClass.AirMissile : StoreClass.StrikeMissile;
            return bomb ? StoreClass.Bomb : StoreClass.Other;
        }
    }
}
