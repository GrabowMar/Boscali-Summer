using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Core.Net;

/// <summary>
/// Shared wire and ownership helpers for per-aircraft `(Protocol, Action, Value)` intent and state sync channels,
/// keeping each airframe's Mirage `[NetworkMessage]` struct names, fields, and `ProtocolVersion` unchanged.
/// </summary>
internal static class AircraftSystemNet
{
    internal static void WriteByteIntent(NetworkWriter writer, byte protocol, byte action, byte value)
    {
        writer.WriteByte(protocol);
        writer.WriteByte(action);
        writer.WriteByte(value);
    }

    internal static TIntent ReadByteIntent<TIntent>(
        NetworkReader reader,
        byte expectedProtocol,
        Func<byte, TIntent> mismatchFactory,
        Func<byte, byte, byte, TIntent> validFactory)
    {
        byte protocol = reader.ReadByte();
        return protocol != expectedProtocol
            ? mismatchFactory(protocol)
            : validFactory(protocol, reader.ReadByte(), reader.ReadByte());
    }

    internal static bool TryResolveOwnedAircraft(INetworkPlayer sender, out Player player, out Aircraft aircraft)
    {
        player = null;
        aircraft = null;
        if (!GameAccess.IsServer() || !NetChannels.TryResolveSender(sender, out player))
            return false;

        Aircraft owned = player.Aircraft;
        if (owned == null || owned.disabled || owned.Owner != sender || owned.Player != player || player.HQ != owned.NetworkHQ)
            return false;

        aircraft = owned;
        return true;
    }

    internal static bool TryResolveClientAircraft(uint persistentId, out Aircraft aircraft)
    {
        aircraft = null;
        if (GameAccess.IsServer() || persistentId == 0u) return false;
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = persistentId }, out Unit unit) || unit == null)
            return false;
        aircraft = unit as Aircraft;
        return aircraft != null;
    }
}

/// <summary>
/// Reusable host-authoritative `(persistentID, action, value)` intent + periodic/event state broadcast + late-join
/// `ClientAuthenticated` active-aircraft replay channel scheduled on <see cref="CoreLoop"/> without an extra MonoBehaviour.
/// </summary>
internal sealed class AircraftSystemNet<TActive, TIntent, TState> : ITickRunner, ISceneService
    where TActive : UnityEngine.Object
{
    internal delegate void UnpackIntentDelegate(TIntent message, out byte protocol, out byte action, out byte value);
    internal delegate bool BuildStateDelegate(Aircraft aircraft, out TState state);
    internal delegate void UnpackStateHeaderDelegate(TState message, out byte protocol, out uint aircraftId);

    private readonly Func<TActive, Aircraft> ownerOf;
    private readonly Predicate<Aircraft> isValidAircraft;
    private readonly Func<byte, byte, float> actionInterval;
    private readonly Func<byte, byte, byte, TIntent> packIntent;
    private readonly UnpackIntentDelegate unpackIntent;
    private readonly BuildStateDelegate buildState;
    private readonly UnpackStateHeaderDelegate unpackStateHeader;
    private readonly Action<Aircraft, byte, byte> applyServerIntent;
    private readonly Action<Aircraft, TState> applyClientState;
    private readonly string intentReportKey;
    private readonly string stateReportKey;
    private float nextResend;

    public string Subsystem { get; }
    public byte ProtocolVersion { get; }
    public float ResendInterval { get; }
    public List<TActive> Active { get; }
    public SenderThrottle Throttle { get; }

    public AircraftSystemNet(
        string subsystem,
        byte protocolVersion,
        List<TActive> activeList,
        Func<TActive, Aircraft> ownerOf,
        Predicate<Aircraft> isValidAircraft,
        Func<byte, byte, float> actionInterval,
        Func<byte, byte, byte, TIntent> packIntent,
        UnpackIntentDelegate unpackIntent,
        BuildStateDelegate buildState,
        UnpackStateHeaderDelegate unpackStateHeader,
        Action<Aircraft, byte, byte> applyServerIntent,
        Action<Aircraft, TState> applyClientState,
        float resendInterval = 4f,
        int throttleCapacity = 64)
    {
        Subsystem = subsystem;
        ProtocolVersion = protocolVersion;
        ResendInterval = resendInterval > 0f ? resendInterval : 4f;
        Active = activeList ?? new List<TActive>();
        Throttle = new SenderThrottle(throttleCapacity);
        this.ownerOf = ownerOf ?? throw new ArgumentNullException(nameof(ownerOf));
        this.isValidAircraft = isValidAircraft ?? (_ => true);
        this.actionInterval = actionInterval ?? throw new ArgumentNullException(nameof(actionInterval));
        this.packIntent = packIntent ?? throw new ArgumentNullException(nameof(packIntent));
        this.unpackIntent = unpackIntent ?? throw new ArgumentNullException(nameof(unpackIntent));
        this.buildState = buildState ?? throw new ArgumentNullException(nameof(buildState));
        this.unpackStateHeader = unpackStateHeader ?? throw new ArgumentNullException(nameof(unpackStateHeader));
        this.applyServerIntent = applyServerIntent ?? throw new ArgumentNullException(nameof(applyServerIntent));
        this.applyClientState = applyClientState ?? throw new ArgumentNullException(nameof(applyClientState));
        string label = string.IsNullOrEmpty(subsystem) ? typeof(TActive).Name : subsystem;
        intentReportKey = "AircraftNet.Intent." + label;
        stateReportKey = "AircraftNet.State." + label;
    }

    public void Register(
        ModuleContext ctx,
        Action<NetworkWriter, TIntent> writeIntent,
        Func<NetworkReader, TIntent> readIntent,
        Action<NetworkWriter, TState> writeState,
        Func<NetworkReader, TState> readState,
        int resetOrder = 40)
    {
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));
        ctx.AddNetMessage(writeIntent, readIntent, onServer: ReceiveIntent);
        ctx.AddNetMessage(writeState, readState, onClient: ReceiveState);
        BindLifecycle(ctx, resetOrder);
    }

    public void BindLifecycle(ModuleContext ctx, int resetOrder = 40)
    {
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));
        ctx.BindPeerAuth(OnClientAuthenticated, waitForSceneReady: true);
        ctx.AddRunner(this, TickMask.Frame, NetRole.Any, Subsystem, resetOrder);
        if (ctx.Net != null)
        {
            ctx.Net.PeerDisconnected += OnPeerDisconnected;
            ctx.OnTeardown(() => ctx.Net.PeerDisconnected -= OnPeerDisconnected);
        }
        ctx.OnTeardown(ResetStatic);
    }

    public void ResetForScene()
    {
        Throttle.Clear();
        nextResend = 0f;
        PruneDestroyedActive();
    }

    public void ResetStatic()
    {
        Active.Clear();
        Throttle.Clear();
        nextResend = 0f;
    }

    public void SendIntent(Aircraft aircraft, byte action, byte value)
    {
        if (aircraft == null || !IsSubsystemAllowed()) return;
        if (GameAccess.IsServer())
        {
            ApplyAndCheckServer(aircraft, action, value);
            return;
        }
        NetHub hub = NetHub.Live;
        if (hub != null && GameManager.IsLocalAircraft(aircraft))
            hub.SendToServer(packIntent(ProtocolVersion, action, value));
    }

    public void Broadcast(Aircraft aircraft)
    {
        NetHub hub = NetHub.Live;
        if (hub != null && buildState(aircraft, out TState state))
            hub.Broadcast(state, excludeLocalPlayer: true);
    }

    public void OnClientAuthenticated(INetworkPlayer player)
    {
        NetHub hub = NetHub.Live;
        if (!IsSubsystemAllowed() || hub == null || !GameAccess.IsServer()) return;
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = manager != null ? manager.Server : null;
        if (server == null || !server.Active || player == null || player.IsHost ||
            !player.IsAuthenticated || !player.IsConnected)
            return;

        nextResend = Mathf.Min(nextResend, Time.unscaledTime + 1.5f);
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            TActive active = Active[i];
            if (active == null)
            {
                Active.RemoveAt(i);
                continue;
            }
            Aircraft owner = ownerOf(active);
            if (owner != null && buildState(owner, out TState state))
                hub.SendTo(player, state);
        }
    }

    public void ReceiveIntent(INetworkPlayer sender, TIntent message)
    {
        if (!IsSubsystemAllowed()) return;
        unpackIntent(message, out byte protocol, out byte action, out byte value);
        if (protocol != ProtocolVersion) return;

        float interval = actionInterval(action, value);
        if (interval < 0f) return;

        if (!AircraftSystemNet.TryResolveOwnedAircraft(sender, out _, out Aircraft aircraft)) return;
        if (!isValidAircraft(aircraft)) return;

        float now = Time.unscaledTime;
        Throttle.Prune(now);
        ulong key = ((ulong)aircraft.persistentID.Id << 8) | action;
        if (interval > 0f && !Throttle.Allow(key, now, interval)) return;

        ApplyAndCheckServer(aircraft, action, value);
    }

    public void ReceiveState(INetworkPlayer sender, TState message)
    {
        if (!IsSubsystemAllowed() || GameAccess.IsServer()) return;
        if (sender != null && !NetHub.IsCurrentServerPeer(sender)) return;

        unpackStateHeader(message, out byte protocol, out uint aircraftId);
        if (protocol != ProtocolVersion) return;
        if (!AircraftSystemNet.TryResolveClientAircraft(aircraftId, out Aircraft aircraft)) return;

        try
        {
            applyClientState(aircraft, message);
        }
        catch (Exception ex)
        {
            PatchGuard.Report(stateReportKey, ex);
        }
    }

    public void Tick(float dt)
    {
        if (!IsSubsystemAllowed() || GameAccess.NetworkManagerOrNull == null) return;
        float now = Time.unscaledTime;
        Throttle.Prune(now);
        if (now < nextResend || !GameAccess.IsServer()) return;
        nextResend = now + ResendInterval;

        for (int i = Active.Count - 1; i >= 0; i--)
        {
            TActive active = Active[i];
            if (active == null)
            {
                Active.RemoveAt(i);
                continue;
            }
            Aircraft owner = ownerOf(active);
            if (owner != null) Broadcast(owner);
        }
    }

    private void ApplyAndCheckServer(Aircraft aircraft, byte action, byte value)
    {
        try
        {
            applyServerIntent(aircraft, action, value);
        }
        catch (Exception ex)
        {
            PatchGuard.Report(intentReportKey, ex);
        }
    }

    private void OnPeerDisconnected(INetworkPlayer peer)
    {
        if (peer == null || !peer.TryGetPlayer<Player>(out Player player) || player == null) return;
        Aircraft aircraft = player.Aircraft;
        if (aircraft != null && aircraft.persistentID.IsValid)
            Throttle.RemovePrefix(aircraft.persistentID.Id, 8);
    }

    private void PruneDestroyedActive()
    {
        for (int i = Active.Count - 1; i >= 0; i--)
            if (Active[i] == null) Active.RemoveAt(i);
    }

    private bool IsSubsystemAllowed() =>
        string.IsNullOrEmpty(Subsystem) || MissionProfile.AllowsModule(Subsystem);
}
