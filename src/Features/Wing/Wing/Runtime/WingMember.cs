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
    internal sealed class WingMember
    {
        public readonly Aircraft Aircraft;
        public readonly Pilot Pilot;
        public readonly FormationPilot Brain;

        public readonly RadarJammerPulser Jammer = new RadarJammerPulser();
        public float JamUntil = float.NaN;
        public readonly AircraftSensor Sensor = new AircraftSensor();
        public readonly AirframeProfile Profile;
        public readonly FaultGuard Faults = new FaultGuard();
        public WingFlightState State;

        public GroundPilot Ground;

        public RecoveryPilot Recovery;

        public RecoveryIntent PendingRecovery;
        public bool HasPendingRecovery, ReserveNow;

        public bool Flew;
        public readonly BingoMonitor Bingo = new BingoMonitor();
        public float BingoClock, BingoFieldAt;

        public float StoppedSince = float.NaN;

        public Airbase ListedAt;
        public float ListedUntil;

        public bool EjectBlocked;

        public bool PadHeld;

        public bool Engaged;
        public Unit AssignedTarget;

        public float NoTargetClock;

        public float TakenBackAt = float.NegativeInfinity;

        public float TargetLost;

        public Missile ThreatMissile;

        public readonly FireCadence Cadence = new FireCadence();

        public SettlePilot Settle;

        public float RollTraceAt;

        public readonly TerrainFloor OwnFloor = new TerrainFloor();

        public PerkEffects Perks = PerkEffects.None;

        public int Voice;

        public SettleJob Job;

        public Unit RescueTarget;
        public Unit StandingTarget;
        public WingMissileSeeker ThreatSeeker;

        public int ThreatSerial;

        public string LandingMode = "";
        public float LandingModeClock;
        public string ThreatSeekerType, ThreatChoice;

        public ControlOutput GroundOutput;
        public bool StopLogged;
        public Airbase BingoField;

        public int Id;
        public AircraftState Last;
        public float NearFloorY = float.NaN;
        public float NoFbwSeconds;
        public bool Released;

        public readonly DamageWatch Damage = new DamageWatch();

        public WinchesterLatch Winchester;

        public float Ammo = 1f;

        public RadarGate RadarGate;

        public WingMember(Aircraft aircraft, int slot, AirframeProfile profile)
        {
            Aircraft = aircraft;
            Pilot = aircraft.pilots[0];
            Brain = new FormationPilot(slot, profile.Class);
            Profile = profile;
        }

        public int Seat;
        public int Number => Seat + 2;

        public bool OnGround => Ground != null && !Ground.Done;

        public bool Sendable => !Released && Alive && !OnGround && Recovery == null && Settle == null;

        public bool Alive => Aircraft != null && !Aircraft.disabled && !Aircraft.HasEjected() && Pilot != null && !Pilot.dead && !Pilot.ejected;
    }
}
