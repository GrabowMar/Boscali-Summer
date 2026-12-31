using System.Collections.Generic;
using BepInEx.Configuration;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using Mirage;
using Mirage.Serialization;
using NuclearOption.MissionEditorScripts;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// The HC-90's own fighters. Each stands on a carriage on a starboard pad and never leaves the rails: the carriage takes it to
/// the lane, turns it, backs it to the stern and throws it over the bow. The host then puts a real fighter in its place.
/// </summary>
[DefaultExecutionOrder(250)]
internal sealed class Hc90AirWing : MonoBehaviour, ICarrierBay
{
    internal const int None = 255;
    private const float ResendS = 4f, HoldResendS = 0.5f;
    private static readonly string[] Names = { "FWD", "MID", "AFT" };

    [SerializeField] private Transform[] cars = new Transform[Hc90Domain.WingBerths], planes = new Transform[Hc90Domain.WingBerths];

    private readonly Aircraft[] released = new Aircraft[Hc90Domain.WingBerths];
    private readonly Vector3[] rest = new Vector3[Hc90Domain.WingBerths];
    private readonly Quaternion[] restTurn = new Quaternion[Hc90Domain.WingBerths];
    private Aircraft ship;
    private Hc90Legs legs;
    private float age, nextSend, restock;
    private bool launchAll;

    internal int Gone { get; private set; }         // a bit per berth whose fighter has left
    internal int Rolling { get; private set; } = None;
    internal Aircraft Ship => ship;

    internal static void Fit(Encyclopedia encyclopedia, Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        AircraftDefinition fighter = encyclopedia.aircraft.Find(d => d != null && d.unitPrefab != null && d.jsonKey == Hc90Domain.WingFighterKey);
        if (fighter == null) { Debug.LogWarning("[HC90] no fighter for the deck"); return; }
        var wing = aircraft.gameObject.AddComponent<Hc90AirWing>();
        for (int i = 0; i < Hc90Domain.WingBerths; i++)
        {
            if (!nodes.TryGetValue("PlaneCar_" + (i + 1), out Transform car)) { Debug.LogWarning("[HC90] no plane carriage " + (i + 1)); continue; }
            var berth = new GameObject("PlaneBerth_" + (i + 1)).transform;
            berth.SetParent(car, false);
            berth.SetPositionAndRotation(car.position, aircraft.transform.rotation * Quaternion.Euler(0f, -90f, 0f));
            wing.cars[i] = car;
            wing.planes[i] = MegaplaneBayTemplate.Visual(fighter.unitPrefab, berth, fighter.jsonKey + "_Deck" + (i + 1), onWheels: true);
            wing.planes[i].gameObject.SetActive(true);
        }
    }

    private void Awake()
    {
        ship = GetComponent<Aircraft>();
        legs = GetComponent<Hc90Legs>();
        for (int i = 0; i < cars.Length; i++)
        {
            if (cars[i] == null) continue;
            rest[i] = transform.InverseTransformPoint(cars[i].position);
            restTurn[i] = Quaternion.Inverse(transform.rotation) * cars[i].rotation;
        }
    }

    private void OnEnable() => Hc90WingNet.All.Add(this);
    private void OnDisable() => Hc90WingNet.All.Remove(this);

    private bool Aboard(int i) => (Gone & (1 << i)) == 0 && i != Rolling && cars[i] != null && cars[i].IsChildOf(transform);

    private int NextReady()
    {
        for (int i = 0; i < cars.Length; i++) if (Aboard(i)) return i;
        return -1;
    }

    private string Blocked()
    {
        if (ship == null || ship.disabled || ship.rb == null || ship.NetworkHQ == null) return "DECK UNAVAILABLE";
        if (Rolling != None) return "LAUNCH IN PROGRESS";
        return NextReady() < 0 ? "NO FIGHTER ABOARD" : HoldReason();
    }

    // Checked at the order and again before the catapult fires.
    private string HoldReason()
    {
        if (transform.up.y < 0.985f) return "LEVEL THE DECK";
        List<Aircraft> all = UnitRegistry.allAircraft;
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i] == null || all[i] == ship) continue;
            Vector3 at = transform.InverseTransformPoint(all[i].transform.position);
            if (Hc90Domain.OverDeck(at.x, at.y, at.z) && Mathf.Abs(at.x - Hc90Domain.LaneSideM) < 13f) return "LANE OCCUPIED";
        }
        return null;
    }

    internal bool Launch(bool all)
    {
        if (ship == null || !ship.IsServer || Blocked() != null) return false;
        launchAll = all;
        Rolling = NextReady();
        age = 0f;
        Send();
        return true;
    }

    internal void Mirror(int gone, int rolling, float rollAge)
    {
        if (Rolling != None && Rolling != rolling) Park(Rolling);
        Gone = gone;
        Rolling = rolling;
        age = rollAge;
    }

    internal Hc90WingState State() => new Hc90WingState
    {
        Protocol = Hc90WingNet.ProtocolVersion, Unit = ship.persistentID.Id, Gone = (byte)Gone, Rolling = (byte)Rolling, Age = (ushort)(age * 100f),
    };

    private void Send()
    {
        nextSend = Time.time + ResendS;
        if (NetHub.Live != null) NetHub.Live.Broadcast(State(), excludeLocalPlayer: true);
    }

    private void Update()
    {
        if (ship == null) return;
        KeyboardShortcut key = MegaplaneSettings.Current != null ? MegaplaneSettings.Current.DropFighterKey.Value : KeyboardShortcut.Empty;
        if (key.MainKey != KeyCode.None && !InputFieldChecker.InsideInputField && key.IsDown() && GameManager.IsLocalAircraft(ship))
            RequestBay(CarrierBayAction.Launch);
        if (ship.IsServer) Serve();
        if (Rolling != None) age += Time.deltaTime;
    }

    private void Serve()
    {
        if (Rolling != None)
        {
            float berth = rest[Rolling].z, fire = Hc90Domain.WingFireS(berth);
            if (ship.disabled || cars[Rolling] == null || !cars[Rolling].IsChildOf(transform))
            {
                // Shot away with its pad, or the ship is lost: the fighter stays where it is
                Gone |= 1 << Rolling;
                Rolling = None;
                launchAll = false;
                Send();
                return;
            }
            if (age < fire && age + Time.deltaTime >= fire && HoldReason() != null)
            {
                age = fire - Time.deltaTime * 1.5f;
                if (Time.time > nextSend - ResendS + HoldResendS) Send();
            }
            if (age >= Hc90Domain.WingReleaseS(berth) && (Gone & (1 << Rolling)) == 0) Release(Rolling);
            if (age >= Hc90Domain.WingCycleS(berth))
            {
                Park(Rolling);
                Rolling = None;
                Send();
                if (launchAll) Launch(true);
            }
        }
        else if (Restock()) { }
        // Nobody gives the order on an AI ship, so it launches while it has a hostile target
        else if (ship.Player == null && MegaplaneBayControls.HasHostileTarget(ship)) Launch(true);
        if (Time.time > nextSend) Send();
    }

    // Kneeling at a friendly airfield, the ship takes a new fighter aboard for each empty carriage.
    private bool Restock()
    {
        int empty = -1;
        for (int i = cars.Length - 1; i >= 0; i--)
            if ((Gone & (1 << i)) != 0 && cars[i] != null && cars[i].IsChildOf(transform)) empty = i;
        if (empty < 0 || ship.disabled || ship.NetworkHQ == null || !legs.Kneeling) { restock = 0f; return false; }
        restock += Time.deltaTime;
        if (restock < Hc90Domain.RestockS) return true;
        restock = 0f;
        if (ship.NetworkHQ.GetNearestAirbase(transform.position, Hc90Domain.RestockRangeM) == null) return true;
        Gone &= ~(1 << empty);
        released[empty] = null;
        if (GameManager.IsLocalAircraft(ship)) HudBus.Notice("sys", HudTone.Ready, Names[empty] + " FIGHTER ABOARD");
        Send();
        return true;
    }

    private void Release(int i)
    {
        Gone |= 1 << i;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner != null && planes[i] != null && Encyclopedia.Lookup.TryGetValue(Hc90Domain.WingFighterKey, out UnitDefinition unit) && unit is AircraftDefinition def)
        {
            Loadout loadout = MegaplaneBay.SelectFighterLoadout(def, ship.NetworkHQ, MegaplaneFighterKit.Standard, out float fuel);
            Vector3 at = planes[i].position;
            Vector3 velocity = ship.rb.GetPointVelocity(at) + transform.forward * Hc90Domain.CatapultSpeedMs + transform.up * 3f;
            Aircraft fighter = spawner.SpawnAircraft(null, def.unitPrefab, loadout, fuel, MegaplaneBay.SelectFighterLivery(def, ship.NetworkHQ),
                at.ToGlobalPosition(), transform.rotation, velocity, null, ship.NetworkHQ, null, 0.85f, 0.85f);
            if (fighter != null)
            {
                released[i] = fighter;
                fighter.SetGear(LandingGear.GearState.LockedRetracted);
                if (!fighter.Ignition) fighter.CmdToggleIgnition();
                MegaplaneBay.AssignHostileTargets(fighter, ship.weaponManager != null ? ship.weaponManager.GetTargetList() : null, ship.NetworkHQ);
            }
        }
        Send();
    }

    private void Park(int i)
    {
        if (cars[i] != null && cars[i].IsChildOf(transform))
            cars[i].SetPositionAndRotation(transform.TransformPoint(rest[i]), transform.rotation * restTurn[i]);
    }

    private void LateUpdate()
    {
        for (int i = 0; i < cars.Length; i++)
        {
            if (cars[i] == null || planes[i] == null) continue;
            bool rolling = i == Rolling;
            bool there = (Gone & (1 << i)) == 0 && !(rolling && age >= Hc90Domain.WingReleaseS(rest[i].z));
            if (planes[i].gameObject.activeSelf != there) planes[i].gameObject.SetActive(there);
            if (!rolling || !cars[i].IsChildOf(transform)) continue;
            Hc90Domain.WingRide(age, rest[i].z, out float side, out float fwd, out float yaw);
            cars[i].SetPositionAndRotation(transform.TransformPoint(new Vector3(side, rest[i].y, fwd)),
                transform.rotation * Quaternion.Euler(0f, yaw + 90f, 0f) * restTurn[i]);
        }
    }

    public bool TryReadBay(out CarrierBayStatus status)
    {
        int aboard = 0;
        bool away = false;
        string slots = "";
        for (int i = 0; i < cars.Length; i++)
        {
            if (Aboard(i)) aboard++;
            away |= released[i] != null && !released[i].disabled;
            slots += (i > 0 ? " / " : "") + Names[i] + (i == Rolling ? " LAUNCHING" : Aboard(i) ? " READY" : " AWAY");
        }
        string blocked = Blocked();
        status = new CarrierBayStatus
        {
            Slots = slots,
            LaunchBlocked = blocked,
            LaunchBothBlocked = blocked ?? (aboard > 1 ? null : "ONLY ONE FIGHTER READY"),
            RecallBlocked = "FIGHTERS LAND BY THEMSELVES",
            WaveOffBlocked = "NO ACTIVE APPROACH",
            TaskBlocked = !away ? "NO AIRBORNE FIGHTER" : !MegaplaneBayControls.HasHostileTarget(ship) ? "NO HOSTILE TARGET" : null,
        };
        return true;
    }

    public void RequestBay(CarrierBayAction action)
    {
        TryReadBay(out CarrierBayStatus status);
        string blocked = action switch
        {
            CarrierBayAction.Launch => status.LaunchBlocked,
            CarrierBayAction.LaunchBoth => status.LaunchBothBlocked,
            CarrierBayAction.Recall => status.RecallBlocked,
            CarrierBayAction.TaskTargets => status.TaskBlocked,
            _ => status.WaveOffBlocked,
        };
        if (blocked != null) { HudBus.Notice("sys", HudTone.Caution, blocked); return; }
        if (action == CarrierBayAction.TaskTargets)
        {
            foreach (Aircraft fighter in released) MegaplaneBay.AssignHostileTargets(fighter, ship.weaponManager.GetTargetList(), ship.NetworkHQ);
            return;
        }
        bool all = action == CarrierBayAction.LaunchBoth;
        if (ship.IsServer) Launch(all);
        else if (NetHub.Live != null) NetHub.Live.SendToServer(new Hc90WingOrder { Protocol = Hc90WingNet.ProtocolVersion, Unit = ship.persistentID.Id, All = all });
        HudBus.Notice("sys", HudTone.Ready, all ? "HC-90 DECK: LAUNCHING ALL" : "HC-90 DECK: LAUNCHING");
    }

    // Fighters land on any free spot, where the deck clamps take them; the ship does not guide them in.
    public int OpenDockSlots() => 0;
    public bool CanDockAircraft(Aircraft fighter) => false;
    public bool DockAircraft(Aircraft fighter) => false;
}

[NetworkMessage]
internal struct Hc90WingOrder
{
    public byte Protocol;
    public uint Unit;
    public bool All;
}

[NetworkMessage]
internal struct Hc90WingState
{
    public byte Protocol;
    public uint Unit;
    public byte Gone, Rolling;
    public ushort Age; // hundredths of a second into the launch
}

/// <summary>Launch orders from a joined HC-90 pilot, and where every ship's fighters are.</summary>
internal static class Hc90WingNet
{
    internal const byte ProtocolVersion = 1;
    private const float OrderIntervalS = 0.4f;
    internal static readonly List<Hc90AirWing> All = new List<Hc90AirWing>();
    private static readonly SenderThrottle Throttle = new SenderThrottle();

    internal static void Register(ModuleContext ctx)
    {
        ctx.AddNetMessage<Hc90WingOrder>(WriteOrder, ReadOrder, onServer: ReceiveOrder);
        ctx.AddNetMessage<Hc90WingState>(WriteState, ReadState, onClient: ReceiveState);
        ctx.BindPeerAuth(OnClientAuthenticated, waitForSceneReady: true);
        ctx.OnTeardown(Throttle.Clear);
    }

    private static void WriteOrder(NetworkWriter w, Hc90WingOrder v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Unit);
        w.WriteByte((byte)(v.All ? 1 : 0));
    }

    private static Hc90WingOrder ReadOrder(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion ? new Hc90WingOrder { Protocol = protocol }
            : new Hc90WingOrder { Protocol = protocol, Unit = r.ReadPackedUInt32(), All = r.ReadByte() == 1 };
    }

    private static void WriteState(NetworkWriter w, Hc90WingState v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Unit);
        w.WriteByte(v.Gone);
        w.WriteByte(v.Rolling);
        w.WriteUInt16(v.Age);
    }

    private static Hc90WingState ReadState(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion ? new Hc90WingState { Protocol = protocol }
            : new Hc90WingState { Protocol = protocol, Unit = r.ReadPackedUInt32(), Gone = r.ReadByte(), Rolling = r.ReadByte(), Age = r.ReadUInt16() };
    }

    private static Hc90AirWing Find(uint id)
    {
        foreach (Hc90AirWing wing in All) if (wing.Ship != null && wing.Ship.persistentID.Id == id) return wing;
        return null;
    }

    private static void ReceiveOrder(INetworkPlayer sender, Hc90WingOrder message)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule(Hc90Domain.Subsystem) || message.Protocol != ProtocolVersion ||
            !NetChannels.TryResolveSender(sender, out Player player) || player.Identity == null) return;
        float now = Time.unscaledTime;
        Throttle.Prune(now);
        if (!Throttle.Allow(player.Identity.NetId, now, OrderIntervalS)) return;
        Hc90AirWing wing = Find(message.Unit);
        if (wing != null && wing.Ship.Player == player && player.Aircraft == wing.Ship) wing.Launch(message.All);
    }

    private static void ReceiveState(INetworkPlayer sender, Hc90WingState message)
    {
        if (GameAccess.IsServer() || (sender != null && !NetHub.IsCurrentServerPeer(sender)) || message.Protocol != ProtocolVersion ||
            message.Gone >= 1 << Hc90Domain.WingBerths || (message.Rolling >= Hc90Domain.WingBerths && message.Rolling != Hc90AirWing.None)) return;
        Find(message.Unit)?.Mirror(message.Gone, message.Rolling, message.Age * 0.01f);
    }

    private static void OnClientAuthenticated(INetworkPlayer player)
    {
        if (NetHub.Live == null || !GameAccess.IsServer() || player == null || player.IsHost || !player.IsAuthenticated || !player.IsConnected) return;
        foreach (Hc90AirWing wing in All) if (wing.Ship != null) NetHub.Live.SendTo(player, wing.State());
    }
}
