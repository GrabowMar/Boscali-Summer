using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.MissionEditorScripts;
using NuclearOption.Networking;
using Rewired;
using Player = NuclearOption.Networking.Player;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Lets the local player fly a linked drone from the cockpit: takes and returns control, picks targets, sends stick and
/// trigger to the host, and warns when the link weakens or drops.
/// </summary>
internal sealed class DronePilot : MonoBehaviour, ISceneService
{
    private const float SendInterval = 0.05f, InputFreshness = 0.35f;


    private struct Sample
    {
        public uint Lease;
        public Vector3 Axes;
        public float Throttle, ReceivedAt;
        public DroneWeapon FireWeapon;
        public uint Target;
    }

    public static DronePilot Active { get; private set; }
    internal static bool Supported { get; } =
        GameRefs.TheaterAndAiRefs.PilotPlayerStateFixedUpdateState != null
        && GameRefs.TheaterAndAiRefs.PilotPlayerStateUpdateState != null
        && GameRefs.NativeCore.MissileSteering != null
        && GameRefs.NativeCore.MissileInputs?.FieldType == typeof(Vector3)
        && GameRefs.NativeCore.MissileLocalAngularVel?.FieldType == typeof(Vector3);
    public Missile Current { get; private set; }
    public Vector3 LastAxes { get; private set; }
    internal bool ThirdPerson { get; private set; }
    internal bool ControlsEnabled { get; private set; }
    internal DroneWeapon Weapon { get; private set; }
    internal float Throttle { get; private set; }
    internal Unit Lock { get; private set; }
    internal GlobalPosition LockPoint { get; private set; }
    internal bool LockReady { get; private set; }
    internal bool TargetHeld => held != null;
    internal int TargetCount => lockCandidates.Count;
    internal int TargetIndex => lockCandidates.IndexOf(Lock) + 1;
    internal bool CanCycleWeapon => hasGun && hasGuided;
    internal bool CanTarget => Current != null && quarry != DroneQuarry.None;
    internal float MuzzleSpeed { get; private set; }
    internal float LinkQuality => Current != null && home != null
        ? DroneLink.Quality(FastMath.Distance(home.GlobalPosition(), Current.GlobalPosition()), WatchtowerPod.LinkScale(home)) : 0f;
    internal string WeaponWord => Weapon == DroneWeapon.Gun ? "CANNON"
        : Weapon == DroneWeapon.Guided
            ? (Current != null && Current.definition != null && VanguardKeys.RoleOf(Current.definition.jsonKey) == VanguardRole.Scout
                ? "WASP" : RemoraBoard.IsManta(Current) ? "AGM" : "AAM")
            : string.Empty;
    internal Transform WeaponMount => weaponMount;
    private Transform weaponMount;
    private bool hasGun, hasGuided;
    private DroneQuarry quarry;
    private DroneWeapon queuedTrigger;
    private Unit held;
    private float nextLock;
    private readonly List<Unit> lockCandidates = new List<Unit>();

    private readonly Dictionary<Missile, Sample> samples = new Dictionary<Missile, Sample>();
    private readonly List<Missile> stale = new List<Missile>();
    private VanguardNet net;
    private DronePilotInput input;
    private Aircraft home;
    private Missile releasePending;
    private uint currentLease, releasePendingLease;
    private float nextSend, nextPrune, homeThrottle, homeBrake, nextWeakLinkNotice;
    private bool wasWeakLink;
    private readonly DroneHomeHold homeHold = new DroneHomeHold();

    public void Configure(VanguardNet network, DroneControlSettings settings)
    {
        net = network;
        input = new DronePilotInput(settings);
    }

    private void Awake() => Active = this;

    private void OnDestroy()
    {
        ResetForScene();
        if (Active == this) Active = null;
    }

    public void ResetForScene()
    {
        Restore();
        releasePending = null;
        samples.Clear();
        stale.Clear();
        nextSend = nextPrune = 0f;
    }

    internal static bool IsPiloting(Missile missile) => DroneRoster.ActivePilot(missile) != null;

    internal static void Receive(Missile missile, Player player, Vector3 axes, float throttle, DroneWeapon fireWeapon, uint target)
    {
        if (Active == null || player == null || !DroneRoster.TryGet(missile, out DroneRoster.Entry entry)
            || entry.Pilot != player || !entry.ValidPilot) return;
        Active.samples[missile] = new Sample
        {
            Lease = entry.Lease, Axes = axes, Throttle = throttle, ReceivedAt = Time.unscaledTime, FireWeapon = fireWeapon, Target = target
        };
    }

    internal static DroneWeapon Trigger(Missile missile, out Unit chosen)
    {
        chosen = null;
        if (!TrySample(missile, out Sample sample) || Time.unscaledTime - sample.ReceivedAt > 0.2f) return DroneWeapon.None;
        if (sample.Target != 0) UnitRegistry.TryGetUnit(new PersistentID { Id = sample.Target }, out chosen);
        return sample.FireWeapon;
    }

    internal void SwitchView()
    {
        ThirdPerson = !ThirdPerson;
        DroneFlightView view = DroneFlightView.Active;
        if (view != null) view.ResetOrbit();
    }

    internal void CycleWeapon()
    {
        if (hasGun && hasGuided) Weapon = Weapon == DroneWeapon.Gun ? DroneWeapon.Guided : DroneWeapon.Gun;
        queuedTrigger = DroneWeapon.None;
        // The pilot's pick carries over; the next send judges it again for the new weapon.
        nextLock = 0f;
    }

    // Steps the marked target, whatever the weapon: the next one off the weapon's axis, and past the last back to automatic.
    internal void NextTarget()
    {
        if (!CanTarget) return;
        VanguardFlight.PilotTargets(Current, quarry, Axis, lockCandidates);
        int count = lockCandidates.Count, at = lockCandidates.IndexOf(Lock);
        if (held == null) held = count == 0 ? null : lockCandidates[at == 0 && count > 1 ? 1 : 0];
        else held = at + 1 < count ? lockCandidates[at + 1] : null;
        RefreshLock();
    }

    private void RefreshLock()
    {
        nextLock = Time.unscaledTime + 0.2f;
        Vector3 axis = Axis;
        VanguardFlight.PilotTargets(Current, quarry, axis, lockCandidates);
        if (held != null && !lockCandidates.Contains(held)) held = null;
        GlobalPosition point = default;
        Unit pick = held != null ? held : VanguardFlight.PickPilotLock(Current, quarry, axis, lockCandidates, out point);
        bool known = pick != null && (held == null || VanguardFlight.Lockable(Current, quarry, pick, out point));
        bool ahead = known && VanguardFlight.InPilotCone(Current, axis, pick, point);
        // Guided rounds need it ahead, the gun within reach; a drone without either only marks it.
        LockReady = Weapon == DroneWeapon.Guided ? ahead
            : Weapon == DroneWeapon.Gun && known && (point - Current.GlobalPosition()).sqrMagnitude <= RemoraArcher.GunRange * RemoraArcher.GunRange;
        // Automatic only offers what is ahead now; a held target stays marked so the pilot can turn onto it.
        Lock = known && (held != null || ahead) ? pick : null;
        LockPoint = point;
    }

    // Weapons aim along the airframe while the drone flies as one.
    private Vector3 Axis => DroneAirframeView.Frame != null ? DroneAirframeView.Frame.transform.forward : Current.transform.forward;

    internal int Ammunition()
    {
        if (Weapon == DroneWeapon.None || Current == null) return 0;
        if (Current.TryGetComponent(out KestrelDrone saker)) return saker.AmmoLeft;
        bool hasSnapshot = RemoraBoard.Views.TryGetValue(Current.persistentID.Id, out RemoraView view);
        if (Weapon == DroneWeapon.Guided) return hasSnapshot ? RemoraBoard.Left(view) : RemoraBoard.Capacity(Current.persistentID.Id);
        return RemoraArcher.GunRounds - view.Shots;
    }

    private static bool TrySample(Missile missile, out Sample sample)
    {
        sample = default;
        return Active != null && DroneRoster.TryGet(missile, out DroneRoster.Entry entry)
            && Active.samples.TryGetValue(missile, out sample) && sample.Lease == entry.Lease
            && Time.unscaledTime - sample.ReceivedAt <= InputFreshness;
    }

    // A client's stick for its drone flying as an airframe on the host.
    internal static bool LinkInput(Missile missile, out Vector3 axes, out float throttle)
    {
        bool fresh = TrySample(missile, out Sample sample);
        axes = sample.Axes;
        throttle = sample.Throttle;
        return fresh;
    }

    internal static bool ApplySteering(Missile missile, ref Vector3 deflections, ref Vector3 localAngularVelocity)
    {
        if (!Supported || missile == null || !missile.LocalSim || missile.rb == null || !IsPiloting(missile)) return false;
        bool hasSample = TrySample(missile, out Sample sample);
        return BoscaliSummer.Core.Ai.Flight.DroneFlightController.ApplyStickSteering(
            missile, hasSample, sample.Axes, sample.Throttle, ref deflections, ref localAngularVelocity);
    }

    internal static bool SupportsLinkAircraft(Aircraft aircraft) => Supported && aircraft != null && !aircraft.disabled
        && !aircraft.HasEjected() && aircraft.autopilot != null && aircraft.pilots.Length > 0
        && aircraft.pilots[0] != null && !aircraft.pilots[0].dead;

    internal static bool SupportsAircraft(Aircraft aircraft) => SupportsLinkAircraft(aircraft) && aircraft.LocalSim
        && aircraft.pilots[0].currentState == aircraft.pilots[0].playerState;

    internal bool Holds(Pilot pilot) => Current != null && home != null && pilot != null && pilot == home.pilots[0];

    internal void HoldAircraft()
    {
        homeHold.Step(home);
    }

    private void Update()
    {
        try { UpdateControl(); }
        catch (Exception error) { PatchGuard.Report("DronePilot.Update", error); Release(); }
    }

    private void UpdateControl()
    {
        float now = Time.unscaledTime;
        if (now >= nextPrune)
        {
            nextPrune = now + 1f;
            foreach (var entry in samples)
                if (!DroneRoster.TryGet(entry.Key, out DroneRoster.Entry link) || link.Lease != entry.Value.Lease) stale.Add(entry.Key);
            foreach (Missile missile in stale) samples.Remove(missile);
            stale.Clear();
        }
        Player local = null;
        if (input == null || !MissionProfile.AllowsModule("vanguard") || !GameManager.GetLocalPlayer<Player>(out local) || local == null || !SupportsAircraft(local.Aircraft))
        {
            if (Current != null)
            {
                bool homeLost = local == null || local.Aircraft == null || local.Aircraft.disabled || local.Aircraft.HasEjected();
                HudBus.Notice("vanguard-drone", HudTone.Warning, "DRONE LINK LOST", homeLost ? "Mothership lost" : "Mothership unavailable");
            }
            Release();
            return;
        }
        DroneRoster.Entry assignment = DroneRoster.TryGet(Current, out DroneRoster.Entry active) &&
            active.ControlledBy(local) && active.VisibleTo(local) ? active : DroneRoster.ControlledBy(local);
        Missile assigned = assignment?.Missile;
        if (assigned != releasePending || (assignment != null && assignment.Lease != releasePendingLease)) releasePending = null;
        if (assigned == null || assigned == releasePending)
        {
            if (Current != null && Current != releasePending)
            {
                string reason = Current.disabled
                    ? "Drone lost"
                    : home != null && !DroneLink.InRange(FastMath.Distance(home.GlobalPosition(), Current.GlobalPosition()), WatchtowerPod.LinkScale(home))
                        ? "Out of link range"
                        : "Link severed";
                HudBus.Notice("vanguard-drone", HudTone.Warning, "DRONE LINK LOST", reason);
            }
            Restore();
            return;
        }
        if (Current != assigned || currentLease != assignment.Lease)
        {
            Restore();
            StartControl(local.Aircraft, assignment);
        }
        if (home != local.Aircraft || (now >= nextSend && !DroneRoster.InRange(local, assignment)))
        {
            if (home == local.Aircraft)
                HudBus.Notice("vanguard-drone", HudTone.Warning, "DRONE LINK LOST", "Out of link range");
            Release();
            return;
        }

        // A Remora, Manta or Saker in the link flies as its airframe, with the game's own HUD and status display.
        Aircraft frame = DroneAirframe.FrameOf(Current);
        // An airframe carries missiles only: the parked drone's cannon goes with the drone.
        hasGun = frame == null && weaponMount != null;
        if (!hasGun && Weapon == DroneWeapon.Gun) Weapon = hasGuided ? DroneWeapon.Guided : DroneWeapon.None;
        if (frame != DroneAirframeView.Frame)
        {
            if (frame != null) DroneAirframeView.Attach(frame, home);
            else DroneAirframeView.Detach();
        }
        if (input.ReturnPressed && RequestReturn()) return;
        if (frame != null && now >= nextSend) CheckAirframeLinkWarning(now);
        // The host simulates the airframe, so its own pilot flies it on the game's controls; clients send theirs.
        if (frame != null && frame.LocalSim)
        {
            if (now >= nextSend)
            {
                nextSend = now + SendInterval;
                if (GameAccess.IsServer()) assignment.TouchInput(now);
            }
            return;
        }
        DronePilotInput.Frame controls = input.Tick(ThirdPerson);
        if (controls.ToggleView) SwitchView();
        if (controls.CycleWeapon) CycleWeapon();
        if (controls.NextTarget) NextTarget();
        ControlsEnabled = controls.Enabled;
        Throttle = controls.Throttle;
        DroneFlightView view = DroneFlightView.Active;
        if (view != null && ThirdPerson)
        {
            if (controls.Center) view.ResetOrbit();
            if (controls.LookDelta != Vector2.zero || controls.Zoom != 0f) view.Orbit(controls.LookDelta, controls.Zoom);
        }
        Vector3 axes = controls.Axes;
        bool fire = controls.Fire;
        if (!ControlsEnabled) queuedTrigger = DroneWeapon.None;
        else if (fire) queuedTrigger = Weapon;
        if (now < nextSend) return;
        nextSend = now + SendInterval;
        if (CanTarget && now >= nextLock) RefreshLock();
        uint target = Lock != null && !Lock.disabled ? Lock.persistentID.Id : 0u;
        if (VanguardNet.SendDroneControls(Current, axes, Throttle, queuedTrigger, target))
        {
            LastAxes = axes;
            queuedTrigger = DroneWeapon.None;
        }
    }

    private void StartControl(Aircraft aircraft, DroneRoster.Entry assignment)
    {
        UnitControlState.NotifyExternalControlEntered("drone");
        home = aircraft;
        ControlInputs inputs = home.GetInputs();
        homeThrottle = inputs.throttle;
        homeBrake = inputs.brake;
        if (home.countermeasureTrigger && home.countermeasureManager != null)
            home.Countermeasures(false, home.countermeasureManager.activeIndex);
        homeHold.Capture(home);
        wasWeakLink = false;
        nextWeakLinkNotice = 0f;
        input.Reset(BoscaliSummer.Core.Ai.Flight.DroneFlightController.CruiseThrottle);
        Current = assignment.Missile;
        currentLease = assignment.Lease;
        ThirdPerson = false;
        DroneFlightView view = DroneFlightView.Active;
        if (view != null) view.ResetOrbit();
        VanguardRole role = assignment.Role;
        bool manta = RemoraBoard.IsManta(Current);
        Gun gun = role == VanguardRole.Drone && !manta ? Current.GetComponentInChildren<Gun>(true) : null;
        weaponMount = gun != null ? gun.transform : null;
        hasGun = weaponMount != null;
        hasGuided = role == VanguardRole.Drone || role == VanguardRole.Scout;
        Weapon = hasGun ? DroneWeapon.Gun : hasGuided ? DroneWeapon.Guided : DroneWeapon.None;
        MuzzleSpeed = gun != null ? gun.info.muzzleVelocity : 1100f;
        quarry = DroneLink.Quarry(role, manta);
        nextSend = nextLock = 0f;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map != null) map.Minimize();
        // A drone flying as an airframe has no on-screen way back, so name it.
        if (DroneAirframeTemplate.IndexOf(Current) >= 0)
            HudBus.Notice("vanguard-drone", HudTone.Info, "DRONE LINK", input.ReleaseKey == KeyCode.None
                ? "EJECT TO RETURN" : input.ReleaseKey.ToString().ToUpperInvariant() + " TO RETURN");
    }

    internal void Release()
    {
        try
        {
            if (Current != null)
            {
                releasePending = Current;
                releasePendingLease = currentLease;
                if (net != null) net.SendDroneAction(Current, DroneAction.Release);
            }
        }
        finally { Restore(); }
    }

    internal bool RequestReturn()
    {
        if (Current == null || !DronePilotInput.CanReturn) return false;
        Release();
        return true;
    }

    private void CheckAirframeLinkWarning(float now)
    {
        float quality = LinkQuality;
        if (quality < 0.20f)
        {
            if (!wasWeakLink || now >= nextWeakLinkNotice)
            {
                wasWeakLink = true;
                nextWeakLinkNotice = now + 8f;
                HudBus.Notice("vanguard-drone", HudTone.Warning, "DRONE LINK WEAK",
                    "Link " + Mathf.RoundToInt(quality * 100f) + "% - return toward mothership");
            }
        }
        else if (quality >= 0.28f)
        {
            wasWeakLink = false;
        }
    }

    private void Restore()
    {
        if (ReferenceEquals(home, null)) return;
        Current = null;
        Lock = held = null;
        LockReady = false;
        wasWeakLink = false;
        nextWeakLinkNotice = 0f;
        homeHold.Reset();
        lockCandidates.Clear();
        weaponMount = null;
        Weapon = DroneWeapon.None;
        queuedTrigger = DroneWeapon.None;
        ControlsEnabled = ThirdPerson = false;
        LastAxes = Vector3.zero;
        Aircraft aircraft = home;
        home = null;
        if (aircraft != null && !aircraft.disabled)
        {
            ControlInputs inputs = aircraft.GetInputs();
            inputs.throttle = homeThrottle;
            inputs.brake = homeBrake;
            inputs.pitch = inputs.roll = inputs.yaw = 0f;
        }
        DroneAirframeView.Detach();
        DroneFlightView view = DroneFlightView.Active;
        if (view != null && !ReferenceEquals(aircraft, null)) view.HandBack(aircraft);
    }
}

/// <summary>
/// Reads the keys, joystick and mouse for flying a linked drone into stick axes, throttle, fire, weapon and view commands,
/// ignoring them while a menu, map or chat is open.
/// </summary>
internal sealed class DronePilotInput
{
    internal struct Frame
    {
        public Vector3 Axes;
        public Vector2 LookDelta;
        public float Throttle, Zoom;
        public bool Enabled, Fire, CycleWeapon, NextTarget, ToggleView, Center;
    }

    private const CursorFlags PanelOwners = CursorFlags.GameMenu | CursorFlags.Map | CursorFlags.SelectionMenu |
        CursorFlags.Dialogue | CursorFlags.Chat | CursorFlags.Loading;
    private readonly DroneControlSettings settings;
    private Joystick lastJoystick;
    private Vector2 mouseStick;
    private float throttle, lastHardwareThrottle;
    private bool fireArmed;

    internal DronePilotInput(DroneControlSettings settings) => this.settings = settings;
    internal KeyCode ReleaseKey => settings.Release.Value;

    private static bool RadialOpen => SceneSingleton<RadialMenuMain>.i != null && RadialMenuMain.IsInUse();
    internal static bool CanReturn => !InputFieldChecker.InsideInputField && !RadialOpen;

    internal static bool GameplayOpen => CanReturn && !GameplayUI.GameIsPaused && !DynamicMap.mapMaximized;

    internal static bool PointerHeld => Input.GetKey(KeyCode.LeftAlt)
        ;
    internal static bool CanUseHudPointer => GameplayOpen && (CursorManager.GetFlags() & PanelOwners) == 0;
    internal static bool CanRead => Application.isFocused && !PointerHeld && !Cursor.visible && CanUseHudPointer;

    internal bool ReturnPressed => Application.isFocused && (Pressed(settings.Release.Value) ||
        DroneAirframeView.Frame == null && CanRead && ButtonDown(MappedPlayer(), "Cancel"));

    internal void Reset(float initialThrottle)
    {
        throttle = Mathf.Clamp01(initialThrottle);
        Suspend();
    }

    internal Frame Tick(bool thirdPerson)
    {
        if (!CanRead)
        {
            Suspend();
            return new Frame { Throttle = throttle };
        }

        Joystick joystick = FindJoystick();
        Rewired.Player mapped = MappedPlayer();
        // Buttons follow the game's own bindings on any device, keyboard and mouse included; axes stay on the stick so mouse flight cannot steer the drone.
        Rewired.Player game = ReInput.isReady ? GameManager.playerInput : null;
        if (lastJoystick != joystick)
        {
            lastJoystick = joystick;
            lastHardwareThrottle = float.NaN;
            fireArmed = false;
        }

        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        bool mouseControl = Held(settings.Orbit.Value);
        Vector2 mouseDelta = mouseControl ? MouseDelta() : Vector2.zero;
        mouseStick = mouseControl && !thirdPerson
            ? Vector2.ClampMagnitude(mouseStick + mouseDelta / 35f, 1f)
            : Vector2.zero;

        float pitch = Steer(joystick, settings.JoystickPitch.Value, settings.PitchDown.Value, settings.PitchUp.Value,
            Axis(mapped, "Pitch"), mouseStick.y);
        float yaw = Steer(joystick, settings.JoystickYaw.Value, settings.YawRight.Value, settings.YawLeft.Value, Axis(mapped, "Yaw"));
        float roll = Steer(joystick, settings.JoystickRoll.Value, settings.RollRight.Value, settings.RollLeft.Value,
            Axis(mapped, "Roll"), mouseStick.x);
        UpdateThrottle(joystick, mapped, dt);

        int fireButton = settings.JoystickFire.Value;
        bool fireHeld = Held(settings.Fire.Value) || (game != null && game.GetButton("Fire")) || (joystick != null && fireButton > 0 &&
            fireButton <= joystick.buttonCount && joystick.GetButton(fireButton - 1));
        // The wheel zooms the chase camera, so a wheel-bound weapon switch is skipped while it turns.
        bool cycle = Pressed(settings.CycleWeapon.Value) || (game != null && Input.mouseScrollDelta.y == 0f &&
            (game.GetButtonDown("Next Weapon") || game.GetButtonDown("Previous Weapon")));
        if (cycle) fireArmed = false;
        if (!fireHeld) fireArmed = true;
        Vector2 orbit = Vector2.zero;
        float zoom = 0f;
        if (thirdPerson)
        {
            float tilt = PlayerSettings.viewInvertPitch ? -1f : 1f;
            orbit = mouseDelta + new Vector2(Axis(mapped, "Pan View"), Axis(mapped, "Tilt View") * tilt) * (90f * dt);
            zoom = Mathf.Clamp(Input.mouseScrollDelta.y, -4f, 4f) + Axis(mapped, "Zoom View") * (8f * dt);
        }
        return new Frame
        {
            Enabled = true,
            Axes = new Vector3(pitch, yaw, roll),
            Throttle = throttle,
            Fire = fireHeld && fireArmed,
            CycleWeapon = cycle,
            // A tap, as the game selects targets, so a button held for something else never steps the target.
            // shortcut: 0.35 removed PlayerSettings.clickDelay, so the tap window is its old 0.25 s default; read the game's setting again if one returns.
            NextTarget = Pressed(settings.NextTarget.Value) ||
                (game != null && game.GetButtonTimedPressUp("Select", 0f, .25f)),
            ToggleView = Pressed(settings.View.Value) || ButtonDown(mapped, "Switch View"),
            LookDelta = orbit,
            Center = Pressed(settings.Center.Value) || ButtonDown(mapped, "Center"),
            Zoom = zoom
        };
    }

    private void Suspend()
    {
        lastJoystick = null;
        lastHardwareThrottle = float.NaN;
        mouseStick = Vector2.zero;
        fireArmed = false;
    }

    private void UpdateThrottle(Joystick joystick, Rewired.Player mapped, float dt)
    {
        float change = KeyAxis(settings.ThrottleUp.Value, settings.ThrottleDown.Value);
        if (TryAxis(joystick, settings.JoystickThrottle.Value, out float analog))
            TrackAbsoluteThrottle(analog, signed: true);
        else if (mapped != null && !mapped.GetButton("Axis Modifier"))
        {
            analog = mapped.GetAxisRaw("Throttle");
            bool fromHardware = ThrottleSource(mapped, out bool button);
            if (PlayerSettings.throttleUseRelative || button)
            {
                lastHardwareThrottle = float.NaN;
                if (fromHardware && Mathf.Abs(analog) > 0.1f) change += Mathf.Sign(analog);
            }

            else if (fromHardware || analog == 0f) TrackAbsoluteThrottle(fromHardware ? analog : 0f, PlayerSettings.throttleUseNegative);
        }
        else lastHardwareThrottle = float.NaN;

        throttle = Mathf.Clamp01(throttle + Mathf.Clamp(change, -1f, 1f) * dt * 0.6f);
    }

    private void TrackAbsoluteThrottle(float analog, bool signed)
    {
        if (float.IsNaN(lastHardwareThrottle)) lastHardwareThrottle = analog;
        else if (Mathf.Abs(analog - lastHardwareThrottle) >= 0.035f)
        {
            throttle = Mathf.Clamp01(signed ? (analog + 1f) * 0.5f : analog);
            lastHardwareThrottle = analog;
        }
    }

    private static Rewired.Player MappedPlayer()
    {
        Rewired.Player player = GameManager.playerInput;
        return player != null && ReInput.isReady && (player.controllers.joystickCount > 0 || player.controllers.customControllerCount > 0)
            ? player : null;
    }

    private static bool HardwareSource(Rewired.Player player, string action) =>
        player.IsCurrentInputSource(action, ControllerType.Joystick) || player.IsCurrentInputSource(action, ControllerType.Custom);

    private static bool ThrottleSource(Rewired.Player player, out bool button)
    {
        button = false;
        var sources = player.GetCurrentInputSources("Throttle");
        if (sources == null) return false;
        for (int i = 0; i < sources.Count; i++)
        {
            InputActionSourceData source = sources[i];
            if (source.controllerType != ControllerType.Joystick && source.controllerType != ControllerType.Custom) continue;
            button = source.actionElementMap.elementType == ControllerElementType.Button;
            return true;
        }
        return false;
    }

    private static float Axis(Rewired.Player player, string action)
    {
        if (player == null) return 0f;
        float value = player.GetAxis(action);
        return Mathf.Abs(value) > 0.001f && HardwareSource(player, action) ? Mathf.Clamp(value, -1f, 1f) : 0f;
    }

    private static bool ButtonDown(Rewired.Player player, string action) => player != null && player.GetButtonDown(action) && HardwareSource(player, action);

    private Joystick FindJoystick()
    {
        string name = settings.JoystickDevice.Value;
        if (string.IsNullOrWhiteSpace(name) || !ReInput.isReady || ReInput.controllers == null) return null;
        var sticks = ReInput.controllers.Joysticks;
        for (int i = 0; i < sticks.Count; i++)
        {
            Joystick stick = sticks[i];
            if (stick != null && stick.enabled && string.Equals(stick.name, name, StringComparison.OrdinalIgnoreCase)) return stick;
        }
        return null;
    }

    private static Vector2 MouseDelta()
    {
        Mouse mouse = ReInput.isReady && ReInput.controllers != null ? ReInput.controllers.Mouse : null;
        if (mouse == null || !mouse.enabled || mouse.axisCount < 2) return Vector2.zero;
        var delta = new Vector2(mouse.GetAxisRaw(0), -mouse.GetAxisRaw(1));
        return Vector2.ClampMagnitude(delta * 0.45f, 25f);
    }

    private static float Steer(Joystick stick, int axis, KeyCode positive, KeyCode negative, float mapped, float mouse = 0f)
    {
        if (Held(positive) || Held(negative)) return KeyAxis(positive, negative);
        if (TryAxis(stick, axis, out float value)) return Mathf.Abs(value) > 0.06f ? value : mouse;
        return mapped != 0f ? mapped : mouse;
    }

    private static bool TryAxis(Joystick joystick, int binding, out float value)
    {
        value = 0f;
        if (joystick == null || binding == 0 || binding < -joystick.axisCount || binding > joystick.axisCount) return false;
        value = joystick.GetAxis(Math.Abs(binding) - 1) * Math.Sign(binding);
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private static int KeyAxis(KeyCode positive, KeyCode negative) => (Held(positive) ? 1 : 0) - (Held(negative) ? 1 : 0);
    private static bool Held(KeyCode key) => key != KeyCode.None && Input.GetKey(key);
    private static bool Pressed(KeyCode key) => key != KeyCode.None && Input.GetKeyDown(key);
}

/// <summary>
/// The part of the Vanguard missile brain that fires a Remora or Manta drone's weapons for a linked player, with the shared
/// rules for which targets can be marked and shot.
/// </summary>
internal sealed partial class VanguardFlight
{
    private static readonly List<float> lockAngles = new List<float>();
    private float nextPilotLock;

    private void TickPilotWeapons()
    {
        if (role != VanguardRole.Drone) return;
        DroneWeapon trigger = DronePilot.Trigger(missile, out Unit chosen);
        DroneQuarry quarry = DroneLink.Quarry(role, manta);
        // The pilot's mark counts only while it is still fair game; gun rounds take it for their proximity fuse.
        if (!Lockable(missile, quarry, chosen, out GlobalPosition known)) chosen = null;
        float now = Time.timeSinceLevelLoad;
        if (trigger == DroneWeapon.Gun && GunUsable &&
            RemoraArcher.CanGun(true, 0f, 0f, gunAmmo, now - lastGunShot, gunShots))
            FireRemoraGun(now, chosen);
        if (trigger != DroneWeapon.Guided || now < nextPilotLock) return;
        nextPilotLock = now + 0.2f;
        // The pilot's own pick wins; a missing or stale one falls back to the nearest target on the nose.
        Unit locked = chosen;
        if (locked == null) locked = FindPilotLock(missile, quarry, droneGrid, out known);
        if (locked != null) TryDroneShot(locked, known - missile.GlobalPosition(), manual: true);
    }

    private static float PilotRange(DroneQuarry quarry) => quarry == DroneQuarry.Ground ? MantaRules.FireRange : RemoraArcher.FireRange;

    internal static bool InPilotCone(Missile drone, Vector3 axis, Unit target, GlobalPosition known) =>
        Vector3.Angle(axis, known - drone.GlobalPosition()) <=
        (RemoraBoard.IsManta(drone) ? MantaRules.FireCone : target is Missile ? RemoraArcher.DefenceCone : RemoraArcher.FireCone);

    // One rule for what a piloted drone may mark and shoot, shared by the pilot's HUD and the host that fires.
    internal static bool Lockable(Missile drone, DroneQuarry quarry, Unit candidate, out GlobalPosition known)
    {
        known = default;
        FactionHQ faction = drone.NetworkHQ;
        if (quarry == DroneQuarry.None || faction == null || !Hostile(candidate, faction)) return false;
        bool fits = quarry == DroneQuarry.Ground ? IsGroundTarget(candidate) : candidate is Aircraft || candidate is Missile;
        float range = PilotRange(quarry);
        return fits && faction.TryGetKnownPosition(candidate, out known) &&
            (known - drone.GlobalPosition()).sqrMagnitude <= range * range;
    }

    // Leaves every markable target in the list, nearest the given axis first.
    internal static void PilotTargets(Missile drone, DroneQuarry quarry, Vector3 axis, List<Unit> candidates)
    {
        GlobalPosition position = drone.GlobalPosition();
        BattlefieldGrid.GetUnitsInRangeNonAlloc(position, PilotRange(quarry), candidates);
        lockAngles.Clear();
        int kept = 0;
        for (int i = 0; i < candidates.Count; i++)
        {
            Unit candidate = candidates[i];
            if (!Lockable(drone, quarry, candidate, out GlobalPosition known)) continue;
            float angle = Vector3.Angle(axis, known - position);
            int at = kept;
            while (at > 0 && lockAngles[at - 1] > angle) at--;
            lockAngles.Insert(at, angle);
            for (int j = kept; j > at; j--) candidates[j] = candidates[j - 1];
            candidates[at] = candidate;
            kept++;
        }
        candidates.RemoveRange(kept, candidates.Count - kept);
    }

    internal static Unit FindPilotLock(Missile drone, DroneQuarry quarry, List<Unit> candidates, out GlobalPosition aim)
    {
        Vector3 nose = drone.transform.forward;
        PilotTargets(drone, quarry, nose, candidates);
        return PickPilotLock(drone, quarry, nose, candidates, out aim);
    }

    internal static Unit PickPilotLock(Missile drone, DroneQuarry quarry, Vector3 axis, List<Unit> candidates, out GlobalPosition aim)
    {
        foreach (Unit candidate in candidates)
            if (Lockable(drone, quarry, candidate, out aim) && InPilotCone(drone, axis, candidate, aim))
                return candidate;
        aim = default;
        return null;
    }
}

/// <summary>
/// List of all steerable drones with their callsign, owner, sharing and current pilot, including the control lease that
/// rejects stale input and the link range check.
/// </summary>
internal static class DroneRoster
{
    internal sealed class Entry
    {
        public Missile Missile;
        public VanguardRole Role;
        public string Callsign;
        public uint OwnerId;
        public uint PilotId;
        public uint Lease, SentSequence;
        public bool Shared;
        public Player Pilot;
        public Aircraft PilotAircraft;
        private uint inputSequence;
        private float lastInput;
        private bool hasInput;

        public bool Alive => Missile != null && !Missile.disabled;
        public bool Occupied => PilotId != 0;
        public bool Friendly(Player player) => Alive && player != null && player.HQ != null && player.HQ == Missile.NetworkHQ;
        public bool Owner(Player player) => OwnerId != 0 && Friendly(player) && OwnerId == PlayerId(player);
        public bool VisibleTo(Player player) => Friendly(player) && (Shared || Owner(player));
        public bool ControlledBy(Player player) => PilotId != 0 && PilotId == PlayerId(player);

        public void SetPilot(Player player)
        {
            Pilot = player;
            PilotAircraft = player != null ? player.Aircraft : null;
            PilotId = PlayerId(player);
            Lease++;
            SentSequence = inputSequence = 0;
            lastInput = Time.unscaledTime;
            hasInput = false;
        }

        internal bool ValidPilot => Pilot != null && Pilot.Aircraft == PilotAircraft && VisibleTo(Pilot) && InRange(Pilot, this) &&
            (Pilot.IsHostPlayer || Pilot.Identity.Owner is { IsConnected: true, IsAuthenticated: true });

        internal bool InputExpired(float now) => now - lastInput > (hasInput ? 2f : 5f);

        internal void TouchInput(float now)
        {
            lastInput = now;
            hasInput = true;
        }

        internal bool AcceptInput(uint sequence, float now)
        {
            if (unchecked((int)(sequence - inputSequence)) <= 0) return false;
            inputSequence = sequence;
            lastInput = now;
            hasInput = true;
            return true;
        }

        internal void Mirror(uint ownerId, uint pilotId, uint lease, bool shared)
        {
            if (Lease != lease) SentSequence = 0;
            OwnerId = ownerId;
            PilotId = pilotId;
            Lease = lease;
            Shared = shared;
        }
    }

    private static readonly List<Entry> Entries = new List<Entry>();
    private static readonly Dictionary<Missile, Entry> ByMissile = new Dictionary<Missile, Entry>();
    private static readonly Dictionary<(Unit, string), int> Counts = new Dictionary<(Unit, string), int>();

    internal static uint PlayerId(Player player) => player != null && player.Identity != null ? player.Identity.NetId : 0;

    internal static bool TryGet(Missile missile, out Entry entry)
    {
        entry = null;
        return missile != null && ByMissile.TryGetValue(missile, out entry) && entry.Alive;
    }

    public static void Track(Missile missile)
    {
        VanguardRole role = VanguardKeys.RoleOf(missile.definition.jsonKey);
        if (!VanguardKeys.IsSteerable(role) || ByMissile.ContainsKey(missile)) return;
        var key = (missile.owner, missile.definition.jsonKey);
        Counts.TryGetValue(key, out int n);
        Counts[key] = ++n;
        var entry = new Entry
        {
            Missile = missile, Role = role, Callsign = DroneLink.Callsign(key.Item2, role, n),
            OwnerId = key.Item1 is Aircraft launcher && launcher != null ? PlayerId(launcher.Player) : 0,
        };
        ByMissile.Add(missile, entry);
        Entries.Add(entry);
    }

    public static void Visible(Player player, List<Entry> into)
    {
        into.Clear();
        foreach (Entry entry in Entries)
            if (entry.VisibleTo(player)) into.Add(entry);
    }

    internal static Entry ControlledBy(Player player)
    {
        foreach (Entry entry in Entries)
            if (entry.VisibleTo(player) && entry.ControlledBy(player)) return entry;
        return null;
    }

    internal static Player ActivePilot(Missile missile) => TryGet(missile, out Entry entry) && entry.ValidPilot ? entry.Pilot : null;

    internal static bool InRange(Player player, Entry entry)
    {
        Aircraft aircraft = player != null ? player.Aircraft : null;
        return entry.Alive && DronePilot.SupportsLinkAircraft(aircraft) &&
            DroneLink.InRange(FastMath.Distance(aircraft.GlobalPosition(), entry.Missile.GlobalPosition()), WatchtowerPod.LinkScale(aircraft));
    }

    internal static IReadOnlyList<Entry> LiveEntries => Entries;

    internal static void Prune()
    {
        for (int i = Entries.Count - 1; i >= 0; i--)
        {
            Entry entry = Entries[i];
            if (entry.Alive) continue;
            ByMissile.Remove(entry.Missile);
            Entries.RemoveAt(i);
        }
    }

    public static void Clear()
    {
        Entries.Clear();
        ByMissile.Clear();
        Counts.Clear();
    }
}
