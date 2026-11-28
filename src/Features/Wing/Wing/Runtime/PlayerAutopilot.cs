using System;
using UnityEngine;

using BoscaliSummer.Modules.Wing.Domain;
using BoscaliSummer.Modules.Wing.Presentation;
using BoscaliSummer.Core.Flight;
using BoscaliSummer.Core.Contracts;
namespace BoscaliSummer.Modules.Wing.Runtime
{
    internal sealed class PlayerAutopilot : IWingService, IPlayerAutopilot
    {
        public static float Aggression = 0.3f;

        public static PlayerAutopilot Instance { get; private set; }

        public string Name => "Autopilot";
        public readonly AutopilotSession Session = new AutopilotSession();

        public readonly NavFollower Nav = new NavFollower();

        private Aircraft bound;
        private AircraftSensor sensor;
        private FixedWingPipeline pipeline;
        private AirframeProfile profile;
        private AircraftState last;
        private ControlOutput lastApplied;
        private bool haveState, throttleActive, faulted;
        private float playerThrottle, apThrottle;

        public static float NavSpeedMargin = 1.3f;

        private float navFloor = float.NaN, navFloorAt = float.NegativeInfinity;

        public PlayerAutopilot()
        {
            Instance = this;
            PlayerAutopilotGauge.Register();
        }

        internal void ReleaseInstance() { if (Instance == this) Instance = null; }

        public void Activate() => Unbind();

        public void Deactivate() => Unbind();

        public void Tick(float dt)
        {
            if (bound == null) return;
            Aircraft local = GameManager.GetLocalAircraft(out Aircraft a) ? a : null;
            if (local != bound || bound.disabled)
            {
                if (Session.Engaged) WingToast.Show("Autopilot off");
                Unbind();
            }
        }

        public void FixedTick(float dt)
        {
        }

        public bool Engaged => Session.Engaged;

        public bool NavActive => Session.Spec.Lateral == LateralHold.Nav;

        public string Status => WingHudText.Autopilot(Session.Spec, Session.LateralOverride, Session.VerticalOverride, Nav.Index, Nav.Count);

        public bool LandingEngaged => false;

        public bool CanLand => false;

        public void ToggleLanding() { }

        public void Command(AutopilotCommand c)
        {
            switch (c)
            {
                case AutopilotCommand.Level: SetLateral(LateralHold.Level); break;
                case AutopilotCommand.Heading: SetLateral(LateralHold.Heading); break;
                case AutopilotCommand.Altitude: SetVertical(VerticalHold.Altitude); break;
                case AutopilotCommand.VerticalSpeed: SetVertical(VerticalHold.VerticalSpeed); break;
                case AutopilotCommand.Speed: ToggleSpeed(); break;
                default: Off(); break;
            }
        }

        public void SetLateral(LateralHold mode)
        {
            if (!Prepare()) return;
            Session.SetLateral(mode, last);
            Announce();
        }

        public void SetVertical(VerticalHold mode)
        {
            if (!Prepare()) return;
            Session.SetVertical(mode, last);
            Announce();
        }

        public void ToggleSpeed()
        {
            if (!Prepare()) return;
            Session.SetSpeed(!Session.Spec.Speed, last, playerThrottle);
            Announce();
        }

        public bool EngageNav(NavPoint[] points, int count)
        {
            if (points == null || count <= 0)
            {
                WingToast.Show("NAV: draw a route first (ROUTE › DRAW, then right-click the map)");
                return false;
            }
            if (!Prepare()) return false;
            Nav.Load(points, count);
            Session.SetLateral(LateralHold.Nav, last);

            bool altitude = false, speed = false;
            for (int i = 0; i < count && i < points.Length; i++)
            {
                altitude |= !float.IsNaN(points[i].Altitude);
                speed |= !float.IsNaN(points[i].Speed);
            }
            if (altitude && Session.Spec.Vertical != VerticalHold.Altitude) Session.SetVertical(VerticalHold.Altitude, last);
            if (speed && !Session.Spec.Speed) Session.SetSpeed(true, last, playerThrottle);
            navFloorAt = float.NegativeInfinity;
            Announce();
            return true;
        }

        public void Off()
        {
            Session.Off();
            throttleActive = false;
            WingToast.Show("Autopilot off");
        }

        internal void AfterAxisControls(PilotPlayerState state)
        {
            if (faulted) return;
            Pilot pilot = FlightAccess.PilotOf(state);
            Aircraft a = pilot != null ? pilot.aircraft : null;
            if (a == null || !Bind(a)) return;
            float dt = Time.fixedDeltaTime;
            last = sensor.Read(a, dt);
            haveState = true;
            ControlInputs inputs = a.GetInputs();
            StickInputs raw = ControlWriter.Read(inputs);
            ControlOutput hands = EngineSticks.ToPure(raw);
            if (!Session.Engaged)
            {
                lastApplied = hands;
                throttleActive = false;
                return;
            }

            var pilotInputs = new PilotInputs
            {
                Pitch = hands.Pitch, Roll = hands.Roll, Yaw = hands.Yaw, Throttle = playerThrottle,
                Gloc = FlightAccess.PilotStrength(state) < 0.2f,
                GearDown = a.gearState != LandingGear.GearState.LockedRetracted,
            };
            AutopilotTick t = Session.Step(last, pilotInputs, profile.MinimumSpeed(1f), dt);
            if (t.Disengaged != ApDisengage.None) WingToast.Show("Autopilot: " + Describe(t.Disengaged));
            if (!Session.Engaged)
            {
                lastApplied = hands;
                throttleActive = false;
                return;
            }
            if (t.Recaptured) pipeline.Track(last, lastApplied, profile);

            if (Session.Spec.Lateral == LateralHold.Nav)
            {
                if (Time.time >= navFloorAt)
                {
                    navFloorAt = Time.time + 0.2f;
                    navFloor = TerrainProbe.LookAhead(last.Pos, last.Vel);
                }
                if (!Nav.Step(last.Pos, last.Speed, navFloor, profile.MinimumSpeed(1f) * NavSpeedMargin, ref Session.Spec))
                    WingToast.Show("NAV: last point passed, holding heading");
            }
            GuidanceCommand g = HoldGuidance.Evaluate(Session.Spec, last, profile);
            var ctx = new LimitContext { FloorY = float.NaN, Clearance = 0f, Aggression = Aggression };
            ControlOutput o = pipeline.Step(g, last, ctx, profile, dt);
            StickInputs sticks = EngineSticks.FromPure(o);
            if (t.WritePitch) inputs.pitch = sticks.Pitch;
            if (t.WriteRoll) inputs.roll = sticks.Roll;
            if (t.WriteYaw) inputs.yaw = sticks.Yaw;
            throttleActive = t.WriteThrottle;
            if (throttleActive)
            {
                apThrottle = sticks.Throttle;
                inputs.throttle = apThrottle;
            }
            lastApplied = new ControlOutput
            {
                Pitch = t.WritePitch ? o.Pitch : hands.Pitch,
                Roll = t.WriteRoll ? o.Roll : hands.Roll,
                Yaw = t.WriteYaw ? o.Yaw : hands.Yaw,
                Throttle = throttleActive ? apThrottle : inputs.throttle,
                Airbrake = throttleActive && o.Airbrake,
            };

            pipeline.NoteAppliedRoll(lastApplied.Roll);
        }

        internal void AfterThrottle(PilotPlayerState state)
        {
            if (faulted) return;
            Pilot pilot = FlightAccess.PilotOf(state);
            Aircraft a = pilot != null ? pilot.aircraft : null;
            if (a == null || a != bound) return;
            ControlInputs inputs = a.GetInputs();
            playerThrottle = inputs.throttle;
            if (throttleActive && Session.Spec.Speed) inputs.throttle = apThrottle;
        }

        internal void Fault(Exception e)
        {
            if (faulted) return;
            faulted = true;
            Session.Off();
            throttleActive = false;
            WingLog.Logger.LogError("[Autopilot] disabled for this mission after an error: " + e);
            WingToast.Show("Autopilot failed and is off; see the log");
        }

        private bool Prepare()
        {
            if (faulted)
            {
                WingToast.Show("Autopilot unavailable after an error; see the log");
                return false;
            }
            Aircraft a = GameManager.GetLocalAircraft(out Aircraft local) ? local : null;
            if (a == null || !Bind(a))
            {
                WingToast.Show("Autopilot: fixed-wing aircraft only");
                return false;
            }
            if (!haveState)
            {
                last = sensor.Read(a, 0f);
                lastApplied = EngineSticks.ToPure(ControlWriter.Read(a.GetInputs()));
                playerThrottle = a.GetInputs().throttle;
                haveState = true;
            }

            return true;
        }

        private bool Bind(Aircraft a)
        {
            if (a == bound) return true;
            Unbind();
            if (a.pilots == null || a.pilots.Length == 0 || a.pilots[0].pilotType != Pilot.PilotType.Plane) return false;
            bound = a;
            sensor = new AircraftSensor();
            pipeline = new FixedWingPipeline();
            profile = AirframeProfiles.For(a, WingLog.Logger);
            return true;
        }

        private void Unbind()
        {
            Session.Off();
            bound = null;
            haveState = false;
            throttleActive = false;
            faulted = false;
        }

        private void Announce()
        {
            string text = Status;
            WingToast.Show(text.Length == 0 ? "Autopilot off" : text);
        }

        private static string Describe(ApDisengage reason)
        {
            switch (reason)
            {
                case ApDisengage.Gloc: return "off (G-LOC)";
                case ApDisengage.GearLow: return "off (gear down, low)";
                case ApDisengage.Slow: return "off (too slow)";
                case ApDisengage.Throttle: return "speed hold off (throttle moved)";
                default: return "off";
            }
        }
    }
}
