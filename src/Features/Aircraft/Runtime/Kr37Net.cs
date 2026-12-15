using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;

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

internal sealed class Kr37Net : MonoBehaviour, ISceneService
{
    internal const byte ProtocolVersion = 1;
    internal const byte FoldAction = 0;
    internal const byte LiveryAction = 1;

    private const float IntentInterval = 0.25f;
    private const float ResendInterval = 4f;

    private static readonly SenderThrottle Throttle = new SenderThrottle();
    private static NetHub netHub;
    private static Kr37Net instance;
    private float nextResend;

    internal static readonly List<Kr37Propulsion> Active = new List<Kr37Propulsion>();

    internal static void Configure(NetHub hub) => netHub = hub;

    internal static bool ValidLivery(byte value) => value <= (byte)Kr37LiveryKind.FactoryTwoTone;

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
        Kr37Propulsion.Jets.Clear();
        Kr37Propulsion.Swivels.Clear();
        Throttle.Clear();
        netHub = null;
    }

    internal static void WriteIntent(NetworkWriter w, Kr37Intent v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Action);
        w.WriteByte(v.Value);
    }

    internal static Kr37Intent ReadIntent(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion
            ? new Kr37Intent { Protocol = protocol }
            : new Kr37Intent { Protocol = protocol, Action = r.ReadByte(), Value = r.ReadByte() };
    }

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

    internal static void SendIntent(Aircraft aircraft, byte action, byte value)
    {
        if (aircraft == null || !MissionProfile.AllowsModule(Kr37Template.Subsystem)) return;
        if (GameAccess.IsServer())
        {
            ApplyServerIntent(aircraft, action, value);
            return;
        }
        if (netHub != null && GameManager.IsLocalAircraft(aircraft))
        {
            netHub.SendToServer(new Kr37Intent
            {
                Protocol = ProtocolVersion,
                Action = action,
                Value = value,
            });
        }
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

    internal static void Broadcast(Aircraft aircraft)
    {
        if (netHub != null && BuildState(aircraft, out Kr37State state))
            netHub.Broadcast(state, excludeLocalPlayer: true);
    }

    internal static void OnClientAuthenticated(INetworkPlayer player)
    {
        if (!MissionProfile.AllowsModule(Kr37Template.Subsystem) || netHub == null) return;
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = manager != null ? manager.Server : null;
        if (server == null || !server.Active || player == null || player == server.LocalPlayer ||
            !player.IsAuthenticated || !player.IsConnected) return;
        if (instance != null) instance.nextResend = Mathf.Min(instance.nextResend, Time.unscaledTime + 1.5f);
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            Kr37Propulsion prop = Active[i];
            if (prop == null) { Active.RemoveAt(i); continue; }
            if (BuildState(prop.Owner, out Kr37State state)) netHub.SendTo(player, state);
        }
    }

    private void Update()
    {
        if (!MissionProfile.AllowsModule(Kr37Template.Subsystem) || GameAccess.NetworkManagerOrNull == null) return;
        Throttle.Prune(Time.unscaledTime);
        if (Time.unscaledTime < nextResend || !GameAccess.IsServer()) return;
        nextResend = Time.unscaledTime + ResendInterval;
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            Kr37Propulsion prop = Active[i];
            if (prop == null) { Active.RemoveAt(i); continue; }
            if (prop.Owner != null) Broadcast(prop.Owner);
        }
    }

    internal static void ReceiveIntent(INetworkPlayer sender, Kr37Intent message)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule(Kr37Template.Subsystem) ||
            message.Protocol != ProtocolVersion || sender == null || !sender.IsAuthenticated || !sender.IsConnected ||
            !sender.TryGetPlayer<Player>(out Player player) || player == null) return;

        bool valid =
            (message.Action == FoldAction && message.Value <= 1) ||
            (message.Action == LiveryAction && ValidLivery(message.Value));
        if (!valid) return;

        Aircraft aircraft = player.Aircraft;
        if (aircraft == null || aircraft.disabled || aircraft.Owner != sender || aircraft.Player != player ||
            player.HQ != aircraft.NetworkHQ || !Kr37Template.Is(aircraft)) return;

        if (!Throttle.Allow(((ulong)aircraft.persistentID.Id << 8) | message.Action, Time.unscaledTime, IntentInterval)) return;
        ApplyServerIntent(aircraft, message.Action, message.Value);
    }

    internal static void ReceiveState(INetworkPlayer sender, Kr37State message)
    {
        if (!MissionProfile.AllowsModule(Kr37Template.Subsystem) || message.Protocol != ProtocolVersion || GameAccess.IsServer()) return;
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.Aircraft }, out Unit unit) || !(unit is Aircraft aircraft)) return;

        if (message.WingFolded <= 1 && aircraft.TryGetComponent(out Kr37Propulsion prop) && prop != null)
            prop.ApplyRemoteWingFold(message.WingFolded == 1);
        if (ValidLivery(message.Livery) && aircraft.TryGetComponent(out Kr37LiverySwapper liv) && liv != null)
            liv.Apply((Kr37LiveryKind)message.Livery);
    }
}
