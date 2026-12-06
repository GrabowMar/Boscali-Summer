using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime;

[NetworkMessage]
internal struct SupportRequestMessage
{
    public byte Protocol;
    public int RequestId;
    public byte Action;
    public float X;
    public float Y;
    public float Z;
}

[NetworkMessage]
internal struct SupportResultMessage
{
    public byte Protocol;
    public int RequestId;
    public byte Action;
    public byte Result;
    public float CooldownSeconds;
    public float Radius;
    public float Duration;
    public int Contacts;
    public float X;
    public float Y;
    public float Z;
}

[NetworkMessage]
internal struct CruiseWaypointMessage
{
    public byte Protocol;
    public int RequestId;
    public float X;
    public float Z;
    public bool Clear;
}

[NetworkMessage]
internal struct CruiseLegsMessage
{
    public byte Protocol;
    public int RequestId;
    public ulong OwnerId;
    public byte Result;
    public string FactionName;
    public byte LegCount;
    public float[] X;
    public float[] Z;
    public bool Dive;
    public float Tti;
}

[NetworkMessage]
internal struct SupportSnapshotMessage
{
    public const int MaxCooldowns = 32;
    public const int MaxStrikes = 8;

    public byte Protocol;
    public byte CooldownCount;
    public byte[] CooldownAction;
    public float[] CooldownRemaining;
    public byte StrikeCount;
    public int[] StrikeRequestId;
    public byte[] StrikeAction;
    public float[] StrikeX;
    public float[] StrikeY;
    public float[] StrikeZ;
    public float[] StrikeRadius;
    public float[] StrikeEta;
    public float[] StrikeDuration;
}

[NetworkMessage]
internal struct SpaceCommandMessage { public SpaceCommand Command; }

[NetworkMessage]
internal struct SpaceReplyMessage { public SpaceReply Reply; }

[NetworkMessage]
internal struct SpaceStateMessage { public SpaceStateData Data; }

[NetworkMessage]
internal struct CyberStateMessage { public CyberStateData Data; }

[NetworkMessage]
internal struct SofStateMessage { public SofStateData Data; }

[NetworkMessage]
internal struct OpsStateMessage { public OpsStateData Data; }

[NetworkMessage]
internal struct FrontStateMessage { public FrontStateData Data; }

internal sealed class SupportNet
{
    internal const byte ProtocolVersion = 53;

    private const float QueryInterval = 0.4f;
    private const float RequestInterval = 0.15f;
    private const float SpaceMutateInterval = 0.08f;
    private const float SpaceSyncInterval = 0.25f;
    private const float PendingAuthTimeout = 30f;
    private const int MaxPendingAuth = 32;

    private struct PendingAuth { public INetworkPlayer Conn; public float ExpiresAt; }

    private readonly SenderThrottle requestThrottle = new SenderThrottle(64);
    private readonly SenderThrottle waypointThrottle = new SenderThrottle(64);
    private readonly SenderThrottle spaceMutateThrottle = new SenderThrottle(64);
    private readonly SenderThrottle spaceSyncThrottle = new SenderThrottle(256);
    private readonly List<PendingAuth> pendingAuth = new List<PendingAuth>(8);
    private readonly SupportManager manager;

    private sealed class WireWriter : ISpaceWriter
    {
        public NetworkWriter W;
        public void WriteByte(byte value) => W.WriteByte(value);
    }

    internal sealed class WireReader
    {
        public NetworkReader R;
        public int Remaining => Math.Max(0, (R.BitLength - R.BitPosition) >> 3);
        public bool TryReadByte(out byte value)
        {
            if (Remaining < 1) { value = 0; return false; }
            value = R.ReadByte();
            return true;
        }
    }

    private static readonly WireWriter WireOut = new WireWriter();
    private static readonly WireReader WireIn = new WireReader();

    public SupportNet(SupportManager support)
    {
        manager = support;
    }

    public void Register(ModuleContext ctx)
    {
        ctx.AddNetMessage<SupportRequestMessage>(WriteRequest, ReadRequest, onServer: ReceiveRequest);
        ctx.AddNetMessage<SupportResultMessage>(WriteResult, ReadResult, onClient: ReceiveResult);
        ctx.AddNetMessage<CruiseWaypointMessage>(WriteWaypoint, ReadWaypoint, onServer: ReceiveWaypoint);
        ctx.AddNetMessage<CruiseLegsMessage>(WriteCruiseLegs, ReadCruiseLegs, onClient: ReceiveCruiseLegs);
        ctx.AddNetMessage<SupportSnapshotMessage>(WriteSnapshot, ReadSnapshot, onClient: ReceiveSnapshot);
        ctx.AddNetMessage<SpaceCommandMessage>(WriteSpaceCommand, ReadSpaceCommand, onServer: ReceiveSpaceCommand);
        ctx.AddNetMessage<SpaceReplyMessage>(WriteSpaceReply, ReadSpaceReply, onClient: ReceiveSpaceReply);

        ctx.AddNetMessage<SpaceStateMessage>(
            StateWriter<SpaceStateMessage, SpaceStateData>(v => v.Data, () => new SpaceStateData { Protocol = ProtocolVersion }, SpaceWire.WriteState),
            StateReader<SpaceStateMessage, SpaceStateData>(d => new SpaceStateMessage { Data = d }, SpaceWire.ReadState),
            onClient: ReceiveSpaceState);
        ctx.AddNetMessage<CyberStateMessage>(
            StateWriter<CyberStateMessage, CyberStateData>(v => v.Data, () => new CyberStateData { Protocol = ProtocolVersion }, CyberWire.WriteState),
            StateReader<CyberStateMessage, CyberStateData>(d => new CyberStateMessage { Data = d }, CyberWire.ReadState),
            onClient: ReceiveCyberState);
        ctx.AddNetMessage<SofStateMessage>(
            StateWriter<SofStateMessage, SofStateData>(v => v.Data, () => new SofStateData { Protocol = ProtocolVersion }, SofWire.WriteState),
            StateReader<SofStateMessage, SofStateData>(d => new SofStateMessage { Data = d }, SofWire.ReadState),
            onClient: ReceiveSofState);
        ctx.AddNetMessage<OpsStateMessage>(
            StateWriter<OpsStateMessage, OpsStateData>(v => v.Data, () => new OpsStateData { Protocol = ProtocolVersion }, OpsWire.WriteState),
            StateReader<OpsStateMessage, OpsStateData>(d => new OpsStateMessage { Data = d }, OpsWire.ReadState),
            onClient: ReceiveOpsState);
        ctx.AddNetMessage<FrontStateMessage>(
            StateWriter<FrontStateMessage, FrontStateData>(v => v.Data, () => new FrontStateData { Protocol = ProtocolVersion }, FrontWire.WriteState),
            StateReader<FrontStateMessage, FrontStateData>(d => new FrontStateMessage { Data = d }, FrontWire.ReadState),
            onClient: ReceiveFrontState);

        void OnClientState(bool active)
        {
            if (active && manager != null) manager.OnSpaceLinked();
        }
        void OnServerState(bool _) => Clear();

        NetHub.ClientStateChanged += OnClientState;
        NetHub.ServerStateChanged += OnServerState;
        ctx.Net.ClientAuthenticated += OnClientAuthenticated;
        ctx.OnTeardown(() =>
        {
            NetHub.ClientStateChanged -= OnClientState;
            NetHub.ServerStateChanged -= OnServerState;
            ctx.Net.ClientAuthenticated -= OnClientAuthenticated;
            Clear();
        });

        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        if (network != null && network.Client != null && network.Client.MessageHandler != null && manager != null)
            manager.OnSpaceLinked();
    }

    public void Clear()
    {
        requestThrottle.Clear();
        waypointThrottle.Clear();
        spaceMutateThrottle.Clear();
        spaceSyncThrottle.Clear();
        pendingAuth.Clear();
    }

    private void OnClientAuthenticated(INetworkPlayer conn)
    {
        if (!GameAccess.IsServer() || conn == null || !conn.IsAuthenticated || manager == null) return;
        if (GameManager.GetLocalPlayer<Player>(out Player local) && local != null && ReferenceEquals(local.Owner, conn)) return;
        if (conn.TryGetPlayer<Player>(out Player player) && player != null && player.HQ != null)
        {
            PushLateJoin(player, conn);
            return;
        }
        float expires = Time.unscaledTime + PendingAuthTimeout;
        for (int i = 0; i < pendingAuth.Count; i++)
        {
            if (ReferenceEquals(pendingAuth[i].Conn, conn))
            {
                pendingAuth[i] = new PendingAuth { Conn = conn, ExpiresAt = expires };
                return;
            }
        }
        if (pendingAuth.Count >= MaxPendingAuth) pendingAuth.RemoveAt(0);
        pendingAuth.Add(new PendingAuth { Conn = conn, ExpiresAt = expires });
    }

    internal void TickPendingAuth()
    {
        if (!GameAccess.IsServer()) return;
        float wall = Time.unscaledTime;
        requestThrottle.Prune(wall);
        waypointThrottle.Prune(wall);
        spaceMutateThrottle.Prune(wall);
        spaceSyncThrottle.Prune(wall);
        for (int i = pendingAuth.Count - 1; i >= 0; i--)
        {
            PendingAuth entry = pendingAuth[i];
            if (entry.Conn == null || !entry.Conn.IsAuthenticated || wall >= entry.ExpiresAt)
            {
                pendingAuth.RemoveAt(i);
                continue;
            }
            if (entry.Conn.TryGetPlayer<Player>(out Player player) && player != null && player.HQ != null)
            {
                pendingAuth.RemoveAt(i);
                PushLateJoin(player, entry.Conn);
            }
        }
    }

    private void PushLateJoin(Player player, INetworkPlayer conn)
    {
        if (manager == null || player == null || player.HQ == null || conn == null || !conn.IsAuthenticated) return;
        manager.SpaceNet?.PushSnapshot(player);
        conn.Send(manager.BuildSnapshot(player));
        manager.SendLateJoinCruiseLegs(player, conn);
    }

    private static ulong SenderKey(INetworkPlayer sender, Player player)
    {
        ulong id = PlayerIdentity.Of(player);
        return id != PlayerIdentity.None ? id : (1UL << 63) | unchecked((uint)sender.GetHashCode());
    }

    private static bool TryAuthenticatedPlayer(INetworkPlayer sender, out Player player)
    {
        player = null;
        return GameAccess.IsServer() && sender != null && sender.IsAuthenticated &&
            sender.TryGetPlayer<Player>(out player) && player != null && player.HQ != null &&
            ReferenceEquals(player.Owner, sender);
    }

    public void Request(int requestId, SupportActionId action, GlobalPosition target)
    {
        var message = new SupportRequestMessage
        {
            Protocol = ProtocolVersion,
            RequestId = requestId,
            Action = (byte)action,
            X = target.x,
            Y = target.y,
            Z = target.z
        };

        if (GameAccess.IsServer())
        {
            if (!GameManager.GetLocalPlayer<Player>(out Player local) || local == null)
            {
                manager.ReportOffline();
                return;
            }
            SupportResult result = manager.Evaluate(local, message);
            SupportResultMessage reply = Reply(message, result, manager.ServerCooldownFor(local, action), local);
            if (result == SupportResult.Accepted) manager.RecordServerStrike(local.HQ, reply);
            manager.ReceiveResult(reply);
            return;
        }

        NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
        NetworkClient client = networkManager != null ? networkManager.Client : null;
        if (client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated)
        {
            manager.ReportOffline();
            return;
        }
        client.Send(message);
    }

    private SupportResultMessage Reply(
        SupportRequestMessage request, SupportResult result, float cooldown, Player player)
    {
        var action = (SupportActionId)request.Action;
        var target = new GlobalPosition(request.X, request.Y, request.Z);
        float radius = manager.GetEffectRadius(action);
        if (action == SupportActionId.Fortify && result == SupportResult.Accepted)
        {
            Airbase zone = SupportTargeting.NearestOwnedAirbase(player, target.ToLocalPosition(), out _);
            if (zone != null)
            {
                target = (zone.center != null ? zone.center.position : zone.transform.position).ToGlobalPosition();
                radius = zone.GetRadius();
            }
        }
        int contacts = manager.TakeContacts(request.RequestId);
        float tti = manager.TakeTti(request.RequestId);
        return new SupportResultMessage
        {
            Protocol = ProtocolVersion, RequestId = request.RequestId, Action = request.Action,
            Result = (byte)result, CooldownSeconds = SupportManager.IsFreeCall(action) ? 0f
                : result == SupportResult.Accepted ? cooldown
                : result == SupportResult.Cooldown ? manager.ServerCooldownRemaining(player, action) : 0f,
            Radius = radius, X = target.x, Y = target.y, Z = target.z,
            Contacts = contacts < 0 ? 0 : contacts,
            Duration = action == SupportActionId.Prsm || action == SupportActionId.Cruise ? ClampTti(tti) :
                action == SupportActionId.Emp ? SupportEffectPolicy.EmpDuration :
                action == SupportActionId.FlareMissile ? manager.Settings.FlareBarrageDuration.Value :
                action == SupportActionId.JtacMark ? manager.Settings.JtacMarkDuration.Value : 10f
        };
    }

    private static float ClampTti(float tti) => Math.Clamp(tti, 0f, 60f);

    private void ReceiveRequest(INetworkPlayer sender, SupportRequestMessage request)
    {
        if (request.Protocol != ProtocolVersion || !TryAuthenticatedPlayer(sender, out Player player)) return;
        if (!requestThrottle.Allow(SenderKey(sender, player), Time.unscaledTime, RequestInterval)) return;
        SupportResult result = manager.Evaluate(player, request);
        SupportResultMessage reply = Reply(request, result, manager.ServerCooldownFor(player, (SupportActionId)request.Action), player);
        if (result == SupportResult.Accepted) manager.RecordServerStrike(player.HQ, reply);
        sender.Send(reply);
    }

    private void ReceiveResult(INetworkPlayer _, SupportResultMessage result)
    {
        if (result.Protocol == ProtocolVersion) manager.ReceiveResult(result);
    }

    internal bool RequestSpace(SpaceCommand command)
    {
        if (GameAccess.IsServer())
        {
            if (!GameManager.GetLocalPlayer<Player>(out Player local) || local == null) return false;
            manager.SpaceNet?.Receive(local, command);
            return true;
        }
        NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
        NetworkClient client = networkManager != null ? networkManager.Client : null;
        if (client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated) return false;
        client.Send(new SpaceCommandMessage { Command = command });
        return true;
    }

    internal bool RequestWaypoint(int requestId, GlobalPosition leg, bool clear)
    {
        if (GameAccess.IsServer())
        {
            if (!GameManager.GetLocalPlayer<Player>(out Player local) || local == null) return false;
            manager.ApplyWaypoint(local, requestId, leg, clear);
            return true;
        }
        NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
        NetworkClient client = networkManager != null ? networkManager.Client : null;
        if (client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated) return false;
        client.Send(new CruiseWaypointMessage
        {
            Protocol = ProtocolVersion, RequestId = requestId, X = leg.x, Z = leg.z, Clear = clear
        });
        return true;
    }

    internal void SendSpaceReply(Player player, SpaceReply reply)
    {
        if (player == null) return;
        if (GameAccess.IsServer() && GameManager.GetLocalPlayer<Player>(out Player local) && ReferenceEquals(local, player))
        {
            manager.QueueSpaceReply(reply);
            return;
        }
        if (player.Owner != null) player.Owner.Send(new SpaceReplyMessage { Reply = reply });
    }

    internal void SendSpaceState(Player player, SpaceStateData data)
    {
        if (player == null || data == null) return;
        if (GameAccess.IsServer() && GameManager.GetLocalPlayer<Player>(out Player local) && ReferenceEquals(local, player))
        {
            manager.ReceiveSpaceState(data);
            return;
        }
        if (player.Owner != null) player.Owner.Send(new SpaceStateMessage { Data = data });
    }

    internal void SendFactionState<TData, TMsg>(Player player, TData data, MirrorFeed<TData> feed, TMsg message) where TData : FactionStateData<TData>, new()
    {
        if (player == null || data == null) return;
        if (GameAccess.IsServer() && GameManager.GetLocalPlayer<Player>(out Player local) && ReferenceEquals(local, player))
        {
            feed.Receive(data);
            return;
        }
        if (player.Owner != null) player.Owner.Send(message);
    }

    private void ReceiveOpsState(INetworkPlayer _, OpsStateMessage message)
    {
        if (message.Data != null && message.Data.Protocol == ProtocolVersion) manager.OpsFeed.Receive(message.Data);
    }

    private void ReceiveFrontState(INetworkPlayer _, FrontStateMessage message)
    {
        if (message.Data != null && message.Data.Protocol == ProtocolVersion) manager.FrontFeed.Receive(message.Data);
    }

    private void ReceiveSofState(INetworkPlayer _, SofStateMessage message)
    {
        if (message.Data != null && message.Data.Protocol == ProtocolVersion) manager.SofFeed.Receive(message.Data);
    }

    private void ReceiveCyberState(INetworkPlayer _, CyberStateMessage message)
    {
        if (message.Data != null && message.Data.Protocol == ProtocolVersion) manager.CyberFeed.Receive(message.Data);
    }

    private void ReceiveSnapshot(INetworkPlayer _, SupportSnapshotMessage message)
    {
        if (message.Protocol == ProtocolVersion) manager.ReceiveSnapshot(message);
    }

    private void ReceiveSpaceCommand(INetworkPlayer sender, SpaceCommandMessage message)
    {
        if (message.Command.Protocol != ProtocolVersion || message.Command.Kind == SpaceCommandKind.None ||
            !TryAuthenticatedPlayer(sender, out Player player) || PlayerIdentity.Of(player) == PlayerIdentity.None) return;
        ulong key = SenderKey(sender, player);
        float wall = Time.unscaledTime;
        bool allowed = message.Command.Mutating
            ? spaceMutateThrottle.Allow(key, wall, SpaceMutateInterval)
            : spaceSyncThrottle.Allow(key ^ ((ulong)message.Command.Kind * 0x9E3779B97F4A7C15UL), wall, SpaceSyncInterval);
        if (!allowed) return;
        manager.SpaceNet?.Receive(player, message.Command);
    }

    private void ReceiveSpaceReply(INetworkPlayer _, SpaceReplyMessage message)
    {
        if (message.Reply.Protocol == ProtocolVersion) manager.ReceiveSpaceReply(message.Reply);
    }

    private void ReceiveSpaceState(INetworkPlayer _, SpaceStateMessage message)
    {
        if (message.Data != null && message.Data.Protocol == ProtocolVersion) manager.ReceiveSpaceState(message.Data);
    }

    public void BroadcastCruiseLegs(CruiseLegsMessage message)
    {
        if (!GameAccess.IsServer()) return;
        NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = networkManager != null ? networkManager.Server : null;
        if (server == null || !server.Active) return;
        server.SendToAll(message, authenticatedOnly: true, excludeLocalPlayer: true);
    }

    private void ReceiveWaypoint(INetworkPlayer sender, CruiseWaypointMessage intent)
    {
        if (intent.Protocol != ProtocolVersion || !TryAuthenticatedPlayer(sender, out Player player)) return;
        if (!intent.Clear && (!float.IsFinite(intent.X) || !float.IsFinite(intent.Z) ||
            Math.Abs(intent.X) > 10000000f || Math.Abs(intent.Z) > 10000000f)) return;
        if (!waypointThrottle.Allow(SenderKey(sender, player), Time.unscaledTime, QueryInterval)) return;
        manager.ApplyWaypoint(player, intent.RequestId, new GlobalPosition(intent.X, 0f, intent.Z), intent.Clear);
    }

    private void ReceiveCruiseLegs(INetworkPlayer _, CruiseLegsMessage message)
    {
        if (message.Protocol == ProtocolVersion) manager.ReceiveCruiseLegs(message);
    }

    private static void WriteRequest(NetworkWriter writer, SupportRequestMessage value)
    {
        writer.WriteByte(value.Protocol);
        writer.WritePackedInt32(value.RequestId);
        writer.WriteByte(value.Action);
        writer.WriteSingle(value.X);
        writer.WriteSingle(value.Y);
        writer.WriteSingle(value.Z);
    }

    private static SupportRequestMessage ReadRequest(NetworkReader reader)
    {
        byte protocol = reader.ReadByte();
        if (protocol != ProtocolVersion) return new SupportRequestMessage { Protocol = protocol };
        return new SupportRequestMessage
        {
            Protocol = protocol,
            RequestId = reader.ReadPackedInt32(),
            Action = reader.ReadByte(),
            X = reader.ReadSingle(),
            Y = reader.ReadSingle(),
            Z = reader.ReadSingle()
        };
    }

    private static void WriteResult(NetworkWriter writer, SupportResultMessage value)
    {
        writer.WriteByte(value.Protocol);
        writer.WritePackedInt32(value.RequestId);
        writer.WriteByte(value.Action);
        writer.WriteByte(value.Result);
        writer.WriteSingle(value.CooldownSeconds);
        writer.WriteSingle(value.Radius);
        writer.WriteSingle(value.Duration);
        writer.WritePackedInt32(value.Contacts);
        writer.WriteSingle(value.X); writer.WriteSingle(value.Y); writer.WriteSingle(value.Z);
    }

    private static SupportResultMessage ReadResult(NetworkReader reader)
    {
        byte protocol = reader.ReadByte();
        if (protocol != ProtocolVersion) return new SupportResultMessage { Protocol = protocol };
        return new SupportResultMessage
        {
            Protocol = protocol, RequestId = reader.ReadPackedInt32(),
            Action = reader.ReadByte(), Result = reader.ReadByte(),
            CooldownSeconds = reader.ReadSingle(),
            Radius = reader.ReadSingle(), Duration = reader.ReadSingle(),
            Contacts = reader.ReadPackedInt32(),
            X = reader.ReadSingle(), Y = reader.ReadSingle(), Z = reader.ReadSingle()
        };
    }

    private static void WriteWaypoint(NetworkWriter w, CruiseWaypointMessage v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedInt32(v.RequestId);
        w.WriteSingle(v.X);
        w.WriteSingle(v.Z);
        w.WriteByte(v.Clear ? (byte)1 : (byte)0);
    }

    private static CruiseWaypointMessage ReadWaypoint(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new CruiseWaypointMessage { Protocol = protocol };
        return new CruiseWaypointMessage
        {
            Protocol = protocol,
            RequestId = r.ReadPackedInt32(),
            X = r.ReadSingle(),
            Z = r.ReadSingle(),
            Clear = r.ReadByte() != 0
        };
    }

    private static void WriteCruiseLegs(NetworkWriter w, CruiseLegsMessage v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedInt32(v.RequestId);
        w.WriteUInt64(v.OwnerId);
        w.WriteByte(v.Result);
        w.WriteString(v.FactionName ?? string.Empty);
        int legs = Math.Max(0, Math.Min((int)v.LegCount, Math.Min(StrikeBallistics.MaxLegs,
            Math.Min(v.X?.Length ?? 0, v.Z?.Length ?? 0))));
        w.WriteByte((byte)legs);
        for (int i = 0; i < legs; i++)
        {
            w.WriteSingle(v.X[i]);
            w.WriteSingle(v.Z[i]);
        }
        w.WriteByte(v.Dive ? (byte)1 : (byte)0);
        w.WriteSingle(v.Tti);
    }

    private static CruiseLegsMessage ReadCruiseLegs(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new CruiseLegsMessage { Protocol = protocol };
        var message = new CruiseLegsMessage
        {
            Protocol = protocol,
            RequestId = r.ReadPackedInt32(),
            OwnerId = r.ReadUInt64(),
            Result = r.ReadByte(),
            FactionName = r.ReadString()
        };
        int legs = r.ReadByte();
        if (legs > StrikeBallistics.MaxLegs) return new CruiseLegsMessage { Protocol = 0 };
        message.LegCount = (byte)legs;
        message.X = new float[StrikeBallistics.MaxLegs];
        message.Z = new float[StrikeBallistics.MaxLegs];
        for (int i = 0; i < legs; i++)
        {
            message.X[i] = r.ReadSingle();
            message.Z[i] = r.ReadSingle();
        }
        message.Dive = r.ReadByte() != 0;
        message.Tti = r.ReadSingle();
        return message;
    }

    private static void WriteSnapshot(NetworkWriter w, SupportSnapshotMessage v)
    {
        w.WriteByte(v.Protocol);
        int cd = Math.Max(0, Math.Min((int)v.CooldownCount, Math.Min(SupportSnapshotMessage.MaxCooldowns,
            Math.Min(v.CooldownAction?.Length ?? 0, v.CooldownRemaining?.Length ?? 0))));
        w.WriteByte((byte)cd);
        for (int i = 0; i < cd; i++)
        {
            w.WriteByte(v.CooldownAction[i]);
            w.WriteSingle(v.CooldownRemaining[i]);
        }
        int sc = Math.Max(0, Math.Min((int)v.StrikeCount, Math.Min(SupportSnapshotMessage.MaxStrikes,
            Math.Min(Math.Min(v.StrikeRequestId?.Length ?? 0, v.StrikeAction?.Length ?? 0),
                Math.Min(Math.Min(v.StrikeX?.Length ?? 0, v.StrikeY?.Length ?? 0),
                Math.Min(Math.Min(v.StrikeZ?.Length ?? 0, v.StrikeRadius?.Length ?? 0),
                Math.Min(v.StrikeEta?.Length ?? 0, v.StrikeDuration?.Length ?? 0)))))));
        w.WriteByte((byte)sc);
        for (int i = 0; i < sc; i++)
        {
            w.WritePackedInt32(v.StrikeRequestId[i]);
            w.WriteByte(v.StrikeAction[i]);
            w.WriteSingle(v.StrikeX[i]);
            w.WriteSingle(v.StrikeY[i]);
            w.WriteSingle(v.StrikeZ[i]);
            w.WriteSingle(v.StrikeRadius[i]);
            w.WriteSingle(v.StrikeEta[i]);
            w.WriteSingle(v.StrikeDuration[i]);
        }
    }

    private static SupportSnapshotMessage ReadSnapshot(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new SupportSnapshotMessage { Protocol = protocol };
        int cd = r.ReadByte();
        if (cd > SupportSnapshotMessage.MaxCooldowns) return default;
        var msg = new SupportSnapshotMessage
        {
            Protocol = protocol,
            CooldownCount = (byte)cd,
            CooldownAction = new byte[cd],
            CooldownRemaining = new float[cd]
        };
        for (int i = 0; i < cd; i++)
        {
            msg.CooldownAction[i] = r.ReadByte();
            msg.CooldownRemaining[i] = r.ReadSingle();
        }
        int sc = r.ReadByte();
        if (sc > SupportSnapshotMessage.MaxStrikes) return default;
        msg.StrikeCount = (byte)sc;
        msg.StrikeRequestId = new int[sc];
        msg.StrikeAction = new byte[sc];
        msg.StrikeX = new float[sc];
        msg.StrikeY = new float[sc];
        msg.StrikeZ = new float[sc];
        msg.StrikeRadius = new float[sc];
        msg.StrikeEta = new float[sc];
        msg.StrikeDuration = new float[sc];
        for (int i = 0; i < sc; i++)
        {
            msg.StrikeRequestId[i] = r.ReadPackedInt32();
            msg.StrikeAction[i] = r.ReadByte();
            msg.StrikeX[i] = r.ReadSingle();
            msg.StrikeY[i] = r.ReadSingle();
            msg.StrikeZ[i] = r.ReadSingle();
            msg.StrikeRadius[i] = r.ReadSingle();
            msg.StrikeEta[i] = r.ReadSingle();
            msg.StrikeDuration[i] = r.ReadSingle();
        }
        return msg;
    }

    private static void WriteSpaceCommand(NetworkWriter w, SpaceCommandMessage v)
    {
        WireOut.W = w;
        try { SpaceWire.WriteCommand(WireOut, v.Command); }
        finally { WireOut.W = null; }
    }

    private static SpaceCommandMessage ReadSpaceCommand(NetworkReader r)
    {
        WireIn.R = r;
        try { return new SpaceCommandMessage { Command = SpaceWire.ReadCommand(WireIn, ProtocolVersion) }; }
        catch (Exception ex) { ModLog.WarnOnce("Support.Net.ReadCommand", ex); return default; }
        finally { WireIn.R = null; }
    }

    private static void WriteSpaceReply(NetworkWriter w, SpaceReplyMessage v)
    {
        WireOut.W = w;
        try { SpaceWire.WriteReply(WireOut, v.Reply); }
        finally { WireOut.W = null; }
    }

    private static SpaceReplyMessage ReadSpaceReply(NetworkReader r)
    {
        WireIn.R = r;
        try { return new SpaceReplyMessage { Reply = SpaceWire.ReadReply(WireIn, ProtocolVersion) }; }
        catch (Exception ex) { ModLog.WarnOnce("Support.Net.ReadReply", ex); return default; }
        finally { WireIn.R = null; }
    }

    private static Action<NetworkWriter, TMsg> StateWriter<TMsg, TData>(
        Func<TMsg, TData> data, Func<TData> inert, Action<ISpaceWriter, TData> write) where TData : class =>
        (w, v) =>
        {
            WireOut.W = w;
            try { write(WireOut, data(v) ?? inert()); }
            finally { WireOut.W = null; }
        };

    private static Func<NetworkReader, TMsg> StateReader<TMsg, TData>(
        Func<TData, TMsg> wrap, Func<WireReader, byte, TData> read) where TData : class =>
        r =>
        {
            WireIn.R = r;
            try { return wrap(read(WireIn, ProtocolVersion)); }
            catch (Exception ex) { ModLog.WarnOnce("Support.Net.ReadState." + typeof(TData).Name, ex); return default; }
            finally { WireIn.R = null; }
        };
}
