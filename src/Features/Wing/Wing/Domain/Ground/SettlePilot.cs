using System;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Economy;

namespace BoscaliSummer.Features.Wing.Domain.Ground
{
    internal enum SettlePhase : byte { Approach, Descend, Down, LiftOff, Done }

    internal sealed class SettlePilot
    {
        public static float ApproachHeight = 15f, ApproachReached = 3f, ApproachNear = 50f, DescentRate = 1.5f,
            TouchdownRate = 0.4f, FlareGain = 0.25f, ContactHeight = 0.2f, TouchdownSpeed = 1f, TouchdownSlide = 1f,
            MaxSlopeDeg = 15f, ContactDwell = 0.5f, CollectiveRampSeconds = 1f, BounceHeight = 2f, LiftOffHeight = 20f,
            SettleSeconds = 60f, ApproachSeconds = 180f;

        public readonly Vec3 Point;
        private readonly float headingDeg;
        private float since, contact, downFor, rampFrom;
        private ControlOutput last;
        private bool trackOnLift;

        public SettlePilot(Vec3 groundPoint, float headingDeg, float time)
        {
            Point = groundPoint;
            this.headingDeg = headingDeg;
            since = time;
        }

        public SettlePhase Phase { get; private set; }

        public float ApproachLimit = ApproachSeconds;

        public Vec3 Target { get; private set; }

        public static bool Landable(bool dryLand, float normalY) => dryLand && normalY >= (float)Math.Cos(MaxSlopeDeg * Math.PI / 180.0);

        public void TakeOff()
        {
            if (Phase == SettlePhase.Done || Phase == SettlePhase.LiftOff) return;
            trackOnLift = Phase == SettlePhase.Down;
            Phase = SettlePhase.LiftOff;
        }

        public ControlOutput Step(in AircraftState s, AirframeProfile p, IFlightPipeline pipeline, float time, float dt,
            WingEventRing events, int slot, in LimitContext approach)
        {
            var groundOff = new LimitContext { FloorY = float.NaN, Aggression = 0.3f };
            switch (Phase)
            {
                case SettlePhase.Approach:
                {
                    if (time - since > ApproachLimit) return GiveUp(time, events, slot);
                    Vec3 over = Point + Vec3.Up * ApproachHeight;
                    bool near = (over - s.Pos).Horizontal.Length < ApproachNear;
                    if (!near) over = new Vec3(over.X, Math.Max(over.Y, s.Pos.Y), over.Z);
                    else if ((over - s.Pos).Horizontal.Length < ApproachReached && Math.Abs(s.Pos.Y - over.Y) < ApproachReached)
                    {
                        Phase = SettlePhase.Descend;
                        since = time;
                        contact = 0f;
                    }
                    return last = Fly(over, Vec3.Zero, s, p, pipeline, dt, near ? groundOff : approach);
                }
                case SettlePhase.Descend:
                {
                    if (time - since > SettleSeconds) return GiveUp(time, events, slot);
                    bool touching = s.RadarAlt < ContactHeight && Math.Abs(s.Vel.Y) < TouchdownSpeed &&
                                    s.Vel.Horizontal.Length < TouchdownSlide && s.Up.Y >= (float)Math.Cos(MaxSlopeDeg * Math.PI / 180.0);
                    contact = touching ? contact + dt : 0f;
                    if (contact >= ContactDwell - 1e-4f)
                    {
                        Phase = SettlePhase.Down;
                        downFor = 0f;
                        rampFrom = last.Throttle;
                        Log(events, time, slot, WingEventKind.Landed);
                        return last = Held();
                    }
                    float rate = Scalar.Clamp(s.RadarAlt * FlareGain, TouchdownRate, DescentRate);
                    return last = Fly(new Vec3(Point.X, s.Pos.Y, Point.Z), new Vec3(0f, -rate, 0f), s, p, pipeline, dt, groundOff);
                }
                case SettlePhase.Down:
                    if (s.RadarAlt > BounceHeight)
                    {
                        Phase = SettlePhase.Descend;
                        since = time;
                        contact = 0f;
                        pipeline.Track(s, last, p);
                        return last;
                    }
                    downFor += dt;
                    return last = Held();
                case SettlePhase.LiftOff:
                    if (trackOnLift)
                    {
                        pipeline.Track(s, last, p);
                        trackOnLift = false;
                    }
                    if (s.RadarAlt >= LiftOffHeight - 3f)
                    {
                        Phase = SettlePhase.Done;
                        Log(events, time, slot, WingEventKind.Airborne);
                    }
                    return last = Fly(Point + Vec3.Up * LiftOffHeight, Vec3.Zero, s, p, pipeline, dt, groundOff);
                default:
                    return last;
            }
        }

        private ControlOutput Held() => new ControlOutput
        {
            Throttle = rampFrom * Math.Max(0f, 1f - downFor / CollectiveRampSeconds), Brake = 1f,
        };

        private ControlOutput Fly(Vec3 target, Vec3 vel, in AircraftState s, AirframeProfile p, IFlightPipeline pipeline, float dt,
            in LimitContext limits)
        {
            Target = target;
            var intent = new FlightIntent
            {
                Ref = new RefState(target, vel, Vec3.Zero),
                Limits = new SpeedLimits(0f, p.CruiseSpeed, false, true),
                Precision = 1f,
                Aggression = 0.3f,
                HasHeading = true,
                HeadingDeg = headingDeg,
            };
            GuidanceCommand g = pipeline.Guide(intent, s, p);
            return pipeline.Step(g, s, limits, p, dt);
        }

        private ControlOutput GiveUp(float time, WingEventRing events, int slot)
        {
            Phase = SettlePhase.Done;
            Log(events, time, slot, WingEventKind.LandingFailed);
            return last;
        }

        private static void Log(WingEventRing events, float time, int slot, WingEventKind kind) =>
            events?.Push(new WingEvent { Time = time, Member = slot, Kind = kind });
    }
}
