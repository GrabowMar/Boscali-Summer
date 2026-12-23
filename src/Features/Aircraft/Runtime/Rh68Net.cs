using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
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

internal sealed class Rh68Net : MonoBehaviour, ISceneService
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
    private const float ResendInterval = 4f;

    private static readonly SenderThrottle Throttle = new SenderThrottle();
    private static Rh68Net instance;
    private float nextResend;

    internal static readonly List<Rh68Propulsion> Active = new List<Rh68Propulsion>();

    private void Awake() => instance = this;

    private void OnDestroy()
    {
        ResetForScene();
        if (instance == this) instance = null;
    }

    public void ResetForScene()
    {
        Throttle.Clear();
        nextResend = 0f;
    }

    internal static void ResetStatic()
    {
        Active.Clear();
        Throttle.Clear();
    }

    internal static void WriteIntent(NetworkWriter w, Rh68Intent v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Action);
        w.WriteByte(v.Value);
    }

    internal static Rh68Intent ReadIntent(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion
            ? new Rh68Intent { Protocol = protocol }
            : new Rh68Intent { Protocol = protocol, Action = r.ReadByte(), Value = r.ReadByte() };
    }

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

    private static void Apply(Aircraft aircraft, byte action, byte value)
    {
        if (aircraft == null) return;
        if (action == FlightModeAction && value <= (byte)Rh68FlightRequestMode.DeckFold && aircraft.TryGetComponent(out Rh68Propulsion propM))
        {
            propM.SetRequestMode((Rh68FlightRequestMode)value);
        }
        else if (action == DriveModeAction && value <= (byte)Rh68DriveMode.Boost && aircraft.TryGetComponent(out Rh68Propulsion propD))
        {
            propD.SetDriveMode((Rh68DriveMode)value);
        }
        else if (action == EmconAction && value <= (byte)Rh68EmconMode.EmconSilent && aircraft.TryGetComponent(out Rh68StealthSystems stE))
        {
            stE.SetEmconMode((Rh68EmconMode)value);
        }
        else if (action == AlphaBaysAction && value <= 1 && aircraft.TryGetComponent(out Rh68WeaponBays baysA))
        {
            baysA.SetAlphaStrikeHold(value == 1);
        }
        else if (action == TfrNoeAction && value <= 1 && aircraft.TryGetComponent(out Rh68StealthSystems stT))
        {
            stT.SetTfrNoe(value == 1);
        }
        else if (action == CcaLinkAction && value <= 1 && aircraft.TryGetComponent(out Rh68StealthSystems stC))
        {
            stC.SetCcaLink(value == 1);
        }
        else if (action == HatchAction && value <= 1 && aircraft.TryGetComponent(out Rh68WeaponBays baysH))
        {
            baysH.SetHatchRequested(value == 1);
        }
        else if (action == LiveryAction && value <= (byte)Rh68LiveryKind.HalyardOchreCharcoal && aircraft.TryGetComponent(out Rh68LiverySwapper liv))
        {
            liv.Apply((Rh68LiveryKind)value);
        }
        else if (action == BrakeTiltAction && value >= 90 && value <= 98 && aircraft.TryGetComponent(out Rh68Propulsion propT))
        {
            propT.SetRemoteSwivelLimit(value);
        }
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

    internal static void Broadcast(Aircraft aircraft)
    {
        if (NetHub.Live != null && BuildState(aircraft, out Rh68State state))
            NetHub.Live.Broadcast(state, excludeLocalPlayer: true);
    }

    internal static void OnClientAuthenticated(INetworkPlayer player)
    {
        if (!MissionProfile.AllowsModule(Rh68Specs.Subsystem) || NetHub.Live == null) return;
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = manager != null ? manager.Server : null;
        if (server == null || !server.Active || player == null || player == server.LocalPlayer ||
            !player.IsAuthenticated || !player.IsConnected) return;
        if (instance != null) instance.nextResend = Mathf.Min(instance.nextResend, Time.unscaledTime + 1.5f);
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            Rh68Propulsion prop = Active[i];
            if (prop == null) { Active.RemoveAt(i); continue; }
            if (BuildState(prop.Owner, out Rh68State state)) NetHub.Live.SendTo(player, state);
        }
    }

    private void Update()
    {
        if (!MissionProfile.AllowsModule(Rh68Specs.Subsystem) || GameAccess.NetworkManagerOrNull == null) return;
        Throttle.Prune(Time.unscaledTime);
        if (Time.unscaledTime < nextResend || !GameAccess.IsServer()) return;
        nextResend = Time.unscaledTime + ResendInterval;
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            Rh68Propulsion prop = Active[i];
            if (prop == null) { Active.RemoveAt(i); continue; }
            if (prop.Owner != null) Broadcast(prop.Owner);
        }
    }

    internal static void ReceiveIntent(INetworkPlayer sender, Rh68Intent message)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule(Rh68Specs.Subsystem) ||
            message.Protocol != ProtocolVersion || sender == null || !sender.IsAuthenticated || !sender.IsConnected ||
            !sender.TryGetPlayer<Player>(out Player player) || player == null) return;

        bool valid =
            (message.Action == FlightModeAction && message.Value <= (byte)Rh68FlightRequestMode.DeckFold) ||
            (message.Action == DriveModeAction && message.Value <= (byte)Rh68DriveMode.Boost) ||
            (message.Action == EmconAction && message.Value <= (byte)Rh68EmconMode.EmconSilent) ||
            (message.Action == AlphaBaysAction && message.Value <= 1) ||
            (message.Action == TfrNoeAction && message.Value <= 1) ||
            (message.Action == CcaLinkAction && message.Value <= 1) ||
            (message.Action == HatchAction && message.Value <= 1) ||
            (message.Action == LiveryAction && message.Value <= (byte)Rh68LiveryKind.HalyardOchreCharcoal) ||
            (message.Action == BrakeTiltAction && message.Value >= 90 && message.Value <= 98);
        if (!valid) return;

        Aircraft aircraft = player.Aircraft;
        if (aircraft == null || aircraft.disabled || aircraft.Owner != sender || aircraft.Player != player ||
            player.HQ != aircraft.NetworkHQ || !Rh68Template.Is(aircraft)) return;

        float interval = message.Action == BrakeTiltAction ? TiltSyncInterval : IntentInterval;
        if (!Throttle.Allow(((ulong)aircraft.persistentID.Id << 8) | message.Action, Time.unscaledTime, interval)) return;
        Apply(aircraft, message.Action, message.Value);
    }

    internal static void ReceiveState(INetworkPlayer sender, Rh68State message)
    {
        if (!MissionProfile.AllowsModule(Rh68Specs.Subsystem) || message.Protocol != ProtocolVersion || GameAccess.IsServer()) return;
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.Aircraft }, out Unit unit) || !(unit is Aircraft aircraft)) return;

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
                stealth.SetEmconMode((Rh68EmconMode)message.EmconMode); // quiet on the periodic resend, as the stock radar key needs
            stealth.SetTfrNoe((message.Flags & 2) != 0);
            stealth.SetCcaLink((message.Flags & 4) != 0);
        }
        if (message.Livery <= (byte)Rh68LiveryKind.HalyardOchreCharcoal && aircraft.TryGetComponent(out Rh68LiverySwapper liv))
            liv.Apply((Rh68LiveryKind)message.Livery);
    }
}
