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
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation
{
    internal sealed class WingMapMenu : IMapWingMenu
    {
        public bool TakesRightClick => WmcMapInput.TakesRightClick;

        public void Fill(Unit clicked, GlobalPosition ground, List<MapMenuRow> rows, List<MapMenuAction> actions)
        {
            WingService w = WingService.Instance;
            if (w == null || w.Selection == null || !AnyFlying(w)) return;

            WingMember member = clicked is Aircraft aircraft ? MemberOf(w, aircraft) : null;
            if (member != null)
            {
                int element = w.ElementOf(member);
                string badge = ElementRoster.Letter(element) + member.Number;
                group = "WING · " + badge;
                string call = WingPilotRoster.Of(member)?.Callsign;
                rows.Add(new MapMenuRow
                {
                    Key = "WINGMAN", Tone = WmcMapOverlay.ElementColor(element),
                    Value = string.IsNullOrEmpty(call) ? badge : badge + "  ·  " + call.ToUpperInvariant(),
                });
                bool trouble = member.Bingo.Bingo || member.Damage.Damaged;
                rows.Add(new MapMenuRow
                {
                    Key = "STATE", Value = State(member),
                    Tone = trouble ? AvStyleHost.FuiColor("caution", AvTheme.Warning) : AvStyleHost.FuiColor("ink", AvTheme.TextPrimary),
                });
                if (!member.Sendable) return;
                WingScope one = WingScope.OfMembers(member.Aircraft.persistentID.Id);
                Add(actions, "FORM UP", AvIcon.Formation, () => WingCommands.FormUp(one), true);
                Add(actions, "ENGAGE", AvIcon.Swords, () => WingCommands.Engage(one), true);
                Add(actions, "BREAK", AvIcon.ArrowBackUp, () => WingCommands.Disengage(one), true);
                Add(actions, "RTB", AvIcon.Runway, () => WingCommands.Rtb(one), true);
                return;
            }

            Scope(out WingScope scope, out string who);
            group = "WING · " + who;
            if (clicked != null)
            {
                if (!Hostile(clicked)) return;
                uint id = clicked.persistentID.Id;
                Add(actions, "ATTACK THIS TRACK", AvIcon.Target,
                    () => WingOrders.Run(new WingOrder { Kind = OrderKind.Attack, Units = new[] { id }, Scope = scope }));
                return;
            }

            Waypoint at = Waypoint.At(ground.x, ground.z);
            Add(actions, "MOVE HERE", AvIcon.MapPin, () => WingOrders.Run(WingOrder.Tasked(WingTask.Move(at), scope)), true);
            Add(actions, "ORBIT HERE", AvIcon.Refresh, () => WingOrders.Run(WingOrder.Tasked(WingTask.Orbit(at), scope)), true);
        }

        private static string group;

        private static void Add(List<MapMenuAction> actions, string label, AvIcon icon, System.Action invoke, bool half = false) =>
            actions.Add(new MapMenuAction { Label = label, Group = group, Icon = icon, Invoke = invoke, Half = half });

        private static void Scope(out WingScope scope, out string who)
        {
            WmcPanel panel = WmcPanel.Instance;
            if (panel != null && panel.Visible && panel.Context.Selection.Count > 0)
            {
                panel.Context.Rescope();
                scope = panel.Context.Scope;
                who = panel.Context.ScopeLabel;
                return;
            }
            scope = WingScope.Wing;
            who = "WING";
        }

        private static string State(WingMember m)
        {
            string doing = m.OnGround ? "ON GROUND" : m.Recovery != null ? "RECOVERING" : m.RescueTarget != null ? "ON RESCUE"
                : m.Engaged ? "ENGAGED" : WingMarkers.TargetOf(m) != null ? "ON TARGET" : "WITH FLIGHT";
            if (m.Bingo.Bingo) doing += "  ·  BINGO";
            else if (m.Bingo.Joker) doing += "  ·  JOKER";
            if (m.Damage.Damaged) doing += "  ·  DAMAGED";
            return doing;
        }

        private static bool AnyFlying(WingService w)
        {
            foreach (WingMember m in w.Members)
                if (m.Sendable) return true;
            return false;
        }

        private static WingMember MemberOf(WingService w, Aircraft aircraft)
        {
            foreach (WingMember m in w.Members)
                if (ReferenceEquals(m.Aircraft, aircraft) && m.Alive && !m.Released) return m;
            return null;
        }

        private static bool Hostile(Unit unit) =>
            unit != null && !unit.disabled && unit.NetworkHQ != null &&
            GameManager.GetLocalHQ(out FactionHQ hq) && hq != null && unit.NetworkHQ != hq;
    }
}
