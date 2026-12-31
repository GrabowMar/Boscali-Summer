using System;
using System.Globalization;
using System.Text;
using BepInEx.Configuration;
using BepInEx.Logging;
using NuclearOption.MissionEditorScripts;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.Ai.Flight.Limits;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// Flies the local player's plane on the autopilot holds (LVL, HDG, ALT, VS, SPD and NAV route), by key or menu, and gives
/// way to stick and throttle input.
/// </summary>
internal sealed class PlayerAutopilot : MonoBehaviour, ISceneService
{
    internal static PlayerAutopilot Active { get; private set; }

    public static float Aggression = 0.3f;
    public static float NavSpeedMargin = 1.3f;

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
    private float navFloor = float.NaN, navFloorAt = float.NegativeInfinity;

    private AutopilotSettings settings;
    private bool enabledSetting;
    private ConfigEntry<KeyboardShortcut>[] keys;
    private AutopilotLandController land;
    private ManualLogSource log;

    private int statusKey = int.MinValue;
    private string status = "";

    private string gaugeLateral, gaugeVertical;
    private int gaugeLateralKey = -1, gaugeVerticalKey = -1;
    private GaugeProvider apGauge;

    public void Configure(AutopilotSettings config, AutopilotLandController landing, ManualLogSource logger)
    {
        UnsubscribeSettings();
        settings = config;
        if (settings != null && settings.Enabled != null)
            settings.Enabled.SettingChanged += OnEnabledChanged;
        enabledSetting = settings != null && settings.Enabled != null && settings.Enabled.Value;
        keys = config?.HoldKeys;
        land = landing;
        log = logger;
        if (isActiveAndEnabled && config != null) Active = this;
        else if (ReferenceEquals(Active, this)) Active = null;
    }

    private void OnEnable()
    {
        if (settings != null) Active = this;
    }

    private void OnDisable()
    {
        if (ReferenceEquals(Active, this)) Active = null;
    }

    private void OnEnabledChanged(object sender, EventArgs e) =>
        enabledSetting = settings != null && settings.Enabled != null && settings.Enabled.Value;

    private void UnsubscribeSettings()
    {
        if (settings != null && settings.Enabled != null)
            settings.Enabled.SettingChanged -= OnEnabledChanged;
        enabledSetting = false;
    }

    private void OnDestroy()
    {
        if (ReferenceEquals(Active, this)) Active = null;
        UnsubscribeSettings();
        UnregisterGauges();
        Unbind();
        settings = null;
        keys = null;
        land = null;
        log = null;
    }

    public void ResetForScene() => Unbind();

    private bool Enabled => enabledSetting && MissionProfile.AllowsModule("autopilot");

    private void Update()
    {
        if (!Enabled)
        {
            if (Session.Engaged) Off();
            return;
        }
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

    internal bool TryWaypoint(Aircraft own, out NavPoint point)
    {
        point = default;
        return bound == own && NavActive && Nav.TryCurrent(out point);
    }

    internal bool RequestsAirbrake(Aircraft aircraft) =>
        aircraft != null && bound == aircraft && Session.Engaged && throttleActive && lastApplied.Airbrake;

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
            return status = FormatStatus(h, Session.LateralOverride, Session.VerticalOverride, Nav.Index, Nav.Count);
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
            Toast("NAV: draw a route first (ROUTE \u203a DRAW, then right-click the map)");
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
        lastApplied = default;
        Toast("Autopilot off");
    }

    internal void ClearForLanding()
    {
        Session.Off();
        throttleActive = false;
        lastApplied = default;
    }

    internal void AfterAxisControls(PilotPlayerState state)
    {
        if (faulted || !Enabled) return;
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
        if (faulted || !Enabled) return;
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
        lastApplied = default;
        log?.LogError("[Autopilot] disabled for this mission after an error: " + e);
        Toast("Autopilot failed and is off; see the log");
    }

    private bool Prepare()
    {
        if (!Enabled)
        {
            Toast("Autopilot is switched off");
            return false;
        }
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
        lastApplied = default;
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

    private static string FormatStatus(in HoldSpec h, bool lateralOverride, bool verticalOverride, int navIndex, int navCount)
    {
        var sb = new StringBuilder();
        if (h.Lateral == LateralHold.Level) AppendPart(sb, "LVL", lateralOverride);
        else if (h.Lateral == LateralHold.Nav)
            AppendPart(sb, navCount > 0 && navIndex >= 0
                ? "NAV " + (navIndex + 1).ToString(CultureInfo.InvariantCulture) + "/" + navCount.ToString(CultureInfo.InvariantCulture)
                : "NAV", lateralOverride);
        else if (h.Lateral == LateralHold.Heading)
        {
            int hdg = (int)Math.Round(h.HeadingDeg) % 360;
            if (hdg < 0) hdg += 360;
            AppendPart(sb, "HDG " + hdg.ToString("000", CultureInfo.InvariantCulture), lateralOverride);
        }
        if (h.Vertical == VerticalHold.Altitude)
            AppendPart(sb, "ALT " + h.AltitudeM.ToString("0", CultureInfo.InvariantCulture), verticalOverride);
        else if (h.Vertical == VerticalHold.VerticalSpeed)
            AppendPart(sb, "VS " + h.VerticalSpeedMps.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture), verticalOverride);
        if (h.Speed) AppendPart(sb, "SPD " + (h.SpeedMps * 3.6f).ToString("0", CultureInfo.InvariantCulture), false);
        return sb.Length == 0 ? "" : "AP " + sb;
    }

    private static void AppendPart(StringBuilder sb, string text, bool overridden)
    {
        if (sb.Length > 0) sb.Append("  ");
        sb.Append(overridden ? "(" + text + ")" : text);
    }

    internal void RegisterGauges()
    {
        apGauge ??= ReadGauge;
        ScopeBus.RegisterGauge("ap", apGauge);
        ScopeBus.RegisterGauge("land", ReadLandGauge);
    }

    internal void UnregisterGauges()
    {
        if (apGauge != null) ScopeBus.UnregisterGauge("ap", apGauge);
        ScopeBus.UnregisterGauge("land", ReadLandGauge);
    }

    private static bool ReadLandGauge(out GaugeSpec gauge)
    {
        gauge = default;
        if (!MissionProfile.AllowsModule("autopilot") || !ScopeBus.TryRead(out ApproachScope d) || !d.Autoland) return false;
        gauge = new GaugeSpec
        {
            Id = "land",
            Label = "AUTOPILOT",
            Kind = GaugeKind.Mode,
            Text = ApproachWords.Of(d.Stage, d.Pad),
            Sub = d.Pad ? d.Field : d.Runway,
            Value = 0f,
            Tone = ScopeTone.Ink,
            Rank = 45,
        };
        return true;
    }

    private bool ReadGauge(out GaugeSpec gauge)
    {
        gauge = default;
        if (!isActiveAndEnabled || !Enabled || !Session.Engaged) return false;
        HoldSpec h = Session.Spec;
        bool nav = h.Lateral == LateralHold.Nav && Nav.Count > 0;
        int heading = ((int)Math.Round(h.HeadingDeg) % 360 + 360) % 360;
        int key = (int)h.Lateral * 1000000 + (h.Lateral == LateralHold.Heading ? heading : nav ? Nav.Index * 100 + Nav.Count : 0);
        if (key != gaugeLateralKey)
        {
            gaugeLateralKey = key;
            gaugeLateral = LateralWord(h.Lateral, heading, Nav.Index, Nav.Count);
        }
        int vkey = h.Vertical == VerticalHold.Altitude ? 1000000 + (int)Math.Round(h.AltitudeM / 10f)
            : h.Vertical == VerticalHold.VerticalSpeed ? 2000000 + (int)Math.Round(h.VerticalSpeedMps * 10f)
            : h.Speed ? 3000000 + (int)Math.Round(h.SpeedMps * 3.6f) : 0;
        if (vkey != gaugeVerticalKey)
        {
            gaugeVerticalKey = vkey;
            gaugeVertical = VerticalWord(h);
        }
        gauge = new GaugeSpec
        {
            Id = "ap",
            Label = "AUTOPILOT",
            Kind = GaugeKind.Mode,
            Text = gaugeLateral,
            Sub = gaugeVertical,
            Value = nav ? Math.Min(1f, (Nav.Index + 0.5f) / Nav.Count) : 0f,
            Tone = ScopeTone.Ink,
            Rank = 45,
        };
        return true;
    }

    private static string LateralWord(LateralHold mode, int heading, int index, int count) =>
        mode == LateralHold.Level ? "LVL"
        : mode == LateralHold.Heading ? "HDG " + heading.ToString("000", CultureInfo.InvariantCulture)
        : mode == LateralHold.Nav ? (count > 0 && index >= 0 ? "NAV " + (index + 1) + "/" + count : "NAV") : "HOLD";

    private static string VerticalWord(in HoldSpec h)
    {
        if (h.Vertical == VerticalHold.Altitude)
            return h.AltitudeM < 10000f ? "ALT" + (int)Math.Round(h.AltitudeM) : "ALT" + (int)Math.Round(h.AltitudeM / 1000f) + "K";
        if (h.Vertical == VerticalHold.VerticalSpeed)
            return "VS" + h.VerticalSpeedMps.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture);
        return h.Speed ? "SPD" + (int)Math.Round(h.SpeedMps * 3.6f) : null;
    }
}
