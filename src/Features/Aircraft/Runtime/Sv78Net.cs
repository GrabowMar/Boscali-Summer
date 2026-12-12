using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;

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

internal sealed class Sv78Net : MonoBehaviour, ISceneService
{
    internal const byte ProtocolVersion = 1;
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
    private const float ResendInterval = 4f;

    private static readonly SenderThrottle Throttle = new SenderThrottle();
    private static Sv78Net instance;
    private float nextResend;

    internal static readonly List<Sv78Propulsion> Active = new List<Sv78Propulsion>();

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

    internal static void WriteIntent(NetworkWriter w, Sv78Intent v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Action);
        w.WriteByte(v.Value);
    }

    internal static Sv78Intent ReadIntent(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion
            ? new Sv78Intent { Protocol = protocol }
            : new Sv78Intent { Protocol = protocol, Action = r.ReadByte(), Value = r.ReadByte() };
    }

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
        if (aircraft == null) return;
        if (GameAccess.IsServer()) Apply(aircraft, action, value);
        else if (NetHub.Live != null)
            NetHub.Live.SendToServer(new Sv78Intent { Protocol = ProtocolVersion, Action = action, Value = value });
    }

    private static void Apply(Aircraft aircraft, byte action, byte value)
    {
        if (aircraft == null) return;
        if (action == ModeAction && value <= (byte)Sv78FlightRequestMode.JetCruise && aircraft.TryGetComponent(out Sv78Propulsion prop))
        {
            prop.SetRequestMode((Sv78FlightRequestMode)value);
        }
        else if (action == DoorsAction && value <= 1 && aircraft.TryGetComponent(out Sv78DoorAndHoistOps opsD))
        {
            opsD.SetDoorsRequested(value == 1);
        }
        else if (action == HoistAction && value <= 1 && aircraft.TryGetComponent(out Sv78DoorAndHoistOps opsH))
        {
            opsH.SetHoistRequested(value == 1);
        }
        else if (action == EmconAction && value <= (byte)Sv78EmconMode.DrfmGhost && aircraft.TryGetComponent(out Sv78StealthSystems stE))
        {
            stE.SetEmconMode((Sv78EmconMode)value);
        }
        else if (action == QuietRotorAction && value <= 1 && aircraft.TryGetComponent(out Sv78StealthSystems stQ))
        {
            stQ.SetQuietRotor(value == 1);
        }
        else if (action == TfrNoeAction && value <= 1 && aircraft.TryGetComponent(out Sv78StealthSystems stT))
        {
            stT.SetTfrNoe(value == 1);
        }
        else if (action == LiveryAction && value <= (byte)Sv78LiveryKind.Halyard && aircraft.TryGetComponent(out Sv78LiverySwapper liv))
        {
            liv.Apply((Sv78LiveryKind)value);
        }
        else if (action == BrakeTiltAction && value >= 90 && value <= 98 && aircraft.TryGetComponent(out Sv78Propulsion propT))
        {
            propT.SetRemoteSwivelLimit(value);
        }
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
            Livery = (byte)(liv != null ? liv.Current : Sv78LiveryKind.Columbian),
            BrakeTilt = (byte)Mathf.Clamp(Mathf.RoundToInt(prop.MirroredSwivelLimit), 90, 98),
        };
        return true;
    }

    internal static void Broadcast(Aircraft aircraft)
    {
        if (NetHub.Live != null && BuildState(aircraft, out Sv78State state))
            NetHub.Live.Broadcast(state, excludeLocalPlayer: true);
    }

    internal static void OnClientAuthenticated(INetworkPlayer player)
    {
        if (!MissionProfile.AllowsModule(Sv78Template.Subsystem) || NetHub.Live == null) return;
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = manager != null ? manager.Server : null;
        if (server == null || !server.Active || player == null || player == server.LocalPlayer ||
            !player.IsAuthenticated || !player.IsConnected) return;
        if (instance != null) instance.nextResend = Mathf.Min(instance.nextResend, Time.unscaledTime + 1.5f);
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            Sv78Propulsion prop = Active[i];
            if (prop == null) { Active.RemoveAt(i); continue; }
            if (BuildState(prop.Owner, out Sv78State state)) NetHub.Live.SendTo(player, state);
        }
    }

    private void Update()
    {
        if (!MissionProfile.AllowsModule(Sv78Template.Subsystem) || GameAccess.NetworkManagerOrNull == null) return;
        Throttle.Prune(Time.unscaledTime);
        if (Time.unscaledTime < nextResend || !GameAccess.IsServer()) return;
        nextResend = Time.unscaledTime + ResendInterval;
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            Sv78Propulsion prop = Active[i];
            if (prop == null) { Active.RemoveAt(i); continue; }
            if (prop.Owner != null) Broadcast(prop.Owner);
        }
    }

    internal static void ReceiveIntent(INetworkPlayer sender, Sv78Intent message)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule(Sv78Template.Subsystem) ||
            message.Protocol != ProtocolVersion || sender == null || !sender.IsAuthenticated || !sender.IsConnected ||
            !sender.TryGetPlayer<Player>(out Player player) || player == null) return;

        bool valid =
            (message.Action == ModeAction && message.Value <= (byte)Sv78FlightRequestMode.JetCruise) ||
            (message.Action == DoorsAction && message.Value <= 1) ||
            (message.Action == HoistAction && message.Value <= 1) ||
            (message.Action == EmconAction && message.Value <= (byte)Sv78EmconMode.DrfmGhost) ||
            (message.Action == QuietRotorAction && message.Value <= 1) ||
            (message.Action == TfrNoeAction && message.Value <= 1) ||
            (message.Action == LiveryAction && message.Value <= (byte)Sv78LiveryKind.Halyard) ||
            (message.Action == BrakeTiltAction && message.Value >= 90 && message.Value <= 98);
        if (!valid) return;

        Aircraft aircraft = player.Aircraft;
        if (aircraft == null || aircraft.disabled || aircraft.Owner != sender || aircraft.Player != player ||
            player.HQ != aircraft.NetworkHQ || !Sv78Template.Is(aircraft)) return;

        float interval = message.Action == BrakeTiltAction ? TiltSyncInterval : IntentInterval;
        if (!Throttle.Allow(((ulong)aircraft.persistentID.Id << 8) | message.Action, Time.unscaledTime, interval)) return;
        Apply(aircraft, message.Action, message.Value);
    }

    internal static void ReceiveState(INetworkPlayer sender, Sv78State message)
    {
        if (!MissionProfile.AllowsModule(Sv78Template.Subsystem) || message.Protocol != ProtocolVersion || GameAccess.IsServer()) return;
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.Aircraft }, out Unit unit) || !(unit is Aircraft aircraft)) return;

        if (message.Mode <= (byte)Sv78FlightRequestMode.JetCruise && aircraft.TryGetComponent(out Sv78Propulsion prop))
            prop.SetRequestMode((Sv78FlightRequestMode)message.Mode, announce: false);
        if (aircraft.TryGetComponent(out Sv78DoorAndHoistOps ops))
        {
            if (message.DoorsOpen <= 1) ops.ApplyRemoteDoors(message.DoorsOpen == 1);
            if (message.HoistOpen <= 1) ops.ApplyRemoteHoist(message.HoistOpen == 1);
        }
        if (aircraft.TryGetComponent(out Sv78StealthSystems stealth))
        {
            if (message.EmconMode <= (byte)Sv78EmconMode.DrfmGhost)
                stealth.ApplyRemoteEmcon((Sv78EmconMode)message.EmconMode);
            stealth.ApplyRemoteQuietRotor((message.QuietAndTfrFlags & 1) != 0);
            stealth.ApplyRemoteTfrNoe((message.QuietAndTfrFlags & 2) != 0);
        }
        if (message.Livery <= (byte)Sv78LiveryKind.Halyard && aircraft.TryGetComponent(out Sv78LiverySwapper liv))
            liv.Apply((Sv78LiveryKind)message.Livery);
        if (!GameManager.IsLocalAircraft(aircraft) && message.BrakeTilt >= 90 && message.BrakeTilt <= 98 &&
            aircraft.TryGetComponent(out Sv78Propulsion propT))
            propT.SetRemoteSwivelLimit(message.BrakeTilt);
    }
}
