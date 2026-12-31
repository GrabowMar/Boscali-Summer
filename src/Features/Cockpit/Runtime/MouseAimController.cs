using System;
using NuclearOption.MissionEditorScripts;
using NuclearOption.PhysicalHUD;
using NuclearOption.UI;
using Rewired;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Presentation;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// Runs the arcade mouse-aim flight director on the local player's aircraft: samples mouse deltas, coordinates 1P cockpit
/// and 3P orbit cameras with free-look, feeds instructor outputs into ControlInputs, and publishes HUD and ScopeBus state.
/// </summary>
internal sealed class MouseAimController : TickRunner
{
    internal struct VJoySuppressState
    {
        public bool Suppress;
        public bool Previous;
    }

    internal struct CockpitCamState
    {
        public bool Active;
        public bool PrevVJoy;
    }

    internal struct OrbitCamState
    {
        public bool Active;
        public float SavedPan;
        public float SavedTilt;
    }

    // Rewired reports the mouse as movement since the last frame, so it must not be multiplied by dt:
    // that turned the aim further the lower the frame rate. This is the old 90 deg/s at 60 fps.
    private const float OrbitFreeLookDegPerMouseUnit = 1.5f;
    private const float OrbitFreeLookPitchLimitDeg = 80f;
    private const float OrbitFreeLookReturnOmega = 16f;
    private const float OrbitPositionSmoothRate = 14f;
    private const float OrbitRotationSmoothRate = 16f;
    private const float TerrainPullInRate = 22f;
    private const float TerrainReleaseRate = 6f;
    private const float DefaultAoaCritDeg = 25f;
    private const float DefaultRefSpeedMps = 160f;
    private const float DefaultTakeoffSpeedMps = 65f;
    private const float DefaultStallSpeedMps = 50f;
    private const float DefaultMaxG = 9f;
    private const float ZoomFovThresholdRatio = 0.82f;

    internal static MouseAimController Live { get; private set; }
    internal static bool OwnsOrbitCamera => Live != null && Live.ownsOrbitCamera;

    private readonly AircraftSensor sensor = new AircraftSensor();

    private MouseAimSettings settings;
    private GaugeProvider gaugeProvider;
    private bool bound;
    private bool settingSubscribed;

    private CameraStateManager watchedCameraManager;
    private Aircraft trackedAircraft;
    private TiltWingController cachedTiltWing;
    private INozzleGauge cachedNozzleGauge;
    private LandingGear[] cachedGears = Array.Empty<LandingGear>();

    private bool cachedIsHelo;
    private bool cachedIsVtol;
    private float cachedRefSpeed = DefaultRefSpeedMps;
    private float cachedStallSpeed = DefaultStallSpeedMps;
    private float cachedTakeoffSpeed = DefaultTakeoffSpeedMps;
    private float cachedMaxG = DefaultMaxG;
    private float cachedMaxRollRateRad;
    private float cachedAoaCritDeg = DefaultAoaCritDeg;

    private MouseAimControllerState solverState;
    private MouseAimOutput lastOutput;
    private MouseAimHudSnapshot lastSnapshot;

    private bool ownsOrbitCamera;
    private bool freeLookActive;
    private bool lastAutopilotEngaged;
    private bool lastGroundSuspended;
    private bool lastUiSuspended;

    private float freeLookPanDeg;
    private float freeLookTiltDeg;
    private SpringDamper freeLookPanSpring;
    private SpringDamper freeLookTiltSpring;
    private float freeLookBlend;

    private bool hasCamEye;
    private Vector3 smoothedCamOffset;
    private bool hasCamRot;
    private Quaternion smoothedCamRot;
    private bool hasTerrainFraction;
    private float smoothedTerrainFraction = 1f;

    internal void Configure(MouseAimSettings config) => settings = config;

    internal void Bind()
    {
        if (bound) return;
        bound = true;
        Live = this;
        if (settings != null && !settingSubscribed)
        {
            settings.Enabled.SettingChanged += OnEnabledSettingChanged;
            settingSubscribed = true;
        }
        gaugeProvider ??= ReadGauge;
        ScopeBus.RegisterGauge("maim", gaugeProvider);
        ResetForScene();
    }

    internal void Teardown()
    {
        DetachCameraManager();
        if (settings != null && settingSubscribed)
        {
            settings.Enabled.SettingChanged -= OnEnabledSettingChanged;
            settingSubscribed = false;
        }
        if (gaugeProvider != null) ScopeBus.UnregisterGauge("maim", gaugeProvider);
        ResetForScene();
        if (ReferenceEquals(Live, this)) Live = null;
        bound = false;
    }

    public override void ResetForScene()
    {
        DetachCameraManager();
        UnbindAircraft();
        solverState = default;
        lastOutput = default;
        lastSnapshot = default;
        ownsOrbitCamera = false;
        freeLookActive = false;
        lastAutopilotEngaged = false;
        lastGroundSuspended = false;
        lastUiSuspended = true;
        ResetOrbitCameraState();
    }

    public override void Tick(float dt)
    {
        if (Application.isBatchMode || settings == null || !MissionProfile.AllowsModule("cockpit"))
        {
            ownsOrbitCamera = false;
            freeLookActive = false;
            lastSnapshot = default;
            return;
        }

        EnsureCameraSubscription();
        PollToggleKey();

        if (!settings.Enabled.Value)
        {
            ownsOrbitCamera = false;
            freeLookActive = false;
            lastGroundSuspended = false;
            lastOutput = default;
            lastSnapshot = default;
            ResetOrbitCameraState();
            return;
        }

        if (!TryGetLiveLocalAircraft(out Aircraft local))
        {
            UnbindAircraft();
            ownsOrbitCamera = false;
            freeLookActive = false;
            lastGroundSuspended = false;
            lastOutput = default;
            lastSnapshot = default;
            ResetOrbitCameraState();
            return;
        }

        EnsureAircraftBound(local);

        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        bool isFirstPerson = cam != null && cam.followingUnit == local && cam.currentState == cam.cockpitState;
        bool isOrbit = cam != null && cam.followingUnit == local && cam.currentState == cam.orbitState;
        bool isChase = cam != null && cam.followingUnit == local && cam.currentState == cam.chaseState;
        bool validCamera = isFirstPerson || isOrbit || isChase;

        bool autopilotEngaged = CockpitState.Autopilot.Engaged || CockpitState.Autopilot.LandingEngaged;
        bool groundSuspended = lastOutput.State == MouseAimState.SuspendedGround ||
            (lastOutput.State == MouseAimState.Disabled && (local.IsLanded() || local.radarAlt < 0.5f || HasWeightOnWheels()));
        bool uiSuspended = !validCamera || IsUiOrSystemSuspended(local);
        lastAutopilotEngaged = autopilotEngaged;
        lastGroundSuspended = groundSuspended;
        lastUiSuspended = uiSuspended;

        ownsOrbitCamera = isOrbit && !autopilotEngaged && !groundSuspended && !IsOrbitCameraBlocked(local);
        if (!ownsOrbitCamera)
            ResetOrbitCameraState();

        bool freeLook = !uiSuspended && !autopilotEngaged && !groundSuspended && IsFreeLookHeld();
        freeLookActive = freeLook;

        float unscaledDt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        if (autopilotEngaged || groundSuspended)
        {
            AnchorToNose(local);
        }
        else if (!uiSuspended && IsMouseDeviceActive())
        {
            SampleMouseInput(cam, local, isFirstPerson, isOrbit, freeLook, unscaledDt);
        }

        if (!freeLook || !isOrbit)
        {
            DecayOrbitFreeLook(unscaledDt);
        }

        RefreshSnapshot(local, cam, isFirstPerson, uiSuspended || autopilotEngaged);
    }

    internal void ReadHudSnapshot(out MouseAimHudSnapshot snapshot)
    {
        if (Application.isBatchMode || settings == null || !settings.Enabled.Value ||
            !MissionProfile.AllowsModule("cockpit") || !CockpitOverlayGate.NotSuppressed() ||
            settings.ReticleStyle.Value == MouseAimReticleStyle.Off)
        {
            snapshot = default;
            return;
        }

        if (trackedAircraft == null || trackedAircraft.disabled || trackedAircraft.HasEjected() ||
            trackedAircraft.cockpit == null || trackedAircraft.cockpit.IsDetached() ||
            !solverState.Initialized || lastAutopilotEngaged || lastUiSuspended)
        {
            snapshot = default;
            return;
        }

        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        bool isFirstPerson = cam != null && cam.followingUnit == trackedAircraft && cam.currentState == cam.cockpitState;
        RefreshSnapshot(trackedAircraft, cam, isFirstPerson, suspended: false);
        snapshot = lastSnapshot;
    }

    // ------------------------------------------------------------------
    // Harmony patch entry points
    // ------------------------------------------------------------------

    internal static void OnAxisControlsPrefix(PilotPlayerState state, out VJoySuppressState suppress)
    {
        suppress = default;
        MouseAimController ctrl = Live;
        if (ctrl == null || !ctrl.IsEnabledForLocalPilot(state, out _)) return;

        suppress.Suppress = true;
        suppress.Previous = PlayerSettings.virtualJoystickEnabled;
        PlayerSettings.virtualJoystickEnabled = false;

        FlightHud hud = SceneSingleton<FlightHud>.i;
        if (hud != null && hud.virtualJoystickPos != null && hud.virtualJoystickPos.gameObject.activeSelf)
            hud.virtualJoystickPos.gameObject.SetActive(false);
    }

    internal static void OnAxisControlsFinalizer(VJoySuppressState suppress)
    {
        if (suppress.Suppress)
            PlayerSettings.virtualJoystickEnabled = suppress.Previous;
    }

    internal static void OnAxisControlsPostfix(PilotPlayerState state)
    {
        MouseAimController ctrl = Live;
        if (ctrl == null || !ctrl.IsEnabledForLocalPilot(state, out Aircraft aircraft)) return;
        ctrl.StepFlightControls(state, aircraft);
    }

    internal static void OnPilotEnterState(Pilot pilot)
    {
        MouseAimController ctrl = Live;
        if (ctrl == null || pilot == null || pilot.aircraft == null) return;
        if (!GameManager.IsLocalAircraft(pilot.aircraft)) return;
        ctrl.HandlePilotEnter(pilot.aircraft);
    }

    internal static void OnCockpitCameraPrefix(CameraStateManager cam, out CockpitCamState camState)
    {
        camState = default;
        MouseAimController ctrl = Live;
        if (ctrl == null || cam == null || ctrl.lastAutopilotEngaged || ctrl.lastGroundSuspended ||
            !ctrl.IsControllingLocalCamera(cam, requireCockpit: true))
            return;

        camState.Active = true;
        camState.PrevVJoy = PlayerSettings.virtualJoystickEnabled;

        bool customFreeLook = !ctrl.lastUiSuspended && !ctrl.lastAutopilotEngaged && ctrl.IsCustomFreeLookHeld();
        bool vanillaFreeLook = !ctrl.lastUiSuspended && !ctrl.lastAutopilotEngaged && IsVanillaFreeLookHeld();

        // Setting virtualJoystickEnabled = true locks vanilla head-pan unless vanilla "Free Look" is held;
        // setting it false lets vanilla's own smooth head-pan drive panView/tiltView for our custom FreeLookKey.
        PlayerSettings.virtualJoystickEnabled = !(customFreeLook && !vanillaFreeLook);
    }

    internal static void OnCockpitCameraFinalizer(CockpitCamState camState)
    {
        if (camState.Active)
            PlayerSettings.virtualJoystickEnabled = camState.PrevVJoy;
    }

    internal static void OnOrbitCameraPrefix(CameraOrbitState orbitState, CameraStateManager cam, out OrbitCamState state)
    {
        state = default;
        MouseAimController ctrl = Live;
        if (ctrl == null || orbitState == null || cam == null || !ctrl.ownsOrbitCamera) return;
        if (cam.currentState != orbitState) return;

        state.Active = true;
        state.SavedPan = orbitState.panView;
        state.SavedTilt = orbitState.tiltView;
    }

    internal static void OnOrbitCameraPostfix(CameraOrbitState orbitState, CameraStateManager cam, OrbitCamState state)
    {
        if (!state.Active || orbitState == null || cam == null) return;

        MouseAimController ctrl = Live;
        if (ctrl == null || !ctrl.ownsOrbitCamera || cam.currentState != orbitState) return;
        ctrl.ApplyOrbitCameraPose(orbitState, cam);
    }

    internal static void OnOrbitCameraFinalizer(CameraOrbitState orbitState, OrbitCamState state)
    {
        if (!state.Active || orbitState == null) return;
        orbitState.panView = state.SavedPan;
        orbitState.tiltView = state.SavedTilt;
    }

    internal static bool OnPhysicalHudSetVirtualJoystickPrefix(PhysicalHUDCenter center)
    {
        MouseAimController ctrl = Live;
        if (ctrl == null || !ctrl.ShouldSuppressVirtualJoystickVisuals()) return true;
        HidePhysicalVirtualJoystick(center);
        return false;
    }

    internal static void OnPhysicalHudUpdateFlightInstrumentsPostfix(PhysicalHUDCenter center)
    {
        MouseAimController ctrl = Live;
        if (ctrl == null || !ctrl.ShouldSuppressVirtualJoystickVisuals()) return;
        HidePhysicalVirtualJoystick(center);
    }

    // ------------------------------------------------------------------
    // Flight control step (FixedUpdate via PilotPlayerState.PlayerAxisControls)
    // ------------------------------------------------------------------

    private void StepFlightControls(PilotPlayerState state, Aircraft aircraft)
    {
        EnsureAircraftBound(aircraft);

        if (CockpitState.Autopilot.Engaged || CockpitState.Autopilot.LandingEngaged)
        {
            AnchorToNose(aircraft);
            lastOutput = default;
            return;
        }

        float dt = Time.fixedDeltaTime;
        if (dt <= 0f) dt = 1f / 60f;

        AircraftState s = sensor.Read(aircraft, dt);
        Transform xform = aircraft.cockpit.xform;
        Rigidbody rb = aircraft.CockpitRB();
        Vector3 localW = rb != null ? xform.InverseTransformDirection(rb.angularVelocity) : Vector3.zero;
        float aoaDeg = AircraftReadout.AngleOfAttack(aircraft);

        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        bool validCamera = cam != null && cam.followingUnit == aircraft &&
            (cam.currentState == cam.cockpitState || cam.currentState == cam.orbitState || cam.currentState == cam.chaseState);
        bool suspended = !validCamera || IsUiOrSystemSuspended(aircraft) || FlightAccess.PilotStrength(state) < 0.2f;

        MouseAimTelemetry tel = new MouseAimTelemetry
        {
            Forward = xform.forward.ToVec3(),
            Right = xform.right.ToVec3(),
            Up = xform.up.ToVec3(),
            VelocityWorld = rb != null ? rb.linearVelocity.ToVec3() : Vec3.Zero,
            IasMps = s.Eas,
            RefSpeedMps = cachedRefSpeed,
            StallSpeedMps = cachedStallSpeed,
            TakeoffSpeedMps = cachedTakeoffSpeed,
            RadarAltM = aircraft.radarAlt,
            AoaDeg = float.IsNaN(aoaDeg) ? 0f : aoaDeg,
            AoaCritDeg = cachedAoaCritDeg,
            SideslipDeg = s.SideslipDeg,
            LoadFactorG = AircraftReadout.LoadFactor(aircraft),
            MaxG = cachedMaxG,
            // Unity LH cockpit frame: +X right, +Y up, +Z forward.
            RollRateP = -localW.z,
            PitchRateQ = -localW.x,
            YawRateR = localW.y,
            MaxRollRateRad = cachedMaxRollRateRad,
            FbwActive = s.FbwActive,
            IsHelicopter = cachedIsHelo,
            IsVtol = cachedIsVtol,
            NozzleAngleDeg = ReadNozzleAngleDeg(),
            AutoHoverActive = aircraft.IsAutoHoverEnabled(),
            GearDeployed = aircraft.gearDeployed,
            WeightOnWheels = HasWeightOnWheels(),
            UiSuspended = suspended,
        };

        // Vanilla PlayerAxisControls ran with virtualJoystickEnabled = false, so ControlInputs holds pure keyboard/HOTAS.
        ControlInputs inputs = aircraft.GetInputs();
        MouseAimManualInput manual = new MouseAimManualInput
        {
            PitchUp = -inputs.pitch,
            RollRight = inputs.roll,
            YawRight = inputs.yaw,
            FreeLook = freeLookActive,
        };

        MouseAimConfig cfg = settings.ToDomainConfig();
        MouseAimOutput output = MouseAimSolver.Step(ref solverState, cfg, tel, manual, dt);
        lastOutput = output;

        if (!output.Active) return;

        // Verified ControlInputs sign convention: pitch = -1 is FULL NOSE UP, +1 is FULL NOSE DOWN.
        float pitchCmd = Mathf.Clamp(-output.PitchUp, -1f, 1f);
        float rollCmd = Mathf.Clamp(output.RollRight, -1f, 1f);
        float yawCmd = Mathf.Clamp(output.YawRight, -1f, 1f);

        inputs.pitch = pitchCmd;
        inputs.roll = rollCmd;
        inputs.yaw = yawCmd;
        state.pitchInput = pitchCmd;
        state.rollInput = rollCmd;
        state.yawInput = yawCmd;
    }

    // ------------------------------------------------------------------
    // Mouse input & 3rd-person orbit camera
    // ------------------------------------------------------------------

    private void SampleMouseInput(CameraStateManager cam, Aircraft aircraft, bool isFirstPerson, bool isOrbit, bool freeLook, float dt)
    {
        Rewired.Player input = GameManager.playerInput;
        if (input == null) return;

        float pan = input.GetAxis("Pan View");
        float tilt = input.GetAxis("Tilt View");
        if (pan == 0f && tilt == 0f) return;

        Camera mainCam = cam != null ? cam.mainCamera : null;
        if (mainCam == null) return;

        if (freeLook)
        {
            if (!isOrbit) return;
            float fovScale = Mathf.Min(mainCam.fieldOfView / 20f, 1f);
            float inv = PlayerSettings.viewInvertPitch ? -1f : 1f;
            freeLookPanDeg = Scalar.Wrap180(freeLookPanDeg + pan * OrbitFreeLookDegPerMouseUnit * PlayerSettings.viewSensitivity * fovScale);
            freeLookTiltDeg = Mathf.Clamp(freeLookTiltDeg + tilt * OrbitFreeLookDegPerMouseUnit * PlayerSettings.viewSensitivity * fovScale * inv,
                -OrbitFreeLookPitchLimitDeg, OrbitFreeLookPitchLimitDeg);
            freeLookPanSpring.Snap(freeLookPanDeg);
            freeLookTiltSpring.Snap(freeLookTiltDeg);
            return;
        }

        if (!solverState.Initialized)
            AnchorToNose(aircraft);

        float refFov = isFirstPerson ? PlayerSettings.defaultFoV : PlayerSettings.defaultExternalFoV;
        if (refFov < 10f) refFov = 50f;
        float currentFov = mainCam.fieldOfView > 1f ? mainCam.fieldOfView : refFov;

        Transform camT = mainCam.transform;
        // Rewired "Pan View" > 0 = mouse RIGHT; "Tilt View" > 0 = mouse DOWN, so mouseDy = -tilt (+ = mouse UP).
        float mouseDx = pan;
        float mouseDy = -tilt;

        MouseAimConfig cfg = settings.ToDomainConfig();
        MouseAimSolver.ApplyMouseDelta(
            ref solverState,
            cfg,
            mouseDx,
            mouseDy,
            dt,
            currentFov,
            refFov,
            camT.right.ToVec3(),
            camT.up.ToVec3());
    }

    private void DecayOrbitFreeLook(float dt)
    {
        if (Mathf.Abs(freeLookPanDeg) < 0.01f && Mathf.Abs(freeLookTiltDeg) < 0.01f)
        {
            freeLookPanDeg = 0f;
            freeLookTiltDeg = 0f;
            freeLookPanSpring.Snap(0f);
            freeLookTiltSpring.Snap(0f);
            return;
        }

        if (AvMotion.ReducedMotion)
        {
            freeLookPanDeg = 0f;
            freeLookTiltDeg = 0f;
            freeLookPanSpring.Snap(0f);
            freeLookTiltSpring.Snap(0f);
            return;
        }

        freeLookPanDeg = freeLookPanSpring.Step(0f, dt, OrbitFreeLookReturnOmega, 1f);
        freeLookTiltDeg = freeLookTiltSpring.Step(0f, dt, OrbitFreeLookReturnOmega, 1f);
    }

    private void ApplyOrbitCameraPose(CameraOrbitState orbitState, CameraStateManager cam)
    {
        Aircraft aircraft = trackedAircraft;
        if (aircraft == null || aircraft.disabled || aircraft.cockpit == null || cam.followingUnit != aircraft)
        {
            ResetOrbitCameraState();
            return;
        }

        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (dt <= 0f) return;

        Vector3 vanillaPos = cam.transform.position;
        Quaternion vanillaRot = cam.transform.rotation;

        Transform cockpitT = aircraft.cockpit.xform;
        Rigidbody rb = aircraft.CockpitRB();
        Vector3 vel = rb != null ? rb.linearVelocity : Vector3.zero;
        Vec3 noseDir = cockpitT.forward.ToVec3();
        Vec3 velDir = vel.sqrMagnitude > 25f ? (vel / vel.magnitude).ToVec3() : noseDir;

        if (!solverState.Initialized)
            AnchorToNose(aircraft);

        MouseAimSolver.StepCameraFrame(
            ref solverState,
            solverState.AimDir,
            noseDir,
            velDir,
            dt,
            AvMotion.ReducedMotion,
            out Vec3 targetLookVec,
            out Vec3 camUpVec);

        Vector3 baseLook = targetLookVec.ToUnity();
        if (baseLook.sqrMagnitude < 1e-6f) baseLook = cockpitT.forward;
        else baseLook.Normalize();

        Vector3 baseUp = camUpVec.ToUnity();
        if (baseUp.sqrMagnitude < 1e-6f) baseUp = Vector3.up;
        else baseUp.Normalize();

        Vector3 baseRight = Vector3.Cross(baseUp, baseLook);
        if (baseRight.sqrMagnitude < 1e-6f) baseRight = cockpitT.right;
        else baseRight.Normalize();
        baseUp = Vector3.Cross(baseLook, baseRight).normalized;

        float targetFreeBlend = freeLookActive ? 1f : 0f;
        freeLookBlend = AvMotion.ReducedMotion
            ? targetFreeBlend
            : Mathf.Lerp(freeLookBlend, targetFreeBlend, AvEase.DampFactor(12f, dt));

        Quaternion yawRot = Quaternion.AngleAxis(freeLookPanDeg, baseUp);
        Vector3 orbitedLook = yawRot * baseLook;
        Vector3 orbitedRight = yawRot * baseRight;
        Quaternion pitchRot = Quaternion.AngleAxis(freeLookTiltDeg, orbitedRight);
        Vector3 viewDir = (pitchRot * orbitedLook).normalized;
        Vector3 viewUp = (pitchRot * baseUp).normalized;

        float dist = (1f + aircraft.maxRadius * (1f + orbitState.viewDistAdjust)) * 2f;
        float dorsal = (0.28f * aircraft.maxRadius + 1.2f) * (1f - freeLookBlend);

        Vector3 pivot = aircraft.transform.position;
        Vector3 desiredOffset = -viewDir * dist + viewUp * dorsal;
        if (!hasCamEye || AvMotion.ReducedMotion)
        {
            smoothedCamOffset = desiredOffset;
            hasCamEye = true;
        }
        else
        {
            smoothedCamOffset = Vector3.Lerp(smoothedCamOffset, desiredOffset, AvEase.DampFactor(OrbitPositionSmoothRate, dt));
        }

        Vector3 eye = pivot + smoothedCamOffset;
        Vector3 ray = eye - pivot;
        float rayLen = ray.magnitude;
        float desiredFraction = 1f;
        if (rayLen > 1e-3f && Physics.Linecast(pivot, eye, out RaycastHit hit, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
        {
            float nearClip = cam.mainCamera != null ? cam.mainCamera.nearClipPlane + 0.1f : 1.1f;
            float clearance = Mathf.Max(1.1f, nearClip);
            desiredFraction = Mathf.Clamp01(Mathf.Max(0f, hit.distance - clearance) / rayLen);
        }

        if (!hasTerrainFraction || AvMotion.ReducedMotion)
        {
            smoothedTerrainFraction = desiredFraction;
            hasTerrainFraction = true;
        }
        else
        {
            float rate = desiredFraction < smoothedTerrainFraction ? TerrainPullInRate : TerrainReleaseRate;
            smoothedTerrainFraction = Mathf.Lerp(smoothedTerrainFraction, desiredFraction, AvEase.DampFactor(rate, dt));
        }

        if (smoothedTerrainFraction < 0.999f)
            eye = pivot + ray * smoothedTerrainFraction;

        Vector3 aimPoint = pivot + baseLook * (dist * 1.4f) + baseUp * (dorsal * 0.55f);
        Vector3 lookTarget = Vector3.Lerp(aimPoint, pivot, freeLookBlend);
        Vector3 aimDelta = lookTarget - eye;
        if (aimDelta.sqrMagnitude < 1e-6f) aimDelta = viewDir;

        Quaternion targetRot = Quaternion.LookRotation(aimDelta, viewUp);
        if (!hasCamRot || AvMotion.ReducedMotion)
        {
            smoothedCamRot = targetRot;
            hasCamRot = true;
        }
        else
        {
            smoothedCamRot = Quaternion.Slerp(smoothedCamRot, targetRot, AvEase.DampFactor(OrbitRotationSmoothRate, dt));
        }

        Vector3 finalPos = eye;
        Quaternion finalRot = smoothedCamRot;

        float lookAtLerp = orbitState.lookAtTargetLerp;
        if (lookAtLerp > 0f)
        {
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lookAtLerp));
            finalPos = Vector3.Lerp(finalPos, vanillaPos, t);
            finalRot = Quaternion.Slerp(finalRot, vanillaRot, t);
        }

        cam.transform.SetPositionAndRotation(finalPos, finalRot);
        if (rb != null) cam.cameraVelocity = rb.linearVelocity;
    }

    private void ResetOrbitCameraState()
    {
        hasCamEye = false;
        hasCamRot = false;
        hasTerrainFraction = false;
        smoothedTerrainFraction = 1f;
        solverState.CamUpInitialized = false;
        freeLookPanDeg = 0f;
        freeLookTiltDeg = 0f;
        freeLookPanSpring.Snap(0f);
        freeLookTiltSpring.Snap(0f);
        freeLookBlend = 0f;
    }

    // ------------------------------------------------------------------
    // Aircraft binding, lifecycle & events
    // ------------------------------------------------------------------

    private void HandlePilotEnter(Aircraft aircraft)
    {
        UnbindAircraft();
        EnsureAircraftBound(aircraft);
        ResetOrbitCameraState();
    }

    private void EnsureAircraftBound(Aircraft aircraft)
    {
        if (trackedAircraft == aircraft) return;
        UnbindAircraft();

        trackedAircraft = aircraft;
        sensor.Restart();
        Pilot pilot = AircraftReadout.PrimaryPilot(aircraft);
        AircraftParameters parameters = aircraft.GetAircraftParameters();

        cachedIsHelo = (aircraft.GetControlsFilter() is HeloControlsFilter) ||
            (pilot != null && pilot.pilotType == Pilot.PilotType.Helo);
        cachedIsVtol = ProfileReader.IsVtol(aircraft) ||
            (pilot != null && pilot.pilotType == Pilot.PilotType.Tiltwing);

        cachedTiltWing = aircraft.GetComponentInChildren<TiltWingController>(true);
        cachedNozzleGauge = cachedTiltWing == null ? aircraft.GetComponentInChildren<INozzleGauge>(true) : null;
        LandingGear[] gears = aircraft.GetComponentsInChildren<LandingGear>(true);
        cachedGears = gears != null ? gears : Array.Empty<LandingGear>();

        float stall = ProfileReader.LiftStallSpeed(aircraft);
        if (stall <= 5f && aircraft.definition != null && aircraft.definition.aircraftInfo != null)
            stall = aircraft.definition.aircraftInfo.stallSpeed / 3.6f;

        cachedTakeoffSpeed = parameters != null && parameters.takeoffSpeed > 5f
            ? parameters.takeoffSpeed
            : DefaultTakeoffSpeedMps;
        cachedStallSpeed = stall > 5f ? stall : Mathf.Max(20f, cachedTakeoffSpeed * 0.85f);

        cachedRefSpeed = parameters != null && parameters.cornerSpeed > 20f
            ? parameters.cornerSpeed
            : (parameters != null && parameters.PIDReferenceAirspeed > 20f ? parameters.PIDReferenceAirspeed : DefaultRefSpeedMps);
        cachedMaxG = AircraftReadout.GLimit(aircraft);
        if (cachedMaxG <= 1f) cachedMaxG = DefaultMaxG;

        cachedMaxRollRateRad = 0f;
        cachedAoaCritDeg = DefaultAoaCritDeg;
        if (FlightAccess.TryReadFlyByWire(aircraft, out float fbwRoll, out float fbwG, out float fbwCorner))
        {
            if (fbwRoll > 0.2f) cachedMaxRollRateRad = fbwRoll;
            if (fbwG > 1f) cachedMaxG = fbwG;
            if (fbwCorner > 20f) cachedRefSpeed = fbwCorner;
        }
        else if (FlightAccess.TryReadHeloFlyByWire(aircraft, out Vector3 heloRates, out float heloG))
        {
            if (heloRates.z > 0.2f) cachedMaxRollRateRad = heloRates.z;
            if (heloG > 1f) cachedMaxG = heloG;
        }

        ControlsFilter filter = aircraft.GetControlsFilter();
        ControlsFilter.FlyByWire fbw = filter != null ? filter.GetFlyByWire() : null;
        if (fbw != null && fbw.alphaLimiter > 5f)
            cachedAoaCritDeg = fbw.alphaLimiter;

        solverState = default;
        AnchorToNose(aircraft);
        ResetOrbitCameraState();
    }

    private void UnbindAircraft()
    {
        trackedAircraft = null;
        cachedTiltWing = null;
        cachedNozzleGauge = null;
        cachedGears = Array.Empty<LandingGear>();
        sensor.Restart();
    }

    private void AnchorToNose(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.cockpit == null) return;
        Transform xform = aircraft.cockpit.xform;
        if (xform == null) return;
        MouseAimSolver.Anchor(ref solverState, xform.forward.ToVec3(), xform.up.ToVec3());
    }

    private void EnsureCameraSubscription()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (watchedCameraManager == cam) return;
        DetachCameraManager();
        if (cam != null)
        {
            watchedCameraManager = cam;
            watchedCameraManager.onSwitchCamera += OnCameraSwitched;
        }
    }

    private void DetachCameraManager()
    {
        if (watchedCameraManager != null)
        {
            watchedCameraManager.onSwitchCamera -= OnCameraSwitched;
            watchedCameraManager = null;
        }
    }

    private void OnCameraSwitched()
    {
        // Keep AimDir world-continuous across 1P <-> 3P swaps, but snap orbit framing cleanly without dragging old offsets.
        ResetOrbitCameraState();
        if (!solverState.Initialized && trackedAircraft != null && !trackedAircraft.disabled)
            AnchorToNose(trackedAircraft);
    }

    private void PollToggleKey()
    {
        KeyCode key = settings.ToggleKey.Value;
        if (key == KeyCode.None || !Input.GetKeyDown(key)) return;
        if (IsToggleKeyBlocked()) return;
        settings.Enabled.Value = !settings.Enabled.Value;
    }

    private void OnEnabledSettingChanged(object sender, EventArgs e)
    {
        if (settings == null || Application.isBatchMode) return;
        bool on = settings.Enabled.Value;
        if (on)
        {
            if (TryGetLiveLocalAircraft(out Aircraft local))
            {
                EnsureAircraftBound(local);
                AnchorToNose(local);
            }
            ResetOrbitCameraState();
        }
        else
        {
            ownsOrbitCamera = false;
            freeLookActive = false;
            lastOutput = default;
            lastSnapshot = default;
            ResetOrbitCameraState();
        }

        if (!TryGetLiveLocalAircraft(out _)) return;
        HudBus.Notice(HudBus.Prompt, HudTone.Info, on ? MfdStrings.Hud.MouseAimOn : MfdStrings.Hud.MouseAimOff);
        if (VisorSound.Enabled)
            VisorSound.Play(on ? VisorClip.Yes : VisorClip.No);
        else
            AvUiSound.Play(on ? AvUiCue.Engage : AvUiCue.Release);
    }

    // ------------------------------------------------------------------
    // HUD snapshot & ScopeBus gauge
    // ------------------------------------------------------------------

    private void RefreshSnapshot(Aircraft aircraft, CameraStateManager cam, bool isFirstPerson, bool suspended)
    {
        MouseAimReticleStyle style = settings.ReticleStyle.Value;
        if (suspended || style == MouseAimReticleStyle.Off || !solverState.Initialized ||
            aircraft == null || aircraft.cockpit == null || aircraft.cockpit.xform == null)
        {
            lastSnapshot = default;
            return;
        }

        Transform xform = aircraft.cockpit.xform;
        Vec3 fwd = xform.forward.ToVec3();
        Vec3 right = xform.right.ToVec3();
        float bankRad = AircraftSensorCore.BankOf(fwd, right) * Mathf.Deg2Rad;

        Camera mainCam = cam != null ? cam.mainCamera : null;
        float refFov = isFirstPerson ? PlayerSettings.defaultFoV : PlayerSettings.defaultExternalFoV;
        if (refFov < 10f) refFov = 50f;
        bool zoomed = mainCam != null && mainCam.fieldOfView > 1f && mainCam.fieldOfView < refFov * ZoomFovThresholdRatio;

        bool visible = CockpitOverlayGate.NotSuppressed() &&
            lastOutput.State != MouseAimState.Disabled &&
            lastOutput.State != MouseAimState.SuspendedUi &&
            lastOutput.VisibilityAlpha > 0.01f;

        lastSnapshot = new MouseAimHudSnapshot
        {
            Visible = visible,
            VisibilityAlpha = lastOutput.VisibilityAlpha,
            State = lastOutput.State,
            ReticleStyle = style,
            Opacity = settings.ReticleOpacity.Value,
            AimDirWorld = solverState.AimDir,
            NoseDirWorld = fwd,
            ErrorDeg = lastOutput.ErrorDeg,
            Saturation01 = lastOutput.Saturation01,
            EnvelopeFlags = lastOutput.EnvelopeFlags,
            OverrideAxes = lastOutput.OverrideAxes,
            FreeLookActive = freeLookActive,
            Zoomed = zoomed,
            IsFirstPerson = isFirstPerson,
            SuppressBoresightPipper = isFirstPerson && IsVanillaFirstPersonBoresightVisible(aircraft),
            IsVtolOrHeli = cachedIsHelo || cachedIsVtol,
            RollRad = bankRad,
        };
    }

    private bool ReadGauge(out GaugeSpec gauge)
    {
        gauge = default;
        if (settings == null || !settings.Enabled.Value || !MissionProfile.AllowsModule("cockpit")) return false;
        if (trackedAircraft == null || trackedAircraft.disabled || lastAutopilotEngaged) return false;

        string text;
        string sub = null;
        ScopeTone tone = ScopeTone.Ink;

        if (freeLookActive)
        {
            text = MfdStrings.Hud.MouseAimFreeLook;
            tone = ScopeTone.Amber;
        }
        else if (lastOutput.OverrideAxes != MouseAimOverrideAxes.None)
        {
            text = MfdStrings.Hud.MouseAimOverride;
            tone = ScopeTone.Amber;
        }
        else if (lastOutput.State == MouseAimState.SuspendedGround)
        {
            text = MfdStrings.Hud.MouseAimGround;
            tone = ScopeTone.Dim;
        }
        else if (lastOutput.State == MouseAimState.ActiveHelicopter)
        {
            text = MfdStrings.Hud.MouseAimHeli;
        }
        else if (lastOutput.State == MouseAimState.ActiveVtolBlend)
        {
            text = MfdStrings.Hud.MouseAimVtol;
        }
        else
        {
            text = MfdStrings.Hud.MouseAimActive;
        }

        if ((lastOutput.EnvelopeFlags & MouseAimEnvelopeFlags.StallAssist) != 0)
        {
            sub = MfdStrings.Hud.MouseAimTagStall;
            tone = ScopeTone.Red;
        }
        else if (lastOutput.Saturation01 >= 0.85f)
        {
            tone = ScopeTone.Red;
        }
        else if (lastOutput.Saturation01 >= 0.4f && tone == ScopeTone.Ink)
        {
            tone = ScopeTone.Amber;
        }

        gauge = new GaugeSpec
        {
            Id = "maim",
            Label = MfdStrings.Hud.MouseAimLabel,
            Kind = GaugeKind.Mode,
            Text = text,
            Sub = sub,
            Value = lastOutput.Saturation01,
            Tone = tone,
            Rank = 46,
        };
        return true;
    }

    // ------------------------------------------------------------------
    // Guards & hardware/game helpers
    // ------------------------------------------------------------------

    private bool IsEnabledForLocalPilot(PilotPlayerState state, out Aircraft aircraft)
    {
        aircraft = null;
        if (Application.isBatchMode || settings == null || !settings.Enabled.Value ||
            !MissionProfile.AllowsModule("cockpit") || state == null)
            return false;

        Pilot pilot = FlightAccess.PilotOf(state);
        if (pilot == null || pilot.dead || pilot.aircraft == null) return false;
        Aircraft candidate = pilot.aircraft;
        if (!GameManager.IsLocalAircraft(candidate) || candidate.disabled || candidate.HasEjected() ||
            candidate.cockpit == null || candidate.cockpit.IsDetached())
            return false;

        aircraft = candidate;
        return true;
    }

    private bool IsControllingLocalCamera(CameraStateManager cam, bool requireCockpit)
    {
        if (Application.isBatchMode || settings == null || !settings.Enabled.Value ||
            !MissionProfile.AllowsModule("cockpit") || cam == null)
            return false;
        if (requireCockpit && cam.currentState != cam.cockpitState) return false;
        if (trackedAircraft == null || trackedAircraft.disabled || cam.followingUnit != trackedAircraft) return false;
        return !UnitControlState.ShouldSuppressWingviewAndRadial && !OnFootState.Active &&
            !DroneRailState.Riding && !AircraftCapabilityState.Drones.Piloting;
    }

    private bool ShouldSuppressVirtualJoystickVisuals() =>
        !Application.isBatchMode && settings != null && settings.Enabled.Value &&
        MissionProfile.AllowsModule("cockpit") && trackedAircraft != null && !trackedAircraft.disabled &&
        !lastAutopilotEngaged;

    private static bool TryGetLiveLocalAircraft(out Aircraft aircraft)
    {
        aircraft = null;
        if (!GameManager.GetLocalAircraft(out Aircraft candidate) || candidate == null) return false;
        if (candidate.disabled || candidate.HasEjected() || candidate.cockpit == null || candidate.cockpit.IsDetached())
            return false;
        Pilot pilot = AircraftReadout.PrimaryPilot(candidate);
        if (pilot == null || pilot.dead) return false;
        aircraft = candidate;
        return true;
    }

    private static bool IsUiOrSystemSuspended(Aircraft aircraft)
    {
        if (Application.isBatchMode || !Application.isFocused || GameplayUI.GameIsPaused || Time.timeScale <= 0f)
            return true;
        if (!GameManager.flightControlsEnabled) return true;
        if (GameManager.gameState == GameState.Editor || GameManager.gameState == GameState.Menu ||
            GameManager.gameState == GameState.Encyclopedia)
            return true;
        if (DynamicMap.mapMaximized || MapTool.QuickMapActive || MapTool.QuickMapOwnsInput) return true;
        if (LeaderboardMenu.IsOpen()) return true;
        CameraControlUI camUi = SceneSingleton<CameraControlUI>.i;
        if (camUi != null && camUi.isOpen) return true;
        RadialMenuMain radial = SceneSingleton<RadialMenuMain>.i;
        if (radial != null && RadialMenuMain.IsInUse()) return true;
        if (AceRadialMenuUi.IsOpenNow || AceRadialInputGuard.Held) return true;
        if (InputFieldChecker.InsideInputField || MapTool.Typing() || AvInput.KeyboardGuard.Active) return true;
        if (CursorManager.Visible || Cursor.visible) return true;
        if (UnitControlState.ShouldSuppressWingviewAndRadial || OnFootState.Active ||
            DroneRailState.Riding || AircraftCapabilityState.Drones.Piloting)
            return true;
        return aircraft == null || aircraft.disabled || aircraft.HasEjected();
    }

    private static bool IsOrbitCameraBlocked(Aircraft aircraft)
    {
        if (Application.isBatchMode || GameplayUI.GameIsPaused || DynamicMap.mapMaximized || PlayerSettings.cinematicMode)
            return true;
        if (GameManager.gameState == GameState.Editor || GameManager.gameState == GameState.Menu ||
            GameManager.gameState == GameState.Encyclopedia)
            return true;
        CameraControlUI camUi = SceneSingleton<CameraControlUI>.i;
        if (camUi != null && camUi.isOpen) return true;
        if (UnitControlState.ShouldSuppressWingviewAndRadial || OnFootState.Active ||
            DroneRailState.Riding || AircraftCapabilityState.Drones.Piloting)
            return true;
        return aircraft == null || aircraft.disabled || aircraft.HasEjected() ||
            aircraft.cockpit == null || aircraft.cockpit.IsDetached();
    }

    private static bool IsToggleKeyBlocked()
    {
        if (!Application.isFocused || GameplayUI.GameIsPaused || DynamicMap.mapMaximized) return true;
        if (GameManager.gameState == GameState.Editor || GameManager.gameState == GameState.Menu ||
            GameManager.gameState == GameState.Encyclopedia)
            return true;
        if (LeaderboardMenu.IsOpen() || InputFieldChecker.InsideInputField || MapTool.Typing() || AvInput.KeyboardGuard.Active)
            return true;
        if (AceRadialMenuUi.IsOpenNow || AceRadialInputGuard.Held) return true;
        RadialMenuMain radial = SceneSingleton<RadialMenuMain>.i;
        if (radial != null && RadialMenuMain.IsInUse()) return true;
        if (UnitControlState.ShouldSuppressWingviewAndRadial || OnFootState.Active || AircraftCapabilityState.Drones.Piloting)
            return true;
        return false;
    }

    private bool IsFreeLookHeld() => IsCustomFreeLookHeld() || IsVanillaFreeLookHeld();

    private bool IsCustomFreeLookHeld()
    {
        KeyCode key = settings != null ? settings.FreeLookKey.Value : KeyCode.None;
        return key != KeyCode.None && Input.GetKey(key);
    }

    private static bool IsVanillaFreeLookHeld()
    {
        Rewired.Player input = GameManager.playerInput;
        return input != null && input.GetButton("Free Look");
    }

    private static bool IsMouseDeviceActive()
    {
        if (!ReInput.isReady || ReInput.controllers == null) return false;
        Mouse mouse = ReInput.controllers.Mouse;
        return mouse != null && mouse.enabled;
    }

    private float ReadNozzleAngleDeg()
    {
        if (cachedTiltWing != null)
            return Mathf.Clamp(cachedTiltWing.GetWingAngle(), 0f, 90f);
        if ((cachedNozzleGauge as UnityEngine.Object) != null)
            return Mathf.Clamp(cachedNozzleGauge.GetNozzleAngle(), 0f, 90f);
        return 0f;
    }

    private bool HasWeightOnWheels()
    {
        for (int i = 0; i < cachedGears.Length; i++)
        {
            LandingGear gear = cachedGears[i];
            if (gear != null && gear.WeightOnWheel(0.05f)) return true;
        }
        return false;
    }

    private static bool IsVanillaFirstPersonBoresightVisible(Aircraft aircraft)
    {
        CombatHUD combat = SceneSingleton<CombatHUD>.i;
        if (combat != null && combat.aircraft == aircraft)
        {
            if (combat.weaponState is PhysicalHUDBoresightState physical &&
                physical.boresightCrosshair != null && physical.boresightCrosshair.enabled)
                return true;
            if (combat.weaponState is HUDBoresightState legacy &&
                legacy.boresight != null && legacy.boresight.enabled)
                return true;
        }

        PhysicalHUDCenter physicalCenter = SceneSingleton<PhysicalHUDCenter>.i;
        if (physicalCenter != null && physicalCenter.gameObject.activeInHierarchy &&
            physicalCenter.WaterlineRenderer != null && physicalCenter.WaterlineRenderer.enabled)
            return true;

        FlightHud flightHud = SceneSingleton<FlightHud>.i;
        return flightHud != null && flightHud.LegacyHUDVisible &&
            flightHud.waterline != null && flightHud.waterline.gameObject.activeInHierarchy;
    }

    private static void HidePhysicalVirtualJoystick(PhysicalHUDCenter center)
    {
        if (center == null) return;
        if (center.virtualJoystickPos != null && center.virtualJoystickPos.gameObject.activeSelf)
            center.virtualJoystickPos.gameObject.SetActive(false);
    }
}
