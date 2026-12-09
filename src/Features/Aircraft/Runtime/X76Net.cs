using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;

namespace BoscaliSummer.Features.Airframes.Runtime;

[NetworkMessage]
internal struct X76Intent
{
    public byte Protocol;
    public byte Action;
    public byte Value;
}

[NetworkMessage]
internal struct X76State
{
    public byte Protocol;
    public uint Aircraft;
    public byte Mode;
    public byte HoistOpen;
    public byte RampOpen;
    public byte Livery;
    public byte BrakeTilt;
}

internal sealed class X76Net : MonoBehaviour, ISceneService
{
    internal const byte ProtocolVersion = 1;
    internal const byte ModeAction = 0;
    internal const byte HoistAction = 1;
    internal const byte RampAction = 2;
    internal const byte LiveryAction = 3;
    internal const byte BrakeTiltAction = 4;

    private const float IntentInterval = 0.35f;
    private const float TiltSyncInterval = 0.10f;
    private const float ResendInterval = 4f;

    private static readonly SenderThrottle Throttle = new SenderThrottle();
    private static X76Net instance;
    private float nextResend;

    internal static readonly List<X76Propulsion> Active = new List<X76Propulsion>();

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

    internal static void WriteIntent(NetworkWriter w, X76Intent v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Action);
        w.WriteByte(v.Value);
    }

    internal static X76Intent ReadIntent(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion
            ? new X76Intent { Protocol = protocol }
            : new X76Intent { Protocol = protocol, Action = r.ReadByte(), Value = r.ReadByte() };
    }

    internal static void WriteState(NetworkWriter w, X76State v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Aircraft);
        w.WriteByte(v.Mode);
        w.WriteByte(v.HoistOpen);
        w.WriteByte(v.RampOpen);
        w.WriteByte(v.Livery);
        w.WriteByte(v.BrakeTilt);
    }

    internal static X76State ReadState(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion
            ? new X76State { Protocol = protocol }
            : new X76State
            {
                Protocol = protocol,
                Aircraft = r.ReadPackedUInt32(),
                Mode = r.ReadByte(),
                HoistOpen = r.ReadByte(),
                RampOpen = r.ReadByte(),
                Livery = r.ReadByte(),
                BrakeTilt = r.ReadByte(),
            };
    }

    internal static void Request(Aircraft aircraft, byte action, byte value)
    {
        if (aircraft == null) return;
        if (GameAccess.IsServer()) Apply(aircraft, action, value);
        else if (NetHub.Live != null)
            NetHub.Live.SendToServer(new X76Intent { Protocol = ProtocolVersion, Action = action, Value = value });
    }

    private static void Apply(Aircraft aircraft, byte action, byte value)
    {
        if (aircraft == null) return;
        if (action == ModeAction && value <= (byte)X76FlightRequestMode.JetCruise && aircraft.TryGetComponent(out X76Propulsion prop))
        {
            prop.SetRequestMode((X76FlightRequestMode)value);
        }
        else if (action == HoistAction && value <= 1 && aircraft.TryGetComponent(out X76RescueAndRampOps opsH))
        {
            opsH.SetHoistRequested(value == 1);
        }
        else if (action == RampAction && value <= 1 && aircraft.TryGetComponent(out X76RescueAndRampOps opsR))
        {
            opsR.SetRampRequested(value == 1);
        }
        else if (action == LiveryAction && value <= (byte)X76LiveryKind.Sof && aircraft.TryGetComponent(out X76LiverySwapper liv))
        {
            liv.Apply((X76LiveryKind)value);
        }
        else if (action == BrakeTiltAction && value >= 90 && value <= 105 && aircraft.TryGetComponent(out X76Propulsion propT))
        {
            propT.SetRemoteSwivelLimit(value);
        }
        else return;

        Broadcast(aircraft);
    }

    private static bool BuildState(Aircraft aircraft, out X76State state)
    {
        state = default;
        if (aircraft == null || !aircraft.persistentID.IsValid) return false;
        X76Propulsion prop = aircraft.GetComponent<X76Propulsion>();
        if (prop == null) return false;
        X76RescueAndRampOps ops = aircraft.GetComponent<X76RescueAndRampOps>();
        X76LiverySwapper liv = aircraft.GetComponent<X76LiverySwapper>();
        state = new X76State
        {
            Protocol = ProtocolVersion,
            Aircraft = aircraft.persistentID.Id,
            Mode = (byte)prop.RequestMode,
            HoistOpen = (byte)(ops != null && ops.HoistDeployed ? 1 : 0),
            RampOpen = (byte)(ops != null && ops.RampOpen ? 1 : 0),
            Livery = (byte)(liv != null ? liv.Current : X76LiveryKind.Darpa),
            BrakeTilt = (byte)Mathf.Clamp(Mathf.RoundToInt(prop.MirroredSwivelLimit), 90, 105),
        };
        return true;
    }

    internal static void Broadcast(Aircraft aircraft)
    {
        if (NetHub.Live != null && BuildState(aircraft, out X76State state))
            NetHub.Live.Broadcast(state, excludeLocalPlayer: true);
    }

    internal static void OnClientAuthenticated(INetworkPlayer player)
    {
        if (!MissionProfile.AllowsModule(X76Template.Subsystem) || NetHub.Live == null) return;
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = manager != null ? manager.Server : null;
        if (server == null || !server.Active || player == null || player == server.LocalPlayer ||
            !player.IsAuthenticated || !player.IsConnected) return;
        if (instance != null) instance.nextResend = Mathf.Min(instance.nextResend, Time.unscaledTime + 1.5f);
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            X76Propulsion prop = Active[i];
            if (prop == null) { Active.RemoveAt(i); continue; }
            if (BuildState(prop.Owner, out X76State state)) NetHub.Live.SendTo(player, state);
        }
    }

    private void Update()
    {
        if (!MissionProfile.AllowsModule(X76Template.Subsystem) || GameAccess.NetworkManagerOrNull == null) return;
        Throttle.Prune(Time.unscaledTime);
        if (Time.unscaledTime < nextResend || !GameAccess.IsServer()) return;
        nextResend = Time.unscaledTime + ResendInterval;
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            X76Propulsion prop = Active[i];
            if (prop == null) { Active.RemoveAt(i); continue; }
            if (prop.Owner != null) Broadcast(prop.Owner);
        }
    }

    internal static void ReceiveIntent(INetworkPlayer sender, X76Intent message)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule(X76Template.Subsystem) ||
            message.Protocol != ProtocolVersion || sender == null || !sender.IsAuthenticated || !sender.IsConnected ||
            !sender.TryGetPlayer<Player>(out Player player) || player == null) return;

        bool valid =
            (message.Action == ModeAction && message.Value <= (byte)X76FlightRequestMode.JetCruise) ||
            (message.Action == HoistAction && message.Value <= 1) ||
            (message.Action == RampAction && message.Value <= 1) ||
            (message.Action == LiveryAction && message.Value <= (byte)X76LiveryKind.Sof) ||
            (message.Action == BrakeTiltAction && message.Value >= 90 && message.Value <= 105);
        if (!valid) return;

        Aircraft aircraft = player.Aircraft;
        if (aircraft == null || aircraft.disabled || aircraft.Owner != sender || aircraft.Player != player ||
            player.HQ != aircraft.NetworkHQ || !X76Template.Is(aircraft)) return;

        float interval = message.Action == BrakeTiltAction ? TiltSyncInterval : IntentInterval;
        if (!Throttle.Allow(((ulong)aircraft.persistentID.Id << 8) | message.Action, Time.unscaledTime, interval)) return;
        Apply(aircraft, message.Action, message.Value);
    }

    internal static void ReceiveState(INetworkPlayer sender, X76State message)
    {
        if (!MissionProfile.AllowsModule(X76Template.Subsystem) || message.Protocol != ProtocolVersion || GameAccess.IsServer()) return;
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.Aircraft }, out Unit unit) || !(unit is Aircraft aircraft)) return;

        if (message.Mode <= (byte)X76FlightRequestMode.JetCruise && aircraft.TryGetComponent(out X76Propulsion prop))
            prop.SetRequestMode((X76FlightRequestMode)message.Mode, announce: false);
        if (message.HoistOpen <= 1 && aircraft.TryGetComponent(out X76RescueAndRampOps ops))
        {
            ops.ApplyRemoteHoist(message.HoistOpen == 1);
            if (message.RampOpen <= 1) ops.ApplyRemoteRamp(message.RampOpen == 1);
        }
        if (message.Livery <= (byte)X76LiveryKind.Sof && aircraft.TryGetComponent(out X76LiverySwapper liv))
            liv.Apply((X76LiveryKind)message.Livery);
        if (!GameManager.IsLocalAircraft(aircraft) && message.BrakeTilt >= 90 && message.BrakeTilt <= 105 &&
            aircraft.TryGetComponent(out X76Propulsion propT))
            propT.SetRemoteSwivelLimit(message.BrakeTilt);
    }
}
