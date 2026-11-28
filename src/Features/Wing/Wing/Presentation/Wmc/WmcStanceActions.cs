using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Pure;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal static class WmcStanceActions
    {
        public static StanceBook Book => WmcStanceFiles.Book;

        public static void Apply(WmcContext c, Stance s)
        {
            if (c == null || s == null) return;
            WmcUi.Order(c, () => Run(c.Scope, s));
        }

        public static OrderResult Run(WingScope scope, Stance s)
        {
            OrderResult r = WingOrders.Run(new WingOrder
            {
                Kind = OrderKind.SetDoctrine, Text = StanceDoctrine.ToDoctrine(s.Axes).ToString(), Scope = scope,
            });
            if (r.Accepted && scope.Kind == ScopeKind.Wing)
            {
                WingConfig w = WingSettings.Instance;
                if (s.FallBack >= 0 && s.FallBack < WmcPostureActions.FallBackRatios.Length)
                    w.FallBackRatio.Value = WmcPostureActions.FallBackRatios[s.FallBack];
                if (s.Winchester >= 0 && s.Winchester <= (int)WinchesterAction.Refit) w.AfterWinchester.Value = (WinchesterAction)s.Winchester;
                if (s.Bingo >= 0 && s.Bingo <= (int)BingoAction.Refit) w.AfterBingo.Value = (BingoAction)s.Bingo;
            }
            return r;
        }

        public static Stance Matching(byte[] liveAxes)
        {
            foreach (Stance s in Book.All)
                if (StanceDiff.Mask(liveAxes, s.Axes) == 0) return s;
            return null;
        }
    }
}
