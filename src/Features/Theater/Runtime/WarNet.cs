using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Features.Theater.Runtime;

internal struct WarSeatSnapshot
{
    public byte Side;
    public bool HasPlayerSeat;
    public ulong HolderPlayerId;
    public string HolderName;
    public bool SeatLocked;
}

[NetworkMessage]
internal struct WarGraphMessage
{
    public byte Protocol;
    public WarGraphSnapshot Graph;
}

[NetworkMessage]
internal struct WarSnapshotMessage
{
    public byte Protocol;
    public WarModelSnapshot Snapshot;
    public WarSeatSnapshot[] Seats;
}

[NetworkMessage]
internal struct WarDeltaMessage
{
    public byte Protocol;
    public WarModelDelta Delta;
}

internal enum WarOrderAction : byte
{
    TakeSeat = 0,
    ReleaseSeat = 1,
    AppointSeat = 2,
    AcceptContract = 6,
    CancelContract = 7,
    AdjustProduction = 8,
    SetCategoryAllocation = 9,
    LockSeat = 11,
    DeployGroupInSector = 12,
    CommandGroupsToSector = 13,
    AssignGeneral = 15,
    FortifySector = 19,
    ApplyEconomyPreset = 22,
    RequestResync = 23,
}

[NetworkMessage]
internal struct WarOrderMessage
{
    public byte Protocol;
    public byte Action;
    public byte Side;
    public int SectorId;
    public int ContractId;
    public int ExpectedCount;
    public int FactoryChange;
    public string ProductKey;
    public ulong TargetPlayerId;
    public int RequestId;
    public byte Category;
    public byte Template;
    public byte Order;
    public byte Stance;
    public int[] GroupIds;
    public byte EconomyPreset;
    public int GeneralId;
    public byte AttachmentKind;
    public int AttachmentTargetId;
    public bool Flag;
}

[NetworkMessage]
internal struct WarOrderReplyMessage
{
    public byte Protocol;
    public int RequestId;
    public bool Accepted;
    public string CausalSentence;
}

/// <summary>
/// Multiplayer traffic of the dynamic strategic sector war (Protocol v15).
/// </summary>
internal sealed class WarNet : ISceneService
{
    internal const byte ProtocolVersion = 15;
    internal const byte KeepOwn = byte.MaxValue;

    private const float OrderIntervalSeconds = 0.25f;
    private const float ResyncCooldownSeconds = 2.0f;
    private const int MaxSeats = 16;
    private const int MaxZones = 128;
    private const int MaxLinks = 512;
    private const int MaxSectors = 32;
    private const int MaxSectorLinks = 128;
    private const int MaxRoadPoints = 512;
    private const int MaxGroups = 128;
    private const int MaxGroupUnits = WarRules.MaxVehiclesPerGroup;
    private const int MaxGenerals = 16;
    private const int MaxPools = 16;
    private const int MaxEffects = 256;
    private const int MaxContracts = 64;
    private const int MaxCategories = 6;
    private const int MaxHistory = 24;
    private const int MaxIds = 96;
    private const int MaxNameLength = 64;
    private const int MaxSentenceLength = 160;
    private const int MaxBreakdownLength = 128;

    private readonly SenderThrottle orderThrottle = new SenderThrottle(64);
    private readonly SenderThrottle resyncThrottle = new SenderThrottle(64);
    private readonly Dictionary<INetworkPlayer, byte> lastSentSideByPeer = new Dictionary<INetworkPlayer, byte>(16);
    private readonly List<INetworkPlayer> stalePeerScratch = new List<INetworkPlayer>(16);
    private static NetworkWriter sizeWriter;
    private static readonly Action<NetworkWriter, WarGraphMessage> WriteGraphDelegate = WriteGraph;
    private static readonly Action<NetworkWriter, WarSnapshotMessage> WriteSnapshotDelegate = WriteSnapshot;
    private static readonly Action<NetworkWriter, WarDeltaMessage> WriteDeltaDelegate = WriteDelta;
    private WarSpineService owner;
    private int nextRequestId = 1;
    private float lastResyncRequestAt = -10f;
    private byte lastObservedClientSide;

    internal void Configure(WarSpineService spine) => owner = spine;

    private bool WithinPayloadLimit<T>(string kind, T message, Action<NetworkWriter, T> write)
    {
        try
        {
            sizeWriter ??= new NetworkWriter(4096, allowResize: true);
            sizeWriter.Reset();
            write(sizeWriter, message);
            int bytes = sizeWriter.ByteLength;
            WarPayloadVerdict verdict = WarNetPayloadPolicy.Evaluate(bytes);
            if (verdict == WarPayloadVerdict.Allow) return true;
            if (verdict == WarPayloadVerdict.Warn)
            {
                ModLog.WarnOnce("WarNet.PayloadWarn." + kind, $"War {kind} payload is {bytes} bytes (approaching Mirage ~118 KB reliable limit).");
                return true;
            }
            ModLog.WarnOnce("WarNet.PayloadRefuse." + kind, $"Refused oversized war {kind} payload ({bytes} bytes > {WarNetPayloadPolicy.MaxBytes} limit).");
            return false;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("WarNet.PayloadMeasure." + kind, ex);
            return true;
        }
    }

    public void ResetForScene()
    {
        orderThrottle.Clear();
        resyncThrottle.Clear();
        lastSentSideByPeer.Clear();
        stalePeerScratch.Clear();
        sizeWriter?.Reset();
        nextRequestId = 1;
        lastResyncRequestAt = -10f;
        lastObservedClientSide = 0;
    }

    internal void PollClientSide()
    {
        if (GameAccess.IsServer() || !MissionManager.IsRunning || owner == null || !owner.HasGraph) return;
        byte localSide = owner.LocalSide;
        if (localSide != 0 && localSide != lastObservedClientSide)
        {
            lastObservedClientSide = localSide;
            RequestResyncFromServer();
        }
    }

    internal void OnClientState(bool active)
    {
        if (!active && !GameAccess.IsServer() && owner != null)
            owner.ClearRemoteView();
    }

    internal void OnPeerDisconnected(INetworkPlayer peer)
    {
        if (peer == null) return;
        lastSentSideByPeer.Remove(peer);
        ulong peerKey = NetChannels.PeerKey(peer);
        orderThrottle.Remove(peerKey);
        resyncThrottle.Remove(peerKey);
        if (peer.TryGetPlayer<Player>(out Player player) && player != null)
        {
            ulong id = PlayerIdentity.Of(player);
            if (id != PlayerIdentity.None)
            {
                orderThrottle.Remove(id);
                resyncThrottle.Remove(id);
            }
        }
    }

    internal void OnServerAuthenticated(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || player == null || player.IsHost || owner == null) return;
        SendFullJoinSnapshot(player);
        if (NetHub.Live != null) NetHub.Live.ScheduleJoinReplay(player, SendFullJoinSnapshot, 2.5f, 0f);
    }

    private void SendFullJoinSnapshot(INetworkPlayer player)
    {
        SendGraph(player);
        SendSnapshot(player);
    }

    internal void SendGraph(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || owner == null || !owner.HasGraph || !NetHub.SceneReady(player) || player.IsHost)
            return;
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkServer server = network != null ? network.Server : null;
        if (server == null || !server.Active || ReferenceEquals(player, server.LocalPlayer)) return;
        try
        {
            var msg = new WarGraphMessage { Protocol = ProtocolVersion, Graph = owner.ExportGraph() };
            if (!WithinPayloadLimit("graph", msg, WriteGraphDelegate)) return;
            player.Send(msg);
        }
        catch (Exception ex) { ModLog.WarnOnce("WarNet.SendGraph", ex); }
    }

    internal void BroadcastGraph(WarGraphSnapshot graph)
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || owner == null || graph == null) return;
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkServer server = network != null ? network.Server : null;
        if (server == null || !server.Active) return;
        IReadOnlyList<INetworkPlayer> players = server.AuthenticatedPlayers;
        if (players == null || players.Count == 0) return;

        var msg = new WarGraphMessage { Protocol = ProtocolVersion, Graph = graph };
        if (!WithinPayloadLimit("graph", msg, WriteGraphDelegate)) return;
        for (int i = 0; i < players.Count; i++)
        {
            INetworkPlayer player = players[i];
            if (!IsRemote(player, server)) continue;
            try { player.Send(msg); }
            catch (Exception ex) { ModLog.WarnOnce("WarNet.BroadcastGraph", ex); }
        }
    }

    internal void SendSnapshot(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || owner == null || !owner.HasGraph || !NetHub.SceneReady(player) || player.IsHost)
            return;
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkServer server = network != null ? network.Server : null;
        if (server == null || !server.Active || ReferenceEquals(player, server.LocalPlayer)) return;

        byte peerSide = ResolvePeerSide(player);
        WarModelSnapshot filtered = WarModel.FilterSnapshotForViewer(owner.ExportJoinerSnapshot(), peerSide);
        try
        {
            var msg = new WarSnapshotMessage { Protocol = ProtocolVersion, Snapshot = filtered, Seats = owner.ExportSeats() };
            if (!WithinPayloadLimit("snapshot", msg, WriteSnapshotDelegate)) return;
            player.Send(msg);
            lastSentSideByPeer[player] = peerSide;
        }
        catch (Exception ex) { ModLog.WarnOnce("WarNet.SendSnapshot", ex); }
    }

    private static bool IsRemote(INetworkPlayer player, NetworkServer server) =>
        NetHub.SceneReady(player) && !player.IsHost && !ReferenceEquals(player, server.LocalPlayer);

    internal bool HasRemotePlayers()
    {
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkServer server = network != null ? network.Server : null;
        if (server == null || !server.Active) return false;
        IReadOnlyList<INetworkPlayer> players = server.AuthenticatedPlayers;
        if (players == null) return false;
        for (int i = 0; i < players.Count; i++) if (IsRemote(players[i], server)) return true;
        return false;
    }

    internal void BroadcastSnapshot(WarModelSnapshot raw)
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || owner == null || !owner.HasGraph) return;
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkServer server = network != null ? network.Server : null;
        if (server == null || !server.Active) return;
        IReadOnlyList<INetworkPlayer> players = server.AuthenticatedPlayers;
        if (players == null || players.Count == 0) return;

        WarSeatSnapshot[] seats = null;
        for (int i = 0; i < players.Count; i++)
        {
            INetworkPlayer player = players[i];
            if (!IsRemote(player, server)) continue;
            seats ??= owner.ExportSeats();
            byte peerSide = ResolvePeerSide(player);
            var msg = new WarSnapshotMessage { Protocol = ProtocolVersion, Snapshot = WarModel.FilterSnapshotForViewer(raw, peerSide), Seats = seats };
            if (!WithinPayloadLimit("snapshot", msg, WriteSnapshotDelegate)) continue;
            try { player.Send(msg); lastSentSideByPeer[player] = peerSide; }
            catch (Exception ex) { ModLog.WarnOnce("WarNet.BroadcastSnapshot", ex); }
        }
        PruneDisconnectedPeers(players);
    }

    internal void BroadcastDelta(WarModelDelta delta)
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || delta == null || owner == null) return;
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkServer server = network != null ? network.Server : null;
        if (server == null || !server.Active) return;
        IReadOnlyList<INetworkPlayer> players = server.AuthenticatedPlayers;
        if (players == null || players.Count == 0) return;

        bool skipSizeCheck = !delta.EffectsChanged && !delta.SectorOrdersChanged && !delta.GroupsChanged &&
                             !delta.GeneralsChanged && !delta.SidesChanged && !delta.ContractsChanged;
        WarModelSnapshot joinerRaw = null;
        WarSeatSnapshot[] joinerSeats = null;

        for (int i = 0; i < players.Count; i++)
        {
            INetworkPlayer player = players[i];
            if (!IsRemote(player, server)) continue;
            byte peerSide = ResolvePeerSide(player);
            if (!lastSentSideByPeer.TryGetValue(player, out byte prevSide) || prevSide != peerSide)
            {
                if (!owner.HasGraph) continue;
                joinerRaw ??= owner.ExportJoinerSnapshot();
                joinerSeats ??= owner.ExportSeats();
                var snapMsg = new WarSnapshotMessage { Protocol = ProtocolVersion, Snapshot = WarModel.FilterSnapshotForViewer(joinerRaw, peerSide), Seats = joinerSeats };
                if (!WithinPayloadLimit("snapshot", snapMsg, WriteSnapshotDelegate)) continue;
                try { player.Send(snapMsg); lastSentSideByPeer[player] = peerSide; }
                catch (Exception ex) { ModLog.WarnOnce("WarNet.SendSnapshot", ex); }
                continue;
            }
            var msg = new WarDeltaMessage { Protocol = ProtocolVersion, Delta = WarModel.FilterDeltaForViewer(delta, peerSide, owner.Model) };
            if (!skipSizeCheck && !WithinPayloadLimit("delta", msg, WriteDeltaDelegate)) continue;
            try { player.Send(msg); }
            catch (Exception ex) { ModLog.WarnOnce("WarNet.BroadcastDelta", ex); }
        }
        PruneDisconnectedPeers(players);
    }

    private void PruneDisconnectedPeers(IReadOnlyList<INetworkPlayer> activePlayers)
    {
        if (lastSentSideByPeer.Count <= activePlayers.Count) return;
        stalePeerScratch.Clear();
        foreach (INetworkPlayer tracked in lastSentSideByPeer.Keys)
        {
            bool found = false;
            for (int i = 0; i < activePlayers.Count; i++) if (ReferenceEquals(activePlayers[i], tracked)) { found = true; break; }
            if (!found) stalePeerScratch.Add(tracked);
        }
        for (int i = 0; i < stalePeerScratch.Count; i++) lastSentSideByPeer.Remove(stalePeerScratch[i]);
        stalePeerScratch.Clear();
    }

    private byte ResolvePeerSide(INetworkPlayer player) =>
        owner != null && player != null && player.TryGetPlayer<Player>(out Player p) && p != null && p.HQ != null
            ? owner.SideOf(p.HQ)
            : (byte)0;

    internal bool SendOrderToServer(WarOrderMessage msg)
    {
        if (GameAccess.IsServer()) return false;
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkClient client = network != null ? network.Client : null;
        if (!NetHub.CanSendToServer(client)) return false;
        msg.Protocol = ProtocolVersion;
        if (nextRequestId >= int.MaxValue) nextRequestId = 1;
        msg.RequestId = nextRequestId++;
        client.Player.Send(msg);
        return true;
    }

    internal void RequestResyncFromServer()
    {
        if (GameAccess.IsServer()) return;
        float now = Time.unscaledTime;
        if (now - lastResyncRequestAt < ResyncCooldownSeconds) return;
        lastResyncRequestAt = now;
        SendOrderToServer(new WarOrderMessage { Action = (byte)WarOrderAction.RequestResync });
    }

    internal void ReceiveGraph(INetworkPlayer sender, WarGraphMessage message)
    {
        if (GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        if (message.Protocol != ProtocolVersion || message.Graph == null || !NetHub.IsCurrentServerPeer(sender)) return;
        owner.ApplyRemoteGraph(message.Graph);
    }

    internal void ReceiveSnapshot(INetworkPlayer sender, WarSnapshotMessage message)
    {
        if (GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        if (message.Protocol != ProtocolVersion || message.Snapshot == null || !NetHub.IsCurrentServerPeer(sender)) return;
        if (!owner.ApplyRemoteSnapshot(message.Snapshot, message.Seats, Array.Empty<int>()))
            RequestResyncFromServer();
        else
            lastObservedClientSide = owner.LocalSide;
    }

    internal void ReceiveDelta(INetworkPlayer sender, WarDeltaMessage message)
    {
        if (GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        if (message.Protocol != ProtocolVersion || message.Delta == null || !NetHub.IsCurrentServerPeer(sender)) return;
        if (!owner.ApplyRemoteDelta(message.Delta))
            RequestResyncFromServer();
    }

    internal void ReceiveOrder(INetworkPlayer sender, WarOrderMessage msg)
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        if (msg.Protocol != ProtocolVersion || sender == null || !sender.IsAuthenticated || !sender.IsConnected) return;

        float now = Time.unscaledTime;
        if (msg.Action == (byte)WarOrderAction.RequestResync)
        {
            resyncThrottle.Prune(now);
            ulong resyncKey = sender.TryGetPlayer<Player>(out Player rp) && rp != null
                ? NetChannels.SenderKey(sender, rp)
                : NetChannels.PeerKey(sender);
            if (!resyncThrottle.Allow(resyncKey, now, ResyncCooldownSeconds)) return;
            SendGraph(sender);
            SendSnapshot(sender);
            return;
        }

        if (!NetChannels.TryResolveSender(sender, out Player player) || player.HQ == null) return;
        orderThrottle.Prune(now);
        ulong senderId = NetChannels.SenderKey(sender, player);
        if (!orderThrottle.Allow(senderId, now, OrderIntervalSeconds))
        {
            SendReply(sender, msg.RequestId, false, "Order rate-limited. Wait a moment");
            return;
        }

        byte playerSide = owner.SideOf(player.HQ);
        if (playerSide == 0 || msg.Side != playerSide)
        {
            SendReply(sender, msg.RequestId, false, "Cannot command another faction");
            return;
        }

        NetworkManagerNuclearOption netMgr = GameAccess.NetworkManagerOrNull;
        NetworkServer server = netMgr != null ? netMgr.Server : null;
        bool senderIsHost = sender.IsHost || (server != null && ReferenceEquals(sender, server.LocalPlayer));
        string senderName = NetText.Clip(player.GetDisplayName(PlayerNameContext.Other), MaxNameLength);
        WarOrderResult result = owner.ApplyNetworkOrder(senderId, senderName, senderIsHost, msg);
        SendReply(sender, msg.RequestId, result.Accepted, result.CausalSentence);
        if (result.Accepted) owner.PublishChanges(Time.unscaledTime);
    }

    internal void ReceiveOrderReply(INetworkPlayer sender, WarOrderReplyMessage reply)
    {
        if (GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        if (reply.Protocol != ProtocolVersion || !NetHub.IsCurrentServerPeer(sender)) return;
        owner.ApplyRemoteOrderReply(reply.Accepted, NetText.Clip(reply.CausalSentence, MaxSentenceLength));
    }

    private static void SendReply(INetworkPlayer target, int requestId, bool accepted, string sentence)
    {
        if (target == null || !target.IsAuthenticated) return;
        target.Send(new WarOrderReplyMessage
        {
            Protocol = ProtocolVersion, RequestId = requestId, Accepted = accepted,
            CausalSentence = NetText.Clip(sentence, MaxSentenceLength),
        });
    }

    internal static void WriteGraph(NetworkWriter w, WarGraphMessage message)
    {
        w.WriteByte(message.Protocol);
        WarGraphSnapshot g = message.Graph;
        if (g == null) { w.WritePackedInt32(0); w.WritePackedInt32(0); w.WritePackedInt32(0); w.WritePackedInt32(0); w.WritePackedInt32(0); return; }
        w.WritePackedInt32(g.GraphId);

        int zCount = g.Zones != null ? Math.Min(g.Zones.Length, MaxZones) : 0;
        w.WritePackedInt32(zCount);
        for (int i = 0; i < zCount; i++)
        {
            WarZoneStaticSnapshot z = g.Zones[i];
            w.WritePackedInt32(z.Id);
            w.WriteString(NetText.Clip(z.Name, MaxNameLength));
            w.WriteByte((byte)z.Kind);
            w.WriteSingle(FiniteOrZero(z.X));
            w.WriteSingle(FiniteOrZero(z.Z));
            w.WriteSingle(FiniteOrZero(z.RadiusM));
            WriteInts(w, z.LinkIds, MaxIds);
        }

        int lCount = g.Links != null ? Math.Min(g.Links.Length, MaxLinks) : 0;
        w.WritePackedInt32(lCount);
        for (int i = 0; i < lCount; i++)
        {
            WarLinkStaticSnapshot l = g.Links[i];
            w.WritePackedInt32(l.Id);
            w.WritePackedInt32(l.ZoneA);
            w.WritePackedInt32(l.ZoneB);
            w.WriteSingle(FiniteOrZero(l.LengthM));
            w.WriteBooleanExtension(l.IsSeaOrAirFallback);
            WriteDeltaCodedRoadPath(w, l.RoadPath);
        }

        int sCount = g.Sectors != null ? Math.Min(g.Sectors.Length, MaxSectors) : 0;
        w.WritePackedInt32(sCount);
        for (int i = 0; i < sCount; i++)
        {
            SectorStaticSnapshot s = g.Sectors[i];
            w.WriteByte((byte)Math.Clamp(s.Id, 0, byte.MaxValue));
            w.WriteString(NetText.Clip(s.Code, 8));
            w.WriteString(NetText.Clip(s.Name, MaxNameLength));
            w.WriteByte((byte)s.StructuralArchetype);
            w.WritePackedInt32(s.AnchorZoneId);
            w.WriteByte((byte)s.AnchorKind);
            WriteInts(w, s.ZoneIds, MaxZones);
            WriteInts(w, s.NeighborSectorIds, MaxSectors);
            w.WritePackedInt32(Quantize2m(s.CenterX));
            w.WritePackedInt32(Quantize2m(s.CenterZ));
            w.WriteByte((byte)Math.Clamp(s.AirbaseCount, 0, byte.MaxValue));
            w.WriteByte((byte)Math.Clamp(s.FactoryCount, 0, byte.MaxValue));
            w.WriteByte((byte)Math.Clamp(s.PortCount, 0, byte.MaxValue));
        }

        int slCount = g.SectorLinks != null ? Math.Min(g.SectorLinks.Length, MaxSectorLinks) : 0;
        w.WritePackedInt32(slCount);
        for (int i = 0; i < slCount; i++)
        {
            SectorLinkStaticSnapshot sl = g.SectorLinks[i];
            w.WriteByte((byte)Math.Clamp(sl.Id, 0, byte.MaxValue));
            w.WriteByte((byte)Math.Clamp(sl.SectorA, 0, byte.MaxValue));
            w.WriteByte((byte)Math.Clamp(sl.SectorB, 0, byte.MaxValue));
            w.WriteSingle(FiniteOrZero(sl.ShortestLengthM));
            w.WriteBooleanExtension(sl.IsSeaOrAirOnly);
            WriteInts(w, sl.ZoneLinkIds, MaxIds);
        }
    }

    internal static WarGraphMessage ReadGraph(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        var drop = new WarGraphMessage { Protocol = protocol };
        if (protocol != ProtocolVersion) return drop;
        int graphId = r.ReadPackedInt32();

        int zCount = r.ReadPackedInt32();
        if (zCount < 0 || zCount > MaxZones) return drop;
        var zones = zCount > 0 ? new WarZoneStaticSnapshot[zCount] : Array.Empty<WarZoneStaticSnapshot>();
        for (int i = 0; i < zCount; i++)
        {
            int id = r.ReadPackedInt32();
            string name = NetText.Clip(r.ReadString(), MaxNameLength);
            byte kind = r.ReadByte();
            float x = r.ReadSingle(), z = r.ReadSingle(), rad = r.ReadSingle();
            int[] linkIds = ReadInts(r, MaxIds);
            if (linkIds == null || !float.IsFinite(x) || !float.IsFinite(z) || !float.IsFinite(rad)) return drop;
            zones[i] = new WarZoneStaticSnapshot { Id = id, Name = name, Kind = kind <= (byte)WarZoneKind.OpsSite ? (WarZoneKind)kind : WarZoneKind.Airbase, X = x, Z = z, RadiusM = rad, LinkIds = linkIds };
        }

        int lCount = r.ReadPackedInt32();
        if (lCount < 0 || lCount > MaxLinks) return drop;
        var links = lCount > 0 ? new WarLinkStaticSnapshot[lCount] : Array.Empty<WarLinkStaticSnapshot>();
        for (int i = 0; i < lCount; i++)
        {
            int id = r.ReadPackedInt32(), za = r.ReadPackedInt32(), zb = r.ReadPackedInt32();
            float len = r.ReadSingle();
            bool fallback = r.ReadBooleanExtension();
            WarPoint[] road = ReadDeltaCodedRoadPath(r);
            if (road == null || !float.IsFinite(len)) return drop;
            links[i] = new WarLinkStaticSnapshot { Id = id, ZoneA = za, ZoneB = zb, LengthM = len, IsSeaOrAirFallback = fallback, RoadPath = road };
        }

        int sCount = r.ReadPackedInt32();
        if (sCount < 0 || sCount > MaxSectors) return drop;
        var sectors = sCount > 0 ? new SectorStaticSnapshot[sCount] : Array.Empty<SectorStaticSnapshot>();
        for (int i = 0; i < sCount; i++)
        {
            byte id = r.ReadByte();
            string code = NetText.Clip(r.ReadString(), 8);
            string name = NetText.Clip(r.ReadString(), MaxNameLength);
            byte arch = r.ReadByte();
            int anchor = r.ReadPackedInt32();
            byte anchorKind = r.ReadByte();
            int[] zIds = ReadInts(r, MaxZones);
            int[] nIds = ReadInts(r, MaxSectors);
            float cx = Dequantize2m(r.ReadPackedInt32()), cz = Dequantize2m(r.ReadPackedInt32());
            byte ab = r.ReadByte(), fac = r.ReadByte(), port = r.ReadByte();
            if (zIds == null || nIds == null) return drop;
            sectors[i] = new SectorStaticSnapshot
            {
                Id = id, Code = code, Name = name,
                StructuralArchetype = arch <= (byte)WarSectorArchetype.CivicCenter ? (WarSectorArchetype)arch : WarSectorArchetype.None,
                AnchorZoneId = anchor,
                AnchorKind = anchorKind <= (byte)WarSectorAnchorKind.Fortress ? (WarSectorAnchorKind)anchorKind : WarSectorAnchorKind.Airfield,
                ZoneIds = zIds, NeighborSectorIds = nIds,
                CenterX = cx, CenterZ = cz, AirbaseCount = ab, FactoryCount = fac, PortCount = port,
            };
        }

        int slCount = r.ReadPackedInt32();
        if (slCount < 0 || slCount > MaxSectorLinks) return drop;
        var sLinks = slCount > 0 ? new SectorLinkStaticSnapshot[slCount] : Array.Empty<SectorLinkStaticSnapshot>();
        for (int i = 0; i < slCount; i++)
        {
            byte id = r.ReadByte(), sa = r.ReadByte(), sb = r.ReadByte();
            float len = r.ReadSingle();
            bool seaAir = r.ReadBooleanExtension();
            int[] zlIds = ReadInts(r, MaxIds);
            if (zlIds == null || !float.IsFinite(len)) return drop;
            sLinks[i] = new SectorLinkStaticSnapshot { Id = id, SectorA = sa, SectorB = sb, ShortestLengthM = len, IsSeaOrAirOnly = seaAir, ZoneLinkIds = zlIds };
        }

        return new WarGraphMessage { Protocol = protocol, Graph = new WarGraphSnapshot { GraphId = graphId, Zones = zones, Links = links, Sectors = sectors, SectorLinks = sLinks } };
    }

    internal static void WriteSnapshot(NetworkWriter w, WarSnapshotMessage message)
    {
        w.WriteByte(message.Protocol);
        WarModelSnapshot s = message.Snapshot;
        if (s == null)
        {
            for (int k = 0; k < 4; k++) w.WritePackedInt32(0);
            w.WriteSingle(0f);
            for (int k = 0; k < 11; k++) w.WritePackedInt32(0);
            return;
        }
        w.WritePackedInt32(s.GraphId);
        w.WritePackedInt32(s.Revision);
        w.WritePackedInt32(s.TopologyRevision);
        w.WritePackedInt32(s.CountersRevision);
        w.WriteSingle(FiniteOrZero(s.GameTime));
        WriteDynamicZones(w, s.Zones);
        WriteDynamicLinks(w, s.Links);
        WriteDynamicSectors(w, s.Sectors);
        WriteSectorOrders(w, s.SectorOrders);
        WriteGroups(w, s.Groups);
        WriteGenerals(w, s.Generals);
        WritePools(w, s.Pools);
        WriteEffects(w, s.Effects);
        WriteSeats(w, message.Seats);
        WriteSides(w, s.Sides);
        WriteContracts(w, s.Contracts);
    }

    internal static WarSnapshotMessage ReadSnapshot(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        var drop = new WarSnapshotMessage { Protocol = protocol };
        if (protocol != ProtocolVersion) return drop;
        int graphId = r.ReadPackedInt32(), revision = r.ReadPackedInt32(), topoRev = r.ReadPackedInt32(), counterRev = r.ReadPackedInt32();
        float gameTime = r.ReadSingle();
        if (!float.IsFinite(gameTime)) return drop;
        WarZoneSnapshot[] zones = ReadDynamicZones(r);
        WarLinkSnapshot[] links = ReadDynamicLinks(r);
        WarSectorSnapshot[] sectors = ReadDynamicSectors(r);
        WarSectorOrderSnapshot[] orders = ReadSectorOrders(r);
        WarGroupSnapshot[] groups = ReadGroups(r);
        WarGeneralSnapshot[] generals = ReadGenerals(r);
        WarPoolSnapshot[] pools = ReadPools(r);
        WarEffectSnapshot[] effects = ReadEffects(r);
        WarSeatSnapshot[] seats = ReadSeats(r);
        WarSideSnapshot[] sides = ReadSides(r);
        WarContractSnapshot[] contracts = ReadContracts(r);
        if (zones == null || links == null || sectors == null || orders == null || groups == null ||
            generals == null || pools == null || effects == null || seats == null || sides == null || contracts == null)
            return drop;
        return new WarSnapshotMessage
        {
            Protocol = protocol,
            Seats = seats,
            Snapshot = new WarModelSnapshot
            {
                GraphId = graphId, Revision = revision, TopologyRevision = topoRev, CountersRevision = counterRev,
                GameTime = gameTime, Zones = zones, Links = links, Sectors = sectors, SectorOrders = orders,
                Groups = groups, Generals = generals, Pools = pools, Effects = effects, Sides = sides, Contracts = contracts,
            },
        };
    }

    internal static void WriteDelta(NetworkWriter w, WarDeltaMessage message)
    {
        w.WriteByte(message.Protocol);
        WarModelDelta d = message.Delta;
        if (d == null)
        {
            for (int k = 0; k < 5; k++) w.WritePackedInt32(0);
            w.WriteSingle(0f);
            for (int k = 0; k < 6; k++) w.WritePackedInt32(0);
            for (int k = 0; k < 6; k++) w.WriteBooleanExtension(false);
            return;
        }
        w.WritePackedInt32(d.GraphId);
        w.WritePackedInt32(d.BaseRevision);
        w.WritePackedInt32(d.NewRevision);
        w.WritePackedInt32(d.TopologyRevision);
        w.WritePackedInt32(d.CountersRevision);
        w.WriteSingle(FiniteOrZero(d.GameTime));

        int zCount = d.ZoneDeltas != null ? Math.Min(d.ZoneDeltas.Length, MaxZones) : 0;
        w.WritePackedInt32(zCount);
        for (int i = 0; i < zCount; i++) WriteZoneWire(w, d.ZoneDeltas[i].ZoneId, d.ZoneDeltas[i].Owner, d.ZoneDeltas[i].Strength, d.ZoneDeltas[i].Supply, d.ZoneDeltas[i].CaptureHoldSeconds, d.ZoneDeltas[i].CandidateOwner);

        int lCount = d.LinkDeltas != null ? Math.Min(d.LinkDeltas.Length, MaxLinks) : 0;
        w.WritePackedInt32(lCount);
        for (int i = 0; i < lCount; i++) WriteLinkWire(w, d.LinkDeltas[i].LinkId, d.LinkDeltas[i].SupplyFlow, d.LinkDeltas[i].EntrenchProgress);

        int sdCount = d.SectorDeltas != null ? Math.Min(d.SectorDeltas.Length, MaxSectors) : 0;
        w.WritePackedInt32(sdCount);
        for (int i = 0; i < sdCount; i++)
        {
            WarSectorDelta sd = d.SectorDeltas[i];
            WriteSectorWire(w, sd.SectorId, sd.Archetype, sd.BonusTag, sd.Owner, sd.ContenderOwner,
                sd.CaptureProgress01, sd.IsContested, sd.Supply01, sd.Strength01, sd.UrbanTier, sd.HasTrenchLine,
                sd.ResourceMask, sd.PlantMask, sd.PlantStandingMask, sd.PlantRebuildSec,
                sd.Fuel, sd.Munitions, sd.Components, sd.Nuclear, sd.GdpMillions, sd.ManpowerPerMin,
                sd.FactoryIntact, sd.FactoryDamaged, sd.EconEfficiency01, sd.UnderInterdiction, sd.CashPerMin,
                sd.FortressIntact, sd.FortressX, sd.FortressZ, sd.FortressRebuildSec);
        }

        WritePools(w, d.Pools);

        int grpCount = d.GroupDeltas != null ? Math.Min(d.GroupDeltas.Length, MaxGroups) : 0;
        w.WritePackedInt32(grpCount);
        for (int i = 0; i < grpCount; i++)
        {
            WarGroupDelta gd = d.GroupDeltas[i];
            w.WritePackedInt32(gd.GroupId);
            w.WriteByte((byte)Math.Clamp(gd.AssignedSectorId, 0, byte.MaxValue));
            w.WriteByte((byte)gd.SectorOrder);
            w.WritePackedInt32(Quantize2m(gd.X));
            w.WritePackedInt32(Quantize2m(gd.Z));
            w.WriteByte(Quantize01(gd.Readiness));
            w.WriteByte(QuantizeHeading(gd.HeadingDeg));
            w.WriteByte((byte)Math.Clamp(gd.AliveCount, 0, byte.MaxValue));
            w.WriteBooleanExtension(gd.IsSettledHold);
            w.WriteByte(gd.SpottedByMask);
            WriteActivity(w, gd.Activity, gd.DestX, gd.DestZ);
        }

        int gCount = d.GeneralDeltas != null ? Math.Min(d.GeneralDeltas.Length, MaxGenerals) : 0;
        w.WritePackedInt32(gCount);
        for (int i = 0; i < gCount; i++)
        {
            WarGeneralDelta gd = d.GeneralDeltas[i];
            w.WritePackedInt32(gd.GeneralId); w.WriteByte((byte)gd.Status);
            w.WritePackedInt32(Quantize2m(gd.X)); w.WritePackedInt32(Quantize2m(gd.Z));
            w.WriteSingle(FiniteOrZero(gd.TransitEtaS)); w.WriteByte(gd.SpottedByMask);
        }

        w.WriteBooleanExtension(d.EffectsChanged); if (d.EffectsChanged) WriteEffects(w, d.Effects);
        w.WriteBooleanExtension(d.SectorOrdersChanged); if (d.SectorOrdersChanged) WriteSectorOrders(w, d.SectorOrders);
        w.WriteBooleanExtension(d.GroupsChanged); if (d.GroupsChanged) WriteGroups(w, d.Groups);
        w.WriteBooleanExtension(d.GeneralsChanged); if (d.GeneralsChanged) WriteGenerals(w, d.Generals);
        w.WriteBooleanExtension(d.SidesChanged); if (d.SidesChanged) WriteSides(w, d.Sides);
        w.WriteBooleanExtension(d.ContractsChanged); if (d.ContractsChanged) WriteContracts(w, d.Contracts);
    }

    internal static WarDeltaMessage ReadDelta(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        var drop = new WarDeltaMessage { Protocol = protocol };
        if (protocol != ProtocolVersion) return drop;
        int graphId = r.ReadPackedInt32(), baseRev = r.ReadPackedInt32(), newRev = r.ReadPackedInt32(), topoRev = r.ReadPackedInt32(), counterRev = r.ReadPackedInt32();
        float gameTime = r.ReadSingle();
        if (!float.IsFinite(gameTime)) return drop;

        int zCount = r.ReadPackedInt32();
        if (zCount < 0 || zCount > MaxZones) return drop;
        var zoneDeltas = zCount > 0 ? new WarZoneDelta[zCount] : Array.Empty<WarZoneDelta>();
        for (int i = 0; i < zCount; i++)
        {
            if (!TryReadZoneWire(r, out int id, out byte owner, out float strength, out float supply, out float hold, out byte cand)) return drop;
            zoneDeltas[i] = new WarZoneDelta { ZoneId = id, Owner = owner, Strength = strength, Supply = supply, CaptureHoldSeconds = hold, CandidateOwner = cand };
        }

        int lCount = r.ReadPackedInt32();
        if (lCount < 0 || lCount > MaxLinks) return drop;
        var linkDeltas = lCount > 0 ? new WarLinkDelta[lCount] : Array.Empty<WarLinkDelta>();
        for (int i = 0; i < lCount; i++) { ReadLinkWire(r, out int id, out float flow, out float entrench); linkDeltas[i] = new WarLinkDelta { LinkId = id, SupplyFlow = flow, EntrenchProgress = entrench }; }

        int sdCount = r.ReadPackedInt32();
        if (sdCount < 0 || sdCount > MaxSectors) return drop;
        var sectorDeltas = sdCount > 0 ? new WarSectorDelta[sdCount] : Array.Empty<WarSectorDelta>();
        for (int i = 0; i < sdCount; i++)
        {
            WarSectorSnapshot ss = ReadSectorWire(r);
            sectorDeltas[i] = new WarSectorDelta
            {
                SectorId = ss.Id, Archetype = ss.Archetype, BonusTag = ss.BonusTag,
                Owner = ss.Owner, ContenderOwner = ss.ContenderOwner, CaptureProgress01 = ss.CaptureProgress01,
                IsContested = ss.IsContested, Supply01 = ss.Supply01, Strength01 = ss.Strength01,
                UrbanTier = ss.UrbanTier, HasTrenchLine = ss.HasTrenchLine,
                ResourceMask = ss.ResourceMask, PlantMask = ss.PlantMask, PlantStandingMask = ss.PlantStandingMask,
                PlantRebuildSec = ss.PlantRebuildSec, Fuel = ss.Fuel, Munitions = ss.Munitions,
                Components = ss.Components, Nuclear = ss.Nuclear, GdpMillions = ss.GdpMillions,
                ManpowerPerMin = ss.ManpowerPerMin, FactoryIntact = ss.FactoryIntact, FactoryDamaged = ss.FactoryDamaged,
                EconEfficiency01 = ss.EconEfficiency01, UnderInterdiction = ss.UnderInterdiction,
                CashPerMin = ss.CashPerMin,
                FortressIntact = ss.FortressIntact, FortressX = ss.FortressX, FortressZ = ss.FortressZ, FortressRebuildSec = ss.FortressRebuildSec,
            };
        }

        WarPoolSnapshot[] pools = ReadPools(r); if (pools == null) return drop;

        int grpCount = r.ReadPackedInt32();
        if (grpCount < 0 || grpCount > MaxGroups) return drop;
        var groupDeltas = grpCount > 0 ? new WarGroupDelta[grpCount] : Array.Empty<WarGroupDelta>();
        for (int i = 0; i < grpCount; i++)
        {
            int gid = r.ReadPackedInt32();
            byte secId = r.ReadByte();
            byte ord = r.ReadByte();
            float gx = Dequantize2m(r.ReadPackedInt32()), gz = Dequantize2m(r.ReadPackedInt32());
            float gread = Dequantize01(r.ReadByte()), ghdg = DequantizeHeading(r.ReadByte());
            int galive = r.ReadByte();
            bool settled = r.ReadBooleanExtension();
            byte mask = r.ReadByte();
            WarGroupActivity act = ReadActivity(r, out float dx, out float dz);
            groupDeltas[i] = new WarGroupDelta
            {
                GroupId = gid, AssignedSectorId = secId,
                SectorOrder = ord <= (byte)WarSectorOrderKind.Reserve ? (WarSectorOrderKind)ord : WarSectorOrderKind.Garrison,
                X = gx, Z = gz, Readiness = gread, HeadingDeg = ghdg, AliveCount = galive,
                IsSettledHold = settled, SpottedByMask = mask, Activity = act, DestX = dx, DestZ = dz,
            };
        }

        int gCount = r.ReadPackedInt32();
        if (gCount < 0 || gCount > MaxGenerals) return drop;
        var genDeltas = gCount > 0 ? new WarGeneralDelta[gCount] : Array.Empty<WarGeneralDelta>();
        for (int i = 0; i < gCount; i++)
        {
            int gid = r.ReadPackedInt32(); byte gstatus = r.ReadByte();
            float gx = Dequantize2m(r.ReadPackedInt32()), gz = Dequantize2m(r.ReadPackedInt32());
            float geta = r.ReadSingle(); byte mask = r.ReadByte();
            if (!float.IsFinite(geta)) return drop;
            genDeltas[i] = new WarGeneralDelta { GeneralId = gid, Status = gstatus <= (byte)WarGeneralStatus.Kia ? (WarGeneralStatus)gstatus : WarGeneralStatus.Ready, X = gx, Z = gz, TransitEtaS = geta, SpottedByMask = mask };
        }

        bool effectsChanged = r.ReadBooleanExtension(); WarEffectSnapshot[] effects = effectsChanged ? ReadEffects(r) : Array.Empty<WarEffectSnapshot>(); if (effects == null) return drop;
        bool ordersChanged = r.ReadBooleanExtension(); WarSectorOrderSnapshot[] orders = ordersChanged ? ReadSectorOrders(r) : Array.Empty<WarSectorOrderSnapshot>(); if (orders == null) return drop;
        bool groupsChanged = r.ReadBooleanExtension(); WarGroupSnapshot[] groups = groupsChanged ? ReadGroups(r) : Array.Empty<WarGroupSnapshot>(); if (groups == null) return drop;
        bool generalsChanged = r.ReadBooleanExtension(); WarGeneralSnapshot[] generals = generalsChanged ? ReadGenerals(r) : Array.Empty<WarGeneralSnapshot>(); if (generals == null) return drop;
        bool sidesChanged = r.ReadBooleanExtension(); WarSideSnapshot[] sides = sidesChanged ? ReadSides(r) : Array.Empty<WarSideSnapshot>(); if (sides == null) return drop;
        bool contractsChanged = r.ReadBooleanExtension(); WarContractSnapshot[] contracts = contractsChanged ? ReadContracts(r) : Array.Empty<WarContractSnapshot>(); if (contracts == null) return drop;

        return new WarDeltaMessage
        {
            Protocol = protocol,
            Delta = new WarModelDelta
            {
                GraphId = graphId, BaseRevision = baseRev, NewRevision = newRev, TopologyRevision = topoRev, CountersRevision = counterRev, GameTime = gameTime,
                ZoneDeltas = zoneDeltas, LinkDeltas = linkDeltas, SectorDeltas = sectorDeltas, Pools = pools, GroupDeltas = groupDeltas, GeneralDeltas = genDeltas,
                EffectsChanged = effectsChanged, Effects = effects, SectorOrdersChanged = ordersChanged, SectorOrders = orders,
                GroupsChanged = groupsChanged, Groups = groups, GeneralsChanged = generalsChanged, Generals = generals,
                SidesChanged = sidesChanged, Sides = sides, ContractsChanged = contractsChanged, Contracts = contracts,
            },
        };
    }

    internal static void WriteOrder(NetworkWriter w, WarOrderMessage m)
    {
        w.WriteByte(m.Protocol); w.WriteByte(m.Action); w.WriteByte(m.Side);
        w.WritePackedInt32(m.SectorId); w.WritePackedInt32(m.ContractId);
        w.WritePackedUInt64(m.TargetPlayerId); w.WritePackedInt32(m.RequestId);
        switch ((WarOrderAction)m.Action)
        {
            case WarOrderAction.AdjustProduction:
                w.WritePackedInt32(m.ExpectedCount); w.WritePackedInt32(m.FactoryChange);
                w.WriteString(NetText.Clip(m.ProductKey ?? string.Empty, MaxBreakdownLength)); break;
            case WarOrderAction.SetCategoryAllocation:
                w.WriteByte(m.Category); w.WritePackedInt32(m.FactoryChange); break;
            case WarOrderAction.LockSeat:
                w.WriteBooleanExtension(m.Flag); break;
            case WarOrderAction.DeployGroupInSector:
                w.WriteByte(m.Template); w.WriteBooleanExtension(m.Flag); break;
            case WarOrderAction.CommandGroupsToSector:
                WriteInts(w, m.GroupIds, WarRules.MaxGroupsPerSide); w.WriteByte(m.Order); w.WriteByte(m.Stance); break;
            case WarOrderAction.AssignGeneral:
                w.WritePackedInt32(m.GeneralId); w.WriteByte(m.AttachmentKind); w.WritePackedInt32(m.AttachmentTargetId); break;
            case WarOrderAction.ApplyEconomyPreset:
                w.WriteByte(m.EconomyPreset); break;
        }
    }

    internal static WarOrderMessage ReadOrder(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new WarOrderMessage { Protocol = protocol };
        var order = new WarOrderMessage
        {
            Protocol = protocol, Action = r.ReadByte(), Side = r.ReadByte(),
            SectorId = r.ReadPackedInt32(), ContractId = r.ReadPackedInt32(),
            TargetPlayerId = r.ReadPackedUInt64(), RequestId = r.ReadPackedInt32(),
        };
        switch ((WarOrderAction)order.Action)
        {
            case WarOrderAction.AdjustProduction:
                order.ExpectedCount = r.ReadPackedInt32(); order.FactoryChange = r.ReadPackedInt32();
                order.ProductKey = NetText.Clip(r.ReadString(), MaxBreakdownLength); break;
            case WarOrderAction.SetCategoryAllocation:
                order.Category = r.ReadByte(); order.FactoryChange = r.ReadPackedInt32(); break;
            case WarOrderAction.LockSeat:
                order.Flag = r.ReadBooleanExtension(); break;
            case WarOrderAction.DeployGroupInSector:
                order.Template = r.ReadByte(); order.Flag = r.ReadBooleanExtension(); break;
            case WarOrderAction.CommandGroupsToSector:
                order.GroupIds = ReadInts(r, WarRules.MaxGroupsPerSide) ?? Array.Empty<int>(); order.Order = r.ReadByte(); order.Stance = r.ReadByte(); break;
            case WarOrderAction.AssignGeneral:
                order.GeneralId = r.ReadPackedInt32(); order.AttachmentKind = r.ReadByte(); order.AttachmentTargetId = r.ReadPackedInt32(); break;
            case WarOrderAction.ApplyEconomyPreset:
                order.EconomyPreset = r.ReadByte(); break;
        }
        return order;
    }

    internal static void WriteOrderReply(NetworkWriter w, WarOrderReplyMessage m)
    {
        w.WriteByte(m.Protocol); w.WritePackedInt32(m.RequestId); w.WriteBooleanExtension(m.Accepted);
        w.WriteString(NetText.Clip(m.CausalSentence, MaxSentenceLength));
    }

    internal static WarOrderReplyMessage ReadOrderReply(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new WarOrderReplyMessage { Protocol = protocol };
        return new WarOrderReplyMessage { Protocol = protocol, RequestId = r.ReadPackedInt32(), Accepted = r.ReadBooleanExtension(), CausalSentence = NetText.Clip(r.ReadString(), MaxSentenceLength) };
    }

    private static void WriteSectorWire(NetworkWriter w, int id, WarSectorArchetype arch, string bonusTag, byte owner, byte contender,
        float captureProg, bool contested, float supply, float strength, byte urbanTier, bool trench,
        byte resMask, byte plantMask, byte plantStandMask, short rebuildSec,
        int fuel, int mun, int cmp, int nuc, int gdp, int mp, byte fIntact, byte fDamaged, float econEff, bool interdicted,
        int cashPerMin, bool fortressIntact, float fortressX, float fortressZ, short fortressRebuildSec)
    {
        w.WriteByte((byte)Math.Clamp(id, 0, byte.MaxValue));
        w.WriteByte((byte)arch);
        w.WriteString(NetText.Clip(bonusTag ?? string.Empty, 24));
        w.WriteByte(owner);
        w.WriteByte(contender);
        w.WriteByte(Quantize01(captureProg));
        w.WriteBooleanExtension(contested);
        w.WriteByte(Quantize01(supply));
        w.WriteByte(Quantize01(strength));
        w.WriteByte(urbanTier);
        w.WriteBooleanExtension(trench);
        w.WriteByte(resMask);
        w.WriteByte(plantMask);
        w.WriteByte(plantStandMask);
        WriteSignedShort(w, rebuildSec);
        w.WritePackedInt32(fuel);
        w.WritePackedInt32(mun);
        w.WritePackedInt32(cmp);
        w.WritePackedInt32(nuc);
        w.WritePackedInt32(gdp);
        w.WritePackedInt32(mp);
        w.WriteByte(fIntact);
        w.WriteByte(fDamaged);
        w.WriteByte(Quantize02(econEff));
        w.WriteBooleanExtension(interdicted);
        w.WritePackedInt32(cashPerMin);
        w.WriteBooleanExtension(fortressIntact);
        w.WritePackedInt32(Quantize2m(fortressX));
        w.WritePackedInt32(Quantize2m(fortressZ));
        WriteSignedShort(w, fortressRebuildSec);
    }

    private static WarSectorSnapshot ReadSectorWire(NetworkReader r)
    {
        byte id = r.ReadByte(), arch = r.ReadByte();
        string bonus = NetText.Clip(r.ReadString(), 24);
        byte owner = r.ReadByte(), contender = r.ReadByte();
        float prog = Dequantize01(r.ReadByte());
        bool contested = r.ReadBooleanExtension();
        float supply = Dequantize01(r.ReadByte()), strength = Dequantize01(r.ReadByte());
        byte urban = r.ReadByte();
        bool trench = r.ReadBooleanExtension();
        byte resMask = r.ReadByte(), pMask = r.ReadByte(), pStand = r.ReadByte();
        short rebuild = ReadSignedShort(r);
        int fuel = r.ReadPackedInt32(), mun = r.ReadPackedInt32(), cmp = r.ReadPackedInt32(), nuc = r.ReadPackedInt32();
        int gdp = r.ReadPackedInt32(), mp = r.ReadPackedInt32();
        byte fi = r.ReadByte(), fd = r.ReadByte();
        float eff = Dequantize02(r.ReadByte());
        bool interdicted = r.ReadBooleanExtension();
        int cashPerMin = r.ReadPackedInt32();
        bool fortIntact = r.ReadBooleanExtension();
        float fortX = Dequantize2m(r.ReadPackedInt32()), fortZ = Dequantize2m(r.ReadPackedInt32());
        short fortRebuild = ReadSignedShort(r);
        return new WarSectorSnapshot
        {
            Id = id, Archetype = arch <= (byte)WarSectorArchetype.CivicCenter ? (WarSectorArchetype)arch : WarSectorArchetype.None,
            BonusTag = bonus, Owner = owner, ContenderOwner = contender, CaptureProgress01 = prog, IsContested = contested,
            Supply01 = supply, Strength01 = strength, UrbanTier = urban, HasTrenchLine = trench,
            ResourceMask = resMask, PlantMask = pMask, PlantStandingMask = pStand, PlantRebuildSec = rebuild,
            Fuel = fuel, Munitions = mun, Components = cmp, Nuclear = nuc, GdpMillions = gdp, ManpowerPerMin = mp,
            FactoryIntact = fi, FactoryDamaged = fd, EconEfficiency01 = eff, UnderInterdiction = interdicted,
            CashPerMin = cashPerMin,
            FortressIntact = fortIntact, FortressX = fortX, FortressZ = fortZ, FortressRebuildSec = fortRebuild,
        };
    }

    private static void WriteDynamicSectors(NetworkWriter w, WarSectorSnapshot[] sectors)
    {
        int count = sectors != null ? Math.Min(sectors.Length, MaxSectors) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarSectorSnapshot s = sectors[i];
            WriteSectorWire(w, s.Id, s.Archetype, s.BonusTag, s.Owner, s.ContenderOwner,
                s.CaptureProgress01, s.IsContested, s.Supply01, s.Strength01, s.UrbanTier, s.HasTrenchLine,
                s.ResourceMask, s.PlantMask, s.PlantStandingMask, s.PlantRebuildSec,
                s.Fuel, s.Munitions, s.Components, s.Nuclear, s.GdpMillions, s.ManpowerPerMin,
                s.FactoryIntact, s.FactoryDamaged, s.EconEfficiency01, s.UnderInterdiction, s.CashPerMin,
                s.FortressIntact, s.FortressX, s.FortressZ, s.FortressRebuildSec);
        }
    }

    private static WarSectorSnapshot[] ReadDynamicSectors(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxSectors) return null;
        var list = count > 0 ? new WarSectorSnapshot[count] : Array.Empty<WarSectorSnapshot>();
        for (int i = 0; i < count; i++) list[i] = ReadSectorWire(r);
        return list;
    }

    private static void WriteSectorOrders(NetworkWriter w, WarSectorOrderSnapshot[] orders)
    {
        int count = orders != null ? Math.Min(orders.Length, MaxSectors * 4) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++) { w.WriteByte(orders[i].Side); w.WriteByte((byte)Math.Clamp(orders[i].SectorId, 0, byte.MaxValue)); w.WriteByte((byte)orders[i].Order); }
    }

    private static WarSectorOrderSnapshot[] ReadSectorOrders(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxSectors * 4) return null;
        var list = count > 0 ? new WarSectorOrderSnapshot[count] : Array.Empty<WarSectorOrderSnapshot>();
        for (int i = 0; i < count; i++)
        {
            byte side = r.ReadByte(), sec = r.ReadByte(), ord = r.ReadByte();
            list[i] = new WarSectorOrderSnapshot { Side = side, SectorId = sec, Order = ord <= (byte)WarSectorOrderKind.Reserve ? (WarSectorOrderKind)ord : WarSectorOrderKind.Garrison };
        }
        return list;
    }

    private static void WriteDeltaCodedRoadPath(NetworkWriter w, WarPoint[] rawPts)
    {
        WarPoint[] pts = rawPts != null && rawPts.Length > 0 ? RoadGeometry.SubdivideRoadPathForWire(rawPts) : Array.Empty<WarPoint>();
        int count = Math.Min(pts.Length, MaxRoadPoints);
        w.WritePackedInt32(count);
        if (count == 0) return;
        int prevX = Quantize2m(pts[0].X), prevZ = Quantize2m(pts[0].Z);
        w.WritePackedInt32(prevX); w.WritePackedInt32(prevZ);
        for (int p = 1; p < count; p++)
        {
            short dx = ClampShort(Quantize2m(pts[p].X) - prevX), dz = ClampShort(Quantize2m(pts[p].Z) - prevZ);
            WriteSignedShort(w, dx); WriteSignedShort(w, dz);
            prevX += dx; prevZ += dz;
        }
    }

    private static WarPoint[] ReadDeltaCodedRoadPath(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxRoadPoints) return null;
        if (count == 0) return Array.Empty<WarPoint>();
        var pts = new WarPoint[count];
        int curX = r.ReadPackedInt32(), curZ = r.ReadPackedInt32();
        pts[0] = new WarPoint(Dequantize2m(curX), Dequantize2m(curZ));
        for (int p = 1; p < count; p++) { curX += ReadSignedShort(r); curZ += ReadSignedShort(r); pts[p] = new WarPoint(Dequantize2m(curX), Dequantize2m(curZ)); }
        return pts;
    }

    private static void WriteZoneWire(NetworkWriter w, int id, byte owner, float strength, float supply, float holdSeconds, byte candidate)
    { w.WritePackedInt32(id); w.WriteByte(owner); w.WriteByte(Quantize01(strength)); w.WriteByte(Quantize01(supply)); w.WriteSingle(FiniteOrZero(holdSeconds)); w.WriteByte(candidate); }

    private static bool TryReadZoneWire(NetworkReader r, out int id, out byte owner, out float strength, out float supply, out float hold, out byte candidate)
    { id = r.ReadPackedInt32(); owner = r.ReadByte(); strength = Dequantize01(r.ReadByte()); supply = Dequantize01(r.ReadByte()); hold = r.ReadSingle(); candidate = r.ReadByte(); return float.IsFinite(hold); }

    private static void WriteLinkWire(NetworkWriter w, int id, float flow, float entrench) { w.WritePackedInt32(id); w.WriteByte(Quantize01(flow)); w.WriteByte(Quantize01(entrench)); }
    private static void ReadLinkWire(NetworkReader r, out int id, out float flow, out float entrench) { id = r.ReadPackedInt32(); flow = Dequantize01(r.ReadByte()); entrench = Dequantize01(r.ReadByte()); }

    private static void WriteDynamicZones(NetworkWriter w, WarZoneSnapshot[] zones)
    {
        int count = zones != null ? Math.Min(zones.Length, MaxZones) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++) WriteZoneWire(w, zones[i].Id, zones[i].Owner, zones[i].Strength, zones[i].Supply, zones[i].CaptureHoldSeconds, zones[i].CandidateOwner);
    }

    private static WarZoneSnapshot[] ReadDynamicZones(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxZones) return null;
        var list = count > 0 ? new WarZoneSnapshot[count] : Array.Empty<WarZoneSnapshot>();
        for (int i = 0; i < count; i++)
        {
            if (!TryReadZoneWire(r, out int id, out byte owner, out float str, out float sup, out float hold, out byte cand)) return null;
            list[i] = new WarZoneSnapshot { Id = id, Owner = owner, Strength = str, Supply = sup, CaptureHoldSeconds = hold, CandidateOwner = cand, LinkIds = Array.Empty<int>() };
        }
        return list;
    }

    private static void WriteDynamicLinks(NetworkWriter w, WarLinkSnapshot[] links)
    {
        int count = links != null ? Math.Min(links.Length, MaxLinks) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++) WriteLinkWire(w, links[i].Id, links[i].SupplyFlow, links[i].EntrenchProgress);
    }

    private static WarLinkSnapshot[] ReadDynamicLinks(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxLinks) return null;
        var list = count > 0 ? new WarLinkSnapshot[count] : Array.Empty<WarLinkSnapshot>();
        for (int i = 0; i < count; i++) { ReadLinkWire(r, out int id, out float flow, out float entrench); list[i] = new WarLinkSnapshot { Id = id, SupplyFlow = flow, EntrenchProgress = entrench, RoadPath = Array.Empty<WarPoint>() }; }
        return list;
    }

    private static void WriteSeats(NetworkWriter w, WarSeatSnapshot[] seats)
    {
        int count = seats != null ? Math.Min(seats.Length, MaxSeats) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarSeatSnapshot s = seats[i];
            w.WriteByte(s.Side); w.WriteBooleanExtension(s.HasPlayerSeat); w.WritePackedUInt64(s.HolderPlayerId);
            w.WriteString(NetText.Clip(s.HolderName, MaxNameLength)); w.WriteBooleanExtension(s.SeatLocked);
        }
    }

    private static WarSeatSnapshot[] ReadSeats(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxSeats) return null;
        var list = count > 0 ? new WarSeatSnapshot[count] : Array.Empty<WarSeatSnapshot>();
        for (int i = 0; i < count; i++)
            list[i] = new WarSeatSnapshot { Side = r.ReadByte(), HasPlayerSeat = r.ReadBooleanExtension(), HolderPlayerId = r.ReadPackedUInt64(), HolderName = NetText.Clip(r.ReadString(), MaxNameLength), SeatLocked = r.ReadBooleanExtension() };
        return list;
    }

    private static void WriteGroups(NetworkWriter w, WarGroupSnapshot[] groups)
    {
        int count = groups != null ? Math.Min(groups.Length, MaxGroups) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarGroupSnapshot g = groups[i];
            w.WritePackedInt32(g.Id); w.WriteByte(g.Side); w.WriteString(NetText.Clip(g.Name, MaxNameLength));
            w.WriteByte((byte)g.Template); w.WritePackedInt32(g.TargetZoneId);
            w.WriteByte((byte)Math.Clamp(g.AssignedSectorId, 0, byte.MaxValue)); w.WriteByte((byte)g.SectorOrder);
            w.WriteByte((byte)g.Mission); w.WriteByte((byte)g.Stance);
            w.WriteByte(Quantize01(g.Readiness)); w.WriteByte((byte)Math.Clamp(g.AliveCount, 0, byte.MaxValue)); w.WriteByte((byte)Math.Clamp(g.MaxCount, 0, byte.MaxValue));
            w.WritePackedInt32(Quantize2m(g.X)); w.WritePackedInt32(Quantize2m(g.Z)); w.WriteByte(QuantizeHeading(g.HeadingDeg));
            w.WritePackedInt32(g.LeaderUnitId); w.WriteBooleanExtension(g.IsAutoAdopted); w.WriteBooleanExtension(g.IsSettledHold);
            w.WriteByte(g.SpottedByMask); WriteInts(w, g.UnitIds, MaxGroupUnits); WriteActivity(w, g.Activity, g.DestX, g.DestZ);
        }
    }

    private static void WriteActivity(NetworkWriter w, WarGroupActivity activity, float destX, float destZ)
    { w.WriteByte((byte)activity); w.WritePackedInt32(Quantize2m(destX)); w.WritePackedInt32(Quantize2m(destZ)); }

    private static WarGroupActivity ReadActivity(NetworkReader r, out float destX, out float destZ)
    { byte a = r.ReadByte(); destX = Dequantize2m(r.ReadPackedInt32()); destZ = Dequantize2m(r.ReadPackedInt32()); return a <= (byte)WarGroupActivity.Withdraw ? (WarGroupActivity)a : WarGroupActivity.Hold; }

    private static WarGroupSnapshot[] ReadGroups(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxGroups) return null;
        var list = count > 0 ? new WarGroupSnapshot[count] : Array.Empty<WarGroupSnapshot>();
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadPackedInt32(); byte side = r.ReadByte(); string name = NetText.Clip(r.ReadString(), MaxNameLength);
            byte tmpl = r.ReadByte(); int tz = r.ReadPackedInt32(); byte secId = r.ReadByte(); byte ord = r.ReadByte();
            byte mission = r.ReadByte(); byte stance = r.ReadByte(); float readiness = Dequantize01(r.ReadByte());
            int alive = r.ReadByte(), max = r.ReadByte();
            float x = Dequantize2m(r.ReadPackedInt32()), z = Dequantize2m(r.ReadPackedInt32()), hdg = DequantizeHeading(r.ReadByte());
            int leader = r.ReadPackedInt32(); bool auto = r.ReadBooleanExtension(), settled = r.ReadBooleanExtension(); byte mask = r.ReadByte();
            int[] unitIds = ReadInts(r, MaxGroupUnits); if (unitIds == null) return null;
            WarGroupActivity act = ReadActivity(r, out float dx, out float dz);
            list[i] = new WarGroupSnapshot
            {
                Id = id, Side = side, Name = name, Template = tmpl < WarGroupCatalog.GroupTemplateCount ? (WarGroupTemplate)tmpl : WarGroupTemplate.Mechanized,
                TargetZoneId = tz, AssignedSectorId = secId, SectorOrder = ord <= (byte)WarSectorOrderKind.Reserve ? (WarSectorOrderKind)ord : WarSectorOrderKind.Garrison,
                Mission = mission <= (byte)WarGroupMission.Reserve ? (WarGroupMission)mission : WarGroupMission.Objective,
                Stance = stance <= (byte)WarGroupStance.HoldFire ? (WarGroupStance)stance : WarGroupStance.Balanced,
                Readiness = readiness, AliveCount = alive, MaxCount = Math.Max(alive, max), X = x, Z = z, HeadingDeg = hdg,
                LeaderUnitId = leader, IsAutoAdopted = auto, IsSettledHold = settled, SpottedByMask = mask, UnitIds = unitIds,
                Activity = act, DestX = dx, DestZ = dz,
            };
        }
        return list;
    }

    private static void WriteGenerals(NetworkWriter w, WarGeneralSnapshot[] generals)
    {
        int count = generals != null ? Math.Min(generals.Length, MaxGenerals) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarGeneralSnapshot g = generals[i];
            w.WritePackedInt32(g.Id); w.WriteByte(g.Side); w.WriteString(NetText.Clip(g.Name, MaxNameLength));
            w.WriteString(NetText.Clip(g.RankTitle, MaxNameLength)); w.WriteByte((byte)g.Trait); w.WriteString(NetText.Clip(g.BonusSummary, MaxSentenceLength));
            w.WriteByte((byte)g.PreferredRole); w.WriteByte((byte)g.AttachmentKind); w.WritePackedInt32(g.AttachmentTargetId);
            w.WriteByte((byte)g.Status); w.WritePackedInt32(Quantize2m(g.X)); w.WritePackedInt32(Quantize2m(g.Z));
            w.WritePackedInt32(Quantize2m(g.DestX)); w.WritePackedInt32(Quantize2m(g.DestZ)); w.WriteSingle(FiniteOrZero(g.TransitEtaS));
            w.WritePackedInt32(g.PhysicalUnitId); w.WriteByte(g.SpottedByMask); w.WriteSingle(FiniteOrZero(g.LastSpottedGameTime));
        }
    }

    private static WarGeneralSnapshot[] ReadGenerals(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxGenerals) return null;
        var list = count > 0 ? new WarGeneralSnapshot[count] : Array.Empty<WarGeneralSnapshot>();
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadPackedInt32(); byte side = r.ReadByte(); string name = NetText.Clip(r.ReadString(), MaxNameLength);
            string rank = NetText.Clip(r.ReadString(), MaxNameLength); byte trait = r.ReadByte(); string bonus = NetText.Clip(r.ReadString(), MaxSentenceLength);
            byte pref = r.ReadByte(), kind = r.ReadByte(); int target = r.ReadPackedInt32(); byte status = r.ReadByte();
            float x = Dequantize2m(r.ReadPackedInt32()), z = Dequantize2m(r.ReadPackedInt32()), dx = Dequantize2m(r.ReadPackedInt32()), dz = Dequantize2m(r.ReadPackedInt32());
            float eta = r.ReadSingle(); int phys = r.ReadPackedInt32(); byte mask = r.ReadByte(); float lastSpot = r.ReadSingle();
            if (!float.IsFinite(eta) || !float.IsFinite(lastSpot)) return null;
            list[i] = new WarGeneralSnapshot
            {
                Id = id, Side = side, Name = name, RankTitle = rank, Trait = trait <= (byte)WarCommanderTrait.Quartermaster ? (WarCommanderTrait)trait : WarCommanderTrait.None,
                BonusSummary = bonus, PreferredRole = pref <= (byte)WarGeneralAttachmentKind.TheaterHq ? (WarGeneralAttachmentKind)pref : WarGeneralAttachmentKind.Sector,
                AttachmentKind = kind <= (byte)WarGeneralAttachmentKind.TheaterHq ? (WarGeneralAttachmentKind)kind : WarGeneralAttachmentKind.Unassigned,
                AttachmentTargetId = target, Status = status <= (byte)WarGeneralStatus.Kia ? (WarGeneralStatus)status : WarGeneralStatus.Ready,
                X = x, Z = z, DestX = dx, DestZ = dz, TransitEtaS = eta, PhysicalUnitId = phys, SpottedByMask = mask, LastSpottedGameTime = lastSpot,
            };
        }
        return list;
    }

    private static void WritePools(NetworkWriter w, WarPoolSnapshot[] pools)
    {
        int count = pools != null ? Math.Min(pools.Length, MaxPools) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++) { w.WriteByte(pools[i].Side); w.WriteSingle(FiniteOrZero(pools[i].Balance)); w.WriteSingle(FiniteOrZero(pools[i].IncomePerMin)); w.WriteSingle(FiniteOrZero(pools[i].SpentTotal)); }
    }

    private static WarPoolSnapshot[] ReadPools(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxPools) return null;
        var list = count > 0 ? new WarPoolSnapshot[count] : Array.Empty<WarPoolSnapshot>();
        for (int i = 0; i < count; i++)
        {
            byte side = r.ReadByte(); float bal = r.ReadSingle(), inc = r.ReadSingle(), sp = r.ReadSingle();
            if (!float.IsFinite(bal) || !float.IsFinite(inc) || !float.IsFinite(sp)) return null;
            list[i] = new WarPoolSnapshot { Side = side, Balance = bal, IncomePerMin = inc, SpentTotal = sp };
        }
        return list;
    }

    private static void WriteEffects(NetworkWriter w, WarEffectSnapshot[] effects)
    {
        int count = effects != null ? Math.Min(effects.Length, MaxEffects) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarEffectSnapshot e = effects[i];
            w.WritePackedInt32(e.Id); w.WriteString(NetText.Clip(e.SourceId, MaxNameLength)); w.WriteByte((byte)e.TargetKind);
            w.WritePackedInt32(e.TargetId); w.WriteString(NetText.Clip(e.Stat, MaxNameLength)); w.WriteByte((byte)e.Op);
            w.WriteSingle(FiniteOrZero(e.Factor)); w.WriteSingle(float.IsPositiveInfinity(e.UntilGameTime) ? -1f : FiniteOrZero(e.UntilGameTime));
            w.WriteString(NetText.Clip(e.Label, MaxNameLength));
        }
    }

    private static WarEffectSnapshot[] ReadEffects(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxEffects) return null;
        var list = count > 0 ? new WarEffectSnapshot[count] : Array.Empty<WarEffectSnapshot>();
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadPackedInt32(); string src = NetText.Clip(r.ReadString(), MaxNameLength); byte tk = r.ReadByte();
            int tid = r.ReadPackedInt32(); string stat = NetText.Clip(r.ReadString(), MaxNameLength); byte op = r.ReadByte();
            float f = r.ReadSingle(), u = r.ReadSingle(); string lbl = NetText.Clip(r.ReadString(), MaxNameLength);
            if (!float.IsFinite(f) || !float.IsFinite(u)) return null;
            list[i] = new WarEffectSnapshot { Id = id, SourceId = src, TargetKind = tk <= (byte)WarEffectTargetKind.Sector ? (WarEffectTargetKind)tk : WarEffectTargetKind.Side, TargetId = tid, Stat = stat, Op = op <= (byte)WarEffectOp.Freeze ? (WarEffectOp)op : WarEffectOp.Multiply, Factor = f, UntilGameTime = u < 0f ? float.PositiveInfinity : u, Label = lbl };
        }
        return list;
    }

    private static void WriteSides(NetworkWriter w, WarSideSnapshot[] sides)
    {
        int count = sides != null ? Math.Min(sides.Length, MaxPools) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarSideSnapshot s = sides[i];
            w.WriteByte(s.Side);
            WriteInts(w, s.CategoryPoints, MaxCategories);
            w.WritePackedInt32(s.IntactFactories); w.WritePackedInt32(s.DamagedFactories);
            w.WriteSingle(FiniteOrZero(s.SyntheticFactories)); w.WriteSingle(FiniteOrZero(s.Funds));
            w.WriteSingle(FiniteOrZero(s.IncomePerMin)); w.WriteSingle(FiniteOrZero(s.UpkeepPerMin));
            w.WriteSingle(FiniteOrZero(s.GdpMillions)); w.WriteSingle(FiniteOrZero(s.GdpGrowthPctPerMin));
            w.WriteSingle(FiniteOrZero(s.IndustrialEfficiencyPct));
            w.WritePackedInt32(s.ManpowerTotal); w.WritePackedInt32(s.ManpowerFielded); w.WritePackedInt32(s.ManpowerCasualties);
            w.WriteSingle(FiniteOrZero(s.ManpowerReplenishPerMin));
            WriteInts(w, s.CategoryStocks, MaxCategories); WriteInts(w, s.CategoryUnitCounts, MaxCategories);
            int bdCount = s.CategoryBreakdowns != null ? Math.Min(s.CategoryBreakdowns.Length, MaxCategories) : 0;
            w.WritePackedInt32(bdCount);
            for (int b = 0; b < bdCount; b++) w.WriteString(NetText.Clip(s.CategoryBreakdowns[b], MaxBreakdownLength));
            WriteFloats(w, s.GdpHistory, MaxHistory); WriteFloats(w, s.FundsHistory, MaxHistory);
            WriteFloats(w, s.IndustryHistory, MaxHistory); WriteFloats(w, s.ManpowerHistory, MaxHistory);
        }
    }

    private static WarSideSnapshot[] ReadSides(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxPools) return null;
        var list = count > 0 ? new WarSideSnapshot[count] : Array.Empty<WarSideSnapshot>();
        for (int i = 0; i < count; i++)
        {
            byte side = r.ReadByte();
            int[] catPts = ReadInts(r, MaxCategories);
            int intact = r.ReadPackedInt32(), damaged = r.ReadPackedInt32();
            float synth = r.ReadSingle(), funds = r.ReadSingle(), inc = r.ReadSingle(), up = r.ReadSingle();
            float gdp = r.ReadSingle(), growth = r.ReadSingle(), eff = r.ReadSingle();
            int mpT = r.ReadPackedInt32(), mpF = r.ReadPackedInt32(), mpC = r.ReadPackedInt32();
            float mpR = r.ReadSingle();
            int[] stocks = ReadInts(r, MaxCategories), counts = ReadInts(r, MaxCategories);
            int bdCount = r.ReadPackedInt32();
            if (catPts == null || stocks == null || counts == null || bdCount < 0 || bdCount > MaxCategories ||
                !float.IsFinite(synth) || !float.IsFinite(funds) || !float.IsFinite(inc) || !float.IsFinite(up) ||
                !float.IsFinite(gdp) || !float.IsFinite(growth) || !float.IsFinite(eff) || !float.IsFinite(mpR))
                return null;
            var bds = bdCount > 0 ? new string[bdCount] : Array.Empty<string>();
            for (int b = 0; b < bdCount; b++) bds[b] = NetText.Clip(r.ReadString(), MaxBreakdownLength);
            float[] gh = ReadFloats(r, MaxHistory), fh = ReadFloats(r, MaxHistory), ih = ReadFloats(r, MaxHistory), mh = ReadFloats(r, MaxHistory);
            if (gh == null || fh == null || ih == null || mh == null) return null;
            list[i] = new WarSideSnapshot
            {
                Side = side, CategoryPoints = catPts, IntactFactories = intact, DamagedFactories = damaged, SyntheticFactories = synth,
                Funds = funds, IncomePerMin = inc, UpkeepPerMin = up, GdpMillions = gdp, GdpGrowthPctPerMin = growth, IndustrialEfficiencyPct = eff,
                ManpowerTotal = mpT, ManpowerFielded = mpF, ManpowerCasualties = mpC, ManpowerReplenishPerMin = mpR,
                CategoryStocks = stocks, CategoryUnitCounts = counts, CategoryBreakdowns = bds,
                GdpHistory = gh, FundsHistory = fh, IndustryHistory = ih, ManpowerHistory = mh,
            };
        }
        return list;
    }

    private static void WriteContracts(NetworkWriter w, WarContractSnapshot[] contracts)
    {
        int count = contracts != null ? Math.Min(contracts.Length, MaxContracts) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarContractSnapshot c = contracts[i];
            w.WritePackedInt32(c.Id); w.WriteByte(c.Side); w.WriteByte((byte)c.Kind);
            w.WritePackedInt32(c.TargetZoneId); w.WritePackedInt32(c.TargetLinkId); w.WriteByte((byte)Math.Clamp(c.SectorId, 0, byte.MaxValue));
            w.WriteString(NetText.Clip(c.SourceTag, MaxNameLength)); w.WriteString(NetText.Clip(c.Title, MaxNameLength));
            w.WriteString(NetText.Clip(c.Detail, MaxSentenceLength)); w.WriteString(NetText.Clip(c.TargetName, MaxNameLength));
            w.WritePackedInt32(Quantize2m(c.X)); w.WritePackedInt32(Quantize2m(c.Z)); w.WriteSingle(FiniteOrZero(c.RadiusM));
            w.WritePackedInt32(c.Money); w.WritePackedInt32(c.Xp); w.WriteByte(Quantize01(c.Progress));
            w.WriteSingle(FiniteOrZero(c.ExpiresAt)); w.WriteByte((byte)c.Status);
            w.WritePackedUInt64(c.AcceptedByPlayerId); w.WriteString(NetText.Clip(c.AcceptedByName, MaxNameLength));
        }
    }

    private static WarContractSnapshot[] ReadContracts(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxContracts) return null;
        var list = count > 0 ? new WarContractSnapshot[count] : Array.Empty<WarContractSnapshot>();
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadPackedInt32(); byte side = r.ReadByte(), kind = r.ReadByte();
            int tz = r.ReadPackedInt32(), tl = r.ReadPackedInt32(); byte sec = r.ReadByte();
            string tag = NetText.Clip(r.ReadString(), MaxNameLength), title = NetText.Clip(r.ReadString(), MaxNameLength);
            string detail = NetText.Clip(r.ReadString(), MaxSentenceLength), tname = NetText.Clip(r.ReadString(), MaxNameLength);
            float x = Dequantize2m(r.ReadPackedInt32()), z = Dequantize2m(r.ReadPackedInt32()), rad = r.ReadSingle();
            int money = r.ReadPackedInt32(), xp = r.ReadPackedInt32(); float prog = Dequantize01(r.ReadByte());
            float exp = r.ReadSingle(); byte status = r.ReadByte(); ulong pid = r.ReadPackedUInt64(); string pname = NetText.Clip(r.ReadString(), MaxNameLength);
            if (!float.IsFinite(rad) || !float.IsFinite(exp)) return null;
            list[i] = new WarContractSnapshot
            {
                Id = id, Side = side, Kind = kind <= (byte)WarContractKind.PlantStrike ? (WarContractKind)kind : WarContractKind.Sead,
                TargetZoneId = tz, TargetLinkId = tl, SectorId = sec, SourceTag = tag, Title = title, Detail = detail, TargetName = tname,
                X = x, Z = z, RadiusM = rad, Money = money, Xp = xp, Progress = prog, ExpiresAt = exp,
                Status = status <= (byte)WarContractStatus.Completed ? (WarContractStatus)status : WarContractStatus.Offered,
                AcceptedByPlayerId = pid, AcceptedByName = pname,
            };
        }
        return list;
    }

    private static void WriteInts(NetworkWriter w, int[] values, int max)
    { int n = values != null ? Math.Min(values.Length, max) : 0; w.WritePackedInt32(n); for (int i = 0; i < n; i++) w.WritePackedInt32(values[i]); }

    private static int[] ReadInts(NetworkReader r, int max)
    { int n = r.ReadPackedInt32(); if (n < 0 || n > max) return null; var a = n > 0 ? new int[n] : Array.Empty<int>(); for (int i = 0; i < n; i++) a[i] = r.ReadPackedInt32(); return a; }

    private static void WriteFloats(NetworkWriter w, float[] values, int max)
    { int n = values != null ? Math.Min(values.Length, max) : 0; w.WritePackedInt32(n); for (int i = 0; i < n; i++) w.WriteSingle(FiniteOrZero(values[i])); }

    private static float[] ReadFloats(NetworkReader r, int max)
    { int n = r.ReadPackedInt32(); if (n < 0 || n > max) return null; var a = n > 0 ? new float[n] : Array.Empty<float>(); for (int i = 0; i < n; i++) { float v = r.ReadSingle(); if (!float.IsFinite(v)) return null; a[i] = v; } return a; }

    private static void WriteSignedShort(NetworkWriter w, short v) => w.WriteUInt16(unchecked((ushort)v));
    private static short ReadSignedShort(NetworkReader r) => unchecked((short)r.ReadUInt16());
    private static short ClampShort(int d) => d < short.MinValue ? short.MinValue : d > short.MaxValue ? short.MaxValue : (short)d;
    private static int Quantize2m(float m) => float.IsFinite(m) ? (int)MathF.Round(m * 0.5f) : 0;
    private static float Dequantize2m(int q) => q * 2f;
    private static byte Quantize01(float v) => !float.IsFinite(v) || v <= 0f ? (byte)0 : v >= 1f ? (byte)255 : (byte)MathF.Round(v * 255f);
    private static float Dequantize01(byte q) => q / 255f;
    private static byte Quantize02(float v) => !float.IsFinite(v) || v <= 0f ? (byte)0 : v >= 2f ? (byte)255 : (byte)MathF.Round(v * 127.5f);
    private static float Dequantize02(byte q) => q / 127.5f;
    private static byte QuantizeHeading(float deg) { if (!float.IsFinite(deg)) return 0; float w = deg % 360f; if (w < 0f) w += 360f; return (byte)((int)MathF.Round(w * (256f / 360f)) & 0xFF); }
    private static float DequantizeHeading(byte q) => q * (360f / 256f);
    private static float FiniteOrZero(float v) => float.IsFinite(v) ? v : 0f;
}
