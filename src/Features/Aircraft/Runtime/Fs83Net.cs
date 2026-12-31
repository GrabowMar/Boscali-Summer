using Mirage;
using Mirage.Serialization;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

[NetworkMessage]
internal struct Fs83Intent
{
    public byte Protocol;
    public byte Action;
    public byte Value;
}

[NetworkMessage]
internal struct Fs83State
{
    internal struct Drone
    {
        public uint Id;
        public byte Dock, Stage;
    }

    public byte Protocol;
    public uint Aircraft;
    public byte Aboard;   // one bit a dock
    public byte Missiles; // still on the drone there, two bits a dock
    public Drone[] Drones;
}

/// <summary>Where one drone stands against its fighter.</summary>
[NetworkMessage]
internal struct Fs83Pose
{
    public byte Protocol;
    public uint Aircraft, Drone;
    public Vector3 At;
    public Quaternion Turn;
}

/// <summary>
/// Network messages of the FS-83 Starling: the pilot's word to the drones, and from the host which are aboard, where the others are bound and
/// how those near the fighter stand against it.
/// </summary>
internal static class Fs83Net
{
    internal const byte ProtocolVersion = 1;
    private const byte DroneAction = 0;
    private const int MostDrones = 4;

    private static readonly AircraftSystemNet<Fs83Drones, Fs83Intent, Fs83State> Channel = new AircraftSystemNet<Fs83Drones, Fs83Intent, Fs83State>(
        Domain.Fs83Domain.Subsystem,
        ProtocolVersion,
        Fs83Drones.Active,
        drones => drones.Owner,
        aircraft => aircraft.TryGetComponent(out Fs83Drones _),
        (action, value) => action == DroneAction && value == 0 ? .25f : -1f,
        (protocol, action, value) => new Fs83Intent { Protocol = protocol, Action = action, Value = value },
        (Fs83Intent m, out byte protocol, out byte action, out byte value) => (protocol, action, value) = (m.Protocol, m.Action, m.Value),
        BuildState,
        (Fs83State m, out byte protocol, out uint aircraft) => (protocol, aircraft) = (m.Protocol, m.Aircraft),
        (aircraft, action, value) => { if (aircraft.TryGetComponent(out Fs83Drones drones)) drones.Obey(); },
        (aircraft, state) => { if (aircraft.TryGetComponent(out Fs83Drones drones)) drones.Apply(state); });

    internal static void Register(ModuleContext ctx, int resetOrder)
    {
        ctx.AddNetMessage<Fs83Intent>((w, m) => AircraftSystemNet.WriteByteIntent(w, m.Protocol, m.Action, m.Value),
            r => AircraftSystemNet.ReadByteIntent(r, ProtocolVersion, p => new Fs83Intent { Protocol = p }, (p, a, v) => new Fs83Intent { Protocol = p, Action = a, Value = v }),
            onServer: Channel.ReceiveIntent);
        ctx.AddNetMessage<Fs83State>(WriteState, ReadState, onClient: Channel.ReceiveState);
        ctx.AddNetMessage<Fs83Pose>(WritePose, ReadPose, onClient: ReceivePose);
        Channel.BindLifecycle(ctx, resetOrder);
    }

    internal static void SendIntent(Aircraft aircraft) => Channel.SendIntent(aircraft, DroneAction, 0);

    internal static void Broadcast(Aircraft aircraft) => Channel.Broadcast(aircraft);

    internal static void BroadcastPose(Aircraft aircraft, uint drone, Vector3 at, Quaternion turn)
    {
        NetHub hub = NetHub.Live;
        if (hub != null) hub.Broadcast(new Fs83Pose { Protocol = ProtocolVersion, Aircraft = aircraft.persistentID.Id, Drone = drone, At = at, Turn = turn });
    }

    private static bool BuildState(Aircraft aircraft, out Fs83State state)
    {
        state = default;
        if (aircraft == null || !aircraft.persistentID.IsValid || !aircraft.TryGetComponent(out Fs83Drones drones)) return false;
        state = drones.State();
        return true;
    }

    private static void ReceivePose(INetworkPlayer sender, Fs83Pose m)
    {
        if (m.Protocol != ProtocolVersion || sender != null && !NetHub.IsCurrentServerPeer(sender)) return;
        if (!(m.At.sqrMagnitude < 1e6f) || !(Mathf.Abs(Quaternion.Dot(m.Turn, m.Turn) - 1f) < .01f)) return; // also what is not a number
        if (AircraftSystemNet.TryResolveClientAircraft(m.Aircraft, out Aircraft aircraft) && aircraft.TryGetComponent(out Fs83Drones drones)) drones.Feed(m.Drone, m.At, m.Turn);
    }

    private static void WriteState(NetworkWriter w, Fs83State m)
    {
        w.WriteByte(m.Protocol);
        w.WritePackedUInt32(m.Aircraft);
        w.WriteByte(m.Aboard);
        w.WriteByte(m.Missiles);
        w.WriteByte((byte)m.Drones.Length);
        foreach (Fs83State.Drone d in m.Drones)
        {
            w.WritePackedUInt32(d.Id);
            w.WriteByte(d.Dock);
            w.WriteByte(d.Stage);
        }
    }

    // A state that makes no sense comes out with protocol 0 and is dropped.
    private static Fs83State ReadState(NetworkReader r)
    {
        if (r.ReadByte() != ProtocolVersion) return default;
        var m = new Fs83State { Protocol = ProtocolVersion, Aircraft = r.ReadPackedUInt32(), Aboard = r.ReadByte(), Missiles = r.ReadByte() };
        int count = r.ReadByte();
        if (count > MostDrones) return default;
        m.Drones = new Fs83State.Drone[count];
        for (int i = 0; i < count; i++)
        {
            m.Drones[i] = new Fs83State.Drone { Id = r.ReadPackedUInt32(), Dock = r.ReadByte(), Stage = r.ReadByte() };
            if (m.Drones[i].Dock >= MostDrones || m.Drones[i].Stage > (byte)Domain.DroneStage.Closing) return default;
        }
        return m;
    }

    private static void WritePose(NetworkWriter w, Fs83Pose m)
    {
        w.WriteByte(m.Protocol);
        w.WritePackedUInt32(m.Aircraft);
        w.WritePackedUInt32(m.Drone);
        w.WriteSingle(m.At.x); w.WriteSingle(m.At.y); w.WriteSingle(m.At.z);
        w.WriteSingle(m.Turn.x); w.WriteSingle(m.Turn.y); w.WriteSingle(m.Turn.z); w.WriteSingle(m.Turn.w);
    }

    private static Fs83Pose ReadPose(NetworkReader r)
    {
        if (r.ReadByte() != ProtocolVersion) return default;
        return new Fs83Pose
        {
            Protocol = ProtocolVersion, Aircraft = r.ReadPackedUInt32(), Drone = r.ReadPackedUInt32(),
            At = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
            Turn = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
        };
    }
}
