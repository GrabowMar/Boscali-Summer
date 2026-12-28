using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using Mirage.Serialization;

namespace BoscaliSummer.Features.Airframes.Runtime;

[NetworkMessage]
internal struct Hx42Intent
{
    public byte Protocol;
    public byte Action;
    public byte Value;
}

[NetworkMessage]
internal struct Hx42State
{
    public byte Protocol;
    public uint Aircraft;
    public byte HerbstOverride;
    public byte Livery;
}

/// <summary>
/// Network messages of the HX-42 Lingfeng: the pilot asks for the Herbst override or a livery change, and the host applies
/// it and tells everyone, late joiners included.
/// </summary>
internal static class Hx42Net
{
    internal const byte ProtocolVersion = 1;
    internal const byte HerbstAction = 0;
    internal const byte LiveryAction = 1;

    private const float IntentInterval = 0.15f;

    private sealed class CoilgunSceneCleaner : ISceneService
    {
        public void ResetForScene() => Hx42CoilgunGuidance.ClearTrackedBullets();
    }

    private static readonly AircraftSystemNet<Hx42Propulsion, Hx42Intent, Hx42State> Channel =
        new AircraftSystemNet<Hx42Propulsion, Hx42Intent, Hx42State>(
            Hx42Template.Subsystem,
            ProtocolVersion,
            Hx42Propulsion.Active,
            prop => prop.Owner,
            Hx42Template.Is,
            ActionInterval,
            (protocol, action, value) => new Hx42Intent { Protocol = protocol, Action = action, Value = value },
            UnpackIntent,
            BuildState,
            UnpackStateHeader,
            ApplyServerIntent,
            ApplyClientState);

    internal static void Register(ModuleContext ctx, int resetOrder = 84)
    {
        ctx.AddNetMessage<Hx42Intent>(WriteIntent, ReadIntent, onServer: ReceiveIntent);
        ctx.AddNetMessage<Hx42State>(WriteState, ReadState, onClient: ReceiveState);
        Channel.BindLifecycle(ctx, resetOrder);
        ctx.AddRunner(new CoilgunSceneCleaner(), TickMask.None, NetRole.Any, Hx42Template.Subsystem, resetOrder);
        ctx.OnTeardown(ResetStatic);
    }

    internal static bool ValidLivery(byte value) => value <= (byte)Hx42LiveryKind.HalyardPrimer;

    internal static void ResetStatic()
    {
        Channel.ResetStatic();
        Hx42Propulsion.Jets.Clear();
        Hx42CoilgunGuidance.ClearTrackedBullets();
    }

    internal static void WriteIntent(NetworkWriter w, Hx42Intent v) =>
        AircraftSystemNet.WriteByteIntent(w, v.Protocol, v.Action, v.Value);

    internal static Hx42Intent ReadIntent(NetworkReader r) =>
        AircraftSystemNet.ReadByteIntent(
            r,
            ProtocolVersion,
            p => new Hx42Intent { Protocol = p },
            (p, a, v) => new Hx42Intent { Protocol = p, Action = a, Value = v });

    internal static void WriteState(NetworkWriter w, Hx42State v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Aircraft);
        w.WriteByte(v.HerbstOverride);
        w.WriteByte(v.Livery);
    }

    internal static Hx42State ReadState(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new Hx42State { Protocol = protocol };
        return new Hx42State
        {
            Protocol = protocol,
            Aircraft = r.ReadPackedUInt32(),
            HerbstOverride = r.ReadByte(),
            Livery = r.ReadByte(),
        };
    }

    internal static void SendIntent(Aircraft aircraft, byte action, byte value) =>
        Channel.SendIntent(aircraft, action, value);

    internal static void Broadcast(Aircraft aircraft) =>
        Channel.Broadcast(aircraft);

    internal static void OnClientAuthenticated(INetworkPlayer player) =>
        Channel.OnClientAuthenticated(player);

    internal static void ReceiveIntent(INetworkPlayer sender, Hx42Intent message) =>
        Channel.ReceiveIntent(sender, message);

    internal static void ReceiveState(INetworkPlayer sender, Hx42State message) =>
        Channel.ReceiveState(sender, message);

    private static float ActionInterval(byte action, byte value) =>
        action == HerbstAction && value <= 1 ? 0.05f :
        action == LiveryAction && ValidLivery(value) ? IntentInterval :
        -1f;

    private static void UnpackIntent(Hx42Intent msg, out byte protocol, out byte action, out byte value)
    {
        protocol = msg.Protocol;
        action = msg.Action;
        value = msg.Value;
    }

    private static void UnpackStateHeader(Hx42State msg, out byte protocol, out uint aircraftId)
    {
        protocol = msg.Protocol;
        aircraftId = msg.Aircraft;
    }

    private static void ApplyServerIntent(Aircraft aircraft, byte action, byte value)
    {
        if (action == HerbstAction)
        {
            if (aircraft.TryGetComponent(out Hx42Propulsion prop) && prop != null)
            {
                prop.ApplyAuthoritativeHerbst(value == 1);
                Broadcast(aircraft);
            }
        }
        else if (action == LiveryAction && ValidLivery(value))
        {
            if (aircraft.TryGetComponent(out Hx42LiverySwapper liv) && liv != null)
            {
                liv.Apply((Hx42LiveryKind)value);
                Broadcast(aircraft);
            }
        }
    }

    private static bool BuildState(Aircraft aircraft, out Hx42State state)
    {
        state = default;
        if (aircraft == null || !aircraft.persistentID.IsValid) return false;
        Hx42Propulsion prop = aircraft.GetComponent<Hx42Propulsion>();
        if (prop == null) return false;
        Hx42LiverySwapper liv = aircraft.GetComponent<Hx42LiverySwapper>();
        state = new Hx42State
        {
            Protocol = ProtocolVersion,
            Aircraft = aircraft.persistentID.Id,
            HerbstOverride = (byte)(prop.HerbstOverrideRequested ? 1 : 0),
            Livery = (byte)(liv != null ? liv.Current : Hx42LiveryKind.HanhaiPearl),
        };
        return true;
    }

    private static void ApplyClientState(Aircraft aircraft, Hx42State message)
    {
        if (message.HerbstOverride <= 1 && !GameManager.IsLocalAircraft(aircraft) &&
            aircraft.TryGetComponent(out Hx42Propulsion prop) && prop != null)
            prop.ApplyRemoteHerbst(message.HerbstOverride == 1);
        if (ValidLivery(message.Livery) && aircraft.TryGetComponent(out Hx42LiverySwapper liv) && liv != null)
            liv.Apply((Hx42LiveryKind)message.Livery);
    }
}
