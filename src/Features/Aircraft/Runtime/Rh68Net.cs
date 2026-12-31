using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using Mirage.Serialization;

namespace BoscaliSummer.Features.Airframes.Runtime;

[NetworkMessage]
internal struct Rh68Intent
{
    public byte Protocol;
    public byte Action;
    public byte Value;
}

[NetworkMessage]
internal struct Rh68State
{
    public byte Protocol;
    public uint Aircraft;
    public byte EmconMode;
    public byte Flags;
    public byte Livery;
}

internal static class Rh68Net
{
    internal const byte ProtocolVersion = 2;
    // The other numbers, up to 8, belonged to the tiltrotor and stay unused.
    internal const byte EmconAction = 2;
    internal const byte TfrNoeAction = 4;
    internal const byte CcaLinkAction = 5;
    internal const byte LiveryAction = 7;

    private const float IntentInterval = 0.25f;

    internal static readonly List<Rh68Propulsion> Active = new List<Rh68Propulsion>();

    private static readonly AircraftSystemNet<Rh68Propulsion, Rh68Intent, Rh68State> Channel =
        new AircraftSystemNet<Rh68Propulsion, Rh68Intent, Rh68State>(
            Rh68Specs.Subsystem,
            ProtocolVersion,
            Active,
            prop => prop.Owner,
            Rh68Template.Is,
            ActionInterval,
            (protocol, action, value) => new Rh68Intent { Protocol = protocol, Action = action, Value = value },
            UnpackIntent,
            BuildState,
            UnpackStateHeader,
            Apply,
            ApplyClientState);

    internal static void Register(ModuleContext ctx, int resetOrder = 84)
    {
        ctx.AddNetMessage<Rh68Intent>(WriteIntent, ReadIntent, onServer: ReceiveIntent);
        ctx.AddNetMessage<Rh68State>(WriteState, ReadState, onClient: ReceiveState);
        Channel.BindLifecycle(ctx, resetOrder);
    }

    internal static void ResetStatic() => Channel.ResetStatic();

    internal static void WriteIntent(NetworkWriter w, Rh68Intent v) =>
        AircraftSystemNet.WriteByteIntent(w, v.Protocol, v.Action, v.Value);

    internal static Rh68Intent ReadIntent(NetworkReader r) =>
        AircraftSystemNet.ReadByteIntent(
            r,
            ProtocolVersion,
            p => new Rh68Intent { Protocol = p },
            (p, a, v) => new Rh68Intent { Protocol = p, Action = a, Value = v });

    internal static void WriteState(NetworkWriter w, Rh68State v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Aircraft);
        w.WriteByte(v.EmconMode);
        w.WriteByte(v.Flags);
        w.WriteByte(v.Livery);
    }

    internal static Rh68State ReadState(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion
            ? new Rh68State { Protocol = protocol }
            : new Rh68State
            {
                Protocol = protocol,
                Aircraft = r.ReadPackedUInt32(),
                EmconMode = r.ReadByte(),
                Flags = r.ReadByte(),
                Livery = r.ReadByte(),
            };
    }

    internal static void Request(Aircraft aircraft, byte action, byte value)
    {
        if (aircraft == null || !MissionProfile.AllowsModule(Rh68Specs.Subsystem)) return;
        if (GameAccess.IsServer())
        {
            Apply(aircraft, action, value);
            return;
        }
        if (NetHub.Live != null)
            NetHub.Live.SendToServer(new Rh68Intent { Protocol = ProtocolVersion, Action = action, Value = value });
    }

    internal static void Broadcast(Aircraft aircraft) =>
        Channel.Broadcast(aircraft);

    internal static void OnClientAuthenticated(INetworkPlayer player) =>
        Channel.OnClientAuthenticated(player);

    internal static void ReceiveIntent(INetworkPlayer sender, Rh68Intent message) =>
        Channel.ReceiveIntent(sender, message);

    internal static void ReceiveState(INetworkPlayer sender, Rh68State message) =>
        Channel.ReceiveState(sender, message);

    private static float ActionInterval(byte action, byte value)
    {
        bool valid =
            (action == EmconAction && value <= (byte)Rh68EmconMode.EmconSilent) ||
            (action == TfrNoeAction && value <= 1) ||
            (action == CcaLinkAction && value <= 1) ||
            (action == LiveryAction && value <= (byte)Rh68LiveryKind.Pala);
        return valid ? IntentInterval : -1f;
    }

    private static void UnpackIntent(Rh68Intent msg, out byte protocol, out byte action, out byte value)
    {
        protocol = msg.Protocol;
        action = msg.Action;
        value = msg.Value;
    }

    private static void UnpackStateHeader(Rh68State msg, out byte protocol, out uint aircraftId)
    {
        protocol = msg.Protocol;
        aircraftId = msg.Aircraft;
    }

    private static void Apply(Aircraft aircraft, byte action, byte value)
    {
        if (aircraft == null) return;
        if (action == EmconAction && value <= (byte)Rh68EmconMode.EmconSilent && aircraft.TryGetComponent(out Rh68StealthSystems stE))
            stE.SetEmconMode((Rh68EmconMode)value);
        else if (action == TfrNoeAction && value <= 1 && aircraft.TryGetComponent(out Rh68StealthSystems stT))
            stT.SetTfrNoe(value == 1);
        else if (action == CcaLinkAction && value <= 1 && aircraft.TryGetComponent(out Rh68StealthSystems stC))
            stC.SetCcaLink(value == 1);
        else if (action == LiveryAction && value <= (byte)Rh68LiveryKind.Pala && aircraft.TryGetComponent(out Rh68LiverySwapper liv))
            liv.Apply((Rh68LiveryKind)value);
        else return;

        Broadcast(aircraft);
    }

    private static bool BuildState(Aircraft aircraft, out Rh68State state)
    {
        state = default;
        if (aircraft == null || !aircraft.persistentID.IsValid) return false;
        Rh68StealthSystems stealth = aircraft.GetComponent<Rh68StealthSystems>();
        Rh68LiverySwapper liv = aircraft.GetComponent<Rh68LiverySwapper>();

        byte flags = 0;
        if (stealth != null && stealth.TfrNoe) flags |= 2;
        if (stealth != null && stealth.CcaLink) flags |= 4;

        state = new Rh68State
        {
            Protocol = ProtocolVersion,
            Aircraft = aircraft.persistentID.Id,
            EmconMode = (byte)(stealth != null ? stealth.EmconMode : Rh68EmconMode.PassiveLo),
            Flags = flags,
            Livery = (byte)(liv != null ? liv.Current : Rh68LiveryKind.Bdf),
        };
        return true;
    }

    private static void ApplyClientState(Aircraft aircraft, Rh68State message)
    {
        if (aircraft.TryGetComponent(out Rh68StealthSystems stealth))
        {
            if (message.EmconMode <= (byte)Rh68EmconMode.EmconSilent)
                stealth.SetEmconMode((Rh68EmconMode)message.EmconMode);
            stealth.SetTfrNoe((message.Flags & 2) != 0);
            stealth.SetCcaLink((message.Flags & 4) != 0);
        }
        if (message.Livery <= (byte)Rh68LiveryKind.Pala && aircraft.TryGetComponent(out Rh68LiverySwapper liv))
            liv.Apply((Rh68LiveryKind)message.Livery);
    }
}
