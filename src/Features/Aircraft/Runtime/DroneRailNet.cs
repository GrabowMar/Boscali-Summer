using BoscaliSummer.Features.Airframes.Domain;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

[NetworkMessage]
internal struct DroneRailOrder
{
    public byte Protocol;
    public uint Truck;
    public byte Action;
}

[NetworkMessage]
internal struct DroneLauncherSync
{
    public byte Protocol;
    public uint Truck;
    public byte Load, Left, Reload;    // reload in whole seconds
    public byte Launched, Slot;
    public ushort Age;                 // hundredths of a second into the launch, NoLaunch = none
    public uint Pilot;                 // the launching player's net id
}

// Orders to the DLV-2 trucks and what every peer must know of them. Also the binding the unit radial talks to.
internal sealed class DroneRailNet : ITickRunner, ISceneService, DroneRailState.IHandler
{
    private const byte ProtocolVersion = 1, LaunchAction = 0, LoadAction = 1;
    private const ushort NoLaunch = ushort.MaxValue;
    private const float OrderInterval = .4f, ResendInterval = 4f;
    private static readonly SenderThrottle Throttle = new SenderThrottle();
    private float nextResend;

    internal static void Register(ModuleContext ctx, int resetOrder = 87)
    {
        var runner = new DroneRailNet();
        ctx.BindState(() => DroneRailState.Bind(runner), DroneRailState.Unbind);
        ctx.AddNetMessage<DroneRailOrder>(WriteOrder, ReadOrder, onServer: ReceiveOrder);
        ctx.AddNetMessage<DroneLauncherSync>(WriteState, ReadState, onClient: ReceiveState);
        ctx.BindPeerAuth(OnClientAuthenticated, waitForSceneReady: true);
        ctx.BindPeerDisconnect(OnPeerDisconnected);
        ctx.OnTeardown(Throttle.Clear);
        ctx.AddRunner(runner, TickMask.Frame, NetRole.Server, GroundSpecs.Subsystem, resetOrder);
    }

    public void ResetForScene()
    {
        Throttle.Clear();
        nextResend = 0f;
    }

    private static void OnPeerDisconnected(INetworkPlayer peer)
    {
        if (peer != null && peer.TryGetPlayer<Player>(out Player player) && player != null && player.Identity != null)
            Throttle.RemovePrefix(player.Identity.NetId, 8);
    }

    internal static void WriteOrder(NetworkWriter w, DroneRailOrder v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Truck);
        w.WriteByte(v.Action);
    }

    internal static DroneRailOrder ReadOrder(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion ? new DroneRailOrder { Protocol = protocol }
            : new DroneRailOrder { Protocol = protocol, Truck = r.ReadPackedUInt32(), Action = r.ReadByte() };
    }

    internal static void WriteState(NetworkWriter w, DroneLauncherSync v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Truck);
        w.WriteByte(v.Load);
        w.WriteByte(v.Left);
        w.WriteByte(v.Reload);
        w.WriteByte(v.Launched);
        w.WriteByte(v.Slot);
        w.WriteUInt16(v.Age);
        w.WritePackedUInt32(v.Pilot);
    }

    internal static DroneLauncherSync ReadState(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new DroneLauncherSync { Protocol = protocol };
        return new DroneLauncherSync
        {
            Protocol = protocol, Truck = r.ReadPackedUInt32(), Load = r.ReadByte(), Left = r.ReadByte(), Reload = r.ReadByte(),
            Launched = r.ReadByte(), Slot = r.ReadByte(), Age = r.ReadUInt16(), Pilot = r.ReadPackedUInt32(),
        };
    }

    // ---- the unit radial ----

    public bool IsLauncher(Unit unit) => GroundDlv2Launcher.Of(unit) != null;

    public string LaunchWord(Unit unit)
    {
        GroundDlv2Launcher truck = GroundDlv2Launcher.Of(unit);
        if (truck == null) return string.Empty;
        GameManager.GetLocalPlayer(out Player player);
        return truck.Block(player) ?? "READY";
    }

    public string LoadWord(Unit unit)
    {
        GroundDlv2Launcher truck = GroundDlv2Launcher.Of(unit);
        if (truck == null) return string.Empty;
        RailMagazine box = truck.Magazine;
        return DroneRail.Name(box.Load) + " " + box.Left + "/" + DroneRail.Rounds(box.Load);
    }

    public void Launch(Unit unit)
    {
        GroundDlv2Launcher truck = GroundDlv2Launcher.Of(unit);
        if (truck == null || !GameManager.GetLocalPlayer(out Player player) || player == null) return;
        string block = truck.Block(player);
        if (block != null) HudBus.Notice("drone-rail", HudTone.Caution, "NO LAUNCH", block);
        else Order(truck, player, LaunchAction);
    }

    public void NextLoad(Unit unit)
    {
        GroundDlv2Launcher truck = GroundDlv2Launcher.Of(unit);
        if (truck != null && GameManager.GetLocalPlayer(out Player player) && player != null) Order(truck, player, LoadAction);
    }

    private static void Order(GroundDlv2Launcher truck, Player player, byte action)
    {
        if (GameAccess.IsServer()) Obey(truck, player, action);
        else if (NetHub.Live != null)
            NetHub.Live.SendToServer(new DroneRailOrder { Protocol = ProtocolVersion, Truck = truck.Vehicle.persistentID.Id, Action = action });
    }

    private static void Obey(GroundDlv2Launcher truck, Player player, byte action)
    {
        // Only whoever drives the truck gives it orders.
        if (!UnitControlState.IsHeldBy(truck.Vehicle.persistentID, player)) return;
        bool done = action == LaunchAction ? truck.Launch(player) : action == LoadAction && truck.NextLoad();
        if (done) Broadcast(truck);
    }

    internal static void ReceiveOrder(INetworkPlayer sender, DroneRailOrder message)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule(GroundSpecs.Subsystem) || message.Protocol != ProtocolVersion ||
            message.Action > LoadAction || !NetChannels.TryResolveSender(sender, out Player player) || player.Identity == null)
            return;
        float now = Time.unscaledTime;
        Throttle.Prune(now);
        if (!Throttle.Allow(((ulong)player.Identity.NetId << 8) | message.Action, now, OrderInterval)) return;
        if (UnitRegistry.TryGetUnit(new PersistentID { Id = message.Truck }, out Unit unit) && GroundDlv2Launcher.Of(unit) is GroundDlv2Launcher truck)
            Obey(truck, player, message.Action);
    }

    internal static void ReceiveState(INetworkPlayer sender, DroneLauncherSync message)
    {
        if (GameAccess.IsServer() || !MissionProfile.AllowsModule(GroundSpecs.Subsystem) || !NetHub.IsCurrentServerPeer(sender) ||
            message.Protocol != ProtocolVersion || message.Load >= DroneRail.LoadCount || message.Launched >= DroneRail.LoadCount ||
            message.Slot >= DroneRail.Rounds((RailLoad)message.Launched) || message.Left > DroneRail.Rounds((RailLoad)message.Load) ||
            !UnitRegistry.TryGetUnit(new PersistentID { Id = message.Truck }, out Unit unit))
            return;
        GroundDlv2Launcher truck = GroundDlv2Launcher.Of(unit);
        if (truck == null) return;
        truck.Mirror((RailLoad)message.Load, message.Left, message.Reload, (RailLoad)message.Launched, message.Slot,
            message.Age == NoLaunch ? -1f : message.Age * .01f, message.Pilot);
    }

    private static DroneLauncherSync StateOf(GroundDlv2Launcher truck)
    {
        RailMagazine box = truck.Magazine;
        return new DroneLauncherSync
        {
            Protocol = ProtocolVersion,
            Truck = truck.Vehicle.persistentID.Id,
            Load = (byte)box.Load,
            Left = (byte)box.Left,
            Reload = (byte)Mathf.Clamp(Mathf.CeilToInt(box.ReadyAt - Time.time), 0, 255),
            Launched = (byte)truck.Aboard,
            Slot = (byte)truck.Slot,
            Age = truck.Launching ? (ushort)(truck.Age * 100f) : NoLaunch,
            Pilot = truck.PilotId,
        };
    }

    private static void Broadcast(GroundDlv2Launcher truck)
    {
        if (NetHub.Live != null) NetHub.Live.Broadcast(StateOf(truck), excludeLocalPlayer: true);
    }

    internal static void OnClientAuthenticated(INetworkPlayer player)
    {
        if (NetHub.Live == null || !GameAccess.IsServer() || player == null || player.IsHost || !player.IsAuthenticated || !player.IsConnected) return;
        foreach (GroundDlv2Launcher truck in GroundDlv2Launcher.All) NetHub.Live.SendTo(player, StateOf(truck));
    }

    public void Tick(float dt)
    {
        Throttle.Prune(Time.unscaledTime);
        if (GroundDlv2Launcher.All.Count == 0 || Time.unscaledTime < nextResend) return;
        nextResend = Time.unscaledTime + ResendInterval;
        foreach (GroundDlv2Launcher truck in GroundDlv2Launcher.All) Broadcast(truck);
    }
}
