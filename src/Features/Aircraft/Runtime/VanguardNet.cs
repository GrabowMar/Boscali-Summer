using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal enum DroneAction : byte
{
    Screen, Strike, RamOn, RamOff, Share, Private, Pilot, Release,
    TargetedAssault, DispersedAssault, GroundStrike, Cover, RadarDecoy,
    BaitCycleMode = 13, BaitDropChute = 14, BaitPopChaff = 15,
    SakerOrbitHold = 16, SakerWeaponsFree = 17,
    Follow = 18, Ramming = 19,
}

[NetworkMessage]
internal struct VanguardDroneOrder
{
    public byte Protocol;
    public byte Action;
    public uint UnitId;
}

[NetworkMessage]
internal struct VanguardDroneState
{
    public byte Protocol;
    public uint DroneId, OwnerId, PilotId, Lease;
    public bool Shared;
}

[NetworkMessage]
internal struct VanguardDroneControls
{
    public byte Protocol;
    public uint DroneId, Lease, Sequence, TargetId;
    public float Pitch, Roll, Yaw, Throttle;
    public byte FireWeapon;
}

[NetworkMessage]
internal struct SkywellIntent
{
    public byte Protocol;
    public byte Action;
    public uint Tanker;
    public byte Value;
    public byte Station;
}

[NetworkMessage]
internal struct SkywellState
{
    public byte Protocol;
    public uint Tanker;
    public byte State;
    public uint Receiver;
    public ushort FuelKg;
    public byte Rounds;
    public byte Order;
    public byte Job;
    public byte JobStation;
    public byte JobIndex;
    public byte JobCount;
    public ushort JobTenths;
    public ushort StateTenths;
    public byte WorkTenths;
    public ushort Flags;
    public ushort PitTenths;
    public ushort FuelGiven, FuelWant;
    public uint Released;
    public byte ReleaseKind;
    public byte Cooldown;
}

[NetworkMessage]
internal struct LanceIntent
{
    public byte Protocol, Station, Kind, Level, Count;
}

[NetworkMessage]
internal struct LanceFx
{
    public byte Protocol;
    public uint ShooterId;
    public byte Station, Kind, Level, Heat, Hits;
    public float Ax, Ay, Az, Bx, By, Bz;
}

[NetworkMessage]
internal struct RemoraState
{
    public byte Protocol;
    public uint Drone, Launcher;
    public byte Fired, Phase, Flares, Jams, Shots;
    public bool BayOpen;
}

[NetworkMessage]
internal struct Sa74State
{
    internal byte Protocol, Kind, Mode, Burst;
    internal uint Epoch, Id, Owner;
    internal Vector3 Position;
    internal Vector3 LaunchPosition;
    internal float Age;
    internal float YieldKilotons;
    internal float BurstHeightM;
    internal int Events;
}

/// <summary>
/// Carries drone orders, sharing and remote piloting between players and the host, which checks each request, publishes who
/// owns or flies a drone, and frees it when the pilot goes quiet.
/// </summary>
internal sealed class VanguardNet : MonoBehaviour, ISceneService
{
    internal const byte ProtocolVersion = 11;
    private const float OrderInterval = 0.2f, ResendInterval = 2f, InputInterval = 0.025f;

    private static VanguardNet instance;
    private readonly SenderThrottle throttle = new SenderThrottle();
    private readonly SenderThrottle inputThrottle = new SenderThrottle();
    private float nextResend;

    private Unit designated;
    private Aircraft designatedFrom;
    private bool ramMode;
    private Aircraft ramFrom;
    private Aircraft groundThreatFor;
    private float nextGroundThreat;
    private Unit groundThreat;

    private void Awake() => instance = this;

    public bool Striking => designated != null && !designated.disabled && designatedFrom != null && !designatedFrom.disabled &&
        GameManager.GetLocalAircraft(out Aircraft me) && me == designatedFrom;

    public bool CanStrike => LocalTarget(out _, out _);

    public bool RamMode => ramMode && ramFrom != null && !ramFrom.disabled && GameManager.GetLocalAircraft(out Aircraft me) && me == ramFrom;

    public Unit Designated => Striking ? designated : null;

    public bool HasTacticalDrones => GameManager.GetLocalAircraft(out Aircraft aircraft) && DroneTactics.HasDrones(aircraft);

    public string TacticalOrderBlock(DroneTacticalOrder order)
    {
        if (!GameManager.GetLocalAircraft(out Aircraft aircraft) || !DroneTactics.HasDrones(aircraft)) return "NO AVAILABLE DRONES";
        if (order == DroneTacticalOrder.TargetedAssault && DroneTactics.TargetedAssaultTarget(aircraft) == null) return "NO HOSTILE TARGET IN RANGE";
        if (order == DroneTacticalOrder.Ramming && !DroneTactics.HasRemora(aircraft)) return "NO REMORA DRONE";
        if (order == DroneTacticalOrder.GroundStrike)
        {
            float now = Time.unscaledTime;
            if (aircraft != groundThreatFor || now >= nextGroundThreat)
            {
                groundThreatFor = aircraft;
                nextGroundThreat = now + OrderInterval;
                groundThreat = DroneTactics.GroundThreat(aircraft);
            }
            if (groundThreat == null || groundThreat.disabled) return "NO ACTIVE GROUND THREAT";
        }
        return null;
    }

    public void IssueTacticalOrder(DroneTacticalOrder order)
    {
        if (order > DroneTacticalOrder.Ramming || TacticalOrderBlock(order) != null ||
            !GameManager.GetLocalAircraft(out Aircraft aircraft) || aircraft == null) return;
        Unit target = order == DroneTacticalOrder.TargetedAssault ? DroneTactics.TargetedAssaultTarget(aircraft)
            : order == DroneTacticalOrder.Ramming ? DroneTactics.RammingTarget(aircraft) : null;
        if (order == DroneTacticalOrder.TargetedAssault && target == null) return;
        DroneAction action = ActionOf(order);
        if (!SendOrder(aircraft, action, target)) return;
        designated = null;
        designatedFrom = null;
    }

    internal static void WriteOrder(NetworkWriter writer, VanguardDroneOrder value)
    {
        writer.WriteByte(value.Protocol);
        writer.WriteByte(value.Action);
        writer.WritePackedUInt32(value.UnitId);
    }

    internal static VanguardDroneOrder ReadOrder(NetworkReader reader)
    {
        byte protocol = reader.ReadByte();
        if (protocol != ProtocolVersion) return new VanguardDroneOrder { Protocol = protocol };
        return new VanguardDroneOrder { Protocol = protocol, Action = reader.ReadByte(), UnitId = reader.ReadPackedUInt32() };
    }

    internal static void WriteState(NetworkWriter writer, VanguardDroneState value)
    {
        writer.WriteByte(value.Protocol);
        writer.WritePackedUInt32(value.DroneId);
        writer.WritePackedUInt32(value.OwnerId);
        writer.WritePackedUInt32(value.PilotId);
        writer.WritePackedUInt32(value.Lease);
        writer.WriteBoolean(value.Shared);
    }

    internal static VanguardDroneState ReadState(NetworkReader reader)
    {
        byte protocol = reader.ReadByte();
        if (protocol != ProtocolVersion) return new VanguardDroneState { Protocol = protocol };
        return new VanguardDroneState
        {
            Protocol = protocol, DroneId = reader.ReadPackedUInt32(), OwnerId = reader.ReadPackedUInt32(),
            PilotId = reader.ReadPackedUInt32(), Lease = reader.ReadPackedUInt32(), Shared = reader.ReadBoolean(),
        };
    }

    internal static void WriteControls(NetworkWriter writer, VanguardDroneControls value)
    {
        writer.WriteByte(value.Protocol);
        writer.WritePackedUInt32(value.DroneId);
        writer.WritePackedUInt32(value.Lease);
        writer.WritePackedUInt32(value.Sequence);
        writer.WriteSingle(value.Pitch);
        writer.WriteSingle(value.Roll);
        writer.WriteSingle(value.Yaw);
        writer.WriteSingle(value.Throttle);
        writer.WriteByte(value.FireWeapon);
        writer.WritePackedUInt32(value.TargetId);
    }

    internal static VanguardDroneControls ReadControls(NetworkReader reader)
    {
        byte protocol = reader.ReadByte();
        if (protocol != ProtocolVersion) return new VanguardDroneControls { Protocol = protocol };
        return new VanguardDroneControls
        {
            Protocol = protocol, DroneId = reader.ReadPackedUInt32(), Lease = reader.ReadPackedUInt32(), Sequence = reader.ReadPackedUInt32(),
            Pitch = reader.ReadSingle(), Roll = reader.ReadSingle(), Yaw = reader.ReadSingle(), Throttle = reader.ReadSingle(),
            FireWeapon = reader.ReadByte(), TargetId = reader.ReadPackedUInt32(),
        };
    }

    public void ResetForScene()
    {
        designated = null;
        designatedFrom = null;
        ramMode = false;
        ramFrom = null;
        groundThreatFor = null;
        groundThreat = null;
        nextGroundThreat = 0f;
        nextResend = 0f;
        throttle.Clear();
        inputThrottle.Clear();
        DroneRoster.Clear();
    }

    internal static void OnPeerDisconnected(INetworkPlayer peer)
    {
        if (peer == null || !peer.TryGetPlayer(out Player player) || player == null) return;
        ulong playerId = DroneRoster.PlayerId(player);
        if (instance != null && playerId != 0ul)
        {
            instance.throttle.Remove(playerId);
            instance.inputThrottle.Remove(playerId);
        }
        Aircraft ac = player.Aircraft;
        if (ac != null)
        {
            uint acId = ac.persistentID.Id;
            SkywellNet.EvictAircraft(acId);
            LanceNet.EvictAircraft(acId);
        }
    }

    public void Strike()
    {
        if (!LocalTarget(out Aircraft aircraft, out Unit target) || !SendOrder(aircraft, DroneAction.Strike, target)) return;
        designated = target;
        designatedFrom = aircraft;
    }

    public void Screen()
    {
        if (!GameManager.GetLocalAircraft(out Aircraft aircraft) || aircraft == null || !SendOrder(aircraft, DroneAction.Screen)) return;
        designated = null;
        designatedFrom = null;
    }

    public void SetRamMode(bool on)
    {
        if (!GameManager.GetLocalAircraft(out Aircraft aircraft) || aircraft == null ||
            !SendOrder(aircraft, on ? DroneAction.RamOn : DroneAction.RamOff)) return;
        ramMode = on;
        ramFrom = aircraft;
    }

    private static bool SendOrder(Aircraft aircraft, DroneAction action, Unit target = null)
    {
        if (!MissionProfile.AllowsModule("vanguard")) return false;
        if (GameAccess.IsServer())
        {
            if (IsTacticalAction(action)) return DroneTactics.Issue(aircraft, TacticalOrderOf(action), target);
            if (action == DroneAction.RamOn || action == DroneAction.RamOff) DroneOrders.SetRamMode(aircraft, action == DroneAction.RamOn);
            else DroneOrders.Order(aircraft, target);
            return true;
        }
        return Send(new VanguardDroneOrder
        {
            Protocol = ProtocolVersion, Action = (byte)action, UnitId = target != null ? target.persistentID.Id : 0u,
        });
    }

    internal bool SendDroneAction(Missile drone, DroneAction action)
    {
        if (!MissionProfile.AllowsModule("vanguard")) return false;
        bool valid = (action >= DroneAction.Share && action <= DroneAction.Release) ||
            (action >= DroneAction.BaitCycleMode && action <= DroneAction.SakerWeaponsFree);
        if (!valid || !DroneRoster.TryGet(drone, out DroneRoster.Entry entry) ||
            !GameManager.GetLocalPlayer(out Player player) || !entry.VisibleTo(player)) return false;
        if (GameAccess.IsServer()) return ApplyDroneAction(player, entry, action);
        return Send(new VanguardDroneOrder { Protocol = ProtocolVersion, Action = (byte)action, UnitId = drone.persistentID.Id });
    }

    internal static bool SendDroneControls(Missile drone, Vector3 axes, float throttle, DroneWeapon fireWeapon = DroneWeapon.None, uint target = 0)
    {
        if (!MissionProfile.AllowsModule("vanguard") || !DroneRoster.TryGet(drone, out DroneRoster.Entry entry) ||
            !GameManager.GetLocalPlayer(out Player player) || !entry.ControlledBy(player)) return false;
        var message = new VanguardDroneControls
        {
            Protocol = ProtocolVersion, DroneId = drone.persistentID.Id, Lease = entry.Lease, Sequence = ++entry.SentSequence,
            Pitch = axes.x, Yaw = axes.y, Roll = axes.z, Throttle = throttle,
            FireWeapon = (byte)fireWeapon, TargetId = target,
        };
        if (GameAccess.IsServer()) return ApplyControls(player, entry, message);
        return Send(message, Channel.Unreliable);
    }

    private static bool Send<T>(T message, Channel channel = Channel.Reliable)
    {
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkClient client = manager != null ? manager.Client : null;
        if (NetHub.ServerSilent || client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated) return false;
        client.Send(message, channel);
        return true;
    }

    private static bool LocalTarget(out Aircraft aircraft, out Unit target)
    {
        target = null;
        if (!GameManager.GetLocalAircraft(out aircraft) || aircraft == null || aircraft.weaponManager == null) return false;
        List<Unit> targets = aircraft.weaponManager.GetTargetList();
        target = targets != null && targets.Count > 0 ? targets[0] : null;
        return target != null && !target.disabled;
    }

    private void Update()
    {
        if (GameAccess.NetworkManagerOrNull == null) return;
        DroneRoster.Prune();
        float now = Time.unscaledTime;
        throttle.Prune(now);
        inputThrottle.Prune(now);
        if (!GameAccess.IsServer()) return;
        if (!MissionProfile.AllowsModule("vanguard"))
        {
            // Disabled hosts reject Release packets. Revoke leases locally and
            // publish the fresh state on the first enabled tick.
            foreach (DroneRoster.Entry entry in DroneRoster.LiveEntries)
                if (entry.Occupied) entry.SetPilot(null);
            nextResend = 0f;
            return;
        }
        bool resend = now >= nextResend;
        if (resend) nextResend = now + ResendInterval;
        foreach (DroneRoster.Entry entry in DroneRoster.LiveEntries)
        {
            DronePilot station = DronePilot.Active;
            bool hosted = entry.Pilot != null && entry.Pilot.IsHostPlayer && station != null && station.Current == entry.Missile;
            bool released = entry.Occupied && (!entry.ValidPilot || (!hosted && entry.InputExpired(now)));
            if (released) entry.SetPilot(null);
            if (released || resend && entry.OwnerId != 0) Publish(entry);
        }
    }

    internal static void ReceiveOrder(INetworkPlayer sender, VanguardDroneOrder message)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule("vanguard") || instance == null ||
            !TrySender(sender, message.Protocol, out Player player) || message.Action > (byte)DroneAction.Ramming) return;
        DroneAction action = (DroneAction)message.Action;

        if (action != DroneAction.Release && !instance.throttle.Allow(DroneRoster.PlayerId(player), Time.unscaledTime, OrderInterval)) return;
        if ((action >= DroneAction.Share && action <= DroneAction.Release) ||
            (action >= DroneAction.BaitCycleMode && action <= DroneAction.SakerWeaponsFree))
        {
            if (FindDrone(message.UnitId, out DroneRoster.Entry entry)) ApplyDroneAction(player, entry, action);
            return;
        }

        Aircraft aircraft = player.Aircraft;
        if (aircraft == null || aircraft.disabled || aircraft.Owner != sender || aircraft.Player != player) return;
        if (IsTacticalAction(action))
        {
            Unit contact = null;
            if (action == DroneAction.TargetedAssault &&
                (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.UnitId }, out contact) || contact == null ||
                    contact.disabled || contact.NetworkHQ == aircraft.NetworkHQ || aircraft.NetworkHQ == null ||
                    !aircraft.NetworkHQ.TryGetKnownPosition(contact, out _))) return;
            if (action == DroneAction.Ramming && message.UnitId != 0 &&
                (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.UnitId }, out contact) || contact == null ||
                    contact.disabled || contact.NetworkHQ == aircraft.NetworkHQ || aircraft.NetworkHQ == null ||
                    !aircraft.NetworkHQ.TryGetKnownPosition(contact, out _))) contact = null;
            DroneTactics.Issue(aircraft, TacticalOrderOf(action), contact);
            return;
        }
        if (action == DroneAction.RamOn || action == DroneAction.RamOff)
        {
            DroneOrders.SetRamMode(aircraft, action == DroneAction.RamOn);
            return;
        }
        Unit target = null;
        if (action == DroneAction.Strike &&
            (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.UnitId }, out target) || target == null ||
                target.disabled || target.NetworkHQ == aircraft.NetworkHQ || aircraft.NetworkHQ == null ||
                !aircraft.NetworkHQ.TryGetKnownPosition(target, out _))) return;
        DroneOrders.Order(aircraft, target);
    }

    private static bool IsTacticalAction(DroneAction action) =>
        (action >= DroneAction.TargetedAssault && action <= DroneAction.RadarDecoy) ||
        action == DroneAction.Follow || action == DroneAction.Ramming;

    private static DroneAction ActionOf(DroneTacticalOrder order) => order switch
    {
        DroneTacticalOrder.TargetedAssault => DroneAction.TargetedAssault,
        DroneTacticalOrder.DispersedAssault => DroneAction.DispersedAssault,
        DroneTacticalOrder.GroundStrike => DroneAction.GroundStrike,
        DroneTacticalOrder.Cover => DroneAction.Cover,
        DroneTacticalOrder.RadarDecoy => DroneAction.RadarDecoy,
        DroneTacticalOrder.Follow => DroneAction.Follow,
        DroneTacticalOrder.Ramming => DroneAction.Ramming,
        _ => DroneAction.Follow,
    };

    private static DroneTacticalOrder TacticalOrderOf(DroneAction action) => action switch
    {
        DroneAction.TargetedAssault => DroneTacticalOrder.TargetedAssault,
        DroneAction.DispersedAssault => DroneTacticalOrder.DispersedAssault,
        DroneAction.GroundStrike => DroneTacticalOrder.GroundStrike,
        DroneAction.Cover => DroneTacticalOrder.Cover,
        DroneAction.RadarDecoy => DroneTacticalOrder.RadarDecoy,
        DroneAction.Follow => DroneTacticalOrder.Follow,
        DroneAction.Ramming => DroneTacticalOrder.Ramming,
        _ => DroneTacticalOrder.Follow,
    };

    private static bool ApplyDroneAction(Player player, DroneRoster.Entry entry, DroneAction action)
    {
        if (!entry.VisibleTo(player)) return false;
        switch (action)
        {
            case DroneAction.Share:
            case DroneAction.Private:
                if (!entry.Owner(player)) return false;
                entry.Shared = action == DroneAction.Share;
                if (!entry.Shared && entry.Occupied && !entry.Owner(entry.Pilot)) entry.SetPilot(null);
                break;
            case DroneAction.Pilot:
                if (entry.ControlledBy(player)) return true;
                if (entry.Occupied || !DroneRoster.InRange(player, entry) || DroneRoster.ControlledBy(player) != null) return false;
                entry.SetPilot(player);
                break;
            case DroneAction.Release:
                if (!entry.ControlledBy(player)) return false;
                entry.SetPilot(null);
                break;
            case DroneAction.BaitCycleMode:
                return entry.Role == VanguardRole.Decoy && MaldxService.RequestCycleMode(entry.Missile);
            case DroneAction.BaitDropChute:
                return entry.Role == VanguardRole.Decoy && MaldxService.RequestDropChute(entry.Missile);
            case DroneAction.BaitPopChaff:
                return entry.Role == VanguardRole.Decoy && MaldxService.RequestPopChaff(entry.Missile);
            case DroneAction.SakerOrbitHold:
                return entry.Role == VanguardRole.Scout && KestrelDrone.ToggleOrbitHold(entry.Missile);
            case DroneAction.SakerWeaponsFree:
                return entry.Role == VanguardRole.Scout && KestrelDrone.ToggleWeaponsFree(entry.Missile);
            default:
                return false;
        }
        Publish(entry);
        return true;
    }

    internal static void ReceiveControls(INetworkPlayer sender, VanguardDroneControls message)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule("vanguard") || instance == null ||
            !TrySender(sender, message.Protocol, out Player player) || !FindDrone(message.DroneId, out DroneRoster.Entry entry) ||
            !entry.ControlledBy(player) || !instance.inputThrottle.Allow(DroneRoster.PlayerId(player), Time.unscaledTime, InputInterval)) return;
        ApplyControls(player, entry, message);
    }

    private static bool ApplyControls(Player player, DroneRoster.Entry entry, VanguardDroneControls message)
    {
        if (!entry.ControlledBy(player) || !entry.ValidPilot || message.Lease != entry.Lease ||
            !Axis(message.Pitch) || !Axis(message.Roll) || !Axis(message.Yaw) || message.FireWeapon > (byte)DroneWeapon.Guided ||
            !(message.Throttle >= 0f && message.Throttle <= 1f) || !entry.AcceptInput(message.Sequence, Time.unscaledTime)) return false;
        DronePilot.Receive(entry.Missile, player, new Vector3(message.Pitch, message.Yaw, message.Roll), message.Throttle, (DroneWeapon)message.FireWeapon, message.TargetId);
        return true;
    }

    private static bool Axis(float value) => value >= -1f && value <= 1f;

    private static bool TrySender(INetworkPlayer sender, byte protocol, out Player player)
    {
        player = null;
        return protocol == ProtocolVersion && sender != null && sender.IsAuthenticated && sender.IsConnected &&
            sender.TryGetPlayer(out player) && player != null && DroneRoster.PlayerId(player) != 0;
    }

    private static bool FindDrone(uint id, out DroneRoster.Entry entry)
    {
        entry = null;
        return UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out Unit unit) &&
            unit is Missile drone && DroneRoster.TryGet(drone, out entry);
    }

    internal static void OnClientAuthenticated(INetworkPlayer peer)
    {
        if (!MissionProfile.AllowsModule("vanguard")) return;
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = manager != null ? manager.Server : null;
        if (server == null || !server.Active || peer == null || peer == server.LocalPlayer ||
            !peer.IsAuthenticated || !peer.IsConnected ||
            !peer.TryGetPlayer<Player>(out Player player) || player == null) return;
        if (instance != null) instance.nextResend = Mathf.Min(instance.nextResend, Time.unscaledTime + 1.5f);
        DroneRoster.Prune();
        IReadOnlyList<DroneRoster.Entry> entries = DroneRoster.LiveEntries;
        for (int i = 0; i < entries.Count; i++)
        {
            DroneRoster.Entry entry = entries[i];
            if (entry.OwnerId == 0 || !entry.Friendly(player)) continue;
            peer.Send(new VanguardDroneState
            {
                Protocol = ProtocolVersion, DroneId = entry.Missile.persistentID.Id, Shared = entry.Shared,
                OwnerId = entry.OwnerId, PilotId = entry.PilotId, Lease = entry.Lease,
            });
        }
    }

    private static void Publish(DroneRoster.Entry entry)
    {
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = manager != null ? manager.Server : null;
        if (server == null || !server.Active) return;
        var state = new VanguardDroneState
        {
            Protocol = ProtocolVersion, DroneId = entry.Missile.persistentID.Id, Shared = entry.Shared,
            OwnerId = entry.OwnerId, PilotId = entry.PilotId, Lease = entry.Lease,
        };
        IReadOnlyList<INetworkPlayer> peers = server.AuthenticatedPlayers;
        for (int i = 0; i < peers.Count; i++)
        {
            INetworkPlayer peer = peers[i];
            if (peer != null && peer != server.LocalPlayer && peer.IsConnected &&
                peer.TryGetPlayer<Player>(out Player player) && entry.Friendly(player)) peer.Send(state);
        }
    }

    internal static void ReceiveState(INetworkPlayer _, VanguardDroneState message)
    {
        if (!MissionProfile.AllowsModule("vanguard") || message.Protocol != ProtocolVersion || GameAccess.IsServer() ||
            !FindDrone(message.DroneId, out DroneRoster.Entry entry)) return;
        entry.Mirror(message.OwnerId, message.PilotId, message.Lease, message.Shared);
    }

    private void OnDestroy()
    {
        if (instance != this) return;
        ResetForScene();
        instance = null;
    }
}

/// <summary>
/// Network messages of the Skywell air refuelling and rearming tender: deploy and service requests, the receiver's own fuel
/// level, and the tender state repeated for late joiners.
/// </summary>
internal sealed class SkywellNet : MonoBehaviour, ISceneService
{
    internal const byte ProtocolVersion = 7;
    internal const byte Toggle = 0;
    internal const byte OrderAction = 3;
    // The receiver's owner reports its fuel level (0-255 of capacity): only the owner simulates its tanks.
    internal const byte FuelReport = 4;
    private const float IntentInterval = 0.5f;
    private const float OrderInterval = 0.25f;
    private const float ResendInterval = 5f;

    private static SkywellNet instance;
    private readonly SenderThrottle throttle = new SenderThrottle();
    private float nextResend, nextReport, reportedAt;
    private int reported = -1;

    private void Awake()
    {
        instance = this;
        SkywellBoard.Changed = Broadcast;
    }

    internal static void WriteIntent(NetworkWriter w, SkywellIntent v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Action);
        w.WritePackedUInt32(v.Tanker);
        w.WriteByte(v.Value);
        w.WriteByte(v.Station);
    }

    internal static SkywellIntent ReadIntent(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion ? new SkywellIntent { Protocol = protocol }
            : new SkywellIntent { Protocol = protocol, Action = r.ReadByte(), Tanker = r.ReadPackedUInt32(), Value = r.ReadByte(), Station = r.ReadByte() };
    }

    internal static void WriteState(NetworkWriter w, SkywellState v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Tanker);
        w.WriteByte(v.State);
        w.WritePackedUInt32(v.Receiver);
        w.WritePackedUInt32(v.FuelKg);
        w.WriteByte(v.Rounds);
        w.WriteByte(v.Order);
        w.WriteByte(v.Job);
        w.WriteByte(v.JobStation);
        w.WriteByte(v.JobIndex);
        w.WriteByte(v.JobCount);
        w.WritePackedUInt32(v.JobTenths);
        w.WritePackedUInt32(v.StateTenths);
        w.WriteByte(v.WorkTenths);
        w.WritePackedUInt32(v.Flags);
        w.WritePackedUInt32(v.PitTenths);
        w.WritePackedUInt32(v.FuelGiven);
        w.WritePackedUInt32(v.FuelWant);
        w.WritePackedUInt32(v.Released);
        w.WriteByte(v.ReleaseKind);
        w.WriteByte(v.Cooldown);
    }

    internal static SkywellState ReadState(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new SkywellState { Protocol = protocol };
        return new SkywellState
        {
            Protocol = protocol,
            Tanker = r.ReadPackedUInt32(),
            State = r.ReadByte(),
            Receiver = r.ReadPackedUInt32(),
            FuelKg = (ushort)Math.Min(r.ReadPackedUInt32(), ushort.MaxValue),
            Rounds = r.ReadByte(),
            Order = r.ReadByte(),
            Job = r.ReadByte(),
            JobStation = r.ReadByte(),
            JobIndex = r.ReadByte(),
            JobCount = r.ReadByte(),
            JobTenths = (ushort)Math.Min(r.ReadPackedUInt32(), ushort.MaxValue),
            StateTenths = (ushort)Math.Min(r.ReadPackedUInt32(), ushort.MaxValue),
            WorkTenths = r.ReadByte(),
            Flags = (ushort)Math.Min(r.ReadPackedUInt32(), ushort.MaxValue),
            PitTenths = (ushort)Math.Min(r.ReadPackedUInt32(), ushort.MaxValue),
            FuelGiven = (ushort)Math.Min(r.ReadPackedUInt32(), ushort.MaxValue),
            FuelWant = (ushort)Math.Min(r.ReadPackedUInt32(), ushort.MaxValue),
            Released = r.ReadPackedUInt32(),
            ReleaseKind = r.ReadByte(),
            Cooldown = r.ReadByte(),
        };
    }

    public void ResetForScene()
    {
        throttle.Clear();
        nextResend = nextReport = reportedAt = 0f;
        reported = -1;
        SkywellFuel.ResetForScene();
    }

    internal static void EvictAircraft(uint aircraftId)
    {
        if (instance != null && aircraftId != 0u)
            instance.throttle.RemovePrefix(aircraftId, 8);
    }

    public static void RequestToggle(Aircraft tanker)
    {
        if (GameAccess.IsServer()) SkywellService.Toggle(tanker);
        else Send(Toggle);
    }

    public static void RequestOrder(Aircraft receiver, byte order, int station)
    {
        if (order > (byte)PitOrder.Munitions || station < -1 || station > 32) return;
        if (GameAccess.IsServer()) SkywellService.SetPrefs(receiver, (PitOrder)order, station);
        else Send(OrderAction, 0u, order, (byte)(station + 1));
    }

    private static void Send(byte action, uint tanker = 0u, byte value = 0, byte station = 0)
    {
        if (NetHub.Live != null) NetHub.Live.SendToServer(new SkywellIntent
        {
            Protocol = ProtocolVersion, Action = action, Tanker = tanker, Value = value, Station = station,
        });
    }

    private void Update()
    {
        if (!MissionProfile.AllowsModule("vanguard") || GameAccess.NetworkManagerOrNull == null) return;
        throttle.Prune(Time.unscaledTime);
        if (Time.unscaledTime >= nextResend && GameAccess.IsServer())
        {
            nextResend = Time.unscaledTime + ResendInterval;
            foreach (SkywellView view in SkywellBoard.Views.Values) Broadcast(view);
        }
        if (!GameAccess.IsServer()) ReportFuel();
    }

    // The server cannot see a remote player's tanks, so while any tender is out the owner reports its fuel level.
    private void ReportFuel()
    {
        if (Time.unscaledTime < nextReport) return;
        nextReport = Time.unscaledTime + 1f;
        if (!GameManager.GetLocalAircraft(out Aircraft me) || me == null || me.disabled || !me.LocalSim) return;
        bool tenderOut = false;
        foreach (SkywellView view in SkywellBoard.Views.Values) tenderOut |= view.Active;
        int level = Mathf.RoundToInt(Mathf.Clamp01(me.GetFuelLevel()) * 255f);
        if (!tenderOut || (level == reported && Time.unscaledTime < reportedAt + ResendInterval)) return;
        reported = level;
        reportedAt = Time.unscaledTime;
        Send(FuelReport, 0u, (byte)level);
    }

    private static SkywellState ToState(SkywellView view) => new SkywellState
    {
        Protocol = ProtocolVersion,
        Tanker = view.Tanker,
        State = (byte)view.State,
        Receiver = view.Receiver,
        FuelKg = view.FuelKg,
        Rounds = view.Rounds,
        Order = (byte)view.Order,
        Job = (byte)view.Job,
        JobStation = view.JobStation,
        JobIndex = view.JobIndex,
        JobCount = view.JobCount,
        JobTenths = view.JobTenths,
        StateTenths = view.Timers.StateTenths,
        WorkTenths = view.WorkTenths,
        Flags = view.Flags,
        PitTenths = view.PitTenths,
        FuelGiven = view.FuelGiven,
        FuelWant = view.FuelWant,
        Released = view.Released,
        ReleaseKind = view.ReleaseKind,
        Cooldown = view.Timers.CooldownSeconds,
    };

    private static void Broadcast(SkywellView view)
    {
        if (NetHub.Live != null) NetHub.Live.Broadcast(ToState(view), excludeLocalPlayer: true);
    }

    internal static void OnClientAuthenticated(INetworkPlayer player)
    {
        if (!MissionProfile.AllowsModule("vanguard") || NetHub.Live == null) return;
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = manager != null ? manager.Server : null;
        if (server == null || !server.Active || player == null || player == server.LocalPlayer ||
            !player.IsAuthenticated || !player.IsConnected) return;
        if (instance != null) instance.nextResend = Mathf.Min(instance.nextResend, Time.unscaledTime + 1.5f);
        foreach (SkywellView view in SkywellBoard.Views.Values) NetHub.Live.SendTo(player, ToState(view));
    }

    internal static void ReceiveIntent(INetworkPlayer sender, SkywellIntent message)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule("vanguard") || instance == null ||
            message.Protocol != ProtocolVersion || sender == null || !sender.IsAuthenticated || !sender.IsConnected ||
            !sender.TryGetPlayer<Player>(out Player player) || player == null) return;
        bool valid = message.Action == Toggle || message.Action == FuelReport ||
            (message.Action == OrderAction && message.Value <= (byte)PitOrder.Munitions && message.Station <= 33);
        if (!valid) return;
        Aircraft aircraft = player.Aircraft;
        if (aircraft == null || aircraft.disabled || aircraft.Owner != sender || aircraft.Player != player ||
            player.HQ != aircraft.NetworkHQ) return;

        if (!instance.throttle.Allow(((ulong)aircraft.persistentID.Id << 8) | message.Action, Time.unscaledTime,
                message.Action == OrderAction ? OrderInterval : IntentInterval)) return;
        if (message.Action == OrderAction) SkywellService.SetPrefs(aircraft, (PitOrder)message.Value, message.Station - 1);
        else if (message.Action == FuelReport) SkywellService.ReportFuel(aircraft, message.Value / 255f);
        else SkywellService.Toggle(aircraft);
    }

    internal static void ReceiveState(INetworkPlayer _, SkywellState message)
    {
        if (!MissionProfile.AllowsModule("vanguard") || message.Protocol != ProtocolVersion || GameAccess.IsServer()) return;
        var view = new SkywellView
        {
            Tanker = message.Tanker,
            State = message.State <= (byte)TenderState.Stowing ? (TenderState)message.State : TenderState.Stowed,
            Receiver = message.Receiver,
            FuelKg = message.FuelKg,
            Rounds = (byte)Math.Min((int)message.Rounds, SkywellMagazine.Rounds),
            Order = message.Order <= (byte)PitOrder.Munitions ? (PitOrder)message.Order : PitOrder.Both,
            Job = message.Job <= (byte)PitJobKind.Cassette ? (PitJobKind)message.Job : PitJobKind.None,
            JobStation = message.JobStation,
            JobIndex = message.JobIndex,
            JobCount = message.JobCount,
            JobTenths = message.JobTenths,
            StateTenths = message.StateTenths,
            WorkTenths = message.WorkTenths,
            Flags = message.Flags,
            PitTenths = message.PitTenths,
            FuelGiven = message.FuelGiven,
            FuelWant = message.FuelWant,
            Released = message.Released,
            ReleaseKind = message.ReleaseKind,
            Cooldown = message.Cooldown,
            At = Time.timeSinceLevelLoad,
        };
        SkywellBoard.Views[message.Tanker] = view;
        SkywellFuel.OwnerSync(view);
    }

    private void OnDestroy()
    {
        ResetForScene();
        if (instance == this)
        {
            instance = null;
            SkywellBoard.Changed = null;
        }
    }
}

/// <summary>
/// Network messages of the RG-12 Lance railgun: charge, release and cancel requests, then the shot, heat and beam effects
/// for everyone, and the warning that a charged one is aimed at you.
/// </summary>
internal sealed class LanceNet : MonoBehaviour, ISceneService
{
    internal const byte ProtocolVersion = 2;
    internal const byte IntentCharge = 0, IntentRelease = 1, IntentCancel = 2;
    internal const byte FxCharge = 0, FxShot = 1, FxBeam = 2, FxCancel = 3;
    private const float ReleaseInterval = 0.8f, ChargeInterval = 0.2f, CueInterval = 5f, MaxBeamRange = 6000f;

    private static LanceNet instance;
    private readonly SenderThrottle throttle = new SenderThrottle();
    private static float nextCue;

    private void Awake() => instance = this;
    private void OnDestroy()
    {
        ResetForScene();
        if (instance == this) instance = null;
    }

    internal static void WriteIntent(NetworkWriter w, LanceIntent v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Station);
        w.WriteByte(v.Kind);
        w.WriteByte(v.Level);
        w.WriteByte(v.Count);
    }

    internal static LanceIntent ReadIntent(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion ? new LanceIntent { Protocol = protocol }
            : new LanceIntent { Protocol = protocol, Station = r.ReadByte(), Kind = r.ReadByte(), Level = r.ReadByte(), Count = r.ReadByte() };
    }

    internal static void WriteFx(NetworkWriter w, LanceFx v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.ShooterId);
        w.WriteByte(v.Station);
        w.WriteByte(v.Kind);
        w.WriteByte(v.Level);
        w.WriteByte(v.Heat);
        w.WriteByte(v.Hits);
        if (v.Kind != FxBeam) return;
        w.WriteSingle(v.Ax); w.WriteSingle(v.Ay); w.WriteSingle(v.Az);
        w.WriteSingle(v.Bx); w.WriteSingle(v.By); w.WriteSingle(v.Bz);
    }

    internal static LanceFx ReadFx(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new LanceFx { Protocol = protocol };
        var fx = new LanceFx
        {
            Protocol = protocol, ShooterId = r.ReadPackedUInt32(), Station = r.ReadByte(), Kind = r.ReadByte(),
            Level = r.ReadByte(), Heat = r.ReadByte(), Hits = r.ReadByte(),
        };
        if (fx.Kind != FxBeam) return fx;
        fx.Ax = r.ReadSingle(); fx.Ay = r.ReadSingle(); fx.Az = r.ReadSingle();
        fx.Bx = r.ReadSingle(); fx.By = r.ReadSingle(); fx.Bz = r.ReadSingle();
        return fx;
    }

    public void ResetForScene()
    {
        throttle.Clear();
        nextCue = 0f;
    }

    internal static void EvictAircraft(uint aircraftId)
    {
        if (instance != null && aircraftId != 0u)
            instance.throttle.RemovePrefix(aircraftId, 10);
    }

    private void Update()
    {
        if (GameAccess.NetworkManagerOrNull != null) throttle.Prune(Time.unscaledTime);
    }

    private static byte Level(float value01) => (byte)Mathf.Clamp(Mathf.RoundToInt(value01 * 255f), 0, 255);
    private static byte HeatByte(float heat) => Level(heat / 1.5f);
    private static float FromLevel(byte level) => level / 255f;
    private static float FromHeat(byte heat) => heat / 255f * 1.5f;

    public static void SendCharge(LancePod pod, float charge01)
    {
        if (GameAccess.IsServer())
            Broadcast(new LanceFx { Kind = FxCharge, ShooterId = pod.Aircraft.persistentID.Id, Station = pod.Station.Number, Level = Level(charge01), Heat = HeatByte(pod.Heat) });
        else SendIntent(pod, IntentCharge, charge01);
    }

    public static void SendRelease(LancePod pod, float requested01, int count) => SendIntent(pod, IntentRelease, requested01, count);

    public static void SendCancel(LancePod pod)
    {
        if (pod.Station == null) return;
        if (GameAccess.IsServer())
            Broadcast(new LanceFx { Kind = FxCancel, ShooterId = pod.Aircraft.persistentID.Id, Station = pod.Station.Number });
        else SendIntent(pod, IntentCancel, 0f);
    }

    private static void SendIntent(LancePod pod, byte kind, float level01, int count = 1)
    {
        if (NetHub.Live != null) NetHub.Live.SendToServer(new LanceIntent
        {
            Protocol = ProtocolVersion, Station = pod.Station.Number, Kind = kind, Level = Level(level01), Count = (byte)Mathf.Clamp(count, 1, 255),
        });
    }

    public static void ServerShot(LancePod pod, float power01) =>
        Broadcast(new LanceFx { Kind = FxShot, ShooterId = pod.Aircraft.persistentID.Id, Station = pod.Station.Number, Level = Level(power01), Heat = HeatByte(pod.Heat) });

    public static void ServerBeam(PersistentID shooter, Vector3 from, Vector3 to, int hits)
    {
        GlobalPosition a = from.ToGlobalPosition(), b = to.ToGlobalPosition();
        Broadcast(new LanceFx
        {
            Kind = FxBeam, ShooterId = shooter.Id, Hits = (byte)Mathf.Min(hits, 255),
            Ax = a.x, Ay = a.y, Az = a.z, Bx = b.x, By = b.y, Bz = b.z,
        });
    }

    private static void Broadcast(LanceFx fx)
    {
        if (!GameAccess.IsServer()) return;
        fx.Protocol = ProtocolVersion;
        if (NetHub.Live != null) NetHub.Live.Broadcast(fx, excludeLocalPlayer: true);
        Apply(fx);
    }

    internal static void ReceiveIntent(INetworkPlayer sender, LanceIntent intent)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule("vanguard") || instance == null ||
            intent.Protocol != ProtocolVersion || intent.Kind > IntentCancel ||
            sender == null || !sender.IsAuthenticated || !sender.IsConnected ||
            !sender.TryGetPlayer<Player>(out Player player) || player == null) return;
        Aircraft aircraft = player.Aircraft;
        if (aircraft == null || aircraft.disabled || aircraft.Owner != sender || aircraft.Player != player ||
            player.HQ != aircraft.NetworkHQ || intent.Station >= aircraft.weaponStations.Count) return;
        WeaponStation station = aircraft.weaponStations[intent.Station];
        int pods = LanceService.AttachedIn(station);
        if (pods == 0) return;
        float interval = intent.Kind == IntentRelease ? ReleaseInterval : ChargeInterval;
        if (!instance.throttle.Allow(((ulong)aircraft.persistentID.Id << 10) | ((ulong)intent.Station << 2) | intent.Kind, Time.unscaledTime, interval)) return;
        uint id = aircraft.persistentID.Id;
        if (intent.Kind == IntentRelease)
        {
            if (station.Ammo <= 0) return;
            int count = Mathf.Clamp(intent.Count, 1, pods);
            if (LanceServer.Release(aircraft, intent.Station, station.Ammo, FromLevel(intent.Level), count, Time.time, out float power, out float heat))
                Broadcast(new LanceFx { Kind = FxShot, ShooterId = id, Station = intent.Station, Level = Level(power), Heat = HeatByte(heat) });
        }
        else if (intent.Kind == IntentCharge)
            Broadcast(new LanceFx { Kind = FxCharge, ShooterId = id, Station = intent.Station, Level = intent.Level, Heat = HeatByte(LanceServer.HeatOf(aircraft, intent.Station)) });
        else if (intent.Kind == IntentCancel)
            Broadcast(new LanceFx { Kind = FxCancel, ShooterId = id, Station = intent.Station });
    }

    internal static void ReceiveFx(INetworkPlayer _, LanceFx fx)
    {
        if (!MissionProfile.AllowsModule("vanguard") || fx.Protocol != ProtocolVersion || GameAccess.IsServer()) return;
        Apply(fx);
    }

    private static void Apply(LanceFx fx)
    {
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = fx.ShooterId }, out Unit unit) || !(unit is Aircraft aircraft) || aircraft.disabled) return;
        if (fx.Kind == FxBeam)
        {
            var a = new GlobalPosition(fx.Ax, fx.Ay, fx.Az);
            var b = new GlobalPosition(fx.Bx, fx.By, fx.Bz);
            if (!Finite(a) || !Finite(b) || FastMath.Distance(a, aircraft.GlobalPosition()) > MaxBeamRange) return;
            LanceFxPlayer.Beam(a, b);
            if (fx.Hits >= 2 && aircraft.Player != null && aircraft.LocalSim)
                LanceService.Notice(HudTone.Info, "THROUGH-SHOT  x" + fx.Hits);
            return;
        }
        List<LancePod> pods = LanceService.PodsIn(aircraft, fx.Station);
        if (pods.Count == 0 || aircraft.LocalSim) return;
        float now = Time.time;
        foreach (LancePod pod in pods)
        {
            pod.Heat = FromHeat(fx.Heat);
            if (fx.Kind == FxCharge)
            {
                pod.RemoteCharge = FromLevel(fx.Level);
                pod.RemoteAt = now;
            }
            else if (fx.Kind == FxShot)
            {
                pod.FxPower = FromLevel(fx.Level);
                pod.FxAt = now;
                pod.RemoteCharge = 0f;
            }
            else if (fx.Kind == FxCancel) pod.RemoteCharge = 0f;
        }
        if (fx.Kind == FxCharge) Cue(pods[0], aircraft, FromLevel(fx.Level), now);
    }

    private static bool Finite(GlobalPosition p) => float.IsFinite(p.x + p.y + p.z);

    private static void Cue(LancePod pod, Aircraft shooter, float charge, float now)
    {
        if (charge < 0.7f || now < nextCue || GameManager.IsHeadless || !GameManager.GetLocalAircraft(out Aircraft me) || me == shooter ||
            me.NetworkHQ == null || me.NetworkHQ == shooter.NetworkHQ || pod.Gun == null) return;
        Vector3 to = me.transform.position - pod.Gun.transform.position;
        if (to.sqrMagnitude > 3500f * 3500f || Vector3.Angle(pod.Gun.transform.forward, to) > 6f) return;
        nextCue = now + CueInterval;
        LanceService.Notice(HudTone.Warning, "RAILGUN CHARGED. AIMED AT YOU");
    }
}

/// <summary>
/// Sends each Remora and Manta drone's status from the host to clients and late joiners: phase, missiles and gun shots
/// fired, flares and jams, and whether the weapon bay is open.
/// </summary>
internal sealed class RemoraNet : MonoBehaviour, ISceneService
{
    internal const byte ProtocolVersion = 5;
    private const float ResendInterval = 2f;
    private static RemoraNet instance;
    private float nextResend;

    private void Awake()
    {
        instance = this;
        RemoraBoard.Changed = Broadcast;
    }

    internal static void WriteState(NetworkWriter w, RemoraState v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Drone);
        w.WritePackedUInt32(v.Launcher);
        w.WriteByte(v.Fired);
        w.WriteByte(v.Phase);
        w.WriteByte(v.Flares);
        w.WriteByte(v.Jams);
        w.WriteByte(v.Shots);
        w.WriteBoolean(v.BayOpen);
    }

    internal static RemoraState ReadState(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new RemoraState { Protocol = protocol };
        return new RemoraState
        {
            Protocol = protocol, Drone = r.ReadPackedUInt32(), Launcher = r.ReadPackedUInt32(),
            Fired = r.ReadByte(), Phase = r.ReadByte(), Flares = r.ReadByte(), Jams = r.ReadByte(), Shots = r.ReadByte(),
            BayOpen = r.ReadBoolean(),
        };
    }

    public void ResetForScene()
    {
        RemoraBoard.Views.Clear();
        nextResend = 0f;
    }

    private void Update()
    {
        if (Time.unscaledTime >= nextResend && MissionProfile.AllowsModule("vanguard") && GameAccess.IsServer())
        {
            nextResend = Time.unscaledTime + ResendInterval;
            foreach (RemoraView view in RemoraBoard.Views.Values) Broadcast(view);
        }
    }

    private static RemoraState ToState(RemoraView view) => new RemoraState
    {
        Protocol = ProtocolVersion, Drone = view.Drone, Launcher = view.Launcher,
        Fired = view.Fired, Phase = (byte)view.Phase, Flares = view.Flares, Jams = view.Jams, Shots = view.Shots,
        BayOpen = view.BayOpen,
    };

    private static void Broadcast(RemoraView view)
    {
        if (MissionProfile.AllowsModule("vanguard") && NetHub.Live != null)
            NetHub.Live.Broadcast(ToState(view), excludeLocalPlayer: true);
    }

    internal static void OnClientAuthenticated(INetworkPlayer player)
    {
        if (!MissionProfile.AllowsModule("vanguard") || NetHub.Live == null) return;
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = manager != null ? manager.Server : null;
        if (server == null || !server.Active || player == null || player == server.LocalPlayer ||
            !player.IsAuthenticated || !player.IsConnected) return;
        if (instance != null) instance.nextResend = Mathf.Min(instance.nextResend, Time.unscaledTime + 1.5f);
        foreach (RemoraView view in RemoraBoard.Views.Values) NetHub.Live.SendTo(player, ToState(view));
    }

    internal static void Receive(INetworkPlayer _, RemoraState state)
    {
        if (!MissionProfile.AllowsModule("vanguard") || state.Protocol != ProtocolVersion || GameAccess.IsServer() ||
            state.Phase > (byte)RemoraPhase.Ram ||
            state.Flares > MantaRules.FlareBursts || state.Jams > RemoraArcher.JamBursts) return;
        RemoraBoard.Views[state.Drone] = new RemoraView
        {
            Drone = state.Drone, Launcher = state.Launcher, Fired = state.Fired, Phase = (RemoraPhase)state.Phase,
            Flares = state.Flares,
            Jams = state.Jams,
            Shots = state.Shots,
            BayOpen = state.BayOpen,
        };
    }

    private void OnDestroy()
    {
        if (instance != this) return;
        ResetForScene();
        instance = null;
        if (RemoraBoard.Changed == (Action<RemoraView>)Broadcast) RemoraBoard.Changed = null;
    }
}

/// <summary>
/// Sends SA-74 launches (nuclear or satellite), releases and fallout sites from the host to clients, repeated every few
/// seconds and to late joiners; launch aborts go out only once.
/// </summary>
internal sealed class Sa74Net : MonoBehaviour, ISceneService
{
    private const byte ProtocolVersion = 3;
    private const byte KindSite = 0, KindRelease = 1, KindLaunch = 2, KindAbort = 3;
    private static Sa74Net instance;
    private static uint dropId, dropEpoch;
    private static float droppedAt;
    private float nextSnapshot;

    private void Awake() => instance = this;
    private void OnDestroy()
    {
        ResetForScene();
        if (instance == this) instance = null;
    }

    internal static void WriteState(NetworkWriter w, Sa74State v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Kind);
        w.WriteByte(v.Mode);
        w.WriteByte(v.Burst);
        w.WritePackedUInt32(v.Epoch);
        w.WritePackedUInt32(v.Id);
        w.WritePackedUInt32(v.Owner);
        w.WriteVector3(v.Position);
        w.WriteVector3(v.LaunchPosition);
        w.WriteSingle(v.Age);
        w.WriteSingle(v.YieldKilotons);
        w.WriteSingle(v.BurstHeightM);
        w.WriteInt32(v.Events);
    }

    internal static Sa74State ReadState(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new Sa74State { Protocol = protocol };
        return new Sa74State
        {
            Protocol = protocol,
            Kind = r.ReadByte(),
            Mode = r.ReadByte(),
            Burst = r.ReadByte(),
            Epoch = r.ReadPackedUInt32(),
            Id = r.ReadPackedUInt32(),
            Owner = r.ReadPackedUInt32(),
            Position = r.ReadVector3(),
            LaunchPosition = r.ReadVector3(),
            Age = r.ReadSingle(),
            YieldKilotons = r.ReadSingle(),
            BurstHeightM = r.ReadSingle(),
            Events = r.ReadInt32()
        };
    }

    public void ResetForScene() { nextSnapshot = 0f; dropId = dropEpoch = 0; droppedAt = 0f; }

    private void Update()
    {
        if (Time.unscaledTime < nextSnapshot || !MissionProfile.AllowsModule("vanguard") || !GameAccess.IsServer()) return;
        nextSnapshot = Time.unscaledTime + 3f;
        if (dropEpoch != Sa74Fallout.Epoch) { dropId = 0; dropEpoch = Sa74Fallout.Epoch; }
        if (!Sa74Fallout.Active && Sa74IcbmService.ActiveCount == 0 && NetHub.Live != null)
            NetHub.Live.Broadcast(new Sa74State { Protocol = ProtocolVersion, Kind = KindSite, Epoch = Sa74Fallout.Epoch }, excludeLocalPlayer: true);
        for (int i = 0; i < Sa74Fallout.Sites.Count; i++) Broadcast(Sa74Fallout.Sites[i]);
        IReadOnlyList<Sa74IcbmFlight> flights = Sa74IcbmService.ActiveFlights;
        for (int i = 0; i < flights.Count; i++) BroadcastLaunch(flights[i]);
        IReadOnlyList<Sa74IcbmFlight> orbital = Sa74IcbmService.OrbitalFlights;
        for (int i = 0; i < orbital.Count; i++) BroadcastLaunch(orbital[i]);
        if (dropId != 0 && !Sa74Fallout.Active && Time.time - droppedAt < 180f) BroadcastRelease(dropEpoch, dropId, Mathf.Max(0f, Time.time - droppedAt));
    }

    internal static void OnClientAuthenticated(INetworkPlayer player)
    {
        if (!MissionProfile.AllowsModule("vanguard") || NetHub.Live == null) return;
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = manager != null ? manager.Server : null;
        if (server == null || !server.Active || player == null || player == server.LocalPlayer ||
            !player.IsAuthenticated || !player.IsConnected) return;
        if (instance != null) instance.nextSnapshot = Mathf.Min(instance.nextSnapshot, Time.unscaledTime + 1.5f);
        if (dropEpoch != Sa74Fallout.Epoch) { dropId = 0; dropEpoch = Sa74Fallout.Epoch; }
        if (!Sa74Fallout.Active && Sa74IcbmService.ActiveCount == 0)
            NetHub.Live.SendTo(player, new Sa74State { Protocol = ProtocolVersion, Kind = KindSite, Epoch = Sa74Fallout.Epoch });
        for (int i = 0; i < Sa74Fallout.Sites.Count; i++) NetHub.Live.SendTo(player, ToState(Sa74Fallout.Sites[i]));
        IReadOnlyList<Sa74IcbmFlight> flights = Sa74IcbmService.ActiveFlights;
        for (int i = 0; i < flights.Count; i++) NetHub.Live.SendTo(player, ToLaunchState(flights[i]));
        IReadOnlyList<Sa74IcbmFlight> orbital = Sa74IcbmService.OrbitalFlights;
        for (int i = 0; i < orbital.Count; i++) NetHub.Live.SendTo(player, ToLaunchState(orbital[i]));
        if (dropId != 0 && !Sa74Fallout.Active && Time.time - droppedAt < 180f)
            NetHub.Live.SendTo(player, ReleaseState(dropEpoch, dropId, Mathf.Max(0f, Time.time - droppedAt)));
    }

    internal static void Released()
    {
        if (!GameAccess.IsServer()) return;
        if (dropEpoch != Sa74Fallout.Epoch) { dropId = 0; dropEpoch = Sa74Fallout.Epoch; }
        droppedAt = Time.time;
        RadioAftermath.Release(dropEpoch, ++dropId, Time.time, 0f);
        BroadcastRelease(dropEpoch, dropId, 0f);
    }

    internal static void BroadcastRelease(uint epoch, uint id, float age)
    {
        if (!GameAccess.IsServer()) return;
        dropEpoch = epoch;
        dropId = id;
        droppedAt = Time.time - age;
        if (NetHub.Live != null) NetHub.Live.Broadcast(ReleaseState(epoch, id, age), excludeLocalPlayer: true);
    }

    private static Sa74State ReleaseState(uint epoch, uint id, float age) => new Sa74State
    {
        Protocol = ProtocolVersion, Kind = KindRelease, Epoch = epoch, Id = id, Age = age
    };

    internal static void BroadcastLaunch(Sa74IcbmFlight flight)
    {
        if (!GameAccess.IsServer() || flight == null || NetHub.Live == null) return;
        NetHub.Live.Broadcast(ToLaunchState(flight), excludeLocalPlayer: true);
    }

    internal static void BroadcastAbort(uint epoch, uint launchId)
    {
        if (!GameAccess.IsServer() || NetHub.Live == null) return;
        NetHub.Live.Broadcast(new Sa74State { Protocol = ProtocolVersion, Kind = KindAbort, Epoch = epoch, Id = launchId }, excludeLocalPlayer: true);
    }

    internal static void BroadcastEpochReset(uint epoch)
    {
        if (!GameAccess.IsServer() || NetHub.Live == null) return;
        NetHub.Live.Broadcast(new Sa74State { Protocol = ProtocolVersion, Kind = KindSite, Epoch = epoch, Id = 0u, Events = 0 }, excludeLocalPlayer: true);
    }

    private static Sa74State ToLaunchState(Sa74IcbmFlight flight) => new Sa74State
    {
        Protocol = ProtocolVersion,
        Kind = KindLaunch,
        Mode = (byte)flight.Mode,
        Burst = (byte)flight.Burst,
        Epoch = flight.Epoch,
        Id = flight.LaunchId,
        Owner = flight.FactionSide,
        Position = flight.TargetPos.AsVector3(),
        LaunchPosition = flight.LaunchPos.AsVector3(),
        Age = Mathf.Max(0f, Time.time - flight.StartedAt),
        YieldKilotons = flight.YieldKt,
        BurstHeightM = flight.BurstHeightM
    };

    private static Sa74State ToState(Sa74Fallout.Site site) => new Sa74State
    {
        Protocol = ProtocolVersion,
        Kind = KindSite,
        Epoch = Sa74Fallout.Epoch,
        Id = site.Id,
        Owner = site.Owner,
        Position = site.Position.AsVector3(),
        Age = Mathf.Max(0f, Time.time - site.Started),
        YieldKilotons = site.YieldKilotons,
        BurstHeightM = site.BurstHeightM,
        Events = Sa74Fallout.Events
    };

    internal static void Broadcast(Sa74Fallout.Site site) { if (NetHub.Live != null) NetHub.Live.Broadcast(ToState(site), excludeLocalPlayer: true); }

    internal static void Receive(INetworkPlayer _, Sa74State state)
    {
        if (!MissionProfile.AllowsModule("vanguard") || GameAccess.IsServer() || state.Protocol != ProtocolVersion ||
            !float.IsFinite(state.Age) || state.Age < 0f || state.Age > 864000f) return;
        if (state.Kind == KindRelease)
        {
            if (state.Epoch != Sa74Fallout.Epoch) Sa74Fallout.ReceiveReset(state.Epoch);
            RadioAftermath.Release(state.Epoch, state.Id, Time.time, state.Age);
            return;
        }
        if (state.Kind == KindAbort)
        {
            Sa74IcbmService.ReceiveAbort(state.Epoch, state.Id);
            return;
        }
        if (state.Kind == KindLaunch && state.Mode == (byte)Sa74LaunchMode.Orbital)
        {
            // SA-74K satellite launch: no warhead, so no yield or burst to check.
            if (!Sa74Fallout.Finite(state.Position) || !Sa74Fallout.Finite(state.LaunchPosition)) return;
            Sa74IcbmService.ReceiveOrbitalLaunch(state.Id, (byte)Mathf.Clamp((int)state.Owner, 0, 255),
                new GlobalPosition(state.LaunchPosition), new GlobalPosition(state.Position), state.Age);
            return;
        }
        if (state.Kind == KindLaunch)
        {
            if (state.Mode > (byte)Sa74LaunchMode.Instant || state.Burst > (byte)Sa74BurstMode.Surface ||
                !float.IsFinite(state.YieldKilotons) || state.YieldKilotons <= 0f || state.YieldKilotons > 500000f ||
                !float.IsFinite(state.BurstHeightM) || state.BurstHeightM < 0f || state.BurstHeightM > 100000f ||
                !Sa74Fallout.Finite(state.Position) || !Sa74Fallout.Finite(state.LaunchPosition)) return;
            Sa74IcbmService.ReceiveLaunch(
                state.Epoch, state.Id, (byte)Mathf.Clamp((int)state.Owner, 0, 255),
                (Sa74LaunchMode)state.Mode, (Sa74BurstMode)state.Burst,
                state.YieldKilotons, state.BurstHeightM,
                new GlobalPosition(state.LaunchPosition), new GlobalPosition(state.Position), state.Age);
            return;
        }
        if (state.Kind != KindSite) return;
        if (state.Id == 0 && state.Events == 0)
        {
            Sa74Fallout.ReceiveReset(state.Epoch);
            Sa74IcbmService.ReceiveAbortAll(state.Epoch);
            return;
        }
        if (state.Events < 1 || !Sa74Fallout.Finite(state.Position) ||
            !float.IsFinite(state.YieldKilotons) || state.YieldKilotons <= 0f || state.YieldKilotons > 500000f ||
            !float.IsFinite(state.BurstHeightM) || state.BurstHeightM < 0f || state.BurstHeightM > 100000f) return;
        Sa74Fallout.Receive(state.Epoch, state.Id, state.Position, state.Age, state.Owner, state.Events, state.YieldKilotons, state.BurstHeightM);
    }
}
