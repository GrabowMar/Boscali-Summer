using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Airframes.Domain;
using Mirage;
using Mirage.Serialization;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

[NetworkMessage]
internal struct TrainWaySync
{
    public byte Protocol;
    public uint Train;
    public Vec3[] Places; // in the world, from the front bogie on backwards
}

// Every few seconds the host tells which way each AT-86 has come. Whoever saw it come knows already; a player who joined since
// would see its cars in a straight line behind the first one.
internal sealed class TrainNet : ITickRunner
{
    private const byte ProtocolVersion = 2;
    private const float ResendInterval = 4f, PerMetre = 100f;

    private static readonly Vec3[] Places = new Vec3[TrainWay.TailPlaces];
    private float nextResend;

    internal static void Register(ModuleContext ctx)
    {
        ctx.AddNetMessage<TrainWaySync>(Write, Read, onClient: Receive);
        ctx.AddRunner(new TrainNet(), TickMask.Frame, NetRole.Server, GroundSpecs.Subsystem);
    }

    // The first place in full, the others in centimetres from it.
    internal static void Write(NetworkWriter w, TrainWaySync v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Train);
        Vec3 first = v.Places[0];
        w.WriteSingle(first.X);
        w.WriteSingle(first.Y);
        w.WriteSingle(first.Z);
        for (int i = 1; i < TrainWay.TailPlaces; i++)
        {
            Vec3 on = v.Places[i] - first;
            WriteShort(w, on.X);
            WriteShort(w, on.Y);
            WriteShort(w, on.Z);
        }
    }

    internal static TrainWaySync Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new TrainWaySync { Protocol = protocol };
        uint train = r.ReadPackedUInt32();
        var first = new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        if (!float.IsFinite(first.X) || !float.IsFinite(first.Y) || !float.IsFinite(first.Z))
            return new TrainWaySync { Protocol = 0 };
        var places = new Vec3[TrainWay.TailPlaces];
        places[0] = first;
        for (int i = 1; i < TrainWay.TailPlaces; i++) places[i] = first + new Vec3(ReadShort(r), ReadShort(r), ReadShort(r));
        return new TrainWaySync { Protocol = protocol, Train = train, Places = places };
    }

    private static void WriteShort(NetworkWriter w, float metres) =>
        w.WriteUInt16(unchecked((ushort)(short)Mathf.Clamp(Mathf.RoundToInt(metres * PerMetre), short.MinValue, short.MaxValue)));

    private static float ReadShort(NetworkReader r) => unchecked((short)r.ReadUInt16()) / PerMetre;

    private static void Receive(INetworkPlayer sender, TrainWaySync message)
    {
        if (GameAccess.IsServer() || !MissionProfile.AllowsModule(GroundSpecs.Subsystem) ||
            sender == null || !NetHub.IsCurrentServerPeer(sender) || message.Protocol != ProtocolVersion || message.Places == null) return;
        foreach (GroundTrain train in GroundTrain.All)
            if (train.Id == message.Train)
            {
                train.HearWay(message.Places);
                return;
            }
    }

    public void Tick(float dt)
    {
        if (GroundTrain.All.Count == 0 || Time.unscaledTime < nextResend || NetHub.Live == null) return;
        nextResend = Time.unscaledTime + ResendInterval;
        foreach (GroundTrain train in GroundTrain.All)
            if (train.TellWay(Places))
                NetHub.Live.Broadcast(new TrainWaySync { Protocol = ProtocolVersion, Train = train.Id, Places = Places }, excludeLocalPlayer: true);
    }
}
