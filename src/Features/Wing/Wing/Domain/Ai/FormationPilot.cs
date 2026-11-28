using System;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Orders;

namespace BoscaliSummer.Features.Wing.Domain.Ai
{
    internal sealed class FormationPilot
    {
        public readonly IFlightPipeline Pipeline;
        public readonly RejoinPlanner Rejoin = new RejoinPlanner();
        public readonly PilotMind Mind = new PilotMind();
        public readonly RolePolicy Roles = new RolePolicy();
        public readonly MissileDefence Defence = new MissileDefence();

        public readonly ReactionManeuver Reaction = new ReactionManeuver();

        public MissileThreat Threat;
        public DefenceCommand LastDefence;

        public int Slot;

        public int Seat;
        public float Precision = 1f, Aggression = 0.5f, Clearance = 60f;

        public float ReactionDelta, BreakRange;

        public bool GuardOff, Pressing;
        public bool AfterburnerAllowed = true;
        public FlightIntent LastIntent;
        public GuidanceCommand LastGuidance;
        public RejoinOutput LastRejoin;
        public ControlOutput LastOutput;
        private HoldOrbit orbit;
        private BehaviourId beforeDefend;
        private bool overrideWas, trackPending;
        private bool gcasWas, emergencyWas;
        private int conversions;

        public FormationPilot(int slot, AirframeClass cls)
        {
            Slot = slot;
            Seat = slot;
            Pipeline = FlightStack.NewPipeline(cls);
        }

        public void Track(in AircraftState s, in ControlOutput applied, AirframeProfile p) => Pipeline.Track(s, applied, p);

        public ControlOutput Step(WingFrame frame, in AircraftState s, AirframeProfile p, float time, float dt,
            WingEventRing events)
        {
            SlotTarget slot = frame.Slots[Slot];
            LeaderEstimate leader = frame.Leader;

            float usable = p.Class == AirframeClass.Rotary ? p.CruiseSpeed : AfterburnerAllowed && p.HasAfterburner ? p.MaxSpeed : p.MilSpeed;
            Rejoin.LaneStepM = Math.Max(RejoinPlanner.LaneStep,
                CollisionBias.RadiusFor(p.MaxRadius, frame.Spacing) + RejoinPlanner.LaneClearance);
            LastRejoin = Rejoin.Step(s, slot, leader, Slot + 1, frame.Spacing, usable, frame.StaggerClear[Slot], dt, frame.Stack);
            if (LastRejoin.FallingBehindStarted) Log(events, time, WingEventKind.FallingBehind);
            if (LastRejoin.FallingBehindCleared) Log(events, time, WingEventKind.FallingBehindCleared);

            BehaviourId basis = Mind.Current == BehaviourId.Defend ? beforeDefend : Mind.Current;
            RefState home = basis == BehaviourId.StationKeep ? slot.Ref
                : basis == BehaviourId.Trail && frame.TrailValid[Slot] ? frame.TrailRef[Slot]
                : basis == BehaviourId.HoldOverhead ? new RefState(HoldCenter(leader), leader.Vel, Vec3.Zero)
                : LastRejoin.Ref;
            LastDefence = Defence.Step(Threat, s, home, Precision, dt, ReactionDelta, BreakRange, GuardOff, Pressing);
            if (LastDefence.Active != (Mind.Current == BehaviourId.Defend))
            {
                BehaviourId was = Mind.Current;
                BehaviourId to = LastDefence.Active ? BehaviourId.Defend : BehaviourId.Rejoin;
                if (LastDefence.Active) beforeDefend = was;

                if (was == BehaviourId.React) Reaction.End();
                Mind.Force(to);
                Transition(events, time, was, to, LastDefence.Active ? TransitionReason.MissileInbound : TransitionReason.MissileClear);
            }

            RefState reaction = default;
            if (Mind.Current == BehaviourId.React)
            {
                reaction = Reaction.Step(s, LastRejoin.Ref, dt, out bool done);
                if (done)
                {
                    Reaction.End();
                    Mind.Force(BehaviourId.Rejoin);
                    Transition(events, time, BehaviourId.React, BehaviourId.Rejoin, TransitionReason.ManeuverDone);
                }
            }

            Roles.Tick(new RoleInput
            {
                AnchorSpeed = leader.Speed,
                MinSpeed = p.MinimumSpeed(1f),

                TopSpeed = p.Class == AirframeClass.Rotary ? p.CruiseSpeed : 0f,
            }, dt, out _);
            var mind = new MindInput
            {
                Sigma = LastRejoin.Sigma,
                SlotError = (slot.Ref.Pos - s.Pos).Length,
                Spacing = frame.Spacing,
                Role = Roles.Current,
                LeaderFlying = leader.Flying,
                LeaderLost = frame.LeaderLost,
            };
            if (Mind.Tick(mind, dt, out BehaviourId from, out TransitionReason reason))
            {
                Transition(events, time, from, Mind.Current, reason);
                if (Mind.Current == BehaviourId.HoldOverhead) orbit.Begin(HoldCenter(leader), OrbitSpeed(p), s.Pos);
            }

            RefState reference = LastRejoin.Ref;
            float spacing = frame.Spacing;
            if (Mind.Current == BehaviourId.StationKeep) reference = slot.Ref;

            else if (Mind.Current == BehaviourId.Trail) reference = frame.TrailValid[Slot] ? frame.TrailRef[Slot] : LastRejoin.Ref;
            else if (Mind.Current == BehaviourId.HoldOverhead)
            {
                bool anchored = !frame.LeaderLost && leader.Flying;
                reference = orbit.Step(HoldCenter(leader), anchored ? leader.Vel : Vec3.Zero, dt);
                spacing = 0f;
            }
            else if (Mind.Current == BehaviourId.Defend) reference = LastDefence.Ref;
            else if (Mind.Current == BehaviourId.React) reference = reaction;

            float aggression = Mind.Current == BehaviourId.Defend ? MissileDefence.DefendAggression
                : Mind.Current == BehaviourId.React ? ReactionManeuver.Aggression : Aggression;
            bool overriding = DefenceThrottle(Mind.Current == BehaviourId.Defend, s, p, out bool idle);
            if ((overrideWas && !overriding) || trackPending) Pipeline.Track(s, LastOutput, p);
            overrideWas = overriding;
            trackPending = false;

            LastIntent = new FlightIntent
            {
                Ref = reference,
                Limits = new SpeedLimits(p.MinimumSpeed(1f), p.MaxSpeed, AfterburnerAllowed, true),
                Precision = Precision,
                Aggression = aggression,
                Spacing = spacing,
                TerrainClearance = Clearance,
                HasHeading = Mind.Current != BehaviourId.HoldOverhead && Mind.Current != BehaviourId.Defend && Mind.Current != BehaviourId.React,
                HeadingDeg = Vec3.HeadingDeg(leader.Track),
            };
            GuidanceCommand guidance = LastGuidance = Pipeline.Guide(LastIntent, s, p);
            var ctx = new LimitContext
            {
                FloorY = FormationWing.FloorFor(frame, Slot, (slot.Ref.Pos - s.Pos).Horizontal.Length),
                NearFloorY = frame.NearFloorY[Slot], HasNearFloor = frame.HasNearFloor[Slot],
                Clearance = Clearance, Aggression = aggression, CollisionBias = frame.Bias[Slot],
            };
            LastOutput = Pipeline.Step(guidance, s, ctx, p, dt);
            if (overriding)
            {
                LastOutput.Throttle = idle ? 0f : 1f;
                LastOutput.Airbrake = false;
            }

            if (Pipeline is TiltwingPipeline tilt && tilt.Conversions != conversions)
            {
                conversions = tilt.Conversions;
                Log(events, time, WingEventKind.Converted);
            }
            bool gcas = Pipeline.GcasActive;
            if (gcas && !gcasWas) Log(events, time, WingEventKind.GcasActivated);
            gcasWas = gcas;
            bool emergency = frame.Emergency[Slot];
            if (emergency && !emergencyWas) Log(events, time, WingEventKind.CollisionEmergency);
            emergencyWas = emergency;
            return LastOutput;
        }

        public ControlOutput FlyIntent(in FlightIntent intent, WingFrame frame, in AircraftState s, AirframeProfile p, float dt)
        {
            LastDefence = Defence.Step(Threat, s, intent.Ref, Precision, dt, ReactionDelta, BreakRange, GuardOff, Pressing);
            FlightIntent fly = intent;
            if (LastDefence.Active)
            {
                fly.Ref = LastDefence.Ref;

                fly.Limits = new SpeedLimits(p.MinimumSpeed(1f), p.MaxSpeed, AfterburnerAllowed, true);
                fly.Aggression = MissileDefence.DefendAggression;
                fly.HasHeading = false;
            }
            bool overriding = DefenceThrottle(LastDefence.Active, s, p, out bool idle);
            if ((overrideWas && !overriding) || trackPending) Pipeline.Track(s, LastOutput, p);
            overrideWas = overriding;
            trackPending = false;
            LastIntent = fly;
            GuidanceCommand guidance = LastGuidance = Pipeline.Guide(fly, s, p);
            bool near = frame.HasNearFloor[Slot];
            var ctx = new LimitContext
            {
                FloorY = near ? frame.NearFloorY[Slot] : float.NaN, NearFloorY = frame.NearFloorY[Slot], HasNearFloor = near,
                Clearance = Clearance, Aggression = fly.Aggression, CollisionBias = frame.Bias[Slot],
            };
            LastOutput = Pipeline.Step(guidance, s, ctx, p, dt);
            if (overriding)
            {
                LastOutput.Throttle = idle ? 0f : 1f;
                LastOutput.Airbrake = false;
            }
            return LastOutput;
        }

        private bool DefenceThrottle(bool defending, in AircraftState s, AirframeProfile p, out bool idle)
        {
            bool fixedWing = Pipeline is FixedWingPipeline || (Pipeline is TiltwingPipeline tw && tw.Mode == TiltwingMode.Plane);
            idle = LastDefence.Idle && s.Tas >= MissileDefence.IdleMinSpeedFactor * p.MinimumSpeed(1f) && !Pipeline.GcasActive;
            return fixedWing && defending && (idle || LastDefence.Full);
        }

        public void EndDefence(float time, WingEventRing events)
        {
            Defence.End();
            Threat = default;
            if (overrideWas) trackPending = true;
            overrideWas = false;
            Reaction.End();
            BehaviourId from = Mind.Current;
            if (from != BehaviourId.Defend && from != BehaviourId.React) return;
            Mind.Force(BehaviourId.Rejoin);
            Transition(events, time, from, BehaviourId.Rejoin, TransitionReason.Commanded);
        }

        public string React(in ReactionOrder o, in AircraftState s, float agl, AirframeProfile p, float time, WingEventRing events)
        {
            BehaviourId from = Mind.Current;
            if (from == BehaviourId.Defend) return "defending";
            if (from == BehaviourId.React && Reaction.Elapsed < ReactionManeuver.MinDwell) return "still maneuvering";
            string why = ReactionManeuver.Refusal(o.Kind, s, agl, p, o.HasThreat);
            if (why != null) return why;
            Reaction.Begin(o, s);
            Mind.Force(BehaviourId.React);
            Transition(events, time, from, BehaviourId.React, TransitionReason.Commanded);
            return null;
        }

        public void FormUp(float time, WingEventRing events)
        {
            BehaviourId from = Mind.Current;

            if (from == BehaviourId.Defend) return;
            Reaction.End();
            if (!Mind.Force(BehaviourId.Rejoin)) return;
            Transition(events, time, from, BehaviourId.Rejoin, TransitionReason.Commanded);
        }

        private void Transition(WingEventRing events, float time, BehaviourId from, BehaviourId to, TransitionReason reason) =>
            events?.Push(new WingEvent { Time = time, Member = Seat, Kind = WingEventKind.BehaviourChanged, From = from, To = to, Reason = reason });

        private Vec3 HoldCenter(in LeaderEstimate leader) =>
            new Vec3(leader.Pos.X, leader.Pos.Y + HoldOrbit.BaseHeight + HoldOrbit.SlotHeight * (Slot + 1), leader.Pos.Z);

        internal static float OrbitSpeed(AirframeProfile p) => Math.Max(1.5f * p.MinimumSpeed(1f), 0.75f * p.CruiseSpeed);

        internal void Log(WingEventRing events, float time, WingEventKind kind) =>
            events?.Push(new WingEvent { Time = time, Member = Seat, Kind = kind });
    }
}
