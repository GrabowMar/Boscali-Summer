using System.Collections.Generic;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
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
using BoscaliSummer.Features.Wing.Presentation.Wmc;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Presentation
{
    internal sealed class WingRadialOrders : IWingOrders
    {
        private readonly List<FormationDefinition> shapes = new List<FormationDefinition>(24);

        public int Members => WingService.Instance != null ? WingService.Instance.Members.Count : 0;

        public string Shape
        {
            get
            {
                FormationSelection selection = WingService.Instance?.Selection;
                return selection?.Current?.Name?.ToUpperInvariant() ?? "";
            }
        }

        public void FormUp() => WingCommands.FormUp(WingScope.Wing);
        public void Engage() => WingCommands.Engage(WingScope.Wing);
        public void BreakOff() => WingCommands.Disengage(WingScope.Wing);
        public void ClearMySix() => WingCommands.ClearMySix();
        public void BogeyDope() => WingCommands.BogeyDope();
        public void EscortMe() => WingCommands.EscortMe();
        public void ReturnToBase() => WingCommands.Rtb(WingScope.Wing);

        private List<FormationDefinition> Shapes()
        {
            shapes.Clear();
            WingService.Instance?.Selection?.Suitable(shapes);
            return shapes;
        }

        public int ShapeCount => Shapes().Count;

        public string ShapeLabel(int index) => index >= 0 && index < Shapes().Count ? shapes[index].Name.ToUpperInvariant() : "";

        public string ShapeFamily(int index) => index >= 0 && index < Shapes().Count ? shapes[index].Family.ToUpperInvariant() : "";

        public bool ShapeActive(int index) => index >= 0 && index < Shapes().Count && shapes[index] == WingService.Instance.Selection.Current;

        public void SelectShape(int index)
        {
            if (index >= 0 && index < Shapes().Count) WingOrders.Run(new WingOrder { Kind = OrderKind.SetShape, Text = shapes[index].Id });
        }
    }
}
