using System;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Tasks;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed partial class WingService
    {
        private void BuildFrames(in AnchorSample leader, float dt)
        {
            for (int e = 1; e < ElementRoster.MaxElements; e++)
            {
                if (Roster.InUse(e) && planners[e]?.Active != true) MergeElement(e);
            }
            AnchorSample playerBody = PlayerBody();

            for (int e = 0; e < ElementRoster.MaxElements; e++)
            {
                if (!Roster.InUse(e)) continue;
                FormationWing wing = WingOf(e);
                if (wing == null) continue;

                wing.SetFormation(wing.Frame.Definition, Selection.SpacingMetres * WingDoctrineRules.SpacingScale(DoctrineOf(e).Interval));
                int n = CollectFormationMembers(e, inputs, others, out int o);

                if (e > 0)
                    wing.Update(PlannerOf(e).Sample(), true, playerBody, inputs, n, others, o, floor.Value, Clearance,
                        AnchorRadius(AnchorKind.Aircraft), dt);
                else if (Planner.Active)
                {
                    wing.Update(leader, true, playerBody, inputs, n, others, o, floor.Value, Clearance, AnchorRadius(leader.Kind), dt);
                }
                else
                {
                    wing.Update(leader, false, default, inputs, n, others, o, floor.Value, Clearance, AnchorRadius(leader.Kind), dt);
                }
            }
        }

        internal int CollectFormationMembers(int element, WingMemberInput[] members, CollisionBody[] traffic, out int trafficCount)
        {
            int count = 0;
            trafficCount = 0;
            foreach (WingMember m in Members)
            {
                if (m.Released) continue;
                if (ElementOf(m) == element)
                {
                    m.Brain.Slot = count;
                    m.Brain.Seat = m.Seat;
                    members[count++] = Input(m);
                }
                else if (m.SampledAt == frameTime && trafficCount < traffic.Length)
                    traffic[trafficCount++] = new CollisionBody
                    {
                        Pos = m.Last.Pos, Vel = m.Last.Vel, Radius = m.Profile.MaxRadius, Rank = CollisionRank(m), Ignored = m.OnGround,
                    };
            }
            return count;
        }

        private WingMemberInput Input(WingMember m) => new WingMemberInput
        {
            State = m.Last,
            Capability = new MemberCapability
            {
                MaxSpeed = m.Profile.Class == AirframeClass.Rotary ? m.Profile.CruiseSpeed
                    : m.Brain.AfterburnerAllowed && m.Profile.HasAfterburner ? m.Profile.MaxSpeed : m.Profile.MilSpeed,
                MinSpeed = m.Profile.MinimumSpeed(1f),
            },
            Radius = m.Profile.MaxRadius,
            NearFloorY = m.NearFloorY,
            HasNearFloor = !float.IsNaN(m.NearFloorY),
            OwnFloorY = m.OwnFloor.Value,
            HasOwnFloor = !float.IsNaN(m.OwnFloor.Value),
            Role = m.Brain.Roles.Current,
            Id = m.Id,
            MissingSample = m.SampledAt != frameTime,
            Grounded = m.OnGround,
            Away = m.Engaged || m.Recovery != null || m.Settle != null
                || m.Brain.Mind.Current == BehaviourId.Defend || m.Brain.Mind.Current == BehaviourId.React,
            Rank = CollisionRank(m),
        };

        private static int CollisionRank(WingMember m) => m.Engaged || Landing(m) ? -1 : m.Seat + 1;

        public WingFrame FrameOf(WingMember m) => WingOf(ElementOf(m))?.Frame ?? Wing?.Frame;

        public int ElementOf(WingMember m) => Roster.ElementOf(m.AircraftId.Id);

        public WingPlanner PlannerOf(int e) => e == 0 ? Planner : planners[e] ?? (planners[e] = new WingPlanner(e));

        private FormationWing WingOf(int e)
        {
            if (e == 0) return Wing;
            if (wings[e] == null && Selection != null)
            {
                wings[e] = new FormationWing(ShapeOf(e), Selection.SpacingMetres);
                wings[e].Solver.StackOffset = Wing != null ? Wing.Solver.StackOffset : 0f;
            }
            return wings[e];
        }

        private void AssignSlots()
        {
            for (int e = 0; e < ElementRoster.MaxElements; e++)
            {
                int k = 0;
                foreach (WingMember m in Members)
                {
                    if (ElementOf(m) != e) continue;
                    m.Brain.Slot = k++;
                    m.Brain.Seat = m.Seat;
                }
            }
        }

        public void MergeElement(int e, TransitionReason reason = TransitionReason.Commanded)
        {
            if (e <= 0) return;

            Roster.Merge(e);
            CloseEmptyElements(reason);
            WingLog.Logger.LogInfo($"[Wing] element {ElementRoster.Letter(e)} rejoined A");
        }

        internal void CloseEmptyElements(TransitionReason reason)
        {
            for (int e = 1; e < ElementRoster.MaxElements; e++)
            {
                if (Roster.InUse(e)) continue;
                if (planners[e]?.Active == true)
                    planners[e].Apply(WingTask.Form(), default, missionTime, Events, reason);
                planners[e] = null;
                wings[e] = null;
                Settings.Forget(e);
            }
            AssignSlots();
        }

        private void ResetElements()
        {
            Roster = new ElementRoster();
            Settings.Clear();
            for (int e = 1; e < ElementRoster.MaxElements; e++)
            {
                wings[e] = null;
                planners[e] = null;
            }
        }
    }
}
