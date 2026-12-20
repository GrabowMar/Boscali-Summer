using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;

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

internal sealed class Hx42Net : MonoBehaviour, ISceneService
{
    internal const byte ProtocolVersion = 1;
    internal const byte HerbstAction = 0;
    internal const byte LiveryAction = 1;

    private const float IntentInterval = 0.15f;
    private const float ResendInterval = 4f;

    private static readonly SenderThrottle Throttle = new SenderThrottle();
    private static NetHub netHub;
    private static Hx42Net instance;
    private float nextResend;

    internal static void Configure(NetHub hub) => netHub = hub;

    internal static bool ValidLivery(byte value) => value <= (byte)Hx42LiveryKind.HalyardPrimer;

    private void Awake() => instance = this;

    private void OnDestroy()
    {
        ResetForScene();
        if (instance == this) instance = null;
    }

    public void ResetForScene()
    {
        Throttle.Clear();
        Hx42CoilgunGuidance.ClearTrackedBullets();
        nextResend = 0f;
    }

    internal static void ResetStatic()
    {
        Hx42Propulsion.Active.Clear();
        Hx42Propulsion.Jets.Clear();
        Throttle.Clear();
        netHub = null;
    }

    internal static void WriteIntent(NetworkWriter w, Hx42Intent v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Action);
        w.WriteByte(v.Value);
    }

    internal static Hx42Intent ReadIntent(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion
            ? new Hx42Intent { Protocol = protocol }
            : new Hx42Intent { Protocol = protocol, Action = r.ReadByte(), Value = r.ReadByte() };
    }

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

    internal static void SendIntent(Aircraft aircraft, byte action, byte value)
    {
        if (aircraft == null || !MissionProfile.AllowsModule(Hx42Template.Subsystem)) return;
        if (GameAccess.IsServer())
        {
            ApplyServerIntent(aircraft, action, value);
            return;
        }
        if (netHub != null && GameManager.IsLocalAircraft(aircraft))
        {
            netHub.SendToServer(new Hx42Intent
            {
                Protocol = ProtocolVersion,
                Action = action,
                Value = value,
            });
        }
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

    internal static void Broadcast(Aircraft aircraft)
    {
        if (netHub != null && BuildState(aircraft, out Hx42State state))
            netHub.Broadcast(state, excludeLocalPlayer: true);
    }

    internal static void OnClientAuthenticated(INetworkPlayer player)
    {
        if (!MissionProfile.AllowsModule(Hx42Template.Subsystem) || netHub == null) return;
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = manager != null ? manager.Server : null;
        if (server == null || !server.Active || player == null || player == server.LocalPlayer ||
            !player.IsAuthenticated || !player.IsConnected) return;

        if (instance != null) instance.nextResend = Mathf.Min(instance.nextResend, Time.unscaledTime + 1.5f);
        for (int i = Hx42Propulsion.Active.Count - 1; i >= 0; i--)
        {
            Hx42Propulsion prop = Hx42Propulsion.Active[i];
            if (prop == null) { Hx42Propulsion.Active.RemoveAt(i); continue; }
            if (BuildState(prop.Owner, out Hx42State state)) netHub.SendTo(player, state);
        }
    }

    private void Update()
    {
        if (!MissionProfile.AllowsModule(Hx42Template.Subsystem) || GameAccess.NetworkManagerOrNull == null) return;
        Throttle.Prune(Time.unscaledTime);
        if (Time.unscaledTime < nextResend || !GameAccess.IsServer()) return;
        nextResend = Time.unscaledTime + ResendInterval;
        for (int i = Hx42Propulsion.Active.Count - 1; i >= 0; i--)
        {
            Hx42Propulsion prop = Hx42Propulsion.Active[i];
            if (prop == null) { Hx42Propulsion.Active.RemoveAt(i); continue; }
            if (prop.Owner != null) Broadcast(prop.Owner);
        }
    }

    internal static void ReceiveIntent(INetworkPlayer sender, Hx42Intent message)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule(Hx42Template.Subsystem) ||
            message.Protocol != ProtocolVersion || sender == null || !sender.IsAuthenticated || !sender.IsConnected ||
            !sender.TryGetPlayer<Player>(out Player player) || player == null) return;

        bool valid =
            (message.Action == HerbstAction && message.Value <= 1) ||
            (message.Action == LiveryAction && ValidLivery(message.Value));
        if (!valid) return;

        Aircraft aircraft = player.Aircraft;
        if (aircraft == null || aircraft.disabled || aircraft.Owner != sender || aircraft.Player != player ||
            player.HQ != aircraft.NetworkHQ || !Hx42Template.Is(aircraft)) return;

        ulong throttleKey = ((ulong)aircraft.persistentID.Id << 9) | ((ulong)message.Action << 1) |
            (message.Action == HerbstAction ? (ulong)message.Value : 0UL);
        if (!Throttle.Allow(throttleKey, Time.unscaledTime, IntentInterval)) return;
        ApplyServerIntent(aircraft, message.Action, message.Value);
    }

    internal static void ReceiveState(INetworkPlayer sender, Hx42State message)
    {
        if (!MissionProfile.AllowsModule(Hx42Template.Subsystem) || message.Protocol != ProtocolVersion || GameAccess.IsServer())
            return;
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.Aircraft }, out Unit unit) || !(unit is Aircraft aircraft))
            return;

        if (message.HerbstOverride <= 1 && !GameManager.IsLocalAircraft(aircraft) &&
            aircraft.TryGetComponent(out Hx42Propulsion prop) && prop != null)
            prop.ApplyRemoteHerbst(message.HerbstOverride == 1);
        if (ValidLivery(message.Livery) && aircraft.TryGetComponent(out Hx42LiverySwapper liv) && liv != null)
            liv.Apply((Hx42LiveryKind)message.Livery);
    }
}
