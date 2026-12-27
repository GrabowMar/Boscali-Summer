using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using Mirage;
using Mirage.Serialization;

namespace BoscaliSummer.Features.Airframes.Runtime;

[NetworkMessage]
internal struct Cb43Intent
{
    public byte Protocol;
    public byte Action;
    public byte Value;
}

[NetworkMessage]
internal struct Cb43State
{
    public byte Protocol;
    public uint Aircraft;
    public byte EngineMode;
    public byte Flags;
}

internal static class Cb43Net
{
    internal const byte ProtocolVersion = 1;
    internal const byte EngineModeAction = 0;
    internal const byte PreOpenBaysAction = 1;
    internal const byte RampHeldAction = 2;
    internal const byte DircmAction = 3;

    private const byte FlagPreOpenBays = 1 << 0;
    private const byte FlagRampHeld = 1 << 1;
    private const byte FlagDircmEnabled = 1 << 2;

    private const float IntentInterval = 0.20f;

    internal static readonly List<Cb43Systems> Active = new List<Cb43Systems>();

    private static readonly AircraftSystemNet<Cb43Systems, Cb43Intent, Cb43State> Channel =
        new AircraftSystemNet<Cb43Systems, Cb43Intent, Cb43State>(
            Cb43Domain.Subsystem,
            ProtocolVersion,
            Active,
            sys => sys.Owner,
            Cb43Template.Is,
            ActionInterval,
            (protocol, action, value) => new Cb43Intent { Protocol = protocol, Action = action, Value = value },
            UnpackIntent,
            BuildState,
            UnpackStateHeader,
            ApplyServerIntent,
            ApplyClientState);

    internal static void Register(ModuleContext ctx, int resetOrder = 85)
    {
        ctx.AddNetMessage<Cb43Intent>(WriteIntent, ReadIntent, onServer: ReceiveIntent);
        ctx.AddNetMessage<Cb43State>(WriteState, ReadState, onClient: ReceiveState);
        Channel.BindLifecycle(ctx, resetOrder);
    }

    internal static bool ValidEngineMode(byte value) => value <= (byte)Cb43EngineMode.SupersonicDash;

    internal static void ResetStatic() => Channel.ResetStatic();

    internal static void WriteIntent(NetworkWriter w, Cb43Intent v) =>
        AircraftSystemNet.WriteByteIntent(w, v.Protocol, v.Action, v.Value);

    internal static Cb43Intent ReadIntent(NetworkReader r) =>
        AircraftSystemNet.ReadByteIntent(
            r,
            ProtocolVersion,
            p => new Cb43Intent { Protocol = p },
            (p, a, v) => new Cb43Intent { Protocol = p, Action = a, Value = v });

    internal static void WriteState(NetworkWriter w, Cb43State v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Aircraft);
        w.WriteByte(v.EngineMode);
        w.WriteByte(v.Flags);
    }

    internal static Cb43State ReadState(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new Cb43State { Protocol = protocol };
        return new Cb43State
        {
            Protocol = protocol,
            Aircraft = r.ReadPackedUInt32(),
            EngineMode = r.ReadByte(),
            Flags = r.ReadByte(),
        };
    }

    internal static void SendIntent(Aircraft aircraft, byte action, byte value) =>
        Channel.SendIntent(aircraft, action, value);

    internal static void Broadcast(Aircraft aircraft) =>
        Channel.Broadcast(aircraft);

    internal static void OnClientAuthenticated(INetworkPlayer player) =>
        Channel.OnClientAuthenticated(player);

    internal static void ReceiveIntent(INetworkPlayer sender, Cb43Intent message) =>
        Channel.ReceiveIntent(sender, message);

    internal static void ReceiveState(INetworkPlayer sender, Cb43State message) =>
        Channel.ReceiveState(sender, message);

    private static float ActionInterval(byte action, byte value) =>
        (action == EngineModeAction && ValidEngineMode(value)) ||
        (action == PreOpenBaysAction && value <= 1) ||
        (action == RampHeldAction && value <= 1) ||
        (action == DircmAction && value <= 1)
            ? IntentInterval
            : -1f;

    private static void UnpackIntent(Cb43Intent msg, out byte protocol, out byte action, out byte value)
    {
        protocol = msg.Protocol;
        action = msg.Action;
        value = msg.Value;
    }

    private static void UnpackStateHeader(Cb43State msg, out byte protocol, out uint aircraftId)
    {
        protocol = msg.Protocol;
        aircraftId = msg.Aircraft;
    }

    private static void ApplyServerIntent(Aircraft aircraft, byte action, byte value)
    {
        if (aircraft == null || !aircraft.TryGetComponent(out Cb43Systems sys) || sys == null) return;

        if (action == EngineModeAction && ValidEngineMode(value))
            sys.ApplyAuthoritativeEngineMode((Cb43EngineMode)value);
        else if (action == PreOpenBaysAction && value <= 1)
            sys.ApplyAuthoritativePreOpenBays(value == 1);
        else if (action == RampHeldAction && value <= 1)
            sys.ApplyAuthoritativeRampHeld(value == 1);
        else if (action == DircmAction && value <= 1)
            sys.ApplyAuthoritativeDircm(value == 1);
        else
            return;

        Broadcast(aircraft);
    }

    private static bool BuildState(Aircraft aircraft, out Cb43State state)
    {
        state = default;
        if (aircraft == null || !aircraft.persistentID.IsValid) return false;
        Cb43Systems sys = aircraft.GetComponent<Cb43Systems>();
        if (sys == null) return false;

        byte flags = 0;
        if (sys.PreOpenBays) flags |= FlagPreOpenBays;
        if (sys.RampHeld) flags |= FlagRampHeld;
        if (sys.DircmEnabled) flags |= FlagDircmEnabled;

        state = new Cb43State
        {
            Protocol = ProtocolVersion,
            Aircraft = aircraft.persistentID.Id,
            EngineMode = (byte)sys.EngineMode,
            Flags = flags,
        };
        return true;
    }

    private static void ApplyClientState(Aircraft aircraft, Cb43State message)
    {
        if (!aircraft.TryGetComponent(out Cb43Systems sys) || sys == null) return;

        Cb43EngineMode mode = ValidEngineMode(message.EngineMode) ? (Cb43EngineMode)message.EngineMode : Cb43EngineMode.Auto;
        sys.ApplyRemoteState(
            mode,
            (message.Flags & FlagPreOpenBays) != 0,
            (message.Flags & FlagRampHeld) != 0,
            (message.Flags & FlagDircmEnabled) != 0);
    }
}
