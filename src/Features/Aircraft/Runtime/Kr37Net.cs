using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using Mirage.Serialization;

namespace BoscaliSummer.Features.Airframes.Runtime;

[NetworkMessage]
internal struct Kr37Intent
{
    public byte Protocol;
    public byte Action;
    public byte Value;
}

[NetworkMessage]
internal struct Kr37State
{
    public byte Protocol;
    public uint Aircraft;
    public byte WingFolded;
    public byte Livery;
}

/// <summary>
/// Network messages of the KR-37 Rosomakha: the pilot asks to fold the wings or change livery, and the host applies it and
/// tells everyone, late joiners included.
/// </summary>
internal static class Kr37Net
{
    internal const byte ProtocolVersion = 1;
    internal const byte FoldAction = 0;
    internal const byte LiveryAction = 1;

    private const float IntentInterval = 0.25f;

    internal static readonly List<Kr37Propulsion> Active = new List<Kr37Propulsion>();

    private static readonly AircraftSystemNet<Kr37Propulsion, Kr37Intent, Kr37State> Channel =
        new AircraftSystemNet<Kr37Propulsion, Kr37Intent, Kr37State>(
            Kr37Template.Subsystem,
            ProtocolVersion,
            Active,
            prop => prop.Owner,
            Kr37Template.Is,
            ActionInterval,
            (protocol, action, value) => new Kr37Intent { Protocol = protocol, Action = action, Value = value },
            UnpackIntent,
            BuildState,
            UnpackStateHeader,
            ApplyServerIntent,
            ApplyClientState);

    internal static void Register(ModuleContext ctx, int resetOrder = 82)
    {
        ctx.AddNetMessage<Kr37Intent>(WriteIntent, ReadIntent, onServer: ReceiveIntent);
        ctx.AddNetMessage<Kr37State>(WriteState, ReadState, onClient: ReceiveState);
        Channel.BindLifecycle(ctx, resetOrder);
        ctx.OnTeardown(ResetStatic);
    }

    internal static bool ValidLivery(byte value) => value <= (byte)Kr37LiveryKind.PalaMatteBlack;

    internal static void ResetStatic()
    {
        Channel.ResetStatic();
        Kr37Propulsion.Jets.Clear();
        Kr37Propulsion.Swivels.Clear();
    }

    internal static void WriteIntent(NetworkWriter w, Kr37Intent v) =>
        AircraftSystemNet.WriteByteIntent(w, v.Protocol, v.Action, v.Value);

    internal static Kr37Intent ReadIntent(NetworkReader r) =>
        AircraftSystemNet.ReadByteIntent(
            r,
            ProtocolVersion,
            p => new Kr37Intent { Protocol = p },
            (p, a, v) => new Kr37Intent { Protocol = p, Action = a, Value = v });

    internal static void WriteState(NetworkWriter w, Kr37State v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Aircraft);
        w.WriteByte(v.WingFolded);
        w.WriteByte(v.Livery);
    }

    internal static Kr37State ReadState(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new Kr37State { Protocol = protocol };
        return new Kr37State
        {
            Protocol = protocol,
            Aircraft = r.ReadPackedUInt32(),
            WingFolded = r.ReadByte(),
            Livery = r.ReadByte(),
        };
    }

    internal static void SendIntent(Aircraft aircraft, byte action, byte value) =>
        Channel.SendIntent(aircraft, action, value);

    internal static void Broadcast(Aircraft aircraft) =>
        Channel.Broadcast(aircraft);

    internal static void OnClientAuthenticated(INetworkPlayer player) =>
        Channel.OnClientAuthenticated(player);

    internal static void ReceiveIntent(INetworkPlayer sender, Kr37Intent message) =>
        Channel.ReceiveIntent(sender, message);

    internal static void ReceiveState(INetworkPlayer sender, Kr37State message) =>
        Channel.ReceiveState(sender, message);

    private static float ActionInterval(byte action, byte value) =>
        (action == FoldAction && value <= 1) || (action == LiveryAction && ValidLivery(value))
            ? IntentInterval
            : -1f;

    private static void UnpackIntent(Kr37Intent msg, out byte protocol, out byte action, out byte value)
    {
        protocol = msg.Protocol;
        action = msg.Action;
        value = msg.Value;
    }

    private static void UnpackStateHeader(Kr37State msg, out byte protocol, out uint aircraftId)
    {
        protocol = msg.Protocol;
        aircraftId = msg.Aircraft;
    }

    private static void ApplyServerIntent(Aircraft aircraft, byte action, byte value)
    {
        if (action == FoldAction)
        {
            if (aircraft.TryGetComponent(out Kr37Propulsion prop) && prop != null)
            {
                prop.ApplyAuthoritativeWingFold(value == 1);
                Broadcast(aircraft);
            }
        }
        else if (action == LiveryAction && ValidLivery(value))
        {
            if (aircraft.TryGetComponent(out Kr37LiverySwapper liv) && liv != null)
            {
                liv.Apply((Kr37LiveryKind)value);
                Broadcast(aircraft);
            }
        }
    }

    private static bool BuildState(Aircraft aircraft, out Kr37State state)
    {
        state = default;
        if (aircraft == null || !aircraft.persistentID.IsValid) return false;
        Kr37Propulsion prop = aircraft.GetComponent<Kr37Propulsion>();
        if (prop == null) return false;
        Kr37LiverySwapper liv = aircraft.GetComponent<Kr37LiverySwapper>();
        state = new Kr37State
        {
            Protocol = ProtocolVersion,
            Aircraft = aircraft.persistentID.Id,
            WingFolded = (byte)(prop.WingFolded ? 1 : 0),
            Livery = (byte)(liv != null ? liv.Current : Kr37LiveryKind.BdfDigitalGrey),
        };
        return true;
    }

    private static void ApplyClientState(Aircraft aircraft, Kr37State message)
    {
        if (message.WingFolded <= 1 && aircraft.TryGetComponent(out Kr37Propulsion prop) && prop != null)
            prop.ApplyRemoteWingFold(message.WingFolded == 1);
        if (ValidLivery(message.Livery) && aircraft.TryGetComponent(out Kr37LiverySwapper liv) && liv != null)
            liv.Apply((Kr37LiveryKind)message.Livery);
    }
}
