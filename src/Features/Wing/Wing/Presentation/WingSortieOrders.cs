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
using BoscaliSummer.Features.Wing.Domain.Pure;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Presentation.Wmc;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Presentation
{
    internal sealed class WingSortieOrders : IWingSortieOrders, IWingService
    {
        private readonly WingSortieTally tally = new WingSortieTally();
        private Unit target;
        private float x, z;
        private bool own, attacking;
        private float accumulated;

        public static WingSortieOrders Current { get; private set; }

        internal int AutoFormUps { get; private set; }

        internal float OrbitMax { get; private set; }

        internal int LastSortieId => tally.SortieId;

        public string Name => "Sorties";
        public void Activate() { Current = this; tally.Clear(); target = null; AutoFormUps = 0; OrbitMax = 0f; accumulated = 0f; }
        public void Deactivate() { tally.Clear(); target = null; if (Current == this) Current = null; }
        public void FixedTick(float dt) { }

        internal static void OnPlayerOrder(WingOrder order)
        {
            WingSortieOrders s = Current;
            if (s == null || s.own || !s.tally.Active || s.tally.Ended || !PlanRules.Holds(order.Kind)) return;
            s.tally.End(WingSortieState.Recalled);
        }

        public string Refusal(in WingSortieOrder order)
        {
            if (WingNet.ClientOnly) return WingSortieRules.HostOnly;
            if (order.Intent == WingSortieIntent.None) return string.IsNullOrEmpty(order.Why) ? WingSortieRules.NoTask : order.Why;
            WingService w = WingService.Instance;
            if (w?.Selection == null) return WingSortieRules.NotReady;
            if (w.Player == null) return WingSortieRules.NotFlying;
            int sendable = 0;
            foreach (WingMember m in w.Members) if (m.Sendable) sendable++;
            if (sendable == 0) return w.Members.Count == 0 ? WingSortieRules.NoWing : WingSortieRules.NoneFlying;
            if (!order.Accepted) return WingSortieRules.NotAccepted;
            if (!float.IsFinite(order.X) || !float.IsFinite(order.Z)) return WingSortieRules.NoPosition;
            if (order.Intent != WingSortieIntent.Destroy) return null;
            if (!new PersistentID { Id = order.TargetId }.TryGetUnit(out Unit u) || u == null || u.disabled) return WingSortieRules.TargetDown;
            FactionHQ hq = w.Player.NetworkHQ;
            if (u.NetworkHQ == null || u.NetworkHQ == hq) return WingSortieRules.NotHostile;
            if (!Tracked(hq, u)) return null;
            if (!w.CanAttackAny(u)) return WingSortieRules.NoWeapon;
            float reach = WingSortieRules.AttackReach(CombatSupervisor.LeashMetres);
            GlobalPosition lead = (w.LeaderUnit ?? w.Player).GlobalPosition(), at = u.GlobalPosition();
            float distance = (float)System.Math.Sqrt((lead.x - at.x) * (lead.x - at.x) + (lead.z - at.z) * (lead.z - at.z));
            return distance > reach ? WingSortieRules.TooFar(distance, reach) : null;
        }

        private static bool Tracked(FactionHQ hq, Unit u) =>
            hq != null && hq.GetTrackingData(u.persistentID) != null && hq.IsTargetPositionAccurate(u, WingService.TargetAccuracyMetres);

        public bool Send(in WingSortieOrder order, out string answer)
        {
            string why = Refusal(in order);
            if (why != null) { answer = why; return false; }
            WingService w = WingService.Instance;
            Unit unit = null;
            bool tracked = false;
            if (order.Intent == WingSortieIntent.Destroy)
            {
                new PersistentID { Id = order.TargetId }.TryGetUnit(out unit);
                tracked = Tracked(w.Player.NetworkHQ, unit);
            }
            bool attack = WingSortieRules.ActionFor(order.Intent, tracked) == SortieAction.Attack;
            WingOrder wingOrder;
            if (attack) wingOrder = new WingOrder { Kind = OrderKind.Attack, Units = new[] { order.TargetId }, Scope = WingScope.Wing };
            else if (order.Intent == WingSortieIntent.Cover)
                wingOrder = WingOrder.Tasked(WingTask.Cap(Waypoint.At(order.X, order.Z), WingSortieRules.CoverRadius), WingScope.Wing);
            else
            {
                WingTask scout = WingTask.Move(Waypoint.At(order.X, order.Z));
                scout.Scout = true;
                wingOrder = WingOrder.Tasked(scout, WingScope.Wing);
            }
            tally.End(WingSortieState.Recalled);
            own = true;
            OrderResult r;
            try { r = WingOrders.Run(wingOrder); }
            finally { own = false; }
            if (!r.Accepted) { answer = string.IsNullOrEmpty(r.Reason) ? WingSortieRules.NoTask : r.Reason; return false; }
            tally.Begin(order.SortieId, order.Intent, order.SecondsRemaining > 0f ? w.MissionTime + order.SecondsRemaining : 0f);
            target = unit; x = order.X; z = order.Z; attacking = attack; OrbitMax = 0f; accumulated = 0f;
            answer = order.Intent == WingSortieIntent.Destroy && !tracked ? WingSortieRules.NotTracked : (r.Ack ?? "");
            return true;
        }

        public bool Recall(int sortieId, out string answer)
        {
            if (tally.Active && tally.SortieId == sortieId && tally.End(WingSortieState.Recalled))
            {
                FormUp();
                answer = "Wing recalled: forming up.";
                return true;
            }
            answer = "The wing is not on this sortie.";
            return false;
        }

        public void Release(int sortieId)
        {
            if (tally.Active && tally.SortieId == sortieId && tally.End(WingSortieState.Done)) FormUp();
        }

        public bool TryGetStatus(int sortieId, out WingSortieStatus status)
        {
            status = default;
            if (WingNet.ClientOnly || !tally.Active || tally.SortieId != sortieId) return false;
            status = new WingSortieStatus(sortieId, tally.State, tally.Wingmen, tally.TargetDown, WingSortieRules.Words(tally.State, tally.Intent, tally.Wingmen));
            return true;
        }

        public void Tick(float dt)
        {
            accumulated += dt;
            if (accumulated < 1f) return;
            accumulated = 0f;
            WingService w = WingService.Instance;
            if (w == null || !tally.Active || tally.Ended) return;
            int flying = 0;
            bool onStation = false;
            foreach (WingMember m in w.Members)
            {
                if (!m.Sendable) continue;
                flying++;
                float dx = m.Last.Pos.X - x, dz = m.Last.Pos.Z - z;
                float d = (float)System.Math.Sqrt(dx * dx + dz * dz);
                if (d > OrbitMax) OrbitMax = d;
                onStation |= attacking ? m.Engaged && ReferenceEquals(m.AssignedTarget, target) : d <= WingSortieRules.CoverRadius;
            }
            bool gone = tally.Intent == WingSortieIntent.Destroy && (target == null || target.disabled);
            tally.Step(w.MissionTime, flying, gone, onStation);
            if (tally.Ended && tally.State == WingSortieState.Done) FormUp();
        }

        private void FormUp()
        {
            AutoFormUps++;
            own = true;
            try { WingOrders.Run(WingOrder.Of(OrderKind.FormUp)); }
            finally { own = false; }
        }
    }
}
