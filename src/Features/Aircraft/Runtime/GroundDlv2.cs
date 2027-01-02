using System.Collections.Generic;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// DLV-2 Sokolnik 6-axle drone launcher on the Truck2-L: one sealed box that stands up, opens and throws a drone out on rails
// with its pilot aboard. Art contract: nomodkit mods/boscalisummer/vehicles/dlv2/art/SPEC.md.
internal sealed class GroundDlv2 : GroundTemplate
{
    internal GroundDlv2() : base(GroundSpecs.Dlv2) { }

    protected override void Configure(GroundBuild build) => build.Definition.CanSlingLoad = false; // 36 t

    protected override void BindArt(GroundBuild build)
    {
        GroundBinding.HideDonor(build);
        GroundBinding.RemoveLods(build.Prefab);
        GroundBinding.MoveScanner(build.Find<TargetDetector>(""), build.Node("sensor"));
        // shortcut: col_box stays on the hull, so a raised box is hit where it lies flat; give it its own part if that shows.
        GroundBinding.ReplaceColliders(build);
        GroundLdc8.LiftHullColliders(build.Prefab, -0.15f);
        GroundBinding.SetWheels(build);
        GroundWheelSteer.Attach(build, steeredAxles: 2, maxSteerDeg: 28f, maxInnerDeg: 32f);
        GroundBinding.ClearDeployables(build.Vehicle);
        foreach (Transform jack in build.Prefixed("deploy_jack_"))
            GroundBinding.AddDeployable(build.Vehicle, jack, new Vector3(0f, -0.5f, 0f), Vector3.zero, 2f);
    }

    protected override void AddBehaviour(GroundBuild build)
    {
        GroundLdc8Rams.Attach(build, build.Node("launcher"));
        GroundDlv2Launcher.Attach(build);
    }
}

// The launch on one truck. The host decides when it starts and spawns the real drone at its end; every peer, the host
// included, plays the same sequence (DroneRail) from the start time it was given.
internal sealed class GroundDlv2Launcher : MonoBehaviour
{
    private const float ViewPatience = 3f;    // how long the pilot's view waits for the real drone
    private static readonly Color Red = new Color(3f, 0.10f, 0.05f), Green = new Color(0.12f, 2.6f, 0.40f);
    private static readonly int Emission = Shader.PropertyToID("_EmissionColor");
    // What the box says, by the clock of DroneRail.
    private static readonly (float At, string Clip, float Volume, float Pitch)[] Cues =
    {
        (0.10f, "hull-thud", 0.45f, 0.8f), (DroneRail.Lamp, "clause-horn", 0.35f, 1f), (DroneRail.Raise, "clause-motor", 0.8f, 1f),
        (3.6f, "airframe-creak", 0.5f, 0.8f), (DroneRail.Raised, "hull-thud", 0.7f, 0.9f), (DroneRail.Locks, "sa74-stage-sep", 0.7f, 1.1f),
        (DroneRail.Crack, "pilot-suit-vent", 0.9f, 0.8f), (DroneRail.Swing, "clause-door", 0.8f, 1f), (DroneRail.Sealed, "hull-thud", 0.8f, 0.7f),
        (DroneRail.Close, "clause-motor", 0.5f, 1.1f),
    };
    internal static readonly List<GroundDlv2Launcher> All = new List<GroundDlv2Launcher>();
    private static int serial;

    [SerializeField] private GroundVehicle vehicle;
    [SerializeField] private Transform box, left, right, deck;
    [SerializeField] private Renderer[] lamps, room;

    private RailMagazine magazine = RailMagazine.Full(RailLoad.Hammerhead);
    private RailLoad load;
    private int slot;
    private Transform rail; // the slot the running launch leaves from
    private float started = -1f, shown, run;
    private uint pilotId;
    private bool fired, handed;
    private GlobalPosition railAt;
    private Quaternion railTurn;
    private RailDroneArt[] drones;
    private AudioSource voice, roar;
    private Light[] glow;
    private MaterialPropertyBlock lampLook, dark;
    private readonly SphericalHarmonicsL2[] ambient = new SphericalHarmonicsL2[1];
    private DroneRailView view;
    private Player pilot;       // host: who launched

    internal GroundVehicle Vehicle => vehicle;
    internal RailMagazine Magazine => magazine;
    internal bool Launching => started >= 0f && Age < DroneRail.Lowered;
    internal float Age => Time.time - started;
    internal int Slot => slot;
    internal uint PilotId => pilotId;
    internal RailLoad Aboard => load;
    internal RailDroneArt Drone => drones != null ? drones[slot] : null;
    internal float Run => run;

    internal static void Attach(GroundBuild build)
    {
        if (!build.HasArt) return;
        GroundDlv2Launcher launcher = build.Prefab.AddComponent<GroundDlv2Launcher>();
        launcher.vehicle = build.Vehicle;
        launcher.box = build.Node("launcher");
        launcher.left = build.Node("seal_L");
        launcher.right = build.Node("seal_R");
        launcher.deck = build.Node("rack_deck");
        var strips = new List<Renderer>();
        foreach (Transform strip in build.Numbered("lamp_")) strips.Add(strip.GetComponent<Renderer>());
        Transform status = build.Node("status"), interior = build.Node("interior");
        if (launcher.box == null || launcher.left == null || launcher.right == null || launcher.deck == null || status == null || interior == null)
        {
            ModLog.WarnOnce("ground.dlv2.art", "DLV-2 art lacks nodes of its launcher (SPEC.md); it cannot launch");
            Object.DestroyImmediate(launcher);
            return;
        }
        strips.Add(status.GetComponent<Renderer>());
        launcher.lamps = strips.ToArray();
        launcher.room = new[]
        {
            interior.GetComponent<Renderer>(), launcher.deck.GetComponent<Renderer>(),
            launcher.left.GetComponent<Renderer>(), launcher.right.GetComponent<Renderer>(),
        };
        launcher.deck.gameObject.SetActive(false);
    }

    internal static GroundDlv2Launcher Of(Unit unit) => unit != null && unit.TryGetComponent(out GroundDlv2Launcher launcher) ? launcher : null;

    private void OnEnable() => All.Add(this);

    private void OnDisable()
    {
        All.Remove(this);
        if (started >= 0f) End();
    }

    private void Start()
    {
        lampLook = new MaterialPropertyBlock();
        dark = new MaterialPropertyBlock();
        PaintLamps(-1f);
    }

    // Why this player cannot launch now; null = go. Both sides ask it: the pilot's machine for the words, the host for the truth.
    internal string Block(Player player)
    {
        if (vehicle == null || vehicle.disabled) return "LOST";
        if (Launching) return "LAUNCHING";
        if (magazine.Reloading(Time.time)) return "RELOADING " + Mathf.CeilToInt(magazine.ReadyAt - Time.time) + " S";
        if (RailDroneArt.Definition(magazine.Load) == null) return "NO DRONE";
        if (player == null || player.HQ == null || vehicle.NetworkHQ != player.HQ) return "NOT YOURS";
        if (vehicle.rb == null || vehicle.rb.linearVelocity.sqrMagnitude > 1f) return "STOP FIRST";
        if (transform.up.y < 0.95f) return "GROUND TOO STEEP";
        // The game swaps a pilot between two live aircraft on the host's own machine only.
        bool hostPilot = GameAccess.IsServer() && player.IsLocalPlayer;
        if (!hostPilot && player.Aircraft != null && !player.Aircraft.disabled) return "LAND AND LEAVE YOUR AIRCRAFT";
        return PathClear() ? null : "NO CLEAR PATH AHEAD";
    }

    private bool PathClear()
    {
        Transform from = SlotAt(magazine.Load, DroneRail.Rounds(magazine.Load) - magazine.Left);
        if (from == null) return false;
        Quaternion turn = box.parent.rotation * Quaternion.Euler(-DroneRail.ElevationDeg, 0f, 0f);
        Vector3 start = box.position + turn * from.localPosition, ahead = turn * Vector3.forward;
        float length = RunFrom(magazine.Load, from), reach = DroneRail.Flight(DroneRail.HandOver(length), length).Distance;
        return !Physics.SphereCast(start + ahead * length, 1.5f, ahead, out _, reach + 60f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
    }

    private Transform SlotAt(RailLoad kind, int index) => box.Find("slot_" + kind + "_" + index);

    private float RunFrom(RailLoad kind, Transform from) => DroneRail.Run(kind, from.localPosition.z + box.localPosition.z);

    // Host: a checked launch order.
    internal bool Launch(Player player)
    {
        if (Block(player) != null) return false;
        RailLoad kind = magazine.Load;
        int from = magazine.Take(Time.time);
        if (from < 0) return false;
        pilot = player;
        vehicle.SetHoldPosition(true);
        Begin(kind, from, 0f, player.Identity.NetId);
        return true;
    }

    // Host: the next drone type that this install has.
    internal bool NextLoad()
    {
        if (Launching) return false;
        for (int i = 1; i < DroneRail.LoadCount; i++)
        {
            var next = (RailLoad)(((int)magazine.Load + i) % DroneRail.LoadCount);
            if (RailDroneArt.Definition(next) != null) return magazine.Swap(next, Time.time);
        }
        return false;
    }

    // Client: what the host says about this truck. age < 0 = no launch running.
    internal void Mirror(RailLoad kind, int left, float reload, RailLoad launched, int from, float age, uint player)
    {
        magazine.Load = kind;
        magazine.Left = left;
        magazine.ReadyAt = reload > 0f ? Time.time + reload : 0f;
        // The state repeats while a launch runs; only a new one starts anything here.
        if (age >= 0f && !Launching) Begin(launched, from, age, player);
    }

    private void Begin(RailLoad kind, int from, float age, uint player)
    {
        if (started >= 0f) End();
        Transform rail = SlotAt(kind, from);
        if (rail == null) return;
        load = kind;
        slot = from;
        this.rail = rail;
        pilotId = player;
        run = RunFrom(kind, rail);
        started = Time.time - age;
        shown = age;
        fired = handed = false;
        if (Application.isBatchMode) return;

        deck.gameObject.SetActive(kind == RailLoad.Remora);
        drones = new RailDroneArt[DroneRail.Rounds(kind)];
        for (int i = from; i < drones.Length && age < DroneRail.HandOver(run); i++) drones[i] = RailDroneArt.Spawn(kind, SlotAt(kind, i));
        voice = Speaker(box, 8f);
        glow = new Light[2];
        for (int i = 0; i < glow.Length; i++)
        {
            var lamp = new GameObject("RailLamp") { layer = gameObject.layer };
            lamp.transform.SetParent(box, false);
            lamp.transform.localPosition = new Vector3(0f, 2f, i == 0 ? 3.6f : 8.4f);
            glow[i] = lamp.AddComponent<Light>();
            glow[i].type = LightType.Point;
            glow[i].range = 6f;
            glow[i].shadows = LightShadows.None;
            glow[i].intensity = 0f;
            glow[i].enabled = false;
        }
        if (GameManager.GetLocalPlayer(out Player local) && local != null && local.Identity != null && local.Identity.NetId == player && Drone != null &&
            age < DroneRail.Fire)
            Board();
    }

    private static AudioSource Speaker(Transform parent, float near)
    {
        var at = new GameObject("RailVoice");
        at.transform.SetParent(parent, false);
        AudioSource source = at.AddComponent<AudioSource>();
        AudioKit.Route(source, AudioMixerKind.Effects);
        source.spatialBlend = 1f;
        source.dopplerLevel = 0f;
        source.minDistance = near;
        source.maxDistance = 900f;
        return source;
    }

    // The local player goes into the box: out of the truck, their own aircraft parked in an orbit, the view on the rails.
    private void Board()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null) return;
        UnitControlState.NotifyExternalControlEntered("drone");
        UnitControlState.HoldHomeAircraft(true);
        if (DynamicMap.mapMaximized) SceneSingleton<DynamicMap>.i.Minimize();
        view = new DroneRailView(this);
        cam.SwitchState(view);
    }

    // Where the launched drone is now, and how fast along its nose.
    internal bool Pose(out Vector3 position, out Quaternion turn, out float speed)
    {
        (float distance, float metresPerSecond) = DroneRail.Flight(Age, run);
        speed = metresPerSecond;
        if (fired)
        {
            turn = railTurn;
            position = railAt.ToLocalPosition() + turn * Vector3.forward * distance;
            return true;
        }
        position = rail != null ? rail.position : box.position;
        turn = box.rotation;
        return rail != null;
    }

    private void Update()
    {
        if (started < 0f) return;
        float age = Age;
        bool lost = vehicle == null || vehicle.disabled;
        if (lost && !fired || age >= DroneRail.Lowered && age >= DroneRail.HandOver(run) + ViewPatience)
        {
            End();
            return;
        }
        if (vehicle.IsServer && !lost && age < DroneRail.Lowered && !vehicle.GetHoldPosition()) vehicle.SetHoldPosition(true);

        box.localRotation = Quaternion.Euler(-DroneRail.Elevation(age), 0f, 0f);
        float open = DroneRail.Seal(age);
        left.localRotation = Quaternion.Euler(0f, -open, 0f);
        right.localRotation = Quaternion.Euler(0f, open, 0f);
        if (!fired && age >= DroneRail.Fire) Fire(age);
        if (vehicle.IsServer && !handed && age >= DroneRail.HandOver(run)) HandOver();
        if (!Application.isBatchMode) Show(age);
        shown = age;
    }

    private void Fire(float age)
    {
        Pose(out Vector3 at, out Quaternion turn, out _);
        railAt = at.ToGlobalPosition();
        railTurn = turn;
        fired = true;
        if (Application.isBatchMode || Drone == null || age > DroneRail.Fire + 1f) return;
        Transform body = Drone.Root.transform;
        body.SetParent(Datum.origin, true);
        roar = Speaker(body, 25f);
        AudioClip blast = SfxClips.Get("sa74-silo-launch");
        if (blast != null) roar.PlayOneShot(blast, 1f);
    }

    private void Show(float age)
    {
        foreach ((float at, string clip, float volume, float pitch) in Cues)
        {
            if (shown >= at || age < at || age > at + 0.5f || voice == null) continue;
            AudioClip sound = SfxClips.Get(clip);
            voice.pitch = pitch;
            if (sound != null) voice.PlayOneShot(sound, volume);
        }
        PaintLamps(age);

        RailDroneArt drone = Drone;
        float over = DroneRail.HandOver(run);
        if (drone != null && fired)
        {
            Pose(out Vector3 at, out Quaternion turn, out _);
            drone.Root.transform.SetPositionAndRotation(at, turn);
            if (load != RailLoad.Hammerhead) drone.Open(DroneRail.Unfold(age, run));
            if (roar != null) roar.volume = Mathf.Clamp01(over - age);
            // The rails throw it out cold; the booster lights clear of the box.
            float clear = DroneRail.Fire + DroneRail.RailTime(run);
            if (shown < clear && age >= clear && age < over) drone.Burn(true);
            if (age >= over) drone.Burn(false);
        }
        bool watching = view != null;
        if (watching)
        {
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (cam == null || cam.currentState != view) Leave(false);      // the game put the pilot in the real drone, or they looked away
            else if (age >= over + ViewPatience) Leave(true);
        }
        Darken(watching && view != null && age < DroneRail.Fire + 1f, age);
        if (view == null && age >= over + 0.3f && drone != null)
        {
            Object.Destroy(drone.Root);
            drones[slot] = null;
        }
    }

    private void PaintLamps(float age)
    {
        if (lampLook == null) return;
        Color colour = DroneRail.Green(age) ? Green : Red;
        int lit = 0;
        for (int i = 0; i < lamps.Length; i++)
        {
            bool on = age >= 0f && DroneRail.Lit(age, i, lamps.Length);
            if (on) lit++;
            lampLook.SetColor(Emission, on ? colour : Color.black);
            lamps[i].SetPropertyBlock(lampLook);
        }
        if (glow == null) return;
        bool inView = view != null;
        bool near = inView;
        if (!near)
        {
            CameraStateManager camMgr = SceneSingleton<CameraStateManager>.i;
            Transform camTf = camMgr != null && camMgr.mainCamera != null ? camMgr.mainCamera.transform
                : (Camera.main != null ? Camera.main.transform : null);
            near = camTf != null && (camTf.position - box.position).sqrMagnitude < 10000f;
        }
        LightShadows shadowMode = inView ? LightShadows.Hard : LightShadows.None;
        for (int i = 0; i < glow.Length; i++)
        {
            if (glow[i] == null) continue;
            float inten = lit * glow.Length > i * lamps.Length ? 2.5f * lit / lamps.Length : 0f;
            bool on = inten > 0.001f && near;
            if (glow[i].enabled != on) glow[i].enabled = on;
            if (on)
            {
                glow[i].color = colour;
                glow[i].intensity = inten;
                if (glow[i].shadows != shadowMode) glow[i].shadows = shadowMode;
            }
        }
    }

    // The game lights every surface with the open sky, also in a sealed box. For the pilot inside, that share is let in with
    // the opening seal instead.
    private void Darken(bool on, float age)
    {
        if (!on)
        {
            if (ambient[0] == default) return;
            ambient[0] = default;
            foreach (Renderer part in room) Lighten(part);
            if (drones != null)
                foreach (RailDroneArt drone in drones)
                    if (drone != null) foreach (Renderer part in drone.Skin) Lighten(part);
            return;
        }
        ambient[0] = RenderSettings.ambientProbe * Mathf.Max(0.004f, DroneRail.Daylight(age));
        dark.CopySHCoefficientArraysFrom(ambient);
        foreach (Renderer part in room) Shade(part);
        foreach (RailDroneArt drone in drones)
            if (drone != null) foreach (Renderer part in drone.Skin) Shade(part);
    }

    private void Shade(Renderer part)
    {
        if (part == null) return;
        part.lightProbeUsage = LightProbeUsage.CustomProvided;
        part.reflectionProbeUsage = ReflectionProbeUsage.Off;
        part.SetPropertyBlock(dark);
    }

    private static void Lighten(Renderer part)
    {
        if (part == null) return;
        part.lightProbeUsage = LightProbeUsage.BlendProbes;
        part.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
        part.SetPropertyBlock(null);
    }

    // Host: the real drone takes over where the rails' picture of it is.
    private void HandOver()
    {
        handed = true;
        AircraftDefinition drone = RailDroneArt.Definition(load);
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (drone == null || drone.unitPrefab == null || spawner == null || vehicle.NetworkHQ == null) return;
        (float distance, float speed) = DroneRail.Flight(DroneRail.HandOver(run), run);
        Vector3 ahead = railTurn * Vector3.forward;
        if (UnitControlState.HoldsAnother(vehicle.persistentID, pilot)) pilot = null; // drives something else by now: the drone flies itself
        // Free them first: with the AI at the stick for even a moment the drone can tear itself apart at this speed.
        if (pilot != null && pilot.Aircraft != null && !pilot.Aircraft.disabled)
            if (pilot.IsLocalPlayer) UnitControlState.ReturnHomeAircraft();
            else pilot = null; // a joined player who took a plane during the launch: the game would throw them out of it
        Loadout loadout = load == RailLoad.Hammerhead ? drone.aircraftParameters.GetRandomStandardLoadout(drone, vehicle.NetworkHQ)?.loadout
            : DroneAirframeTemplate.LoadoutFor((int)load - 1);
        spawner.SpawnAircraft(pilot, drone.unitPrefab, loadout, 1f, default, railAt + ahead * distance,
            railTurn, ahead * speed, null, vehicle.NetworkHQ, DroneAirframe.RailTag + (int)load + ":" + ++serial, 1f, 1f);
    }

    // restore: nobody else took the camera, so it goes back to where the player belongs.
    private void Leave(bool restore)
    {
        DroneRailView was = view;
        view = null;
        if (was == null) return;
        was.Close();
        UnitControlState.HoldHomeAircraft(false);
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (!restore || cam == null) return;
        FlightHud.EnableCanvas(true);
        if (GameManager.GetLocalAircraft(out Aircraft home) && home != null && !home.disabled)
        {
            cam.SetFollowingUnit(home);
            cam.SwitchState(cam.cockpitState);
            return;
        }
        cam.SetFollowingUnit(null);
        cam.SwitchState(cam.freeState);
        if (!DynamicMap.mapMaximized) SceneSingleton<DynamicMap>.i.Maximize();
    }

    private void End()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        Leave(view != null && cam != null && cam.currentState == view);
        Darken(false, 0f);
        started = -1f;
        pilot = null;
        if (box != null) box.localRotation = left.localRotation = right.localRotation = Quaternion.identity;
        if (deck != null) deck.gameObject.SetActive(false);
        PaintLamps(-1f);
        if (drones != null)
            foreach (RailDroneArt drone in drones)
                if (drone != null && drone.Root != null) Object.Destroy(drone.Root);
        drones = null;
        if (voice != null) Object.Destroy(voice.gameObject);
        if (glow != null)
            foreach (Light lamp in glow)
                if (lamp != null) Object.Destroy(lamp.gameObject);
        glow = null;
    }
}
