using System;
using BepInEx.Configuration;
using BepInEx.Logging;
using NuclearOption.MissionEditorScripts;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Autopilot.Domain;

namespace BoscaliSummer.Features.Autopilot.Runtime
{
    internal sealed class PlayerAutopilot : MonoBehaviour, ISceneService, IPlayerAutopilot
    {
        public static float Aggression = 0.3f;

        public static PlayerAutopilot Instance { get; private set; }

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

        private ConfigEntry<KeyboardShortcut>[] keys;
        private AutopilotLandController land;
        private ManualLogSource log;

        public void Configure(ConfigEntry<KeyboardShortcut>[] holdKeys, AutopilotLandController landing, ManualLogSource logger)
        {
            keys = holdKeys;
            land = landing;
            log = logger;
        }

        private void Awake() => Instance = this;

        private void OnDestroy() { if (Instance == this) Instance = null; }

        public void ResetForScene() => Unbind();

        private void Update()
        {
            PollKeys();
            if (bound == null) return;
            Aircraft local = GameManager.GetLocalAircraft(out Aircraft a) ? a : null;
            if (local != bound || bound.disabled)
            {
                if (Session.Engaged) Toast("Autopilot off");
                Unbind();
            }
        }

        private void PollKeys()
        {
            if (keys == null || GameplayUI.GameIsPaused || InputFieldChecker.InsideInputField || MapTool.Typing()) return;
            for (int i = 0; i < keys.Length; i++)
                if (keys[i] != null && keys[i].Value.MainKey != KeyCode.None && keys[i].Value.IsDown()) Command((AutopilotCommand)i);
        }

        public bool Engaged => Session.Engaged;

        public bool NavActive => Session.Spec.Lateral == LateralHold.Nav;

        private int statusKey = int.MinValue;
        private string status = "";

        public string Status
        {
            get
            {
                HoldSpec h = Session.Spec;
                int key = (int)h.Lateral * 7 + (int)h.Vertical * 3 + (h.Speed ? 1 : 0) + Mathf.RoundToInt(h.HeadingDeg) * 101
                    + Mathf.RoundToInt(h.AltitudeM) * 1009 + Mathf.RoundToInt(h.VerticalSpeedMps * 10f) * 13 + Mathf.RoundToInt(h.SpeedMps) * 17
                    + Nav.Index * 5 + Nav.Count * 1021 + (Session.LateralOverride ? 2 : 0) + (Session.VerticalOverride ? 4 : 0);
                if (key == statusKey) return status;
                statusKey = key;
                return status = AutopilotText.Status(h, Session.LateralOverride, Session.VerticalOverride, Nav.Index, Nav.Count);
            }
        }

        public bool LandingEngaged => land != null && land.IsEngaged;

        public bool CanLand => land != null && GameManager.GetLocalAircraft(out Aircraft a) && land.CanEngage(a);

        public void ToggleLanding()
        {
            if (land != null) land.Toggle();
        }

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
                Toast("NAV: draw a route first (ROUTE › DRAW, then right-click the map)");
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
            Toast("Autopilot off");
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
            if (t.Disengaged != ApDisengage.None) Toast("Autopilot: " + Describe(t.Disengaged));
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
                    Toast("NAV: last point passed, holding heading");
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
            log.LogError("[Autopilot] disabled for this mission after an error: " + e);
            Toast("Autopilot failed and is off; see the log");
        }

        private bool Prepare()
        {
            if (faulted)
            {
                Toast("Autopilot unavailable after an error; see the log");
                return false;
            }
            Aircraft a = GameManager.GetLocalAircraft(out Aircraft local) ? local : null;
            if (a == null || !Bind(a))
            {
                Toast("Autopilot: fixed-wing aircraft only");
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
            profile = AirframeProfiles.For(a, log);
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
            Toast(text.Length == 0 ? "Autopilot off" : text);
        }

        private static void Toast(string text)
        {
            MessageUI ui = SceneSingleton<MessageUI>.i;
            if (ui != null) ui.GameMessage(text);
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
