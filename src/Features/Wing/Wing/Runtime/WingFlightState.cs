using UnityEngine;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed class WingFlightState : PilotBaseState
    {
        private WingService owner;
        private readonly WingMember member;
        private bool handbackStarted;

        public WingFlightState(WingService owner, WingMember member)
        {
            this.owner = owner;
            this.member = member;
            stateDisplayName = "wing command";
        }

        public override void EnterState(Pilot pilot)
        {
            this.pilot = pilot;
            aircraft = pilot.aircraft;
            controlInputs = aircraft.GetInputs();
            aircraft.SetFlightAssist(true);

            if (!member.OnGround && aircraft.gearState != LandingGear.GearState.LockedRetracted) aircraft.SetGear(false);
            switch (member.Profile.Class)
            {
                case AirframeClass.Rotary:
                    var controlsFilter = aircraft.GetControlsFilter();
                    if (controlsFilter != null) controlsFilter.SetAutoHover(false);
                    controlInputs.customAxis1 = RotaryController.AuxNeutral;
                    break;
                case AirframeClass.FixedWing:
                    controlInputs.customAxis1 = 1f;
                    break;
            }

            member.Sensor.Restart();
            member.Last = member.Sensor.Read(aircraft, Time.fixedDeltaTime);
            member.Brain.Track(member.Last, EngineSticks.ToPure(ControlWriter.Read(controlInputs)), member.Profile);
        }

        public override void UpdateState(Pilot pilot)
        {
            // The game still dispatches UpdateState while physics ownership is changing.
            if (owner == null) HandBack();
        }

        public override void FixedUpdateState(Pilot pilot)
        {
            if (owner != null && !member.Released && member.CanControl && ReferenceEquals(pilot, member.Pilot))
                owner.StepMember(member);
        }

        internal void Detach() => owner = null;

        internal void HandBack(bool onGround = false)
        {
            if (handbackStarted || !member.CanControl || !ReferenceEquals(member.Pilot.currentState, this)) return;
            Pilot p = member.Pilot;
            Aircraft a = member.Aircraft;
            bool airborne = !onGround && a.radarAlt > a.definition.spawnOffset.y + 1f;
            PilotBaseState native = airborne ? WingService.NativeCombatState(p)
                : p.pilotType == Pilot.PilotType.Plane ? (PilotBaseState)p.AITaxiState : p.AIHeloTakeoffState;
            handbackStarted = true;
            p.SwitchState(native ?? p.parkedState);
        }

        public override void LeaveState()
        {
        }
    }
}
