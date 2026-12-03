using System;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;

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
        public int Slot, Seat;
        public float Precision = 1f, Aggression = 0.5f, Clearance = 60f;
        public float ReactionDelta, BreakRange;
        public bool GuardOff, Pressing;
        public bool AfterburnerAllowed = true;
        public FlightIntent LastIntent;
        public GuidanceCommand LastGuidance;
        public RejoinOutput LastRejoin;
        public ControlOutput LastOutput;

        private WingFrame assignedFrame;
        private int assignedRevision, assignedSlot;
        private HoldOrbit orbit;
        private bool heldLastStep, throttleOverridden, trackPending, gcasActive, collisionEmergency;
        private int conversions;

        public FormationPilot(int slot, AirframeClass cls)
        {
            Seat = Slot = slot;
            Pipeline = FlightStack.NewPipeline(cls);
        }

        public void Track(in AircraftState s, in ControlOutput applied, AirframeProfile p)
        {
            Pipeline.Track(s, applied, p);
            LastOutput = applied;
            throttleOverridden = trackPending = false;
        }

        public ControlOutput Step(WingFrame frame, in AircraftState s, AirframeProfile profile, float time, float dt,
            WingEventRing events)
        {
            if (assignedFrame != frame || assignedSlot != Slot || assignedRevision != frame.Revision)
            {
                assignedFrame = frame;
                assignedSlot = Slot;
                assignedRevision = frame.Revision;
                Rejoin.Reset();
                Roles.Reset();
                if (Mind.Current == BehaviourId.HoldOverhead)
                    Mind.Force(BehaviourId.HoldOverhead);
                else if (Mind.Current == BehaviourId.Rejoin || Mind.Current == BehaviourId.StationKeep || Mind.Current == BehaviourId.Trail)
                    SetBehaviour(BehaviourId.Rejoin, TransitionReason.Commanded, time, events);
            }

            var slot = frame.Slots[Slot];
            var leader = frame.Leader;
            float slotError = (slot.Ref.Pos - s.Pos).Length;
            float cruise = profile.Class == AirframeClass.Rotary ? profile.CruiseSpeed
                : AfterburnerAllowed && profile.HasAfterburner ? profile.MaxSpeed : profile.MilSpeed;
            Rejoin.LaneStepM = Math.Max(RejoinPlanner.LaneStep,
                CollisionBias.RadiusFor(profile.MaxRadius, frame.Spacing) + RejoinPlanner.LaneClearance);
            LastRejoin = Rejoin.Step(s, slot, leader, Slot + 1, frame.Spacing, cruise, frame.StaggerClear[Slot], dt, frame.Stack);
            if (LastRejoin.FallingBehindStarted) Log(events, time, WingEventKind.FallingBehind);
            if (LastRejoin.FallingBehindCleared) Log(events, time, WingEventKind.FallingBehindCleared);

            if (frame.LeaderLost) Roles.Reset();
            else Roles.Tick(new RoleInput
            {
                AnchorSpeed = leader.Speed, MinSpeed = profile.MinimumSpeed(1f),
                TopSpeed = profile.Class == AirframeClass.Rotary ? profile.CruiseSpeed : 0f,
            }, dt, out _);

            var input = new MindInput
            {
                Sigma = LastRejoin.Sigma, SlotError = slotError, Spacing = frame.Spacing,
                LeaderFlying = leader.Flying, LeaderLost = frame.LeaderLost, Role = Roles.Current,
            };
            // Only the active override can consume a command. Formation is evaluated
            // again on the very step the game returns control.
            RefState home = Mind.Current == BehaviourId.StationKeep ? slot.Ref
                : Mind.Current == BehaviourId.Trail && frame.TrailValid[Slot] ? frame.TrailRef[Slot] : LastRejoin.Ref;
            UpdateDefence(s, home, dt);
            RefState reference = LastRejoin.Ref;
            if (LastDefence.Active)
            {
                if (Mind.Current == BehaviourId.React) Reaction.End();
                SetBehaviour(BehaviourId.Defend, TransitionReason.MissileInbound, time, events);
                reference = LastDefence.Ref;
            }
            else
            {
                if (Mind.Current == BehaviourId.Defend)
                    SetBehaviour(BehaviourId.Rejoin, TransitionReason.MissileClear, time, events);
                if (Mind.Current == BehaviourId.React)
                {
                    reference = Reaction.Step(s, LastRejoin.Ref, dt, out bool done);
                    if (done)
                    {
                        Reaction.End();
                        SetBehaviour(BehaviourId.Rejoin, TransitionReason.ManeuverDone, time, events);
                    }
                }
                if (Mind.Current != BehaviourId.React)
                {
                    if (Mind.Tick(input, dt, out BehaviourId from, out TransitionReason reason))
                        Transition(events, time, from, Mind.Current, reason);
                    reference = FormationReference(frame, s, profile, dt);
                }
            }

            BehaviourId current = Mind.Current;
            heldLastStep = current == BehaviourId.HoldOverhead;
            float aggression = current == BehaviourId.Defend ? MissileDefence.DefendAggression
                : current == BehaviourId.React ? ReactionManeuver.Aggression : Aggression;
            var intent = new FlightIntent
            {
                Ref = reference, Limits = Limits(profile), Precision = Precision, Aggression = aggression,
                Spacing = heldLastStep ? 0f : frame.Spacing, TerrainClearance = Clearance,
                HasHeading = current == BehaviourId.Rejoin || current == BehaviourId.Trail || current == BehaviourId.StationKeep,
                HeadingDeg = Vec3.HeadingDeg(leader.Track),
            };
            float floor = FormationWing.FloorFor(frame, Slot, (slot.Ref.Pos - s.Pos).Horizontal.Length);
            var output = Apply(intent, frame, floor, s, profile, dt);
            ReportFlightEvents(frame, time, events);
            return output;
        }

        private RefState FormationReference(WingFrame frame, in AircraftState s, AirframeProfile profile, float dt)
        {
            switch (Mind.Current)
            {
                case BehaviourId.StationKeep: return frame.Slots[Slot].Ref;
                case BehaviourId.Trail: return frame.TrailValid[Slot] ? frame.TrailRef[Slot] : LastRejoin.Ref;
                case BehaviourId.HoldOverhead:
                    Vec3 center;
                    // A leader that flickers back into view must not drag the holding
                    // circle across the map while the mind is confirming reacquisition.
                    if (frame.LeaderLost || (heldLastStep && frame.Leader.Flying && Roles.Current != Role.HighCover))
                        center = heldLastStep ? orbit.Center : s.Pos;
                    else
                        center = frame.Leader.Pos + Vec3.Up * (HoldOrbit.BaseHeight + HoldOrbit.SlotHeight * (Slot + 1));
                    if (!heldLastStep) orbit.Begin(center, OrbitSpeed(profile), s.Pos);
                    Vec3 velocity = !frame.LeaderLost && frame.Leader.Flying && Roles.Current == Role.HighCover ? frame.Leader.Vel : Vec3.Zero;
                    return orbit.Step(center, velocity, dt);
                default: return LastRejoin.Ref;
            }
        }

        public ControlOutput FlyIntent(in FlightIntent intent, WingFrame frame, in AircraftState s, AirframeProfile p, float dt)
        {
            heldLastStep = false;
            FlightIntent fly = intent;
            UpdateDefence(s, intent.Ref, dt);
            if (LastDefence.Active)
            {
                fly.Ref = LastDefence.Ref;
                fly.Limits = Limits(p);
                fly.Aggression = MissileDefence.DefendAggression;
                fly.HasHeading = false;
            }
            float floor = frame.HasNearFloor[Slot] ? frame.NearFloorY[Slot] : float.NaN;
            return Apply(fly, frame, floor, s, p, dt);
        }

        private SpeedLimits Limits(AirframeProfile p) => new SpeedLimits(p.MinimumSpeed(1f), p.MaxSpeed, AfterburnerAllowed, true);

        private void UpdateDefence(in AircraftState state, in RefState home, float dt) =>
            LastDefence = Defence.Step(Threat, state, home, Precision, dt, ReactionDelta, BreakRange, GuardOff, Pressing);

        private ControlOutput Apply(in FlightIntent intent, WingFrame frame, float floor, in AircraftState s, AirframeProfile p, float dt)
        {
            bool plane = Pipeline is FixedWingPipeline || (Pipeline is TiltwingPipeline tw && tw.Mode == TiltwingMode.Plane);
            bool idle = LastDefence.Idle && s.Tas >= MissileDefence.IdleMinSpeedFactor * p.MinimumSpeed(1f) && !Pipeline.GcasActive;
            bool overrideThrottle = plane && LastDefence.Active && (idle || LastDefence.Full);
            if (trackPending || (throttleOverridden && !overrideThrottle)) Pipeline.Track(s, LastOutput, p);
            throttleOverridden = overrideThrottle;
            trackPending = false;

            LastIntent = intent;
            LastGuidance = Pipeline.Guide(intent, s, p);
            var context = new LimitContext
            {
                FloorY = floor, NearFloorY = frame.NearFloorY[Slot], HasNearFloor = frame.HasNearFloor[Slot],
                Clearance = Clearance, Aggression = intent.Aggression, CollisionBias = frame.Bias[Slot],
            };
            LastOutput = Pipeline.Step(LastGuidance, s, context, p, dt);
            if (overrideThrottle)
            {
                LastOutput.Throttle = idle ? 0f : 1f;
                LastOutput.Airbrake = false;
            }
            return LastOutput;
        }

        private void ReportFlightEvents(WingFrame frame, float time, WingEventRing events)
        {
            if (Pipeline is TiltwingPipeline tilt && tilt.Conversions != conversions)
            {
                conversions = tilt.Conversions;
                Log(events, time, WingEventKind.Converted);
            }
            if (Pipeline.GcasActive && !gcasActive) Log(events, time, WingEventKind.GcasActivated);
            gcasActive = Pipeline.GcasActive;
            if (frame.Emergency[Slot] && !collisionEmergency) Log(events, time, WingEventKind.CollisionEmergency);
            collisionEmergency = frame.Emergency[Slot];
        }

        public void EndDefence(float time, WingEventRing events)
        {
            Defence.End();
            Threat = default;
            LastDefence = default;
            trackPending |= throttleOverridden;
            throttleOverridden = false;
            Reaction.End();
            if (Mind.Current == BehaviourId.Defend || Mind.Current == BehaviourId.React)
                SetBehaviour(BehaviourId.Rejoin, TransitionReason.Commanded, time, events);
        }

        public string React(in ReactionOrder order, in AircraftState s, float agl, AirframeProfile p, float time, WingEventRing events)
        {
            if (Mind.Current == BehaviourId.Defend) return "defending";
            if (Mind.Current == BehaviourId.React && Reaction.Elapsed < ReactionManeuver.MinDwell) return "still maneuvering";
            string why = ReactionManeuver.Refusal(order.Kind, s, agl, p, order.HasThreat);
            if (why != null) return why;
            Reaction.Begin(order, s);
            SetBehaviour(BehaviourId.React, TransitionReason.Commanded, time, events);
            return null;
        }

        public void FormUp(float time, WingEventRing events)
        {
            if (Mind.Current == BehaviourId.Defend) return;
            Reaction.End();
            Rejoin.Reset();
            SetBehaviour(BehaviourId.Rejoin, TransitionReason.Commanded, time, events);
        }

        private void SetBehaviour(BehaviourId next, TransitionReason why, float time, WingEventRing events)
        {
            var from = Mind.Current;
            if (Mind.Force(next)) Transition(events, time, from, next, why);
        }

        private void Transition(WingEventRing events, float time, BehaviourId from, BehaviourId to, TransitionReason reason) =>
            events?.Push(new WingEvent { Time = time, Member = Seat, Kind = WingEventKind.BehaviourChanged, From = from, To = to, Reason = reason });

        internal static float OrbitSpeed(AirframeProfile p) => Math.Max(1.5f * p.MinimumSpeed(1f), 0.75f * p.CruiseSpeed);

        internal void Log(WingEventRing events, float time, WingEventKind kind) =>
            events?.Push(new WingEvent { Time = time, Member = Seat, Kind = kind });
    }
}
