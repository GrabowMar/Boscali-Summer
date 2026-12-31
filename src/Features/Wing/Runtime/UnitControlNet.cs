using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Runtime;

internal enum UnitControlNetAction : byte
{
    RequestPossess = 0,
    Release = 1,
    ToggleDeploy = 2,
    ToggleRadar = 3,
    DeployCargo = 4,
    SetFireControlTarget = 5,
    ClearFireControlTarget = 6,
    TriggerCountermeasure = 7,
    SetFireControlArc = 8,
    /// <summary>Buy a unit: UnitId is the airfield's network id, TargetId the definition's place in the encyclopedia.</summary>
    OrderUnit = 9,
    /// <summary>A submarine: TargetId 1 takes her up, 0 lets her dive.</summary>
    Dive = 10,
}

internal enum UnitControlStateMsgKind : byte
{
    LeaseGranted = 0,
    LeaseReleased = 1,
    LeaseDenied = 2,
    ResetAll = 3,
    /// <summary>The answer to the requester's own action: status text in PlayerName, radar state in Reason.</summary>
    ActionResult = 4,
    /// <summary>The requester's unit hit something; Reason 1 is a kill.</summary>
    Hit = 5,
    /// <summary>The requester's unit was hit; PlayerId is the bearing it came from, in degrees.</summary>
    HitFrom = 6,
    /// <summary>The requester's bought unit is there; or, with UnitId 0, Reason is the <see cref="BoscaliSummer.Core.State.UnitOrderProblem"/>.</summary>
    UnitDelivered = 7,
}

[NetworkMessage]
internal struct UnitControlRequestMsg
{
    public byte Protocol;
    public byte Action;
    public uint UnitId;
    public float PosX;
    public float PosY;
    public float PosZ;
    public uint TargetId;
}

[NetworkMessage]
internal struct UnitControlInputMsg
{
    public byte Protocol;
    public uint UnitId;
    public uint Seq;
    public float Throttle;
    public float Steer;
    public float Brake;
    public float AimDirX;
    public float AimDirY;
    public float AimDirZ;
    public float AimPointX;
    public float AimPointY;
    public float AimPointZ;
    public uint TargetId;
    public short SelectedGroup;
    public byte Flags;
    public byte TurretStance;
}

[NetworkMessage]
internal struct UnitControlStateMsg
{
    public byte Protocol;
    public byte Kind;
    public uint UnitId;
    public int PlayerId;
    public string PlayerName;
    public byte Reason;
}

/// <summary>
/// Server-authoritative Mirage networking layer for direct unit possession (<c>ProtocolVersion = 1</c>).
/// <para>
/// Vanilla-client safety: host/singleplayer executes directly in-process and ONLY sends custom
/// <see cref="UnitControlStateMsg"/> packets to Boscali-Summer-capable remote peers (never flooding
/// vanilla clients with unknown Mirage message IDs).
/// </para>
/// </summary>
internal sealed class UnitControlNet
{
    internal const byte ProtocolVersion = 1;
    private const float RequestThrottleSeconds = 0.15f;
    private const float InputThrottleSeconds = 0.025f; // up to 40Hz cap on server
    private const float ClientSendIntervalSeconds = 0.05f; // 20Hz stream

    private const byte FlagFireHeld = 1 << 0;
    private const byte FlagRippleFire = 1 << 1;
    private const byte FlagHasAimPoint = 1 << 2;
    private const byte FlagHeadingHold = 1 << 3;
    private const byte FlagBothThrottle = 1 << 4;
    private const byte FlagHandbrake = 1 << 5;
    private const byte FlagCruiseToggle = 1 << 6;

    private UnitControlService service;
    private NetHub hub;
    private readonly SenderThrottle requestThrottle = new SenderThrottle();
    private readonly SenderThrottle inputThrottle = new SenderThrottle();
    private readonly HashSet<INetworkPlayer> knownBoscaliPeers = new HashSet<INetworkPlayer>();
    private readonly List<UnitControlLease> scratchLeases = new List<UnitControlLease>(16);

    private float nextInputSendTime;
    private uint localInputSeq;
    private int lastSentInputHash;
    private bool lastSentFireHeld;

    public void Configure(UnitControlService owner, ModuleContext ctx)
    {
        service = owner;
        if (hub != null) hub.ModdedPeerHello -= OnModdedHello;
        hub = ctx.Net;
        if (hub != null) hub.ModdedPeerHello += OnModdedHello;
        ctx.BindPeerAuth(OnClientAuthenticated);
        ctx.BindPeerDisconnect(OnPeerDisconnected);
        ctx.Every(1.0f, PruneThrottles, subsystem: "unit-control", label: "UnitControlNet");

        ctx.AddNetMessage<UnitControlRequestMsg>(WriteRequest, ReadRequest, onServer: OnServerRequest);
        ctx.AddNetMessage<UnitControlInputMsg>(WriteInput, ReadInput, onServer: OnServerInput);
        ctx.AddNetMessage<UnitControlStateMsg>(WriteState, ReadState, onClient: OnClientState);

        ctx.OnTeardown(Teardown);
    }

    public void ResetForScene()
    {
        requestThrottle.Clear();
        inputThrottle.Clear();
        knownBoscaliPeers.Clear();
        nextInputSendTime = 0f;
        localInputSeq = 0u;
        lastSentInputHash = 0;
        lastSentFireHeld = false;
    }

    public void Teardown()
    {
        if (hub != null)
        {
            hub.ModdedPeerHello -= OnModdedHello;
            hub = null;
        }
        ResetForScene();
        service = null;
    }

    private void OnPeerDisconnected(INetworkPlayer peer)
    {
        if (peer == null) return;
        knownBoscaliPeers.Remove(peer);
        ulong peerKey = NetChannels.PeerKey(peer);
        requestThrottle.Remove(peerKey);
        inputThrottle.Remove(peerKey);
        if (peer.TryGetPlayer<Player>(out Player player) && player != null)
        {
            ulong id = PlayerIdentity.Of(player);
            if (id != PlayerIdentity.None)
            {
                requestThrottle.Remove(id);
                inputThrottle.Remove(id);
            }
        }
    }

    private void PruneThrottles()
    {
        float now = Time.unscaledTime;
        requestThrottle.Prune(now);
        inputThrottle.Prune(now);
    }

    public bool CanSendClientRequests()
    {
        if (GameAccess.IsServer() || NetHub.Live == null || NetHub.ServerSilent)
            return false;

        NetworkManagerNuclearOption net = GameAccess.NetworkManagerOrNull;
        NetworkClient client = net != null ? net.Client : null;
        return NetHub.CanSendToServer(client);
    }

    public bool SendRequest(UnitControlNetAction action, uint unitId, GlobalPosition worldGlobalPos = default, uint targetId = 0u)
    {
        if (!CanSendClientRequests()) return false;
        NetHub.Live.SendToServer(new UnitControlRequestMsg
        {
            Protocol = ProtocolVersion,
            Action = (byte)action,
            UnitId = unitId,
            PosX = worldGlobalPos.x,
            PosY = worldGlobalPos.y,
            PosZ = worldGlobalPos.z,
            TargetId = targetId,
        });
        return true;
    }

    /// <summary>
    /// Streams remote client controls to server at 20Hz with immediate dispatch on trigger state edges
    /// and per-tick deduplication to avoid Mirage rate-limit drops.
    /// </summary>
    public void SendClientInputIfDue(
        uint unitId,
        in SurfaceControlInput input,
        bool bothThrottleKeysHeld,
        bool handbrakeHeld,
        bool cruiseTogglePressed)
    {
        if (!CanSendClientRequests() || unitId == 0u) return;

        float now = Time.unscaledTime;
        bool triggerEdge = input.FireHeld != lastSentFireHeld || cruiseTogglePressed;
        if (!triggerEdge && now < nextInputSendTime)
            return;

        byte flags = 0;
        if (input.FireHeld) flags |= FlagFireHeld;
        if (input.RippleFire) flags |= FlagRippleFire;
        if (input.HasAimPoint) flags |= FlagHasAimPoint;
        if (input.HeadingHoldActive) flags |= FlagHeadingHold;
        if (bothThrottleKeysHeld) flags |= FlagBothThrottle;
        if (handbrakeHeld) flags |= FlagHandbrake;
        if (cruiseTogglePressed) flags |= FlagCruiseToggle;

        int hash = HashCode.Combine(
            Mathf.RoundToInt(input.Throttle * 100f),
            Mathf.RoundToInt(input.Steer * 100f),
            Mathf.RoundToInt(input.AimDirX * 200f),
            Mathf.RoundToInt(input.AimDirY * 200f),
            Mathf.RoundToInt(input.AimDirZ * 200f),
            input.TargetPersistentId,
            input.SelectedGroupIndex,
            flags);

        // Keepalive at least every 0.4s even when idle so deadman timeout (1.5s) never trips
        if (!triggerEdge && hash == lastSentInputHash && now < nextInputSendTime + 0.35f)
            return;

        nextInputSendTime = now + ClientSendIntervalSeconds;
        lastSentInputHash = hash;
        lastSentFireHeld = input.FireHeld;

        // Convert local AimPoint to floating-origin-safe GlobalPosition on the wire!
        GlobalPosition aimGlobal = input.HasAimPoint
            ? new Vector3(input.AimPointX, input.AimPointY, input.AimPointZ).ToGlobalPosition()
            : default;

        NetHub.Live.SendToServer(new UnitControlInputMsg
        {
            Protocol = ProtocolVersion,
            UnitId = unitId,
            Seq = ++localInputSeq,
            Throttle = Mathf.Clamp(input.Throttle, -1f, 1f),
            Steer = Mathf.Clamp(input.Steer, -1f, 1f),
            Brake = Mathf.Clamp01(input.Brake),
            AimDirX = input.AimDirX,
            AimDirY = input.AimDirY,
            AimDirZ = input.AimDirZ,
            AimPointX = aimGlobal.x,
            AimPointY = aimGlobal.y,
            AimPointZ = aimGlobal.z,
            TargetId = input.TargetPersistentId,
            SelectedGroup = (short)Math.Clamp(input.SelectedGroupIndex, -1, short.MaxValue),
            Flags = flags,
            TurretStance = (byte)input.TurretStance,
        });
    }

    public void NotifyPeerLeaseState(INetworkPlayer peer, UnitControlStateMsgKind kind, uint unitId, int playerId, string playerName, byte reason = 0)
    {
        if (!GameAccess.IsServer() || peer == null || !peer.IsConnected || !peer.IsAuthenticated)
            return;

        SendStateTo(peer, new UnitControlStateMsg
        {
            Protocol = ProtocolVersion,
            Kind = (byte)kind,
            UnitId = unitId,
            PlayerId = playerId,
            PlayerName = NetText.Clip(playerName, 32),
            Reason = reason,
        });
    }

    public void BroadcastLeaseStateToModdedPeers(
        UnitControlStateMsgKind kind,
        uint unitId,
        int playerId,
        string playerName,
        byte reason = 0,
        INetworkPlayer excludePeer = null)
    {
        if (!GameAccess.IsServer()) return;
        if (hub != null) knownBoscaliPeers.UnionWith(hub.Modded); // cleared per scene, and hellos are not repeated
        if (knownBoscaliPeers.Count == 0) return;

        var msg = new UnitControlStateMsg
        {
            Protocol = ProtocolVersion,
            Kind = (byte)kind,
            UnitId = unitId,
            PlayerId = playerId,
            PlayerName = NetText.Clip(playerName, 32),
            Reason = reason,
        };

        foreach (INetworkPlayer peer in knownBoscaliPeers)
        {
            if (peer != null && peer != excludePeer && peer.IsConnected && peer.IsAuthenticated && !peer.IsHost)
                SendStateTo(peer, msg);
        }
    }

    private void OnClientAuthenticated(INetworkPlayer sender)
    {
        // Note: Do NOT proactively push custom messages to unknown joiners who might be vanilla clients!
        // Vanilla clients charge unknown message IDs with SetError(60, RpcSync).
        // Peers join knownBoscaliPeers as soon as they send any valid ProtocolVersion UnitControl message.
        if (sender == null || !sender.IsConnected)
            knownBoscaliPeers.Remove(sender);
    }

    private void OnServerRequest(INetworkPlayer sender, UnitControlRequestMsg msg)
    {
        if (!MissionProfile.AllowsModule("unit-control") || !GameAccess.IsServer() || service == null) return;
        if (sender == null || !sender.IsConnected || !sender.IsAuthenticated) return;
        if (msg.Protocol != ProtocolVersion) return;
        if (!float.IsFinite(msg.PosX) || !float.IsFinite(msg.PosY) || !float.IsFinite(msg.PosZ)) return;
        if (!sender.TryGetPlayer<Player>(out Player player) || player == null) return;

        ulong senderId = NetChannels.SenderKey(sender, player);
        // The pilot's game has already applied these, so a dropped one leaves host and pilot apart.
        var action = (UnitControlNetAction)msg.Action;
        bool applied = action == UnitControlNetAction.Release || action == UnitControlNetAction.SetFireControlTarget ||
            action == UnitControlNetAction.ClearFireControlTarget || action == UnitControlNetAction.SetFireControlArc;
        if (!requestThrottle.Allow(senderId, Time.unscaledTime, RequestThrottleSeconds, enforce: !applied))
            return;

        bool newlyRegistered = knownBoscaliPeers.Add(sender);
        if (newlyRegistered)
            SendExistingLeasesSnapshot(sender);

        service.HandleServerNetRequest(sender, player, msg);
    }

    private void OnServerInput(INetworkPlayer sender, UnitControlInputMsg msg)
    {
        if (!MissionProfile.AllowsModule("unit-control") || !GameAccess.IsServer() || service == null) return;
        if (sender == null || !sender.IsConnected || !sender.IsAuthenticated) return;
        if (msg.Protocol != ProtocolVersion) return;
        // A NaN from the joiner would stick in the turret's traverse and elevation, even after they let go.
        if (!float.IsFinite(msg.Throttle) || !float.IsFinite(msg.Steer) || !float.IsFinite(msg.Brake) ||
            !float.IsFinite(msg.AimDirX) || !float.IsFinite(msg.AimDirY) || !float.IsFinite(msg.AimDirZ) ||
            !float.IsFinite(msg.AimPointX) || !float.IsFinite(msg.AimPointY) || !float.IsFinite(msg.AimPointZ)) return;
        if (!sender.TryGetPlayer<Player>(out Player player) || player == null) return;

        ulong senderId = NetChannels.SenderKey(sender, player);
        // A cruise press travels in this one packet only, so the spacing rule must not drop it.
        if (!inputThrottle.Allow(senderId, Time.unscaledTime, InputThrottleSeconds, enforce: (msg.Flags & FlagCruiseToggle) == 0))
            return;

        knownBoscaliPeers.Add(sender);

        var input = new SurfaceControlInput
        {
            Throttle = Mathf.Clamp(msg.Throttle, -1f, 1f),
            Steer = Mathf.Clamp(msg.Steer, -1f, 1f),
            Brake = Mathf.Clamp01(msg.Brake),
            AimDirX = msg.AimDirX,
            AimDirY = msg.AimDirY,
            AimDirZ = msg.AimDirZ,
            AimPointX = msg.AimPointX,
            AimPointY = msg.AimPointY,
            AimPointZ = msg.AimPointZ,
            HasAimPoint = (msg.Flags & FlagHasAimPoint) != 0,
            TargetPersistentId = msg.TargetId,
            SelectedGroupIndex = msg.SelectedGroup,
            FireHeld = (msg.Flags & FlagFireHeld) != 0,
            RippleFire = (msg.Flags & FlagRippleFire) != 0,
            HeadingHoldActive = (msg.Flags & FlagHeadingHold) != 0,
            TurretStance = msg.TurretStance <= 2 ? (TurretAiStance)msg.TurretStance : TurretAiStance.Defense,
            Seq = msg.Seq,
        };

        bool bothThrottle = (msg.Flags & FlagBothThrottle) != 0;
        bool handbrake = (msg.Flags & FlagHandbrake) != 0;
        bool cruiseToggle = (msg.Flags & FlagCruiseToggle) != 0;

        service.HandleServerNetInput(player, msg.UnitId, in input, bothThrottle, handbrake, cruiseToggle);
    }

    private void OnClientState(INetworkPlayer sender, UnitControlStateMsg msg)
    {
        if (service == null || GameAccess.IsServer()) return;
        if (!MissionProfile.AllowsModule("unit-control") && msg.Kind != (byte)UnitControlStateMsgKind.ResetAll) return;
        if (msg.Protocol != ProtocolVersion) return;
        if (!NetHub.IsCurrentServerPeer(sender)) return;

        service.HandleClientNetState(msg);
    }

    // A joining player sees who drives what without having to ask for a unit first.
    private void OnModdedHello(INetworkPlayer peer)
    {
        if (!GameAccess.IsServer()) return;
        knownBoscaliPeers.Add(peer);
        SendExistingLeasesSnapshot(peer);
    }

    private void SendExistingLeasesSnapshot(INetworkPlayer peer)
    {
        if (service == null) return;
        scratchLeases.Clear();
        service.CollectActiveLeases(scratchLeases);
        for (int i = 0; i < scratchLeases.Count; i++)
        {
            UnitControlLease l = scratchLeases[i];
            NotifyPeerLeaseState(peer, UnitControlStateMsgKind.LeaseGranted, l.UnitId, l.PlayerId, l.PlayerName);
        }
    }

    private static void SendStateTo(INetworkPlayer peer, UnitControlStateMsg msg)
    {
        try
        {
            if (NetHub.Live != null) NetHub.Live.SendTo(peer, msg);
            else peer.Send(msg);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("UnitControl.SendStateTo", ex);
        }
    }

    private static void WriteRequest(NetworkWriter writer, UnitControlRequestMsg value)
    {
        writer.WriteByte(value.Protocol);
        writer.WriteByte(value.Action);
        writer.WritePackedUInt32(value.UnitId);
        writer.WriteSingle(value.PosX);
        writer.WriteSingle(value.PosY);
        writer.WriteSingle(value.PosZ);
        writer.WritePackedUInt32(value.TargetId);
    }

    private static UnitControlRequestMsg ReadRequest(NetworkReader reader)
    {
        byte proto = reader.ReadByte();
        if (proto != ProtocolVersion) return new UnitControlRequestMsg { Protocol = proto };
        return new UnitControlRequestMsg
        {
            Protocol = proto,
            Action = reader.ReadByte(),
            UnitId = reader.ReadPackedUInt32(),
            PosX = reader.ReadSingle(),
            PosY = reader.ReadSingle(),
            PosZ = reader.ReadSingle(),
            TargetId = reader.ReadPackedUInt32(),
        };
    }

    private static void WriteInput(NetworkWriter writer, UnitControlInputMsg value)
    {
        writer.WriteByte(value.Protocol);
        writer.WritePackedUInt32(value.UnitId);
        writer.WritePackedUInt32(value.Seq);
        writer.WriteSingle(value.Throttle);
        writer.WriteSingle(value.Steer);
        writer.WriteSingle(value.Brake);
        writer.WriteSingle(value.AimDirX);
        writer.WriteSingle(value.AimDirY);
        writer.WriteSingle(value.AimDirZ);
        writer.WriteSingle(value.AimPointX);
        writer.WriteSingle(value.AimPointY);
        writer.WriteSingle(value.AimPointZ);
        writer.WritePackedUInt32(value.TargetId);
        writer.WritePackedInt32(value.SelectedGroup);
        writer.WriteByte(value.Flags);
        writer.WriteByte(value.TurretStance);
    }

    private static UnitControlInputMsg ReadInput(NetworkReader reader)
    {
        byte proto = reader.ReadByte();
        if (proto != ProtocolVersion) return new UnitControlInputMsg { Protocol = proto };
        return new UnitControlInputMsg
        {
            Protocol = proto,
            UnitId = reader.ReadPackedUInt32(),
            Seq = reader.ReadPackedUInt32(),
            Throttle = reader.ReadSingle(),
            Steer = reader.ReadSingle(),
            Brake = reader.ReadSingle(),
            AimDirX = reader.ReadSingle(),
            AimDirY = reader.ReadSingle(),
            AimDirZ = reader.ReadSingle(),
            AimPointX = reader.ReadSingle(),
            AimPointY = reader.ReadSingle(),
            AimPointZ = reader.ReadSingle(),
            TargetId = reader.ReadPackedUInt32(),
            SelectedGroup = (short)Math.Clamp(reader.ReadPackedInt32(), -1, short.MaxValue),
            Flags = reader.ReadByte(),
            TurretStance = reader.ReadByte(),
        };
    }

    private static void WriteState(NetworkWriter writer, UnitControlStateMsg value)
    {
        writer.WriteByte(value.Protocol);
        writer.WriteByte(value.Kind);
        writer.WritePackedUInt32(value.UnitId);
        writer.WritePackedInt32(value.PlayerId);
        writer.WriteString(NetText.Clip(value.PlayerName, 32));
        writer.WriteByte(value.Reason);
    }

    private static UnitControlStateMsg ReadState(NetworkReader reader)
    {
        byte proto = reader.ReadByte();
        if (proto != ProtocolVersion) return new UnitControlStateMsg { Protocol = proto };
        return new UnitControlStateMsg
        {
            Protocol = proto,
            Kind = reader.ReadByte(),
            UnitId = reader.ReadPackedUInt32(),
            PlayerId = reader.ReadPackedInt32(),
            PlayerName = NetText.Clip(reader.ReadString(), 32),
            Reason = reader.ReadByte(),
        };
    }
}
