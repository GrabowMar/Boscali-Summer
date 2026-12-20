using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Airframes.Domain;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;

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

internal sealed class Cb43Net : MonoBehaviour, ISceneService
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
    private const float ResendInterval = 4f;

    private static readonly SenderThrottle Throttle = new SenderThrottle();
    private static NetHub netHub;
    private static Cb43Net instance;
    private float nextResend;

    internal static readonly List<Cb43Systems> Active = new List<Cb43Systems>();

    internal static void Configure(NetHub hub) => netHub = hub;

    internal static bool ValidEngineMode(byte value) => value <= (byte)Cb43EngineMode.SupersonicDash;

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
        netHub = null;
    }

    internal static void WriteIntent(NetworkWriter w, Cb43Intent v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Action);
        w.WriteByte(v.Value);
    }

    internal static Cb43Intent ReadIntent(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion
            ? new Cb43Intent { Protocol = protocol }
            : new Cb43Intent { Protocol = protocol, Action = r.ReadByte(), Value = r.ReadByte() };
    }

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

    internal static void SendIntent(Aircraft aircraft, byte action, byte value)
    {
        if (aircraft == null || !MissionProfile.AllowsModule(Cb43Domain.Subsystem)) return;
        if (GameAccess.IsServer())
        {
            ApplyServerIntent(aircraft, action, value);
            return;
        }
        if (netHub != null && GameManager.IsLocalAircraft(aircraft))
        {
            netHub.SendToServer(new Cb43Intent
            {
                Protocol = ProtocolVersion,
                Action = action,
                Value = value,
            });
        }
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

    internal static void Broadcast(Aircraft aircraft)
    {
        if (netHub != null && BuildState(aircraft, out Cb43State state))
            netHub.Broadcast(state, excludeLocalPlayer: true);
    }

    internal static void OnClientAuthenticated(INetworkPlayer player)
    {
        if (!MissionProfile.AllowsModule(Cb43Domain.Subsystem) || netHub == null) return;
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = manager != null ? manager.Server : null;
        if (server == null || !server.Active || player == null || player == server.LocalPlayer ||
            !player.IsAuthenticated || !player.IsConnected) return;

        if (instance != null) instance.nextResend = Mathf.Min(instance.nextResend, Time.unscaledTime + 1.5f);
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            Cb43Systems sys = Active[i];
            if (sys == null) { Active.RemoveAt(i); continue; }
            if (BuildState(sys.Owner, out Cb43State state)) netHub.SendTo(player, state);
        }
    }

    private void Update()
    {
        if (!MissionProfile.AllowsModule(Cb43Domain.Subsystem) || GameAccess.NetworkManagerOrNull == null) return;
        Throttle.Prune(Time.unscaledTime);
        if (Time.unscaledTime < nextResend || !GameAccess.IsServer()) return;
        nextResend = Time.unscaledTime + ResendInterval;
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            Cb43Systems sys = Active[i];
            if (sys == null) { Active.RemoveAt(i); continue; }
            if (sys.Owner != null) Broadcast(sys.Owner);
        }
    }

    internal static void ReceiveIntent(INetworkPlayer sender, Cb43Intent message)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule(Cb43Domain.Subsystem) ||
            message.Protocol != ProtocolVersion || sender == null || !sender.IsAuthenticated || !sender.IsConnected ||
            !sender.TryGetPlayer<Player>(out Player player) || player == null) return;

        bool valid =
            (message.Action == EngineModeAction && ValidEngineMode(message.Value)) ||
            (message.Action == PreOpenBaysAction && message.Value <= 1) ||
            (message.Action == RampHeldAction && message.Value <= 1) ||
            (message.Action == DircmAction && message.Value <= 1);
        if (!valid) return;

        Aircraft aircraft = player.Aircraft;
        if (aircraft == null || aircraft.disabled || aircraft.Owner != sender || aircraft.Player != player ||
            player.HQ != aircraft.NetworkHQ || !Cb43Template.Is(aircraft)) return;

        ulong throttleKey = ((ulong)aircraft.persistentID.Id << 8) | message.Action;
        if (!Throttle.Allow(throttleKey, Time.unscaledTime, IntentInterval)) return;
        ApplyServerIntent(aircraft, message.Action, message.Value);
    }

    internal static void ReceiveState(INetworkPlayer sender, Cb43State message)
    {
        if (!MissionProfile.AllowsModule(Cb43Domain.Subsystem) || message.Protocol != ProtocolVersion || GameAccess.IsServer())
            return;
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.Aircraft }, out Unit unit) || !(unit is Aircraft aircraft))
            return;
        if (!aircraft.TryGetComponent(out Cb43Systems sys) || sys == null) return;

        Cb43EngineMode mode = ValidEngineMode(message.EngineMode) ? (Cb43EngineMode)message.EngineMode : Cb43EngineMode.Auto;
        sys.ApplyRemoteState(
            mode,
            (message.Flags & FlagPreOpenBays) != 0,
            (message.Flags & FlagRampHeld) != 0,
            (message.Flags & FlagDircmEnabled) != 0);
    }
}
