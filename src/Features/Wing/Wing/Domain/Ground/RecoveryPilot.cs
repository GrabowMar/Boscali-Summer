using System;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Formation;

namespace BoscaliSummer.Features.Wing.Domain.Ground
{
    internal enum RecoveryIntent : byte { Rtb, Refit }

    internal enum RecoveryPhase : byte { Approach, Landing, Ground, Servicing, Departing, Reserve, Released, Done }

    internal enum RecoveryAction : byte { None, Reserve, Service }

    internal sealed class RecoveryPilot
    {
        public static float ApproachDistance = 5000f, ApproachHeight = 450f, ApproachReached = 800f;
        public static float HeloApproachDistance = 1500f, HeloApproachHeight = 150f, LandingSeconds = 300f;
        public static float StackStep = 150f, HeloStackStep = 40f, RetrySeconds = 20f;
        public static int MaxLandingTries = 3;

        public RecoveryIntent Intent { get; private set; }
        public readonly FieldTraffic Field;
        public RecoveryPhase Phase { get; private set; } = RecoveryPhase.Approach;
        public int FailedLandings { get; private set; }

        public GroundPilot Ground { get; private set; }

        private readonly int owner, stack;
        private readonly AirframeClass cls;
        private float landingSince = float.NaN, serviceUntil = float.NaN, retryAt = float.NegativeInfinity;
        private HoldOrbit hold;
        private bool holding, noStand;

        public bool Holding => holding;

        public RecoveryPilot(int owner, FieldTraffic field, AirframeClass cls, RecoveryIntent intent, int stack = 0)
        {
            this.owner = owner;
            Field = field;
            this.cls = cls;
            Intent = intent;
            this.stack = Math.Max(0, stack);
        }

        public static RecoveryPilot FromGround(int owner, GroundPilot ground, RecoveryIntent intent, AirframeClass cls = AirframeClass.FixedWing) =>
            new RecoveryPilot(owner, ground.Field, cls, intent) { Ground = ground, Phase = RecoveryPhase.Ground };

        private bool Vertical => cls != AirframeClass.FixedWing;

        public Vec3 ApproachPoint(in AircraftState s)
        {
            if (Vertical)
            {
                Vec3 centre = Field.Field.Center, away = (s.Pos - centre).Horizontal;
                away = away.SqrLength > 1e-4f ? away.Normalized : Vec3.Forward;
                Vec3 p = centre + away * HeloApproachDistance;
                return new Vec3(p.X, centre.Y + HeloApproachHeight + HeloStackStep * stack, p.Z);
            }
            RunwaySample r = Field.Runway;
            Vec3 threshold = Field.Reverse ? r.End : r.Start, dir = r.Direction(Field.Reverse);
            Vec3 point = threshold - dir * ApproachDistance;
            return new Vec3(point.X, threshold.Y + ApproachHeight + StackStep * stack, point.Z);
        }

        public FlightIntent ApproachIntent(in AircraftState s, AirframeProfile p, float time, float dt, out bool handOver,
            bool threatened = false)
        {
            Vec3 point = ApproachPoint(s);
            Vec3 to = (point - s.Pos).Horizontal;

            float reach = holding ? 2f * HoldOrbit.RadiusFor(FormationPilot.OrbitSpeed(p)) + ApproachReached : ApproachReached;
            bool reached = to.Length < reach;
            handOver = reached && !threatened && time >= retryAt && (Vertical || Field.TryClaimLanding(owner, time));
            Vec3 dir = to.SqrLength > 1e-4f ? to.Normalized : s.Fwd.Horizontal.Normalized;
            Vec3 heading = Vertical ? dir : Field.Runway.Direction(Field.Reverse);
            RefState reference = new RefState(point, dir * p.CruiseSpeed, Vec3.Zero);
            if (reached && !handOver)
            {
                if (Vertical) reference = new RefState(point, Vec3.Zero, Vec3.Zero);
                else
                {
                    if (!holding) hold.Begin(point, FormationPilot.OrbitSpeed(p), s.Pos);
                    reference = hold.Step(point, Vec3.Zero, dt);
                }
            }
            holding = reached && !handOver && !Vertical;
            return new FlightIntent
            {
                Ref = reference,
                Limits = new SpeedLimits(Vertical ? 0f : p.MinimumSpeed(1f), p.CruiseSpeed, false, true),
                Precision = 1f,
                Aggression = 0.3f,
                HasHeading = !holding,
                HeadingDeg = Vec3.HeadingDeg(heading),
            };
        }

        public void LandingBegun(float time)
        {
            Phase = RecoveryPhase.Landing;
            landingSince = time;
        }

        public bool LandingOverdue(float time) => Phase == RecoveryPhase.Landing && time - landingSince > LandingSeconds;

        public void LandingFailed(float time, WingEventRing events, int slot)
        {
            Field.ReleaseLanding(owner);
            retryAt = time + RetrySeconds;
            FailedLandings++;
            Phase = FailedLandings >= MaxLandingTries ? RecoveryPhase.Released : RecoveryPhase.Approach;
            Log(events, time, slot, WingEventKind.LandingFailed);
        }

        public void Landed(FieldTraffic landedAt, in AircraftState s, float time, WingEventRing events, int slot)
        {
            Field.ReleaseLanding(owner);
            Ground = new GroundPilot(owner, landedAt, cls, new WingPose(s.Pos, s.Fwd), -1);

            noStand = !Vertical && !Ground.TaxiIn(s, time, events, slot);
            if (Vertical || noStand) Ground.StandHere(new WingPose(s.Pos, s.Fwd), time);
            Phase = RecoveryPhase.Ground;
            Log(events, time, slot, WingEventKind.Landed);
        }

        public bool Upgrade(RecoveryIntent intent)
        {
            if (intent == Intent || intent != RecoveryIntent.Refit) return false;
            if (Phase != RecoveryPhase.Approach && Phase != RecoveryPhase.Landing && Phase != RecoveryPhase.Ground) return false;
            Intent = intent;
            return true;
        }

        public RecoveryAction Update(float time, float fuel, float ammo, WingEventRing events, int slot)
        {
            switch (Phase)
            {
                case RecoveryPhase.Ground when Ground.Phase == GroundPhase.Stand:
                    if (Intent == RecoveryIntent.Rtb || noStand)
                    {
                        Phase = RecoveryPhase.Reserve;
                        Log(events, time, slot, WingEventKind.Reserved);
                        return RecoveryAction.Reserve;
                    }
                    Phase = RecoveryPhase.Servicing;
                    serviceUntil = time + RefitTimer.Seconds(fuel, ammo);
                    return RecoveryAction.None;
                case RecoveryPhase.Servicing when time >= serviceUntil:
                    return RecoveryAction.Service;
                case RecoveryPhase.Departing when Ground.Done:
                    Phase = RecoveryPhase.Done;
                    return RecoveryAction.None;
                default:
                    return RecoveryAction.None;
            }
        }

        public void Serviced(float time, int abreast, WingEventRing events, int slot)
        {
            if (Phase != RecoveryPhase.Servicing) return;
            if (!Vertical) Ground.Field.Departures.Expect(owner, abreast);
            Ground.Depart();
            Phase = RecoveryPhase.Departing;
            Log(events, time, slot, WingEventKind.Serviced);
        }

        public void Leave() => Field.ReleaseLanding(owner);

        private static void Log(WingEventRing events, float time, int slot, WingEventKind kind) =>
            events?.Push(new WingEvent { Time = time, Member = slot, Kind = kind });
    }
}
