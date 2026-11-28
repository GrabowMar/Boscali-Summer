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
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal static class WmcPostureActions
    {
        public static readonly float[] FallBackRatios = { 0f, 1.5f, 2f, 3f };
        public const string HostOnly = "The host sets these";

        public static string Cannot(WmcContext c) => c != null && c.Client ? HostOnly : "Wing Command is not ready";

        public static void Axis(WmcContext c, DoctrineAxis axis, int value)
        {
            if (c == null) return;
            string word = WingDoctrine.ValueName(axis, (byte)value);
            if (word == null) return;
            WmcUi.Order(c, () => WingOrders.Run(new WingOrder { Kind = OrderKind.SetOverride, Number = (int)axis, Text = word, Scope = c.Scope }));
        }

        public static void Shape(WmcContext c, string id)
        {
            if (c == null || string.IsNullOrEmpty(id)) return;
            WmcUi.Order(c, () => WingOrders.Run(new WingOrder { Kind = OrderKind.SetShape, Text = id, Scope = c.Scope }));
        }

        public static void Spacing(WmcContext c, int i) => WmcUi.Order(c, () => WingCommands.SetSpacing((SpacingPreset)i));

        public static void Power(WmcContext c, int i) => WmcUi.Order(c, () => WingCommands.Afterburner(i == 1));
    }
}
