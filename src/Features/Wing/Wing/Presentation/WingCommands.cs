using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Services;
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
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Presentation.Wmc;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Presentation
{
    internal static class WingCommands
    {
        public static void Autopilot(AutopilotCommand c)
        {
            if (ModuleServices.TryGet(out IPlayerAutopilot ap)) ap.Command(c);
        }

        public static void Call(int n) => WingOrders.Run(new WingOrder { Kind = OrderKind.Call, Number = n });

        public static void NextField()
        {
            if (!Ready(out WingService w) || w.Player == null) return;
            Airbase field = w.NextField(w.Player);
            WingToast.Show(field != null
                ? $"Launch field: {field.name} ({(field.transform.position - w.Player.transform.position).magnitude / 1000f:0} km)"
                : "No friendly field to launch from");
        }

        public static void FormUp() => FormUp(default);

        public static void FormUp(WingScope scope) => WingOrders.Run(WingOrder.Of(OrderKind.FormUp, scope));

        public static void TakeOff(WingScope scope) => WingOrders.Run(WingOrder.Of(OrderKind.TakeOff, scope));

        public static void NextShape() => WingOrders.Run(WingOrder.Of(OrderKind.NextShape));

        public static void SetSpacing(SpacingPreset preset) => WingOrders.Run(new WingOrder { Kind = OrderKind.SetSpacing, Number = (int)preset });

        public static void CycleSpacing()
        {
            WingService w = WingService.Instance;
            if (w?.Selection != null) SetSpacing((SpacingPreset)(((int)w.Selection.Spacing + 1) % 4));
        }

        public static void Rtb() => Rtb(default);

        public static void Rtb(WingScope scope) => WingOrders.Run(WingOrder.Of(OrderKind.Rtb, scope));

        public static void Refit(WingScope scope) => WingOrders.Run(WingOrder.Of(OrderKind.Refit, scope));

        public static void Dismiss() => WingOrders.Run(WingOrder.Of(OrderKind.Dismiss));

        public static void RunGrid(GridOrder order, WingScope scope)
        {
            switch (order)
            {
                case GridOrder.Splash: Splash(scope); break;
                case GridOrder.Engage: Engage(scope); break;
                case GridOrder.MyTarget: AttackTarget(scope); break;
                case GridOrder.Scout: ScoutAhead(scope); break;
                case GridOrder.Break: Disengage(scope); break;
                case GridOrder.ClearSix: ClearMySix(); break;
                case GridOrder.FormUp: FormUp(scope); break;
                case GridOrder.Patrol: PatrolHere(scope); break;
                case GridOrder.Escort: EscortMe(); break;
                case GridOrder.Call: Call(1); break;
                case GridOrder.Bogey: BogeyDope(); break;
                case GridOrder.Rtb: Rtb(scope); break;
                case GridOrder.Refit: Refit(scope); break;
                case GridOrder.TakeOff: TakeOff(scope); break;
                case GridOrder.Rescue: Rescue(scope); break;
                case GridOrder.Ecm: WingOrders.Run(WingOrder.Of(OrderKind.Ecm, scope)); break;
            }
        }

        public static float MoveAheadMetres = 10000f, PatrolHalfMetres = 10000f, OrderHeightMin = 50f, ScoutAheadMetres = 20000f;

        public static void OrbitHere() => OrbitHere(default);

        public static void OrbitHere(WingScope scope) => Order(p => WingTask.Orbit(Point(p, 0f, 0f)), scope);

        public static void HoldHere(WingScope scope) =>
            Order(p => WingTask.Hold(Point(p, 0f, 0f), Vec3.HeadingDeg(p.transform.forward.ToVec3())), scope);

        public static void Rescue(WingScope scope) => WingOrders.Run(WingOrder.Of(OrderKind.Rescue, scope));

        public static void MoveAhead() => MoveAhead(default);

        public static void MoveAhead(WingScope scope) => Order(p => WingTask.Move(Point(p, MoveAheadMetres, 0f)), scope);

        public static void ScoutAhead(WingScope scope) => Order(p =>
        {
            WingTask t = WingTask.Move(Point(p, ScoutAheadMetres, 0f));
            t.Scout = true;
            return t;
        }, scope);

        public static void PatrolHere(WingScope scope) =>
            Order(p => WingTask.Patrol(false, Point(p, -PatrolHalfMetres, 0f), Point(p, PatrolHalfMetres, 0f)), scope);

        private static Waypoint Point(Aircraft p, float forward, float right)
        {
            Vec3 at = p.GlobalPosition().ToVec3();
            Vec3 f = p.transform.forward.ToVec3().Horizontal;
            f = f.SqrLength > 1e-4f ? f.Normalized : Vec3.Forward;
            Vec3 there = at + f * forward + new Vec3(f.Z, 0f, -f.X) * right;
            Waypoint w = Waypoint.At(there.X, there.Z);

            w.Altitude = p.radarAlt > OrderHeightMin ? at.Y : float.NaN;
            return w;
        }

        private static void Order(Func<Aircraft, WingTask> make, WingScope scope)
        {
            if (!Ready(out WingService w)) return;
            if (w.Player == null)
            {
                WingToast.Show("Not flying");
                return;
            }
            WingOrders.Run(WingOrder.Tasked(make(w.Player), scope));
        }

        public static void Engage() => Engage(default);

        public static void Engage(WingScope scope) => WingOrders.Run(WingOrder.Of(OrderKind.Engage, scope));

        public static float GoHighMetres = 300f, GoLowMetres = -150f;

        public static void Stack(float metres, string what) => WingOrders.Run(new WingOrder { Kind = OrderKind.Stack, Number = metres, Text = what });

        public static void Afterburner(bool allowed) => WingOrders.Run(new WingOrder { Kind = OrderKind.Afterburner, Flag = allowed });

        public static void BuddyAttack()
        {
            if (!Ready(out WingService w) || w.Player == null) return;
            List<Unit> targets = SelectedEnemies(w.Player);
            if (targets.Count == 0)
            {
                WingToast.Show("Buddy attack: select a target first");
                return;
            }

            var pair = new List<uint>();
            foreach (WingMember m in w.Members)
                if (m.Sendable && w.PairOf(m) == 1 && (object)m.Aircraft != null) pair.Add(m.Aircraft.persistentID.Id);
            if (pair.Count == 0)
            {
                WingToast.Show("Buddy attack: no second element");
                return;
            }
            WingOrders.Run(new WingOrder { Kind = OrderKind.Attack, Units = Ids(targets), Scope = WingScope.OfMembers(pair.ToArray()) });
        }

        public static void AttackTarget() => AttackTarget(default);

        public static void AttackTarget(WingScope scope)
        {
            if (!Ready(out WingService w) || w.Player == null) return;
            List<Unit> targets = SelectedEnemies(w.Player);
            if (targets.Count == 0)
            {
                WingToast.Show("No enemy target selected");
                return;
            }
            WingOrders.Run(new WingOrder { Kind = OrderKind.Attack, Units = Ids(targets), Scope = scope });
        }

        private static uint[] Ids(List<Unit> units)
        {
            int n = Math.Min(units.Count, WingOrder.MaxUnits);
            var ids = new uint[n];
            for (int i = 0; i < n; i++) ids[i] = units[i].persistentID.Id;
            return ids;
        }

        public static void Splash() => Splash(default);

        public static void Splash(WingScope scope)
        {
            if (!Ready(out WingService w) || w.Player == null) return;
            List<Unit> targets = SelectedEnemies(w.Player);
            if (targets.Count == 0)
            {
                WingToast.Show("Splash: select a target first");
                return;
            }
            WingOrders.Run(new WingOrder { Kind = OrderKind.Splash, Units = new[] { targets[0].persistentID.Id }, Scope = scope });
        }

        public static void ClearMySix() => WingOrders.Run(WingOrder.Of(OrderKind.ClearSix));

        public static void BogeyDope() => WingOrders.Run(WingOrder.Of(OrderKind.BogeyDope));

        public static bool BogeyDopeCall(WingService w, out string answer)
        {
            WingChatter radio = WingChatter.Instance;
            if (radio != null) return radio.BogeyDope(w, out answer);
            answer = "No wingmen to ask";
            return false;
        }

        public static void Disengage() => Disengage(default);

        public static void Disengage(WingScope scope) => WingOrders.Run(WingOrder.Of(OrderKind.BreakOff, scope));

        private static List<Unit> SelectedEnemies(Aircraft player)
        {
            var enemies = new List<Unit>();
            List<Unit> targets = player.weaponManager != null ? player.weaponManager.GetTargetList() : null;
            if (targets == null) return enemies;
            foreach (Unit u in targets)
                if (u != null && !u.disabled && u.NetworkHQ != null && u.NetworkHQ != player.NetworkHQ) enemies.Add(u);
            return enemies;
        }

        public static void EscortMe() => WingOrders.Run(WingOrder.Of(OrderKind.EscortMe));

        public static AircraftDefinition CallAirframe()
        {
            string name = WingSettings.Instance.CallAirframe.Value;
            if (string.IsNullOrWhiteSpace(name)) return null;
            var catalogue = Encyclopedia.i != null ? Encyclopedia.i.aircraft : null;
            if (catalogue != null)
                foreach (AircraftDefinition d in catalogue)
                    if (d != null && string.Equals(d.unitName, name.Trim(), StringComparison.OrdinalIgnoreCase)) return d;
            WingToast.Show($"Unknown airframe '{name}'; calling your own type");
            return null;
        }

        private static bool Ready(out WingService w)
        {
            w = WingService.Instance;
            if (w?.Selection != null) return true;
            WingToast.Show("Wing Command is not ready");
            return false;
        }
    }
}
