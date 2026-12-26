using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;

namespace BoscaliSummer.Features.Airframes.Runtime;

// A Palaglider's pilot after jumping off in flight: wingsuit, canopy, and for the player at this machine the walk after landing. It
// rides on the game's own PilotDismounted, whose rules for a crash, water, landing and rescue stay. The server flies it, all draw it.
[DefaultExecutionOrder(100)] // after the forces and the damping PilotDismounted sets
internal sealed class PalagliderJumper : MonoBehaviour
{
    private const float LowestExit = 25f; // any lower the game helps the pilot down beside the trike; below 20 m it would take the trike for the ground
    private const float PushOff = 2f, LiftOff = 1f, FirstPull = 1f, WalkBelow = 2f, WalkAfter = 1.5f, GustTime = .5f, SendEvery = .1f, MapAfter = 5f;

    private PilotDismounted pilot;
    private Rigidbody body;
    private Aircraft trike;
    private PalagliderJumpView view;
    private PalagliderJumpHud hud;
    private Renderer[] vanilla; // the game's own pilot, hidden while the jumpsuit is drawn
    private Vector3 wind, stick;
    private float pitch, roll, sendAt;
    private bool pull, left, mine;

    // This player's own, from the jump to the first step on the ground.
    internal static PalagliderJumper Local { get; private set; }

    internal WingsuitFlight Flight { get; private set; }
    internal PalagliderSuit Suit { get; private set; }
    internal PilotDismounted Pilot => pilot;
    internal PalagliderJumpView View => view;
    internal bool Mine => mine;
    internal Vector3 Air => body.linearVelocity - wind;
    internal float DownFor { get; private set; } = -1f; // s since the flight ended, below 0 before
    internal bool Inside => Local == this && view.Inside;

    private bool Over => pilot.disabled || pilot.inWater ||
        pilot.animationState == PilotDismounted.PilotState.landing || pilot.animationState == PilotDismounted.PilotState.dead;

    // Called where the game would start its parachute. False: it still should.
    internal static bool TakeOver(PilotDismounted pilot)
    {
        if (!UnitRegistry.TryGetUnit((PersistentID?)pilot.parentUnit, out Aircraft trike) || !PalagliderTemplate.Is(trike) || trike.radarAlt < LowestExit ||
            !trike.GetComponent<PalagliderRig>().HasPilot) return false;
        pilot.gameObject.AddComponent<PalagliderJumper>().Begin(pilot, trike);
        return true;
    }

    private void Begin(PilotDismounted jumped, Aircraft from)
    {
        pilot = jumped;
        trike = from;
        body = jumped.rb;
        wind = from.GetWindVelocity();
        Flight = new WingsuitFlight(from.transform.eulerAngles.y);
        if (Application.isBatchMode) return;
        vanilla = GetComponentsInChildren<Renderer>(true);
        Suit = PalagliderSuit.Build(this, from);
        foreach (Renderer r in vanilla) r.forceRenderingOff = true;
        mine = GameManager.IsLocalPlayer(jumped.Networkplayer);
        if (!mine) return;
        view = new PalagliderJumpView(this);
        hud = PalagliderJumpHud.Create();
        Local = this;
    }

    private void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;
        if (!left) Leave();
        if (Over || DownFor >= 0f) { Ground(dt); return; }
        if (NetworkSceneSingleton<LevelInfo>.i != null) wind = Vector3.Lerp(wind, NetworkSceneSingleton<LevelInfo>.i.GetWind(transform.GlobalPosition()), dt / GustTime);
        if (pull && Flight.Airborne > FirstPull) Flight.Pull(); // whoever hammers the key to get out does not mean the canopy
        pull = false;
        if (!mine && !pilot.LocalSim)
        {
            // Somebody else's, flown elsewhere: the lean says what the stick does.
            pitch = 0f;
            roll = Mathf.Asin(Mathf.Clamp(-transform.right.y, -1f, 1f)) / (Flight.Open > 0f ? WingsuitFlight.CanopyLean : WingsuitFlight.SuitLean);
            if (pilot.NetworkchuteDeployedNetwork) Flight.Pull();
        }
        Vector3 air = Air;
        Flight.Step(air, pitch, Mathf.Clamp(roll, -1f, 1f), dt);
        if (!pilot.LocalSim)
        {
            if (mine && Time.time >= sendAt)
            {
                sendAt = Time.time + SendEvery;
                PalagliderJumpNet.Send(pilot, pitch, roll, Flight.Pulled);
            }
            return;
        }
        if (Flight.Pulled) pilot.NetworkchuteDeployedNetwork = true;
        body.linearDamping = 0f;
        body.AddForce(Flight.Force(air, LevelInfo.GetAirDensity(transform.position.GlobalY())));
        body.angularVelocity = Vector3.zero;
        body.MoveRotation(Quaternion.Euler(0f, Flight.Heading, -Flight.Lean * Mathf.Rad2Deg));
    }

    internal void ShowVanillaPilot()
    {
        foreach (Renderer r in vanilla) if (r != null) r.forceRenderingOff = false;
    }

    // Off the seat, forwards and up. The game has just put the pilot down two metres beside it.
    private void Leave()
    {
        left = true;
        foreach (Collider c in trike.GetComponentsInChildren<Collider>())
            if (c.enabled) Physics.IgnoreCollision(c, pilot.pilotCollider);
        body.interpolation = RigidbodyInterpolation.Interpolate;
        if (pilot.LocalSim)
        {
            Quaternion facing = Quaternion.Euler(0f, Flight.Heading, 0f);
            Vector3 seat = trike.transform.TransformPoint(PalagliderVisuals.Seat);
            transform.SetPositionAndRotation(seat, facing);
            body.position = seat;
            body.rotation = facing;
            body.mass = WingsuitFlight.Mass;
            body.linearVelocity = trike.rb.linearVelocity + facing * new Vector3(0f, LiftOff, PushOff);
        }
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (mine && cam != null && cam.followingUnit == pilot) cam.SwitchState(view);
    }

    private void Update()
    {
        if (!mine || Local != this) return;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (left && cam != null && cam.followingUnit == pilot && cam.currentState != view) cam.SwitchState(view); // back from looking at somebody else
        bool hands = GameManager.flightControlsEnabled && !DynamicMap.mapMaximized && !RadialMenuMain.IsInUse() && !NuclearOption.UI.LeaderboardMenu.IsOpen();
        Rewired.Player keys = GameManager.playerInput;
        Vector2 held = Vector2.zero;
        if (hands)
        {
            // The game's mouse stick, for those who fly with it: it swings back to the middle by itself.
            if (PlayerSettings.virtualJoystickEnabled && !keys.GetButton("Free Look"))
            {
                float up = PlayerSettings.virtualJoystickInvertPitch ? 1f : -1f;
                stick += PlayerSettings.virtualJoystickSensitivity * Mathf.Min(Time.unscaledDeltaTime, .1f) * 30f * new Vector3(keys.GetAxis("Pan View"), up * keys.GetAxis("Tilt View"));
                stick = Vector3.Lerp(Vector3.ClampMagnitude(stick, 150f), Vector3.zero, PlayerSettings.virtualJoystickCentering * 2f * Time.deltaTime);
            }
            held = new Vector2(keys.GetAxis("Roll") + stick.x / 150f, keys.GetAxis("Pitch") - stick.y / 150f);
        }
        Steer(held.y, held.x, hands && keys.GetButtonDown("Eject"));
        hud.Frame(Flight, pilot.radarAlt, -body.linearVelocity.y, Air.magnitude, !DynamicMap.mapMaximized);
    }

    internal void Steer(float pitchTo, float rollTo, bool open)
    {
        pitch = Mathf.Clamp(pitchTo, -1f, 1f);
        roll = Mathf.Clamp(rollTo, -1f, 1f);
        pull |= open;
    }

    // The game holds the pilot up from here on. A player at this machine takes a step or two and is on foot.
    private void Ground(float dt)
    {
        DownFor = Mathf.Max(DownFor, 0f) + dt;
        if (Local != this) return;
        if (pilot.disabled || pilot.inWater || pilot.animationState == PilotDismounted.PilotState.dead) End(true);
        else if (pilot.speed < WalkBelow || DownFor > WalkAfter) Walk();
    }

    private void Walk()
    {
        Vector3 feet = transform.position + Vector3.down * .9f;
        Transform deck = null;
        if (Physics.Raycast(transform.position, Vector3.down, out RaycastHit ground, 3f, PhysicsLayers.OnlySolid, QueryTriggerInteraction.Ignore))
        {
            feet = ground.point;
            if (ground.rigidbody != null) deck = ground.rigidbody.transform;
        }
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        float yaw = view.Yaw;
        cam.SetFollowingUnit(null); // the game may take the pilot home a few seconds after landing; the walk goes on
        if (!OnFootState.Begin(new OnFootStart(feet + Vector3.up * .05f, yaw, deck, "MAP", () => SceneSingleton<DynamicMap>.i.Maximize())))
        {
            cam.SetFollowingUnit(pilot);
            End(true);
            return;
        }
        pilot.SetCollidable(false); // the walker starts where the game's pilot stands, and is the same person
        Suit.gameObject.SetActive(false);
        cam.onSwitchCamera += AwayFromFeet;
        End(false);
    }

    // The walk ends when the player picks the next aircraft or gets into it.
    private static void AwayFromFeet()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (OnFootState.Active && cam.currentState != cam.cockpitState && cam.currentState != cam.selectionState) return;
        cam.onSwitchCamera -= AwayFromFeet;
        OnFootState.End();
    }

    private void End(bool map)
    {
        Local = null;
        if (hud != null) Destroy(hud.gameObject);
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam != null && cam.currentState == view) cam.SetFollowingUnit(pilot != null && !pilot.disabled ? pilot : null);
        if (map && pilot != null && pilot.Networkplayer != null) pilot.Networkplayer.ShowMap(MapAfter);
    }

    private void OnDestroy()
    {
        if (Local == this) End(false);
    }
}

[NetworkMessage]
internal struct PalagliderStick
{
    public byte Protocol;
    public uint Pilot;
    public sbyte Pitch, Roll;
    public bool Open;
}

// The server flies every jumper, so a player on another machine sends it the stick ten times a second.
internal static class PalagliderJumpNet
{
    internal const byte ProtocolVersion = 1;
    private static readonly SenderThrottle Throttle = new SenderThrottle();
    private static NetHub hub;

    internal static void Configure(NetHub net) => hub = net;

    internal static void Reset()
    {
        hub = null;
        Throttle.Clear();
    }

    internal static void Send(PilotDismounted pilot, float pitch, float roll, bool open)
    {
        if (hub != null) hub.SendToServer(new PalagliderStick { Protocol = ProtocolVersion, Pilot = pilot.persistentID.Id, Pitch = (sbyte)(pitch * 127f), Roll = (sbyte)(roll * 127f), Open = open });
    }

    internal static void Write(NetworkWriter w, PalagliderStick v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Pilot);
        w.WriteByte((byte)v.Pitch);
        w.WriteByte((byte)v.Roll);
        w.WriteByte((byte)(v.Open ? 1 : 0));
    }

    internal static PalagliderStick Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new PalagliderStick { Protocol = protocol };
        return new PalagliderStick { Protocol = protocol, Pilot = r.ReadPackedUInt32(), Pitch = (sbyte)r.ReadByte(), Roll = (sbyte)r.ReadByte(), Open = r.ReadByte() == 1 };
    }

    internal static void OnPeerDisconnected(INetworkPlayer peer)
    {
        if (peer != null && peer.TryGetPlayer<Player>(out Player player) && player != null && player.Identity != null)
            Throttle.RemovePrefix(player.Identity.NetId, 32);
    }

    internal static void Receive(INetworkPlayer sender, PalagliderStick message)
    {
        if (!GameAccess.IsServer() || message.Protocol != ProtocolVersion || !MissionProfile.AllowsModule(PalagliderDomain.Subsystem) ||
            sender == null || !sender.IsAuthenticated || !sender.IsConnected || !sender.TryGetPlayer<Player>(out Player player) || player == null) return;
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.Pilot }, out Unit unit) || !(unit is PilotDismounted pilot) || pilot.Networkplayer != player ||
            !pilot.TryGetComponent(out PalagliderJumper jumper)) return;
        Throttle.Prune(Time.unscaledTime);
        ulong netId = player.Identity != null ? player.Identity.NetId : 0u;
        if (Throttle.Allow((netId << 32) | message.Pilot, Time.unscaledTime, .04f)) jumper.Steer(message.Pitch / 127f, message.Roll / 127f, message.Open);
    }
}
