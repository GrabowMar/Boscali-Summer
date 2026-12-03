using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Pure;
namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed class WingMember
    {
        public readonly Aircraft Aircraft;
        public readonly PersistentID AircraftId;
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
        public double SampledAt = double.NaN, DrivenAt = double.NaN;
        public float NextConditionSample;
        public ClosureSample StationClosure;
        public WingFrame StationFrame;
        public int StationRevision, StationSlot;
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
            AircraftId = aircraft.persistentID;
            Pilot = aircraft.pilots[0];
            Brain = new FormationPilot(slot, profile.Class);
            Profile = profile;
        }

        public int Seat;
        public int Number => Seat + 2;

        public bool OnGround => Ground != null && !Ground.Done;

        public bool Sendable => !Released && Alive && !OnGround && Recovery == null && Settle == null;

        public bool Alive => Aircraft != null && !Aircraft.disabled && !Aircraft.HasEjected() && Pilot != null && !Pilot.dead && !Pilot.ejected;

        public bool CanControl => CanControlPilot(Aircraft, Pilot);

        internal static bool CanControlPilot(Aircraft aircraft, Pilot pilot) =>
            aircraft != null && !aircraft.disabled && aircraft.IsServer && aircraft.LocalSim && aircraft.Player == null &&
            pilot != null && !pilot.dead && !pilot.ejected && !pilot.playerControlled &&
            ReferenceEquals(AircraftReadout.PrimaryPilot(aircraft), pilot) && ReferenceEquals(pilot.aircraft, aircraft) &&
            !ReferenceEquals(pilot.currentState, pilot.playerState);
    }

    internal sealed class FaultGuard
    {
        public static int Limit = 3;
        public static float WindowSeconds = 10f;

        private readonly float[] times = new float[8];
        private int count;

        public bool Record(float time)
        {
            int limit = System.Math.Max(1, System.Math.Min(Limit, times.Length));
            if (count == limit)
            {
                for (int i = 1; i < count; i++) times[i - 1] = times[i];
                count--;
            }
            times[count++] = time;
            return count == limit && time - times[0] <= WindowSeconds;
        }
    }
}
