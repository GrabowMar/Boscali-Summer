using UnityEngine;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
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

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed class WingFlightState : PilotBaseState
    {
        private readonly WingMember member;

        public WingFlightState(WingMember member)
        {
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
                    aircraft.GetControlsFilter()?.SetAutoHover(false);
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
        }

        public override void FixedUpdateState(Pilot pilot) => WingService.Instance?.StepMember(member);

        public override void LeaveState()
        {
        }
    }
}
