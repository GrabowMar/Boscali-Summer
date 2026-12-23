using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

[DefaultExecutionOrder(-100)]
internal sealed class Rh68Propulsion : MonoBehaviour, INozzleGauge
{
    /// <summary>The game's landing pattern banks up to 100 degrees at 90 m/s, where this wing holds height to about 50.</summary>
    internal const float AiBankLimit = 50f;
    private const float HoverAlt = 1.5f;
    private const float CruiseSeedSpeed = 72f;
    private const float HoverMaxTilt = 40f;
    private const float HoverForwardSpeed = 30f;
    private const float HoverReverseSpeed = 16f;
    private const float HoverSideSpeed = 22f;
    private const float HoverAttitudeP = 36f;
    private const float HoverAttitudeD = 12f;
    private const float HoverMaxTiltAccel = 36f;
    private const float HoverYawRate = 1.9f;
    private const float HoverYawGain = 6.4f;
    private const float HoverMaxYawAccel = 9.8f;
    private const float HoverDirectShare = 0.38f;
    private const float StickDeadzone = 0.055f;
    private const float ThrottleDeadband = 0.07f;
    private const float HoverClimbSpeed = 17f;
    private const float HoverDescentSpeed = 10f;
    private const float HoverVertGain = 1.85f;
    private const float HoverHorizGain = 2.85f;
    private const float HoverReserve = 0.94f;
    private const float HoverMinHorizAccel = 1.4f;
    private const float HoldLatchSpeed = 0.65f;
    private const float HoldLatchClimb = 0.65f;
    private const float HoldPosGain = 0.7f;
    private const float HoldPosMaxSpeed = 3f;
    private const float HoldAltGain = 0.5f;
    private const float HoldAltMaxSpeed = 2f;
    private const float AxisLockFrom = 0.2f;
    private const float AxisLockTo = 0.4f;

    internal const float CruiseSwivelLimit = 90f;
    internal const float BrakeSwivelLimit = 97.5f;
    private const float SwivelSyncInterval = 0.12f;
    private const float SwivelSyncStep = 3f;

    private static readonly string[] FlightModeNames = { "AUTO", "HOVER", "TILT", "AIRPLANE", "DECK FOLD" };
    private static readonly string[] PhaseNames = { "HOVER", "TRANSIT", "CRUISE", "FOLDED" };
    private static readonly string[] DriveModeNames = { "AUTO", "EV", "HYBRID", "BOOST" };
    private static readonly string[] GaugeWords = { "AUTO EV", "AUTO HYB", "EV SILENT", "HYBRID", "CHARGING", "BOOST", "LIMP EV", "NO PWR" };
    private static readonly string[] PercentStrings = BuildPercentStrings();
    private static readonly float[] GaugeTicks = { Rh68HybridPowertrainState.AutoEvEnterCharge, Rh68HybridPowertrainState.EvBatteryFloor };

    private static readonly HashSet<Unit> Silent = new HashSet<Unit>();
    private static Aircraft gaugeAircraft;
    private static Rh68Propulsion gaugeProp;
    private static bool hinted;

    private readonly Rh68TiltRotorState tiltState = new Rh68TiltRotorState();
    private readonly Rh68HybridPowertrainState powertrain = new Rh68HybridPowertrainState();

    private Aircraft aircraft;
    private DuctedThrustSystem propulsion;
    private Turbofan engine;
    private JetNozzle[] nozzles;
    [SerializeField] private Transform rotorNozzleL;
    [SerializeField] private Transform rotorNozzleR;
    [SerializeField] private Transform dorsalExhaust;
    private AnimationCurve availableThrust;
    private Keyframe[] baseThrustKeys;
    private Keyframe[] scaledThrustKeys;
    private ControlInputs inputs;
    private PilotBaseState commandSource;
    private Rh68Damage damage;
    private Rh68StealthSystems stealth;

    private AeroPart[] aeroParts;
    private Rigidbody[] partBodies;
    private Rigidbody[] uniqueBodies;
    private int uniqueBodyCount;

    private float[] baseIrMin = Array.Empty<float>();
    private float[] baseIrMax = Array.Empty<float>();
    private float baseFuelMin, baseFuelMax, baseStaticThrust, baseParasiticLoss;
    private float baseTurbineVol, baseFlightVol;
    private bool lastEvApplied, lastBoostApplied;
    private float lastThrustScaleApplied = -1f;
    private float lastHealthCapApplied = -1f;
    private int warnedBatteryLevel;
    private bool dryAnnounced, tgLossAnnounced;

    private Vector3 stick;
    private Vector3 rotorMix;
    private Vector2 attitudeTrim;
    private GlobalPosition holdPoint;
    private bool seeded;
    private bool holdingPlanar;
    private bool holdingAltitude;
    private bool convertingForward;
    private float pilotThrottle;
    private float collectiveTrim;
    private float mixAuthority;
    private float collectiveCommand;
    private float holdAltitude;
    private float lastHoverStep;
    private float hoverVectorDeg;
    private float remoteSwivelLimit = CruiseSwivelLimit;
    private float sentSwivelLimit = CruiseSwivelLimit;
    private float nextSwivelSync;
    private PhysicalHUDAppManager boundPhysHud;
    private bool boundPhysNozzle;

    public float GetNozzleAngle() => tiltState.TiltDeg;

    internal Aircraft Owner => aircraft;
    internal Vector3 PilotLevers { get; private set; }
    internal Rh68FlightRequestMode RequestMode { get; private set; } = Rh68FlightRequestMode.Auto;
    internal Rh68DriveMode RequestDriveMode => powertrain.RequestedMode;
    internal Rh68TiltPhase Phase => tiltState.Phase;
    internal float TiltDeg => tiltState.TiltDeg;
    internal float FoldDeg => tiltState.FoldDeg;
    internal float StowDeg => tiltState.StowDeg;
    internal float RotorRpmRatio => tiltState.RotorRpmRatio;
    internal float RotorPhaseDeg => tiltState.RotorPhaseDeg;
    internal float FlaperonDroop01 => tiltState.FlaperonDroop01;
    internal bool IsDeckFolded => tiltState.IsDeckFolded;

    internal float BatterySoc => powertrain.BatterySoc;
    internal bool EvActive => powertrain.EvActive;
    internal bool BoostActive => powertrain.BoostActive;
    internal bool LimpHomeActive => powertrain.LimpHomeActive;
    internal bool DorsalLouversOpen => powertrain.DorsalLouversOpen;
    internal float CurrentBatteryPowerKw => powertrain.CurrentBatteryPowerKw;
    internal float CurrentTgPowerKw => powertrain.CurrentTgPowerKw;
    internal float LiveIrScale => powertrain.IrScale;
    internal float LiveAudioScale => powertrain.AudioScale;
    internal float EstimatedEvMinutes => powertrain.EstimatedEvMinutesRemaining;

    internal float MirroredSwivelLimit =>
        propulsion != null && GameManager.IsLocalAircraft(aircraft) && !aircraft.disabled
            ? Mathf.Clamp(propulsion.swivelLimit, CruiseSwivelLimit, BrakeSwivelLimit)
            : remoteSwivelLimit;

    internal bool OnGround =>
        aircraft != null &&
        (aircraft.IsLanded() ||
         (aircraft.radarAlt <= 1.25f &&
          (aircraft.gearDeployed || aircraft.gearState == LandingGear.GearState.LockedExtended)));

    internal static bool IsSilent(Unit unit) => unit != null && Silent.Contains(unit);
    internal static string FlightModeLabel(Rh68FlightRequestMode mode) => FlightModeNames[(int)mode];
    internal static string PhaseLabel(Rh68TiltPhase phase) => PhaseNames[(int)phase];
    internal static string DriveModeLabel(Rh68DriveMode mode) => DriveModeNames[(int)mode];

    internal static void ResetStatic()
    {
        hinted = false;
        gaugeAircraft = null;
        gaugeProp = null;
        Silent.Clear();
    }

    private static string[] BuildPercentStrings()
    {
        var arr = new string[101];
        for (int i = 0; i <= 100; i++) arr[i] = "BAT " + i + "%";
        return arr;
    }

    internal void BindNozzles(Transform rotorL, Transform rotorR, Transform exhaust)
    {
        rotorNozzleL = rotorL;
        rotorNozzleR = rotorR;
        dorsalExhaust = exhaust;
    }

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        propulsion = GetComponent<DuctedThrustSystem>();
        engine = GetComponentInChildren<Turbofan>(true);
        damage = GetComponent<Rh68Damage>();
        stealth = GetComponent<Rh68StealthSystems>();
        if (propulsion != null)
        {
            nozzles = propulsion.nozzles;
            availableThrust = propulsion.thrustAtAirspeed;
            if (availableThrust != null)
                baseThrustKeys = availableThrust.keys;
        }
        if (nozzles != null)
        {
            baseIrMin = new float[nozzles.Length];
            baseIrMax = new float[nozzles.Length];
            for (int i = 0; i < nozzles.Length; i++)
            {
                if (nozzles[i] == null) continue;
                baseIrMin[i] = nozzles[i].IRMin;
                baseIrMax[i] = nozzles[i].IRMax;
            }
        }
        if (engine != null)
        {
            baseFuelMin = engine.fuelConsumptionMin;
            baseFuelMax = engine.fuelConsumptionMax;
            baseStaticThrust = engine.staticThrust;
            baseParasiticLoss = engine.parasiticThrustLoss;
            baseTurbineVol = engine.turbineAudioVolume;
        }
        if (aircraft != null)
        {
            baseFlightVol = aircraft.flightSoundVolume;
            inputs = aircraft.GetInputs();
            aircraft.onInitialize += OnAircraftInitialized;
        }
        CacheAeroParts();
        // Pre-seed 90 deg hover pose immediately for helipad spawns & hangar previews
        tiltState.Reset(Rh68TiltPhase.VtolHover, Rh68TiltRotorState.HoverTiltDeg);
        if (propulsion != null)
        {
            propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Manual;
            propulsion.angle = Rh68TiltRotorState.HoverTiltDeg;
            propulsion.swivelLimit = CruiseSwivelLimit;
        }
        if (inputs != null) inputs.customAxis1 = 0f;
    }

    private void OnEnable() => Rh68Net.Active.Add(this);

    private void Start()
    {
        if (!seeded && aircraft != null) Seed();
        SyncNativeHudApps();
        if (engine != null) engine.OnEngineDisable += OnEngineDisable;
        if (nozzles != null)
        {
            for (int i = 0; i < nozzles.Length; i++)
                if (nozzles[i] != null && nozzles[i].part != null)
                    nozzles[i].part.OnDetach += OnNacelleDetached;
        }
    }

    private void OnAircraftInitialized()
    {
        if (!seeded && aircraft != null) Seed();
        SyncNativeHudApps();
    }

    private void LateUpdate()
    {
        if (aircraft == null || aircraft.disabled || !GameManager.IsLocalAircraft(aircraft)) return;
        PhysicalHUDAppManager physMgr = SceneSingleton<PhysicalHUDAppManager>.i;
        bool needNozzleBind = physMgr != null && physMgr.Aircraft == aircraft && (physMgr != boundPhysHud || !boundPhysNozzle);
        PhysicalHUDRoot physRoot = SceneSingleton<PhysicalHUDRoot>.i;
        bool loadingStuck = physRoot != null && physRoot.LoadingScreen != null &&
                            !physRoot.LoadingScreen.IsPlaying && physRoot.LoadingScreen.gameObject.activeSelf;
        if (needNozzleBind || loadingStuck)
            SyncNativeHudApps();
    }

    internal void SyncNativeHudApps()
    {
        if (aircraft == null || aircraft.disabled || !GameManager.IsLocalAircraft(aircraft)) return;
        if (inputs == null) inputs = aircraft.GetInputs();

        // RH-68 disables vanilla TacScreen BootHandler in favor of its own XVS-4K boot sequence,
        // so dismiss the orphaned PhysicalLoadingScreen (otherwise stuck showing "[VeryLongAndVeryCoolAppName]").
        PhysicalHUDRoot physRoot = SceneSingleton<PhysicalHUDRoot>.i;
        if (physRoot != null && physRoot.LoadingScreen != null)
        {
            PhysicalLoadingScreen loading = physRoot.LoadingScreen;
            if (!loading.IsPlaying && loading.gameObject.activeSelf)
                loading.gameObject.SetActive(false);
        }

        PhysicalHUDAppManager physMgr = SceneSingleton<PhysicalHUDAppManager>.i;
        if (physMgr == null || physMgr.Aircraft != aircraft) return;
        if (physMgr != boundPhysHud)
        {
            boundPhysHud = physMgr;
            boundPhysNozzle = false;
        }

        PhysicalHUDApp[] apps = physMgr.Apps;
        if (apps == null) return;
        for (int i = 0; i < apps.Length; i++)
        {
            PhysicalHUDApp app = apps[i];
            if (app == null) continue;
            if (app is PhysicalLoadingScreen loadingApp && !loadingApp.IsPlaying && loadingApp.gameObject.activeSelf)
            {
                loadingApp.gameObject.SetActive(false);
            }
            else if (app is PhysicalNozzleGauge physGauge)
            {
                // Donor VTOLTrainer1 physicalHUDExtras serializes sourceName="VTOLTrainer1" (inputRange=-120),
                // which misses BS_RH68Sparrowhawk in partLookup and leaves the 3D HUD frozen at "NOZZLE 0".
                physGauge.sourceName = aircraft.gameObject.name;
                physGauge.inputRange = -CruiseSwivelLimit;
                physGauge.system = this;
                if (inputs != null) physGauge.inputs = inputs;
                physGauge.lastDisplayedAngle = int.MinValue;
                physGauge.lastChange = Time.timeSinceLevelLoad;
                ApplyImmediateNozzlePose(physGauge);
                boundPhysNozzle = true;
            }
        }
    }

    private void ApplyImmediateNozzlePose(PhysicalNozzleGauge physGauge)
    {
        if (physGauge == null) return;
        float tilt = tiltState.TiltDeg;
        float axis = inputs != null ? inputs.customAxis1 : 1f - Mathf.Clamp01(tilt / CruiseSwivelLimit);
        if (physGauge.inputAnchor != null)
            physGauge.inputAnchor.localEulerAngles = new Vector3(0f, 0f, Mathf.Clamp01(1f - axis) * physGauge.inputRange);
        if (physGauge.nozzleIconTransform != null)
            physGauge.nozzleIconTransform.localEulerAngles = new Vector3(0f, 0f, -tilt);
        if (physGauge.nozzleText != null)
        {
            int rounded = Mathf.RoundToInt(tilt);
            physGauge.lastDisplayedAngle = rounded;
            physGauge.nozzleText.SetText("NOZZLE {0}°", rounded);
        }
    }

    private void OnDisable()
    {
        Rh68Net.Active.Remove(this);
        if (aircraft != null) Silent.Remove(aircraft);
        remoteSwivelLimit = CruiseSwivelLimit;
        sentSwivelLimit = CruiseSwivelLimit;
        nextSwivelSync = 0f;
        boundPhysHud = null;
        boundPhysNozzle = false;
    }

    private void OnDestroy()
    {
        if (aircraft != null)
        {
            aircraft.onInitialize -= OnAircraftInitialized;
            Silent.Remove(aircraft);
        }
        if (engine != null) engine.OnEngineDisable -= OnEngineDisable;
        if (nozzles != null)
        {
            for (int i = 0; i < nozzles.Length; i++)
                if (nozzles[i] != null && nozzles[i].part != null)
                    nozzles[i].part.OnDetach -= OnNacelleDetached;
        }
    }

    private void OnNacelleDetached(UnitPart nacelle)
    {
        if (nozzles == null) return;
        for (int i = 0; i < nozzles.Length; i++)
        {
            JetNozzle nozzle = nozzles[i];
            if (nozzle == null || nozzle.part != nacelle) continue;
            nozzle.thrustProportion = 0f;
            nozzle.pitchThrust = 0f;
            nozzle.rollThrust = 0f;
            if (aircraft != null && nozzle.irSource != null) aircraft.RemoveIRSource(nozzle.irSource);
        }
    }

    private void OnEngineDisable()
    {
        if (dorsalExhaust == null || nozzles == null || nozzles.Length == 0 || nozzles[0] == null) return;
        GameObject fxPrefab = nozzles[0].failureEffect;
        if (fxPrefab == null) return;
        if (damage != null && damage.TailDetached) return;
        GameObject smoke = Instantiate(fxPrefab, dorsalExhaust);
        smoke.transform.SetPositionAndRotation(dorsalExhaust.position, dorsalExhaust.rotation);
    }

    private void CacheAeroParts()
    {
        aeroParts = GetComponentsInChildren<AeroPart>(true);
        partBodies = new Rigidbody[aeroParts.Length];
        uniqueBodies = new Rigidbody[aeroParts.Length];
    }

    internal void SetRemoteSwivelLimit(float degrees)
    {
        remoteSwivelLimit = Mathf.Clamp(degrees, CruiseSwivelLimit, BrakeSwivelLimit);
        if (propulsion != null && !GameManager.IsLocalAircraft(aircraft) && !aircraft.disabled)
            propulsion.swivelLimit = remoteSwivelLimit;
    }

    // What the host last reported to a joined player.
    internal int HostMode = -1, HostDrive = -1;

    internal bool CanFoldDeck => OnGround && (aircraft == null || aircraft.speed <= 2.5f);

    internal void SetRequestMode(Rh68FlightRequestMode mode, bool announce = true)
    {
        if (mode == Rh68FlightRequestMode.DeckFold && !CanFoldDeck)
        {
            if (announce && GameManager.IsLocalAircraft(aircraft))
                Rh68Control.Say("BLADE FOLD BLOCKED: GROUND ONLY (STOPPED)");
            return;
        }
        if (RequestMode == mode) return;
        RequestMode = mode;
        collectiveTrim = 0f;
        attitudeTrim = Vector2.zero;
        if (propulsion != null) propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Manual;
        if (announce && GameManager.IsLocalAircraft(aircraft))
            Rh68Control.Say("RH-68 FLIGHT MODE: " + FlightModeNames[(int)mode]);
    }

    internal void SetDriveMode(Rh68DriveMode mode, bool announce = true)
    {
        if (powertrain.RequestedMode == mode) return;
        powertrain.SetMode(mode);
        if (announce && GameManager.IsLocalAircraft(aircraft))
            Rh68Control.Say("RH-68 HYBRID DRIVE: " + DriveModeNames[(int)mode]);
    }

    internal void SyncRemoteBattery(float soc) => powertrain.SyncSoc(soc);

    internal void ToggleHoverOrCruise()
    {
        Rh68FlightRequestMode next = tiltState.Phase == Rh68TiltPhase.AirplaneCruise || RequestMode == Rh68FlightRequestMode.Airplane
            ? Rh68FlightRequestMode.Hover
            : Rh68FlightRequestMode.Airplane;
        Rh68Net.Request(aircraft, Rh68Net.FlightModeAction, (byte)next);
    }

    internal void CaptureCommand(Vector3 rawAxes)
    {
        if (aircraft == null || aircraft.pilots == null || aircraft.pilots.Length == 0 || aircraft.pilots[0] == null ||
            !(aircraft.pilots[0].currentState is PilotPlayerState player)) return;

        commandSource = player;
        stick = new Vector3(Shape(rawAxes.z, StickDeadzone), Shape(rawAxes.y, StickDeadzone), Shape(rawAxes.x, StickDeadzone));
        stick.y *= Mathf.Abs(stick.y) * 0.5f + 0.5f;
        float throttle = player.simulatedThrottle;
        if (PlayerSettings.throttleUseNegative) throttle = 0.5f * (throttle + 1f);
        if (player.collective && PlayerSettings.invertCollective) throttle = 1f - throttle;
        pilotThrottle = Mathf.Clamp01(throttle);
        PilotLevers = new Vector3(Mathf.Clamp(rawAxes.x, -1f, 1f), Mathf.Clamp(rawAxes.z, -1f, 1f), pilotThrottle);

        if (aircraft.disabled || !aircraft.Ignition || aircraft.IsAutoHoverEnabled()) return;
        ControlsFilter filter = aircraft.GetControlsFilter();
        if (filter == null || filter.flyByWire == null || !filter.flyByWire.Enabled) return;
        if (tiltState.Phase == Rh68TiltPhase.VtolHover ||
            (tiltState.Phase == Rh68TiltPhase.TiltTransition && tiltState.TiltDeg > 35f && aircraft.speed < 58f))
        {
            filter.flyByWire.pitchAdjuster = 0f;
            filter.flyByWire.i = 0f;
            filter.flyByWire.rollTrim = 0f;
        }
        else if (convertingForward && aircraft.flightAssist && aircraft.rb != null &&
                 pilotThrottle >= 0.45f && stick.z == 0f && transform.up.y > 0.7f)
        {
            float speed = Mathf.Max(1f, aircraft.speed);
            float pitch = Mathf.Asin(Mathf.Clamp(transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            float trim = Mathf.Clamp(95000f / (speed * speed) - 2.4f, 0f, 10f);
            float rateCommand = aircraft.rb.linearVelocity.y * 0.035f + (pitch - trim) * 0.045f;
            inputs.pitch = Mathf.Clamp(rateCommand, -0.45f, 0.45f) * Mathf.InverseLerp(140f, 92f, speed);
        }
    }

    internal bool HasPlayerCommand =>
        commandSource != null && aircraft != null && aircraft.pilots != null && aircraft.pilots.Length > 0 &&
        aircraft.pilots[0] != null && aircraft.pilots[0].currentState == commandSource;

    private float ForwardSpeed()
    {
        if (aircraft == null) return 0f;
        if (aircraft.rb == null) return aircraft.speed;
        Vector3 velocity = aircraft.rb.linearVelocity - SurfaceVelocity(aircraft.radarAlt);
        Vector3 axis = transform.forward;
        if (tiltState.Phase == Rh68TiltPhase.VtolHover || tiltState.Phase == Rh68TiltPhase.TiltTransition)
            axis = Vector3.ProjectOnPlane(axis, Vector3.up).normalized;
        return Mathf.Max(0f, Vector3.Dot(axis, velocity));
    }

    private void FixedUpdate()
    {
        mixAuthority = 0f;
        if (aircraft == null || propulsion == null) return;

        if (aircraft.disabled)
        {
            Silent.Remove(aircraft);
            remoteSwivelLimit = CruiseSwivelLimit;
            propulsion.swivelLimit = CruiseSwivelLimit;
            if (GameManager.IsLocalAircraft(aircraft)) SyncSwivelLimit(CruiseSwivelLimit);
            return;
        }

        if (!seeded) Seed();
        if (propulsion.mode != DuctedThrustSystem.DuctedThrustMode.Manual)
            propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Manual;

        bool local = GameManager.IsLocalAircraft(aircraft);
        bool manual = local && HasPlayerCommand && !aircraft.IsAutoHoverEnabled();
        if (!manual)
        {
            stick = Vector3.zero;
            hoverVectorDeg = 0f;
        }

        float dt = Time.fixedDeltaTime;
        bool gearDown = aircraft.gearDeployed || aircraft.gearState == LandingGear.GearState.LockedExtended;
        bool onGround = OnGround;
        float forwardSpeed = ForwardSpeed();

        // 1) Step Series Hybrid-Electric Powertrain
        bool deckFolding = RequestMode == Rh68FlightRequestMode.DeckFold || tiltState.Phase == Rh68TiltPhase.DeckFolded || tiltState.FoldDeg > 0.1f;
        bool running = aircraft.Ignition && !aircraft.disabled && !deckFolding;
        bool fuelEmpty = aircraft.GetFuelQuantity() <= 0.5f;
        bool tgLost = damage != null && damage.TurbogeneratorLost;
        float demand = engine != null ? Mathf.Clamp01(engine.GetThrustRatio()) : pilotThrottle;
        powertrain.Step(dt, demand, tiltState.TiltDeg, running, fuelEmpty, tgLost);

        if (local)
        {
            if (fuelEmpty && !dryAnnounced)
            {
                dryAnnounced = true;
                Rh68Control.Say("JP-8 DRY: EV BATTERY LIMP-HOME (" + Mathf.RoundToInt(powertrain.BatterySoc * 100f) + "%)", 5f);
            }
            if (tgLost && !tgLossAnnounced)
            {
                tgLossAnnounced = true;
                Rh68Control.Say("TURBOGENERATOR OFFLINE: EV LIMP-HOME (" + Mathf.RoundToInt(powertrain.BatterySoc * 100f) + "%)", 5f);
            }
            if (powertrain.AutoFallbackTriggered)
            {
                Rh68Control.Say("BATTERY FLOOR REACHED: TURBOGENERATOR RELIGHT (HYBRID)", 4.5f);
            }
            CheckBatteryWarnings();
        }
        if (powertrain.AutoFallbackTriggered && GameAccess.IsServer())
            Rh68Net.Broadcast(aircraft);

        // 2) Step OSTR Tiltrotor State Machine
        if (RequestMode == Rh68FlightRequestMode.DeckFold && (!onGround || forwardSpeed > 2.5f))
        {
            RequestMode = Rh68FlightRequestMode.Hover;
            if (GameAccess.IsServer()) Rh68Net.Broadcast(aircraft);
        }

        Rh68TiltPhase targetPhase = Rh68AutoModeScheduler.ResolveTarget(
            RequestMode, tiltState.Phase, forwardSpeed, aircraft.radarAlt, gearDown, onGround);

        float hoverTiltTarget = Rh68TiltRotorState.HoverTiltDeg;
        bool aiFlown = !local && aircraft.LocalSim && aircraft.Player == null && aircraft.Ignition && !aircraft.IsAutoHoverEnabled();
        if (targetPhase == Rh68TiltPhase.VtolHover && tiltState.Phase == Rh68TiltPhase.VtolHover && manual)
            hoverTiltTarget = ComputeHoverTiltTarget();
        else if (targetPhase == Rh68TiltPhase.VtolHover && forwardSpeed > 38f)
            hoverTiltTarget = BrakeSwivelLimit;
        else if (aiFlown && inputs != null)
            hoverTiltTarget = Sv78AutoModeScheduler.AiHoverTiltDeg(onGround, inputs.throttle);
        if (targetPhase == Rh68TiltPhase.VtolHover && aircraft.IsAutoHoverEnabled() && aircraft.speed > 4f && aircraft.radarAlt > 2f)
            hoverTiltTarget = Mathf.Max(hoverTiltTarget, Mathf.Lerp(Rh68TiltRotorState.HoverTiltDeg, BrakeSwivelLimit, Mathf.InverseLerp(4f, 30f, aircraft.speed)));
        // Another player's tilt comes in with their synced inputs; past 90 degrees, with the swivel-limit message.
        if (!aircraft.LocalSim && inputs != null)
            hoverTiltTarget = remoteSwivelLimit > CruiseSwivelLimit + .5f ? remoteSwivelLimit :
                CruiseSwivelLimit * (1f - Mathf.Clamp01(inputs.customAxis1));

        float transitionFloorDeg = ComputeTransitionTiltFloorDeg(forwardSpeed, onGround);
        bool wasHovering = tiltState.Phase == Rh68TiltPhase.VtolHover;
        tiltState.Step(targetPhase, dt, forwardSpeed, hoverTiltTarget, transitionFloorDeg, powertrain.EvActive, onGround, aircraft.Ignition);

        if (!manual || targetPhase == Rh68TiltPhase.VtolHover || forwardSpeed >= 138f)
            convertingForward = false;
        else if (wasHovering && tiltState.Phase == Rh68TiltPhase.TiltTransition)
            convertingForward = true;

        // 3) Align Wingtip Nozzles to Live Composite CG & Apply Hybrid Powertrain Output
        Vector3 compositeComWorld = ComputeCompositeCenterOfMass(out bool hasCom);
        Vector3 liveCgLocal = hasCom ? transform.InverseTransformPoint(compositeComWorld) : new Vector3(0f, -0.70f, 0f);
        bool detachedL = damage != null && damage.IsNacelleDetached(0);
        bool detachedR = damage != null && damage.IsNacelleDetached(1);
        Quaternion tiltWorld = aircraft.transform.rotation * Quaternion.AngleAxis(-tiltState.TiltDeg, Vector3.right);
        if (!detachedL) AimNozzle(rotorNozzleL, liveCgLocal, tiltWorld);
        if (!detachedR) AimNozzle(rotorNozzleR, liveCgLocal, tiltWorld);
        ApplyPowertrainAndShares(detachedL, detachedR);

        propulsion.swivelLimit = Mathf.Max(CruiseSwivelLimit, tiltState.TiltDeg);
        propulsion.angle = tiltState.TiltDeg;
        if (inputs != null && aircraft.LocalSim)
            inputs.customAxis1 = 1f - Mathf.Clamp01(tiltState.TiltDeg / Mathf.Max(1f, propulsion.swivelLimit));

        if (local)
        {
            SyncSwivelLimit(propulsion.swivelLimit);
        }
        else if (!aircraft.LocalSim)
        {
            propulsion.swivelLimit = remoteSwivelLimit;
            return;
        }

        // 4) Hover, Conversion, or NOE TFR Control Assist
        if (tiltState.Phase == Rh68TiltPhase.VtolHover && aircraft.LocalSim && !aircraft.disabled && aircraft.Ignition)
        {
            Rigidbody body = aircraft.rb != null ? aircraft.rb : aircraft.CockpitRB();
            if (body != null)
            {
                if (!hasCom) compositeComWorld = body.worldCenterOfMass;
                if (manual)
                {
                    Vector3 relVel = body.linearVelocity - SurfaceVelocity(aircraft.radarAlt);
                    ApplyHoverFlight(body, compositeComWorld, relVel, aircraft.radarAlt);
                }
                else
                {
                    StabilizeUncommandedHover(body, compositeComWorld);
                }
            }
        }
        else if (tiltState.Phase == Rh68TiltPhase.TiltTransition && aircraft.LocalSim && !aircraft.disabled && aircraft.Ignition)
        {
            collectiveTrim = 0f;
            attitudeTrim = Vector2.zero;
            Rigidbody body = aircraft.rb != null ? aircraft.rb : aircraft.CockpitRB();
            if (body != null)
            {
                if (!hasCom) compositeComWorld = body.worldCenterOfMass;
                if (aircraft.IsAutoHoverEnabled())
                {
                    StabilizeUncommandedHover(body, compositeComWorld);
                    if (aircraft.radarAlt < 42f && body.linearVelocity.y < -4f && inputs != null)
                        inputs.throttle = Mathf.Max(inputs.throttle, 0.72f);
                }
                else
                {
                    StabilizeTransitionFlight(body, compositeComWorld, forwardSpeed, manual, aiFlown);
                }
            }
        }
        else
        {
            collectiveTrim = 0f;
            attitudeTrim = Vector2.zero;
            // 30 m AGL Nap-of-Earth Terrain-Following Auto-Hold in clean airplane cruise
            if (local && stealth != null && stealth.TfrNoe && aircraft.speed >= Rh68StealthSuiteState.TfrMinSpeedMs &&
                aircraft.LocalSim && !aircraft.disabled && aircraft.Ignition && inputs != null && Mathf.Abs(stick.z) < 0.12f)
            {
                Rigidbody body = aircraft.rb != null ? aircraft.rb : aircraft.CockpitRB();
                float vy = body != null ? body.linearVelocity.y : 0f;
                float tfrPitch = Rh68StealthSuiteState.ComputeTfrPitchCommand(
                    aircraft.radarAlt, stealth.TerrainAheadClearanceM, vy);
                // The command is positive for climb, while positive inputs.pitch is nose down.
                inputs.pitch = Mathf.Lerp(inputs.pitch, -tfrPitch, 0.65f);
            }
        }
    }

    private void CheckBatteryWarnings()
    {
        if (powertrain.BatterySoc > 0.30f) { warnedBatteryLevel = 0; return; }
        int lvl = powertrain.LimpHomeActive && powertrain.BatterySoc <= 0.001f ? 3
            : powertrain.BatterySoc < 0.12f ? 2
            : powertrain.BatterySoc < 0.25f ? 1 : 0;
        if (lvl <= warnedBatteryLevel || !(powertrain.EvActive || powertrain.BoostActive || powertrain.LimpHomeActive)) return;
        warnedBatteryLevel = lvl;
        Rh68Control.Say(lvl == 3
            ? "HV BATTERY DEPLETED: NO ELECTRIC DRIVE"
            : "HV BATTERY " + Mathf.RoundToInt(powertrain.BatterySoc * 100f) + "%", lvl == 1 ? 4f : 6f);
    }

    private void ApplyPowertrainAndShares(bool detachedL, bool detachedR)
    {
        if (powertrain.EvActive) Silent.Add(aircraft);
        else Silent.Remove(aircraft);

        float healthL = damage != null ? damage.NacelleHealth(0) : 1f;
        float healthR = damage != null ? damage.NacelleHealth(1) : 1f;
        // Dual redundant HV busbars feed independent wingtip SiC motors (no cross-shaft).
        // Cut thrust cleanly during the entire DeckFold/unfold cycle AND scale with live rotor RPM
        // so braking/tilting to 0° on the helipad never applies forward ground thrust.
        bool foldStop = RequestMode == Rh68FlightRequestMode.DeckFold || tiltState.Phase == Rh68TiltPhase.DeckFolded || tiltState.FoldDeg > 0.1f;
        float rpmDrive = foldStop ? 0f : Mathf.InverseLerp(0.05f, 0.35f, tiltState.RotorRpmRatio);
        float driveL = detachedL ? 0f : healthL * rpmDrive;
        float driveR = detachedR ? 0f : healthR * rpmDrive;
        float hoverAuthority = 0.22f * Mathf.Sin(tiltState.TiltDeg * Mathf.Deg2Rad);

        if (nozzles != null && nozzles.Length >= 2)
        {
            if (nozzles[0] != null)
            {
                nozzles[0].thrustProportion = 0.5f * driveL;
                nozzles[0].rollThrust = hoverAuthority * driveL;
                nozzles[0].pitchThrust = 0f;
            }
            if (nozzles[1] != null)
            {
                nozzles[1].thrustProportion = 0.5f * driveR;
                nozzles[1].rollThrust = -hoverAuthority * driveR;
                nozzles[1].pitchThrust = 0f;
            }
            float irScale = powertrain.IrScale;
            for (int i = 0; i < nozzles.Length; i++)
            {
                if (nozzles[i] == null || i >= baseIrMin.Length) continue;
                nozzles[i].IRMin = baseIrMin[i] * irScale;
                nozzles[i].IRMax = baseIrMax[i] * irScale;
            }
        }

        float healthCap = 0.5f * (driveL + driveR);
        float thrustScale = powertrain.ThrustScale;
        bool stateChanged = powertrain.EvActive != lastEvApplied ||
                            powertrain.BoostActive != lastBoostApplied ||
                            Mathf.Abs(thrustScale - lastThrustScaleApplied) > 0.01f ||
                            Mathf.Abs(healthCap - lastHealthCapApplied) > 0.02f;
        if (stateChanged)
        {
            lastEvApplied = powertrain.EvActive;
            lastBoostApplied = powertrain.BoostActive;
            lastThrustScaleApplied = thrustScale;
            lastHealthCapApplied = healthCap;

            if (engine != null)
            {
                engine.fuelConsumptionMin = baseFuelMin * powertrain.FuelBurnScale;
                engine.fuelConsumptionMax = baseFuelMax * powertrain.FuelBurnScale;
                // Keep staticThrust unscaled so Turbofan.GetThrustRatio() stays a clean [0..1] spool ratio, while
                // DuctedThrustSystem.thrustAtAirspeed below delivers the actual EV (-10%) / Hybrid (100%) / Boost (+15%)
                // thrust scaling. Deck-fold / dual-nacelle loss cuts output to 0 via parasiticThrustLoss.
                float effectiveThrust = healthCap > 0.001f ? baseStaticThrust : 0f;
                engine.staticThrust = Mathf.Max(1f, baseStaticThrust);
                engine.parasiticThrustLoss = baseParasiticLoss + engine.staticThrust - effectiveThrust;
                engine.turbineAudioVolume = baseTurbineVol * powertrain.TurbineAudioScale;
            }
            if (propulsion != null && baseThrustKeys != null && baseThrustKeys.Length > 0)
            {
                float curveScale = Mathf.Max(0.2f, thrustScale);
                if (scaledThrustKeys == null || scaledThrustKeys.Length != baseThrustKeys.Length)
                    scaledThrustKeys = new Keyframe[baseThrustKeys.Length];
                for (int i = 0; i < baseThrustKeys.Length; i++)
                {
                    Keyframe k = baseThrustKeys[i];
                    scaledThrustKeys[i] = new Keyframe(k.time, k.value * curveScale, k.inTangent * curveScale, k.outTangent * curveScale);
                }
                propulsion.thrustAtAirspeed = new AnimationCurve(scaledThrustKeys);
            }
            aircraft.flightSoundVolume = baseFlightVol * powertrain.AudioScale;
        }
    }

    private Vector3 ComputeCompositeCenterOfMass(out bool hasCom)
    {
        if (aeroParts == null || aeroParts.Length == 0)
        {
            hasCom = false;
            return transform.position;
        }
        RefreshUniqueBodies();
        Vector3 weightedSum = Vector3.zero;
        float totalMass = 0f;
        for (int i = 0; i < uniqueBodyCount; i++)
        {
            Rigidbody rb = uniqueBodies[i];
            if (rb == null) continue;
            weightedSum += rb.worldCenterOfMass * rb.mass;
            totalMass += rb.mass;
        }
        if (totalMass <= 1f) { hasCom = false; return transform.position; }
        hasCom = true;
        return weightedSum / totalMass;
    }

    private void ApplyCompositeTorque(Rigidbody primaryBody, Vector3 compositeComWorld, Vector3 angularAccel)
    {
        if (aeroParts == null || aeroParts.Length == 0)
        {
            if (primaryBody != null) primaryBody.AddTorque(angularAccel, ForceMode.Acceleration);
            return;
        }
        bool appliedAny = false;
        for (int i = 0; i < uniqueBodyCount; i++)
        {
            Rigidbody rb = uniqueBodies[i];
            if (rb == null) continue;
            rb.AddTorque(angularAccel, ForceMode.Acceleration);
            rb.AddForce(Vector3.Cross(angularAccel, rb.worldCenterOfMass - compositeComWorld), ForceMode.Acceleration);
            appliedAny = true;
        }
        if (!appliedAny && primaryBody != null) primaryBody.AddTorque(angularAccel, ForceMode.Acceleration);
    }

    private void RefreshUniqueBodies()
    {
        bool changed = false;
        for (int i = 0; i < aeroParts.Length; i++)
        {
            AeroPart part = aeroParts[i];
            Rigidbody rb = part != null && !part.IsDetached() ? part.rb : null;
            if (rb != partBodies[i]) { partBodies[i] = rb; changed = true; }
        }
        if (!changed) return;
        uniqueBodyCount = 0;
        for (int i = 0; i < partBodies.Length; i++)
        {
            Rigidbody rb = partBodies[i];
            if (rb != null && Array.IndexOf(uniqueBodies, rb, 0, uniqueBodyCount) < 0) uniqueBodies[uniqueBodyCount++] = rb;
        }
    }

    private void AimNozzle(Transform nozzle, Vector3 liveCgLocal, Quaternion tiltWorld)
    {
        if (nozzle == null || aircraft == null) return;
        Vector3 acLocal = transform.InverseTransformPoint(nozzle.position);
        bool moved = false;
        if (Mathf.Abs(acLocal.y - liveCgLocal.y) > 0.005f) { acLocal.y = liveCgLocal.y; moved = true; }
        if (Mathf.Abs(acLocal.z - liveCgLocal.z) > 0.005f) { acLocal.z = liveCgLocal.z; moved = true; }
        if (moved) nozzle.position = transform.TransformPoint(acLocal);
        nozzle.rotation = tiltWorld;
    }

    private void StabilizeUncommandedHover(Rigidbody body, Vector3 compositeComWorld)
    {
        if (body == null || engine == null) return;
        float thrustAuth = Mathf.InverseLerp(0.05f, 0.40f, engine.GetThrustRatio());
        float tiltAuth = tiltState.Phase == Rh68TiltPhase.TiltTransition
            ? Mathf.Max(0.45f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(20f, 70f, tiltState.TiltDeg)))
            : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(45f, 75f, tiltState.TiltDeg));
        float authority = thrustAuth * tiltAuth * (damage != null ? damage.HoverStability : 1f);
        if (authority <= 0.01f) return;

        Vector3 up = transform.up;
        Vector3 desiredUp = Vector3.up;
        if (aircraft.IsAutoHoverEnabled() && aircraft.radarAlt > 1.5f)
        {
            Vector3 planarVel = Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up);
            float planarSpeed = planarVel.magnitude;
            if (planarSpeed > 4f)
            {
                Vector3 brakeDir = -planarVel / planarSpeed;
                float flareDeg = Mathf.InverseLerp(4f, 40f, planarSpeed) * 14f;
                desiredUp = (Vector3.up + brakeDir * Mathf.Tan(flareDeg * Mathf.Deg2Rad)).normalized;
                body.AddForce(brakeDir * (Mathf.Clamp((planarSpeed - 3.5f) * 0.14f, 0f, 4.5f) * authority), ForceMode.Acceleration);
            }
        }
        float currentYaw = Vector3.Dot(body.angularVelocity, up);
        Vector3 tiltOmega = body.angularVelocity - up * currentYaw;
        Vector3 tiltAccel = Vector3.ClampMagnitude(Vector3.Cross(up, desiredUp) * 20f - tiltOmega * 7.5f, 26f);
        float yawAccel = Mathf.Clamp(-currentYaw * 5.0f, -6f, 6f);
        ApplyCompositeTorque(body, compositeComWorld, (tiltAccel + up * yawAccel) * authority);
    }

    private void StabilizeTransitionFlight(Rigidbody body, Vector3 compositeComWorld, float forwardSpeed, bool manual, bool aiFlown)
    {
        if (body == null || engine == null || forwardSpeed >= 78f) return;
        float speedFade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(54f, 78f, forwardSpeed));
        float tiltAuth = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 30f, tiltState.TiltDeg));
        float thrustAuth = Mathf.InverseLerp(0.05f, 0.40f, engine.GetThrustRatio());
        float authority = speedFade * tiltAuth * thrustAuth * (damage != null ? damage.HoverStability : 1f);
        if (authority <= 0.01f) return;

        Vector3 up = transform.up;
        Vector3 heading = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        if (heading.sqrMagnitude < 0.001f) heading = Vector3.Cross(transform.right, Vector3.up);
        heading.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, heading);
        float pitchDeg = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg, -8f, 14f);
        float incidence = 6.5f * Mathf.InverseLerp(22f, 54f, forwardSpeed);
        if (manual)
        {
            pitchDeg = Mathf.Clamp(incidence - stick.z * 11f - body.linearVelocity.y * 0.4f, -12f, 16f);
        }
        else if (aiFlown && inputs != null && inputs.throttle > 0.9f)
        {
            // The autopilot leaves the nose flat after a lift-off: too little for the wing, and it sinks back onto the runway.
            pitchDeg = Mathf.Clamp(Mathf.Max(pitchDeg, incidence - body.linearVelocity.y * 0.4f), -8f, 14f);
        }
        Vector3 safeUp = Vector3.Cross((heading + Vector3.up * Mathf.Tan(pitchDeg * Mathf.Deg2Rad)).normalized, right).normalized;
        if (manual) safeUp = Quaternion.AngleAxis(-stick.x * 32f, heading) * safeUp;
        else if (aiFlown)
        {
            // As with the pitch: the bank the autopilot flies stands, up to its limit. Levelling the wings kept it from turning.
            float bank = Vector3.SignedAngle(right, transform.right, heading);
            safeUp = Quaternion.AngleAxis(Mathf.Clamp(bank, -AiBankLimit, AiBankLimit), heading) * safeUp;
        }
        float currentYaw = Vector3.Dot(body.angularVelocity, up);
        Vector3 tiltOmega = body.angularVelocity - up * currentYaw;
        Vector3 tiltAccel = Vector3.ClampMagnitude(Vector3.Cross(up, safeUp) * 16f - tiltOmega * 6.0f, 22f);
        if (manual)
        {
            float yawRate = Mathf.Lerp(HoverYawRate, 0.4f, Mathf.InverseLerp(0f, 58f, forwardSpeed));
            tiltAccel += up * Mathf.Clamp((stick.y * yawRate - currentYaw) * 4f, -6f, 6f);
        }
        ApplyCompositeTorque(body, compositeComWorld, tiltAccel * authority);
    }

    private float ComputeTransitionTiltFloorDeg(float speedMs, bool onGround)
    {
        float groundFloor = onGround ? Rh68Specs.MinStoTiltDeg : 0f;
        float wingLiftFrac = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(26f, 73f, speedMs));
        if (wingLiftFrac >= 0.999f) return groundFloor;
        float mass = Mathf.Max(1f, aircraft.GetMass());
        float unsupportedN = (1f - wingLiftFrac) * mass * Physics.gravity.magnitude;
        float availN = (availableThrust != null ? availableThrust.Evaluate(speedMs) : Rh68Specs.HoverMaxThrustN)
                     * (damage != null ? damage.RotorThrustCapacity : 1f)
                     * Mathf.Max(0.4f, powertrain.ThrustScale)
                     * Mathf.Max(0.65f, engine != null ? engine.GetThrustRatio() : 1f);
        float holdDeg = Mathf.Asin(Mathf.Clamp01(unsupportedN / Mathf.Max(1f, availN))) * Mathf.Rad2Deg;
        return Mathf.Clamp(Mathf.Max(holdDeg, groundFloor), groundFloor, 68f);
    }

    private float ComputeHoverTiltTarget()
    {
        if (aircraft.radarAlt <= 0.35f)
            return 90f - Mathf.Clamp01(stick.z) * 18f * Mathf.InverseLerp(6.5f, 3f, aircraft.speed);
        if (stick.z < -0.15f && aircraft.speed > 16f)
            return Mathf.Lerp(90f, BrakeSwivelLimit, Mathf.Clamp01(-stick.z));
        return 90f - hoverVectorDeg;
    }

    private void ApplyHoverFlight(Rigidbody body, Vector3 compositeComWorld, Vector3 relativeVelocity, float altitude)
    {
        float rotorCap = (damage != null ? damage.RotorThrustCapacity : 1f) * Mathf.Max(0f, powertrain.ThrustScale);
        if (!aircraft.Ignition || rotorCap <= 0.01f)
        {
            collectiveTrim = 0f;
            attitudeTrim = Vector2.zero;
            return;
        }

        bool airborne = altitude > 0.35f;
        float dt = Time.fixedDeltaTime;
        if (Time.fixedTime - lastHoverStep > dt * 1.5f || !airborne)
        {
            holdingPlanar = holdingAltitude = false;
            collectiveTrim = 0f;
            attitudeTrim = Vector2.zero;
        }
        lastHoverStep = Time.fixedTime;

        GlobalPosition position = body.position.ToGlobalPosition();
        Vector3 surfaceVelocity = body.linearVelocity - relativeVelocity;
        Vector3 up = transform.up;
        Vector3 heading = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        if (heading.sqrMagnitude < 0.001f) heading = Vector3.Cross(transform.right, Vector3.up);
        heading.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, heading);

        float g = Physics.gravity.magnitude;
        float mass = Mathf.Max(1f, aircraft.GetMass());
        float nominalThrust = (availableThrust != null ? availableThrust.Evaluate(aircraft.speed) : Rh68Specs.HoverMaxThrustN)
            * rotorCap * Mathf.Max(0.4f, powertrain.ThrustScale);

        if (!airborne && pilotThrottle <= 0.5f + ThrottleDeadband)
        {
            hoverVectorDeg = 0f;
            rotorMix = Vector3.zero;
            mixAuthority = 1f;
            collectiveCommand = pilotThrottle * Mathf.Min(0.65f, g * mass / Mathf.Max(1f, nominalThrust));
            ApplyHoverMix();
            return;
        }

        var command = new Vector3(stick.x, 0f, stick.z);
        float sideAbs = Mathf.Abs(command.x);
        float forwardAbs = Mathf.Abs(command.z);
        command.x *= Mathf.InverseLerp(AxisLockFrom, AxisLockTo, sideAbs / Mathf.Max(forwardAbs, 0.001f));
        command.z *= Mathf.InverseLerp(AxisLockFrom, AxisLockTo, forwardAbs / Mathf.Max(sideAbs, 0.001f));
        command = Vector3.ClampMagnitude(command, 1f);

        Vector3 desiredVelocity = heading * (command.z * (command.z >= 0f ? HoverForwardSpeed : HoverReverseSpeed))
                                + right * (command.x * HoverSideSpeed);
        Vector3 planarVelocity = Vector3.ProjectOnPlane(relativeVelocity, Vector3.up);
        if (command.sqrMagnitude > 0f) holdingPlanar = false;
        else if (airborne && !holdingPlanar && planarVelocity.magnitude < HoldLatchSpeed)
        {
            holdingPlanar = true;
            holdPoint = position;
        }
        if (holdingPlanar)
        {
            holdPoint += surfaceVelocity * dt;
            desiredVelocity = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(holdPoint - position, Vector3.up) * HoldPosGain, HoldPosMaxSpeed);
        }

        Vector3 planarError = desiredVelocity - planarVelocity;
        float maxTilt = Mathf.Lerp(10f, HoverMaxTilt, Mathf.InverseLerp(0.35f, 5f, altitude)) * Mathf.Lerp(1f, 0.55f, Mathf.InverseLerp(26f, 55f, aircraft.speed));
        float reservedAccel = nominalThrust * HoverReserve / mass;
        float horizontalBudget = Mathf.Sqrt(Mathf.Max(0f, reservedAccel * reservedAccel - g * g));
        float maxHorizontalAccel = Mathf.Min(Mathf.Tan(maxTilt * Mathf.Deg2Rad) * g, Mathf.Max(HoverMinHorizAccel, horizontalBudget));
        Vector3 horizontalAccel = Vector3.ClampMagnitude(planarError * HoverHorizGain, maxHorizontalAccel);
        Vector3 desiredThrust = (Vector3.up * g + horizontalAccel).normalized;

        float forwardAccel = airborne ? Vector3.Dot(heading, horizontalAccel) : 0f;
        hoverVectorDeg = airborne ? Mathf.Clamp(forwardAccel * 1.4f, 0f, 14f) : 0f;
        float actualForwardTilt = Mathf.Clamp(90f - tiltState.TiltDeg, 0f, 16f);
        Vector3 desiredUp = Quaternion.AngleAxis(-actualForwardTilt, right) * desiredThrust;

        float approachSpeed = Vector3.Dot(planarVelocity, heading);
        float fastApproach = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(30f, 65f, approachSpeed));
        if (airborne && fastApproach > 0f)
        {
            float flareLimit = Mathf.Clamp(50000f / (approachSpeed * approachSpeed) - 3f - relativeVelocity.y * 0.3f, -6f, 10f);
            float flare = Mathf.Atan2(-Vector3.Dot(desiredUp, heading), desiredUp.y) * Mathf.Rad2Deg;
            desiredUp = Quaternion.AngleAxis(Mathf.Max(0f, flare - flareLimit) * fastApproach, right) * desiredUp;
            hoverVectorDeg = Mathf.Lerp(hoverVectorDeg, CruiseSwivelLimit - BrakeSwivelLimit, fastApproach);
            float diskDrag = 0.5f * aircraft.airDensity * approachSpeed * approachSpeed * 5.2f;
            float brake = Mathf.Min(diskDrag, mass * 6f) * fastApproach * rotorCap;
            body.AddForceAtPosition(-heading * brake, compositeComWorld);
        }

        float authority = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(45f, 75f, tiltState.TiltDeg));
        if (authority <= 0f) return;

        float currentYaw = Vector3.Dot(body.angularVelocity, up);
        rotorMix = new Vector3(0f, stick.y, 0f);
        bool stabilizeAttitude = engine != null && (altitude > 0.12f || pilotThrottle > 0.08f || Vector3.Angle(up, desiredUp) > 2f);
        if (stabilizeAttitude)
        {
            Vector3 tiltOmega = body.angularVelocity - up * currentYaw;
            Vector3 tiltError = Vector3.Cross(up, desiredUp);
            if (Vector3.Dot(up, desiredUp) < 0f && tiltError.sqrMagnitude < 0.05f) tiltError = transform.forward;
            Vector3 tiltAccel = Vector3.ClampMagnitude(tiltError * HoverAttitudeP - tiltOmega * HoverAttitudeD, HoverMaxTiltAccel);
            float yawAccel = Mathf.Clamp((stick.y * HoverYawRate - currentYaw) * HoverYawGain, -HoverMaxYawAccel, HoverMaxYawAccel);
            float thrustAuth = Mathf.InverseLerp(0.05f, 0.50f, engine.GetThrustRatio());
            float diffGain = Mathf.Lerp(0.14f, 0.07f, Mathf.InverseLerp(8f, 32f, aircraft.speed));
            float trimAuth = Mathf.InverseLerp(10f, 28f, aircraft.speed) * thrustAuth;

            Vector2 trimError = new Vector2(Vector3.Dot(tiltError, transform.right), -Vector3.Dot(tiltError, transform.forward));
            attitudeTrim = Vector2.ClampMagnitude(Vector2.Lerp(attitudeTrim, trimError * 1.1f, 0.6f * dt), 0.30f);
            rotorMix.x = Mathf.Clamp(Vector3.Dot(tiltAccel, transform.right) * diffGain + attitudeTrim.x * trimAuth, -1f, 1f);
            rotorMix.y = Mathf.Clamp(yawAccel * 0.16f, -1f, 1f);
            rotorMix.z = Mathf.Clamp(-Vector3.Dot(tiltAccel, transform.forward) * diffGain + attitudeTrim.y * trimAuth, -1f, 1f);

            float stab = damage != null ? damage.HoverStability : 1f;
            float groundScale = altitude > 0.12f ? 0.85f : 0.65f;
            ApplyCompositeTorque(body, compositeComWorld, (tiltAccel + up * yawAccel) * (groundScale * authority * thrustAuth * stab));
            float push = horizontalAccel.magnitude;
            if (push > 0.01f && altitude > 0.12f)
            {
                Vector3 along = horizontalAccel / push;
                float tiltPush = Vector3.Dot(Vector3.ProjectOnPlane(up, Vector3.up) * (g / Mathf.Max(0.5f, up.y)), along);
                body.AddForce(along * (Mathf.Clamp(push - tiltPush, 0f, push) * HoverDirectShare * authority * thrustAuth * stab), ForceMode.Acceleration);
            }
        }
        else
        {
            attitudeTrim = Vector2.zero;
        }

        float descent = Mathf.Lerp(0.85f, HoverDescentSpeed, Mathf.InverseLerp(0.4f, 18f, altitude));
        float climbStick = Shape((pilotThrottle - 0.5f) * 2f, ThrottleDeadband * 2f);
        float targetVertical = climbStick * (climbStick >= 0f ? HoverClimbSpeed : descent);
        if (climbStick != 0f) holdingAltitude = false;
        else if (airborne && !holdingAltitude && Mathf.Abs(relativeVelocity.y) < HoldLatchClimb)
        {
            holdingAltitude = true;
            holdAltitude = position.y;
        }
        if (holdingAltitude)
        {
            holdAltitude += surfaceVelocity.y * dt;
            targetVertical = Mathf.Clamp((holdAltitude - position.y) * HoldAltGain, -HoldAltMaxSpeed, HoldAltMaxSpeed);
        }

        float verticalError = targetVertical - relativeVelocity.y;
        float nozzleTilt = (90f - tiltState.TiltDeg) * Mathf.Deg2Rad;
        float vertProj = Mathf.Max(0.45f, up.y * Mathf.Cos(nozzleTilt) + transform.forward.y * Mathf.Sin(nozzleTilt));
        float accelToCollective = mass / Mathf.Max(1f, nominalThrust * vertProj);
        float excess = airborne && engine != null ? engine.GetThrustRatio() / accelToCollective - g : 0f;
        float demandCol = (g + Mathf.Clamp(verticalError * HoverVertGain - excess, -9f, 10f)) * accelToCollective;
        if (airborne && demandCol + collectiveTrim > 0f && demandCol + collectiveTrim < 1f)
            collectiveTrim = Mathf.Clamp(collectiveTrim + verticalError * 0.055f * dt, -0.2f, 0.2f);
        float collective = Mathf.Clamp01(demandCol + collectiveTrim);
        mixAuthority = authority;
        collectiveCommand = Mathf.Lerp(pilotThrottle, collective, authority);
        ApplyHoverMix();
    }

    internal void ApplyHoverMix()
    {
        if (mixAuthority <= 0f || aircraft == null || aircraft.disabled || aircraft.IsAutoHoverEnabled() ||
            !HasPlayerCommand || inputs == null) return;

        inputs.pitch = Mathf.Lerp(inputs.pitch, rotorMix.x, mixAuthority);
        if (aircraft.radarAlt > 0.35f)
            inputs.yaw = Mathf.Lerp(inputs.yaw, rotorMix.y, mixAuthority);
        inputs.roll = Mathf.Lerp(inputs.roll, rotorMix.z, mixAuthority);
        inputs.throttle = collectiveCommand;
    }

    private Vector3 SurfaceVelocity(float altitude)
    {
        if (altitude > 18f) return Vector3.zero;
        RaycastHit hit = aircraft.hit;
        Rigidbody surface = hit.rigidbody;
        return surface != null ? surface.GetPointVelocity(hit.point) * (1f - Mathf.InverseLerp(8f, 18f, altitude)) : Vector3.zero;
    }

    private void SyncSwivelLimit(float limit)
    {
        float clamped = Mathf.Clamp(limit, CruiseSwivelLimit, BrakeSwivelLimit);
        bool boundary = (clamped <= CruiseSwivelLimit + 0.5f && sentSwivelLimit > CruiseSwivelLimit + 0.5f) ||
                        (clamped >= BrakeSwivelLimit - 0.5f && sentSwivelLimit < BrakeSwivelLimit - 0.5f);
        if (!boundary && Mathf.Abs(clamped - sentSwivelLimit) < SwivelSyncStep) return;
        float now = Time.unscaledTime;
        if (now < nextSwivelSync) return;
        sentSwivelLimit = clamped;
        nextSwivelSync = now + SwivelSyncInterval;
        Rh68Net.Request(aircraft, Rh68Net.BrakeTiltAction, (byte)Mathf.RoundToInt(clamped));
    }

    private static float Shape(float input, float deadzone)
    {
        float amount = Mathf.InverseLerp(deadzone, 1f, Mathf.Abs(input));
        return Mathf.Sign(input) * amount * Mathf.Lerp(0.8f, 1f, amount);
    }

    private void Seed()
    {
        bool fast = ForwardSpeed() > CruiseSeedSpeed && aircraft.radarAlt > HoverAlt;
        tiltState.Reset(fast ? Rh68TiltPhase.AirplaneCruise : Rh68TiltPhase.VtolHover);
        seeded = true;
        if (propulsion != null)
        {
            propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Manual;
            propulsion.angle = tiltState.TiltDeg;
            propulsion.swivelLimit = Mathf.Max(CruiseSwivelLimit, tiltState.TiltDeg);
        }
        if (inputs != null)
            inputs.customAxis1 = 1f - Mathf.Clamp01(tiltState.TiltDeg / Mathf.Max(1f, propulsion != null ? propulsion.swivelLimit : CruiseSwivelLimit));
        if (!hinted && GameManager.IsLocalAircraft(aircraft))
        {
            hinted = true;
            Rh68Control.Say("RH-68 SPARROWHAWK: XVS-4K / HYBRID-EV OSTR / 4-BAY STEALTH ONLINE", 6f);
        }
    }

    private static Rh68Propulsion LocalPropulsion()
    {
        if (!GameManager.GetLocalAircraft(out Aircraft mine) || mine == null || mine.disabled) return null;
        if (mine != gaugeAircraft)
        {
            gaugeAircraft = mine;
            gaugeProp = mine.GetComponent<Rh68Propulsion>();
        }
        return gaugeProp;
    }

    internal static bool ReadGauge(out GaugeSpec gauge)
    {
        gauge = default;
        if (!MissionProfile.AllowsModule(Rh68Specs.Subsystem)) return false;
        Rh68Propulsion p = LocalPropulsion();
        if (p == null) return false;
        int pct = Mathf.Clamp(Mathf.RoundToInt(p.BatterySoc * 100f), 0, 100);
        int word = p.LimpHomeActive && p.BatterySoc <= 0.001f ? 7
            : p.LimpHomeActive ? 6
            : p.BoostActive ? 5
            : p.RequestDriveMode == Rh68DriveMode.Auto ? (p.EvActive ? 0 : 1)
            : p.EvActive ? 2
            : p.CurrentBatteryPowerKw < -25f ? 4
            : 3;
        bool low = p.BatterySoc < 0.16f && (p.EvActive || p.BoostActive || p.LimpHomeActive);
        gauge = new GaugeSpec
        {
            Id = "rh68-drive",
            Label = "RH-68",
            Kind = GaugeKind.Bar,
            Value = p.BatterySoc,
            Text = GaugeWords[word],
            Sub = PercentStrings[pct],
            Tone = low || word >= 6 ? ScopeTone.Amber : ScopeTone.Ink,
            Flash = low,
            Ticks = GaugeTicks,
            TickCount = GaugeTicks.Length,
            TickTone = ScopeTone.Amber,
            Rank = 30,
        };
        return true;
    }
}
