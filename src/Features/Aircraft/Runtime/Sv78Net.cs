using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using Mirage.Serialization;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

[NetworkMessage]
internal struct Sv78Intent
{
    public byte Protocol;
    public byte Action;
    public byte Value;
}

[NetworkMessage]
internal struct Sv78State
{
    public byte Protocol;
    public uint Aircraft;
    public byte Mode;
    public byte DoorsOpen;
    public byte HoistOpen;
    public byte EmconMode;
    public byte QuietAndTfrFlags;
    public byte Livery;
    public byte BrakeTilt;
}

internal static class Sv78Net
{
    internal const byte ProtocolVersion = 2; // 2: two skins, BDF 0 and PALA 1
    internal const byte ModeAction = 0;
    internal const byte DoorsAction = 1;
    internal const byte HoistAction = 2;
    internal const byte EmconAction = 3;
    internal const byte QuietRotorAction = 4;
    internal const byte TfrNoeAction = 5;
    internal const byte LiveryAction = 6;
    internal const byte BrakeTiltAction = 7;

    private const float IntentInterval = 0.25f;
    private const float TiltSyncInterval = 0.10f;

    internal static readonly List<Sv78Propulsion> Active = new List<Sv78Propulsion>();

    private static readonly AircraftSystemNet<Sv78Propulsion, Sv78Intent, Sv78State> Channel =
        new AircraftSystemNet<Sv78Propulsion, Sv78Intent, Sv78State>(
            Sv78Template.Subsystem,
            ProtocolVersion,
            Active,
            prop => prop.Owner,
            Sv78Template.Is,
            ActionInterval,
            (protocol, action, value) => new Sv78Intent { Protocol = protocol, Action = action, Value = value },
            UnpackIntent,
            BuildState,
            UnpackStateHeader,
            Apply,
            ApplyClientState);

    internal static void Register(ModuleContext ctx, int resetOrder = 83)
    {
        ctx.AddNetMessage<Sv78Intent>(WriteIntent, ReadIntent, onServer: ReceiveIntent);
        ctx.AddNetMessage<Sv78State>(WriteState, ReadState, onClient: ReceiveState);
        Channel.BindLifecycle(ctx, resetOrder);
    }

    internal static void ResetStatic() => Channel.ResetStatic();

    internal static void WriteIntent(NetworkWriter w, Sv78Intent v) =>
        AircraftSystemNet.WriteByteIntent(w, v.Protocol, v.Action, v.Value);

    internal static Sv78Intent ReadIntent(NetworkReader r) =>
        AircraftSystemNet.ReadByteIntent(
            r,
            ProtocolVersion,
            p => new Sv78Intent { Protocol = p },
            (p, a, v) => new Sv78Intent { Protocol = p, Action = a, Value = v });

    internal static void WriteState(NetworkWriter w, Sv78State v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Aircraft);
        w.WriteByte(v.Mode);
        w.WriteByte(v.DoorsOpen);
        w.WriteByte(v.HoistOpen);
        w.WriteByte(v.EmconMode);
        w.WriteByte(v.QuietAndTfrFlags);
        w.WriteByte(v.Livery);
        w.WriteByte(v.BrakeTilt);
    }

    internal static Sv78State ReadState(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion
            ? new Sv78State { Protocol = protocol }
            : new Sv78State
            {
                Protocol = protocol,
                Aircraft = r.ReadPackedUInt32(),
                Mode = r.ReadByte(),
                DoorsOpen = r.ReadByte(),
                HoistOpen = r.ReadByte(),
                EmconMode = r.ReadByte(),
                QuietAndTfrFlags = r.ReadByte(),
                Livery = r.ReadByte(),
                BrakeTilt = r.ReadByte(),
            };
    }

    internal static void Request(Aircraft aircraft, byte action, byte value)
    {
        if (aircraft == null || !MissionProfile.AllowsModule(Sv78Template.Subsystem)) return;
        if (GameAccess.IsServer()) Apply(aircraft, action, value);
        else if (NetHub.Live != null)
            NetHub.Live.SendToServer(new Sv78Intent { Protocol = ProtocolVersion, Action = action, Value = value });
    }

    internal static void Broadcast(Aircraft aircraft) =>
        Channel.Broadcast(aircraft);

    internal static void OnClientAuthenticated(INetworkPlayer player) =>
        Channel.OnClientAuthenticated(player);

    internal static void ReceiveIntent(INetworkPlayer sender, Sv78Intent message) =>
        Channel.ReceiveIntent(sender, message);

    internal static void ReceiveState(INetworkPlayer sender, Sv78State message) =>
        Channel.ReceiveState(sender, message);

    private static float ActionInterval(byte action, byte value)
    {
        if (action == BrakeTiltAction && value >= 90 && value <= 98) return TiltSyncInterval;
        bool valid =
            (action == ModeAction && value <= (byte)Sv78FlightRequestMode.JetCruise) ||
            (action == DoorsAction && value <= 1) ||
            (action == HoistAction && value <= 1) ||
            (action == EmconAction && value <= (byte)Sv78EmconMode.DrfmGhost) ||
            (action == QuietRotorAction && value <= 1) ||
            (action == TfrNoeAction && value <= 1) ||
            (action == LiveryAction && value <= (byte)Sv78LiveryKind.Pala);
        return valid ? IntentInterval : -1f;
    }

    private static void UnpackIntent(Sv78Intent msg, out byte protocol, out byte action, out byte value)
    {
        protocol = msg.Protocol;
        action = msg.Action;
        value = msg.Value;
    }

    private static void UnpackStateHeader(Sv78State msg, out byte protocol, out uint aircraftId)
    {
        protocol = msg.Protocol;
        aircraftId = msg.Aircraft;
    }

    private static void Apply(Aircraft aircraft, byte action, byte value)
    {
        if (aircraft == null) return;
        if (action == ModeAction && value <= (byte)Sv78FlightRequestMode.JetCruise && aircraft.TryGetComponent(out Sv78Propulsion prop))
            prop.SetRequestMode((Sv78FlightRequestMode)value);
        else if (action == DoorsAction && value <= 1 && aircraft.TryGetComponent(out Sv78DoorAndHoistOps opsD))
            opsD.SetDoorsRequested(value == 1);
        else if (action == HoistAction && value <= 1 && aircraft.TryGetComponent(out Sv78DoorAndHoistOps opsH))
            opsH.SetHoistRequested(value == 1);
        else if (action == EmconAction && value <= (byte)Sv78EmconMode.DrfmGhost && aircraft.TryGetComponent(out Sv78StealthSystems stE))
            stE.SetEmconMode((Sv78EmconMode)value);
        else if (action == QuietRotorAction && value <= 1 && aircraft.TryGetComponent(out Sv78StealthSystems stQ))
            stQ.SetQuietRotor(value == 1);
        else if (action == TfrNoeAction && value <= 1 && aircraft.TryGetComponent(out Sv78StealthSystems stT))
            stT.SetTfrNoe(value == 1);
        else if (action == LiveryAction && value <= (byte)Sv78LiveryKind.Pala && aircraft.TryGetComponent(out Sv78LiverySwapper liv))
            liv.Apply((Sv78LiveryKind)value);
        else if (action == BrakeTiltAction && value >= 90 && value <= 98 && aircraft.TryGetComponent(out Sv78Propulsion propT))
            propT.SetRemoteSwivelLimit(value);
        else return;

        Broadcast(aircraft);
    }

    private static bool BuildState(Aircraft aircraft, out Sv78State state)
    {
        state = default;
        if (aircraft == null || !aircraft.persistentID.IsValid) return false;
        Sv78Propulsion prop = aircraft.GetComponent<Sv78Propulsion>();
        if (prop == null) return false;
        Sv78DoorAndHoistOps ops = aircraft.GetComponent<Sv78DoorAndHoistOps>();
        Sv78StealthSystems stealth = aircraft.GetComponent<Sv78StealthSystems>();
        Sv78LiverySwapper liv = aircraft.GetComponent<Sv78LiverySwapper>();
        byte flags = 0;
        if (stealth != null && stealth.QuietRotor) flags |= 1;
        if (stealth != null && stealth.TfrNoe) flags |= 2;

        state = new Sv78State
        {
            Protocol = ProtocolVersion,
            Aircraft = aircraft.persistentID.Id,
            Mode = (byte)prop.RequestMode,
            DoorsOpen = (byte)(ops != null && ops.DoorsRequested ? 1 : 0),
            HoistOpen = (byte)(ops != null && ops.HoistRequested ? 1 : 0),
            EmconMode = (byte)(stealth != null ? stealth.RequestedEmcon : Sv78EmconMode.DrfmCancel),
            QuietAndTfrFlags = flags,
            Livery = (byte)(liv != null ? liv.Current : Sv78LiveryKind.Bdf),
            BrakeTilt = (byte)Mathf.Clamp(Mathf.RoundToInt(prop.MirroredSwivelLimit), 90, 98),
        };
        return true;
    }

    private static void ApplyClientState(Aircraft aircraft, Sv78State message)
    {
        if (message.Mode <= (byte)Sv78FlightRequestMode.JetCruise && aircraft.TryGetComponent(out Sv78Propulsion prop))
            prop.SetRequestMode((Sv78FlightRequestMode)message.Mode);
        if (aircraft.TryGetComponent(out Sv78DoorAndHoistOps ops))
        {
            if (message.DoorsOpen <= 1) ops.ApplyRemoteDoors(message.DoorsOpen == 1);
            if (message.HoistOpen <= 1) ops.ApplyRemoteHoist(message.HoistOpen == 1);
        }
        if (aircraft.TryGetComponent(out Sv78StealthSystems stealth))
        {
            if (message.EmconMode <= (byte)Sv78EmconMode.DrfmGhost)
                stealth.SetEmconMode((Sv78EmconMode)message.EmconMode);
            stealth.SetQuietRotor((message.QuietAndTfrFlags & 1) != 0);
            stealth.SetTfrNoe((message.QuietAndTfrFlags & 2) != 0);
        }
        if (message.Livery <= (byte)Sv78LiveryKind.Pala && aircraft.TryGetComponent(out Sv78LiverySwapper liv))
            liv.Apply((Sv78LiveryKind)message.Livery);
        if (!GameManager.IsLocalAircraft(aircraft) && message.BrakeTilt >= 90 && message.BrakeTilt <= 98 &&
            aircraft.TryGetComponent(out Sv78Propulsion propT))
            propT.SetRemoteSwivelLimit(message.BrakeTilt);
    }
}
