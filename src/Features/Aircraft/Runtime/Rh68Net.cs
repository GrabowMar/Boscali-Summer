using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using Mirage.Serialization;
using UnityEngine;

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
    public byte FlightMode;
    public byte DriveMode;
    public byte EmconMode;
    public byte Flags;
    public byte Livery;
    public byte BrakeTilt;
    public byte BatteryPct;
}

internal static class Rh68Net
{
    internal const byte ProtocolVersion = 1;
    internal const byte FlightModeAction = 0;
    internal const byte DriveModeAction = 1;
    internal const byte EmconAction = 2;
    internal const byte AlphaBaysAction = 3;
    internal const byte TfrNoeAction = 4;
    internal const byte CcaLinkAction = 5;
    internal const byte HatchAction = 6;
    internal const byte LiveryAction = 7;
    internal const byte BrakeTiltAction = 8;

    private const float IntentInterval = 0.25f;
    private const float TiltSyncInterval = 0.10f;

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
        w.WriteByte(v.FlightMode);
        w.WriteByte(v.DriveMode);
        w.WriteByte(v.EmconMode);
        w.WriteByte(v.Flags);
        w.WriteByte(v.Livery);
        w.WriteByte(v.BrakeTilt);
        w.WriteByte(v.BatteryPct);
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
                FlightMode = r.ReadByte(),
                DriveMode = r.ReadByte(),
                EmconMode = r.ReadByte(),
                Flags = r.ReadByte(),
                Livery = r.ReadByte(),
                BrakeTilt = r.ReadByte(),
                BatteryPct = r.ReadByte(),
            };
    }

    internal static void Request(Aircraft aircraft, byte action, byte value)
    {
        if (aircraft == null) return;
        if (GameAccess.IsServer())
        {
            Apply(aircraft, action, value);
            return;
        }
        // The host refuses these without a word to the pilot, whose own game knows the same rules and says why.
        if (action == FlightModeAction && value == (byte)Rh68FlightRequestMode.DeckFold &&
            aircraft.TryGetComponent(out Rh68Propulsion prop) && !prop.CanFoldDeck)
            prop.SetRequestMode(Rh68FlightRequestMode.DeckFold);
        else if (action == HatchAction && value == 1 && aircraft.TryGetComponent(out Rh68WeaponBays bays) && !bays.CanOpenHatch)
            bays.SetHatchRequested(true);
        else if (NetHub.Live != null)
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
        if (action == BrakeTiltAction && value >= 90 && value <= 98) return TiltSyncInterval;
        bool valid =
            (action == FlightModeAction && value <= (byte)Rh68FlightRequestMode.DeckFold) ||
            (action == DriveModeAction && value <= (byte)Rh68DriveMode.Boost) ||
            (action == EmconAction && value <= (byte)Rh68EmconMode.EmconSilent) ||
            (action == AlphaBaysAction && value <= 1) ||
            (action == TfrNoeAction && value <= 1) ||
            (action == CcaLinkAction && value <= 1) ||
            (action == HatchAction && value <= 1) ||
            (action == LiveryAction && value <= (byte)Rh68LiveryKind.HalyardOchreCharcoal);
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
        if (action == FlightModeAction && value <= (byte)Rh68FlightRequestMode.DeckFold && aircraft.TryGetComponent(out Rh68Propulsion propM))
            propM.SetRequestMode((Rh68FlightRequestMode)value);
        else if (action == DriveModeAction && value <= (byte)Rh68DriveMode.Boost && aircraft.TryGetComponent(out Rh68Propulsion propD))
            propD.SetDriveMode((Rh68DriveMode)value);
        else if (action == EmconAction && value <= (byte)Rh68EmconMode.EmconSilent && aircraft.TryGetComponent(out Rh68StealthSystems stE))
            stE.SetEmconMode((Rh68EmconMode)value);
        else if (action == AlphaBaysAction && value <= 1 && aircraft.TryGetComponent(out Rh68WeaponBays baysA))
            baysA.SetAlphaStrikeHold(value == 1);
        else if (action == TfrNoeAction && value <= 1 && aircraft.TryGetComponent(out Rh68StealthSystems stT))
            stT.SetTfrNoe(value == 1);
        else if (action == CcaLinkAction && value <= 1 && aircraft.TryGetComponent(out Rh68StealthSystems stC))
            stC.SetCcaLink(value == 1);
        else if (action == HatchAction && value <= 1 && aircraft.TryGetComponent(out Rh68WeaponBays baysH))
            baysH.SetHatchRequested(value == 1);
        else if (action == LiveryAction && value <= (byte)Rh68LiveryKind.HalyardOchreCharcoal && aircraft.TryGetComponent(out Rh68LiverySwapper liv))
            liv.Apply((Rh68LiveryKind)value);
        else if (action == BrakeTiltAction && value >= 90 && value <= 98 && aircraft.TryGetComponent(out Rh68Propulsion propT))
            propT.SetRemoteSwivelLimit(value);
        else return;

        Broadcast(aircraft);
    }

    private static bool BuildState(Aircraft aircraft, out Rh68State state)
    {
        state = default;
        if (aircraft == null || !aircraft.persistentID.IsValid) return false;
        Rh68Propulsion prop = aircraft.GetComponent<Rh68Propulsion>();
        if (prop == null) return false;
        Rh68WeaponBays bays = aircraft.GetComponent<Rh68WeaponBays>();
        Rh68StealthSystems stealth = aircraft.GetComponent<Rh68StealthSystems>();
        Rh68LiverySwapper liv = aircraft.GetComponent<Rh68LiverySwapper>();

        byte flags = 0;
        if (bays != null && bays.AlphaStrikeHold) flags |= 1;
        if (stealth != null && stealth.TfrNoe) flags |= 2;
        if (stealth != null && stealth.CcaLink) flags |= 4;
        if (bays != null && bays.HatchRequested) flags |= 8;

        state = new Rh68State
        {
            Protocol = ProtocolVersion,
            Aircraft = aircraft.persistentID.Id,
            FlightMode = (byte)prop.RequestMode,
            DriveMode = (byte)prop.RequestDriveMode,
            EmconMode = (byte)(stealth != null ? stealth.EmconMode : Rh68EmconMode.PassiveLo),
            Flags = flags,
            Livery = (byte)(liv != null ? liv.Current : Rh68LiveryKind.ColumbianNightSlate),
            BrakeTilt = (byte)Mathf.Clamp(Mathf.RoundToInt(prop.MirroredSwivelLimit), 90, 98),
            BatteryPct = (byte)Mathf.Clamp(Mathf.RoundToInt(prop.BatterySoc * 100f), 0, 100),
        };
        return true;
    }

    private static void ApplyClientState(Aircraft aircraft, Rh68State message)
    {
        if (aircraft.TryGetComponent(out Rh68Propulsion prop))
        {
            // Only a change on the host is news: the pilot's own game also switches modes by itself.
            var mode = (Rh68FlightRequestMode)message.FlightMode;
            if (message.FlightMode <= (byte)Rh68FlightRequestMode.DeckFold && prop.RequestMode != mode)
                prop.SetRequestMode(mode, announce: prop.HostMode != message.FlightMode);
            if (message.DriveMode <= (byte)Rh68DriveMode.Boost)
                prop.SetDriveMode((Rh68DriveMode)message.DriveMode, announce: prop.HostDrive != message.DriveMode);
            prop.HostMode = message.FlightMode;
            prop.HostDrive = message.DriveMode;
            if (message.BatteryPct <= 100)
                prop.SyncRemoteBattery(message.BatteryPct * 0.01f);
            if (!GameManager.IsLocalAircraft(aircraft) && message.BrakeTilt >= 90 && message.BrakeTilt <= 98)
                prop.SetRemoteSwivelLimit(message.BrakeTilt);
        }
        if (aircraft.TryGetComponent(out Rh68WeaponBays bays))
        {
            bays.SetAlphaStrikeHold((message.Flags & 1) != 0);
            bays.ApplyRemoteHatch((message.Flags & 8) != 0);
        }
        if (aircraft.TryGetComponent(out Rh68StealthSystems stealth))
        {
            if (message.EmconMode <= (byte)Rh68EmconMode.EmconSilent)
                stealth.SetEmconMode((Rh68EmconMode)message.EmconMode);
            stealth.SetTfrNoe((message.Flags & 2) != 0);
            stealth.SetCcaLink((message.Flags & 4) != 0);
        }
        if (message.Livery <= (byte)Rh68LiveryKind.HalyardOchreCharcoal && aircraft.TryGetComponent(out Rh68LiverySwapper liv))
            liv.Apply((Rh68LiveryKind)message.Livery);
    }
}
