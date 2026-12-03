using UnityEngine;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Presentation;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed partial class WingService
    {
        public readonly WingPlanner Planner = new WingPlanner();

        public static float AnchorAirborneHeight = 5f;

        public OrderResult Order(WingTask task) => OrderElement(0, task);

        public OrderResult OrderElement(int e, WingTask task, TransitionReason reason = TransitionReason.Commanded)
        {
            if (e < 0 || e >= ElementRoster.MaxElements || (e > 0 && !Roster.InUse(e)))
                return OrderResult.Refused("that element has no wingmen");
            if (e > 0)
            {
                if (task == null || task.Kind == TaskKind.Form)
                {
                    MergeElement(e, reason);
                    return OrderResult.Ok;
                }

                OrderResult d = PlannerOf(e).Apply(task, Snapshot(e), missionTime, Events, reason);
                if (d.Accepted) WingOf(e)?.ResetLeader();
                WingLog.Logger.LogInfo(d.Accepted
                    ? $"[Wing] element {ElementRoster.Letter(e)}: task {(task != null ? task.Kind : TaskKind.Form)} ordered"
                    : $"[Wing] element {ElementRoster.Letter(e)}: task refused: {d.Reason}");
                return d;
            }
            OrderResult r = Planner.Apply(task, Snapshot(0), missionTime, Events, reason);

            if (r.Accepted && task != null && task.Kind != TaskKind.Form && Escorting)
            {
                Anchor = null;
                Escorting = false;
            }
            WingLog.Logger.LogInfo(r.Accepted
                ? $"[Wing] task {(task != null ? task.Kind : TaskKind.Form)} ordered"
                : $"[Wing] task {(task != null ? task.Kind : TaskKind.Form)} refused: {r.Reason}");
            return r;
        }

        public string TaskRefusal(WingTask task) =>
            task == null || task.Kind == TaskKind.Form ? null : WingPlanner.Validate(task, Snapshot(-1));

        public bool SkipLeg(int e) => e >= 0 && e < ElementRoster.MaxElements &&
            (e == 0 || Roster.InUse(e)) && PlannerOf(e).Skip(Snapshot(e), missionTime, Events);

        private bool plannerWas;

        private void StepPlanner(float dt)
        {
            for (int e = 1; e < ElementRoster.MaxElements; e++)
            {
                WingPlanner p = planners[e];
                if (p == null || !p.Active || !Roster.InUse(e)) continue;
                p.Step(Snapshot(e), missionTime, dt, Events);
                Settle(e, p.TakeArrival());
            }
            if (Planner.Active) Planner.Step(Snapshot(0), missionTime, dt, Events);
            Settle(0, Planner.TakeArrival());
            if (Planner.Active == plannerWas) return;
            plannerWas = Planner.Active;
            Wing?.ResetLeader();
        }

        private void Settle(int e, ArrivalAction a)
        {
            if (a != ArrivalAction.Land && a != ArrivalAction.Cargo) return;
            int n = LandHere(a == ArrivalAction.Cargo, out string refusal, m => ElementOf(m) == e);
            if (n == 0) WingToast.Show(Roster.Name(e) + ": cannot land here: " + refusal);
        }

        private AnchorSample PlayerBody()
        {
            Aircraft p = Player;
            if (!Flying(p) || IsMember(p)) return default;
            return new AnchorSample { Pos = p.GlobalPosition().ToVec3(), Vel = p.rb != null ? p.rb.velocity.ToVec3() : Vec3.Zero, Present = true };
        }

        private WingSnapshot Snapshot(int element)
        {
            var s = new WingSnapshot { FloorY = floor != null ? floor.Value : float.NaN, CruiseSpeed = float.MaxValue, AllRotary = true };
            Vec3 sum = Vec3.Zero, vel = Vec3.Zero, allSum = Vec3.Zero, allVel = Vec3.Zero;
            int airborne = 0;
            foreach (WingMember m in Members)
            {
                if (m.Released || !m.Alive || (element >= 0 && ElementOf(m) != element)) continue;
                s.Members++;
                if (m.Recovery != null)
                {
                    s.Recovering++;
                    continue;
                }
                allSum += m.Last.Pos;
                allVel += m.Last.Vel;
                s.CruiseSpeed = System.Math.Min(s.CruiseSpeed, m.Profile.CruiseSpeed);
                s.MinSpeed = System.Math.Max(s.MinSpeed, m.Profile.MinimumSpeed(1f));
                s.AllRotary &= m.Profile.Class == AirframeClass.Rotary;
                if (m.OnGround) continue;
                sum += m.Last.Pos;
                vel += m.Last.Vel;
                airborne++;
                s.WingAirborne = true;
            }
            int active = s.Members - s.Recovering;
            if (active == 0)
            {
                s.CruiseSpeed = 0f;
                s.AllRotary = false;
            }
            if (airborne > 0)
            {
                s.Centroid = sum * (1f / airborne);
                s.MeanVel = vel * (1f / airborne);
            }
            else if (active > 0)
            {
                s.Centroid = allSum * (1f / active);
                s.MeanVel = allVel * (1f / active);
            }

            Unit u = element > 0 ? null : Anchor != null ? Anchor : (Unit)Player;
            if (Alive(u))
            {
                s.AnchorPresent = true;
                s.AnchorPos = u.GlobalPosition().ToVec3();
                s.AnchorVel = u.rb != null ? u.rb.velocity.ToVec3() : Vec3.Zero;
                Transform t = u.transform;
                s.AnchorFwd = t.forward.ToVec3();

                s.AnchorBankDeg = u is Aircraft ? Vector3.SignedAngle(Vector3.Cross(Vector3.up, t.forward), t.right, t.forward) : 0f;
                s.AnchorAirborne = u is Aircraft a && a.radarAlt > AnchorAirborneHeight;
            }
            var map = NetworkSceneSingleton<LevelInfo>.i != null ? NetworkSceneSingleton<LevelInfo>.i.LoadedMapSettings : null;
            if (map != null)
            {
                s.MapHalfX = map.MapSize.x * 0.5f;
                s.MapHalfZ = map.MapSize.y * 0.5f;
            }
            return s;
        }
    }
}
