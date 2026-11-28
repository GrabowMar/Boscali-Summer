using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Pure;

namespace BoscaliSummer.Features.Wing.Domain.Ai
{
    internal static class StanceDoctrine
    {
        public static byte[] Axes(WingDoctrine d)
        {
            var a = new byte[Stance.AxisCount];
            for (int i = 0; i < Stance.AxisCount; i++) a[i] = d.Get((DoctrineAxis)i);
            return a;
        }

        public static WingDoctrine ToDoctrine(byte[] axes)
        {
            WingDoctrine d = WingDoctrine.Reserve;
            if (axes == null || axes.Length < Stance.AxisCount) return d;
            for (int i = 0; i < Stance.AxisCount; i++) d = d.With((DoctrineAxis)i, axes[i]);
            return d;
        }

        public static Stance[] BuiltIns => new[]
        {
            new Stance { Id = "reserve", Name = "RESERVE", Axes = Axes(WingDoctrine.Reserve), BuiltIn = true },
            new Stance { Id = "escort", Name = "ESCORT", Axes = Axes(WingDoctrine.Escort), BuiltIn = true },
            new Stance { Id = "sweep", Name = "SWEEP", Axes = Axes(WingDoctrine.Sweep), BuiltIn = true },
            new Stance
            {
                Id = "intercept", Name = "INTERCEPT", BuiltIn = true,
                Axes = Axes(new WingDoctrine(MissileGuard.Self, MissileResponse.Press, FormationInterval.Standard, true,
                    TargetPolicy.Air, EngagementReach.Long, WeaponsPolicy.Missiles, RadarPolicy.On)),
            },
            new Stance
            {
                Id = "strike", Name = "STRIKE", BuiltIn = true, Winchester = (sbyte)WinchesterAction.Rtb,
                Axes = Axes(new WingDoctrine(MissileGuard.Self, MissileResponse.Break, FormationInterval.Open, true,
                    TargetPolicy.Ground, EngagementReach.Long, WeaponsPolicy.Auto, RadarPolicy.Silent)),
            },
            new Stance
            {
                Id = "silent", Name = "SILENT", BuiltIn = true,
                Axes = Axes(new WingDoctrine(MissileGuard.Off, MissileResponse.Break, FormationInterval.Close, false,
                    TargetPolicy.Hold, EngagementReach.Slot, WeaponsPolicy.Auto, RadarPolicy.Off)),
            },
        };
    }
}
