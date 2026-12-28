using System;
using System.Collections;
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
    ExecuteOrder = 3,
    SetDoctrine = 4,
    AcceptContract = 6,
    CancelContract = 7,
    AdjustProduction = 8,
    SetCategoryAllocation = 9,
    StartFocus = 10,
    LockSeat = 11,
    DeployGroup = 12,
    CommandGroup = 13,
    RejoinFront = 14,
    AssignGeneral = 15,
    DrawFrontLine = 16,
    DeleteFrontLine = 17,
    FortifyZone = 19,
    LaunchAirPackage = 20,
    SetAirDoctrine = 21,
    ApplyEconomyPreset = 22,
    RequestResync = 23,
}

[NetworkMessage]
internal struct WarOrderMessage
{
    public byte Protocol;
    public byte Action;
    public byte Side;
    public byte Verb;
    public int FrontId;
    public int ZoneId;
    public int RegimentId;
    public int TargetFrontId;
    public byte Posture;
    public byte Aggressiveness;
    public bool IsAirAssault;
    public byte Doctrine;
    public int ContractId;
    public int ExpectedCount;
    public int FactoryChange;
    public string ProductKey;
    public ulong TargetPlayerId;
    public int RequestId;
    public WarDirective Directive;
    public byte Category;
    public int FocusId;

    // Group, air, economy-preset, general & drawn-front payload fields
    public byte Template;
    public byte Mission;
    public byte Stance;
    public int[] GroupIds;
    public int BrigadeId; // PHASE-2C-REMOVE
    public int BaseZoneId;
    public byte AirPackageKind;
    public byte AirPriority;
    public byte FormationSize;
    public byte EconomyPreset;
    public int GeneralId;
    public byte AttachmentKind;
    public int AttachmentTargetId;
    public bool Flag;
    public float TargetX;
    public float TargetZ;
    public int FocusUnitId;
    public WarPoint[] ControlPoints;
}

/// <summary>A war notice the host shows itself, for one joined player.</summary>
[NetworkMessage]
internal struct WarNoticeMessage
{
    public byte Protocol;
    public byte Tone;
    public string Channel;
    public string Title;
    public string Detail;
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
/// Multiplayer traffic of the war: the host sends the zone map to all, but groups, fronts and air missions only as far as a
/// player's side may see them; clients send in their orders.
/// </summary>
internal sealed class WarNet : ISceneService
{
    // v10 splits static WarGraphMessage (sent once per GraphId w/ 2m delta-coded road paths),
    // replaces Regiments/Brigades with BattleGroups + WarAirPackages + WarAirDoctrines,
    // quantizes deltas, and applies full per-side (including side 0) FOW redaction.
    // v11: one order carries several battle groups; groups carry their activity and destination.
    // v12: the host sends joined players its war notices.
    internal const byte ProtocolVersion = 12;
    /// <summary>Mission or stance byte that leaves the group's own unchanged.</summary>
    internal const byte KeepOwn = byte.MaxValue;
    private const int MaxCategories = 6;
    private const int MaxHistory = 24;
    private const int MaxBreakdownLength = 128;

    private const float OrderIntervalSeconds = 0.25f;
    private const float ResyncCooldownSeconds = 2.0f;
    private const int MaxSeats = 16;

    private const int MaxZones = 128;
    private const int MaxLinks = 512;
    private const int MaxRoadPoints = 512;
    private const int MaxFronts = 64;
    private const int MaxFrontControlPoints = WarRules.MaxFrontControlPoints;
    private const int MaxGroups = 128;
    private const int MaxGroupUnits = WarRules.MaxVehiclesPerGroup;
    private const int MaxAirPackages = 32;
    private const int MaxAirDoctrines = 16;
    private const int MaxGenerals = 16;
    private const int MaxOffensives = 64;
    private const int MaxPools = 16;
    private const int MaxEffects = 256;
    private const int MaxContracts = 64;
    private const int MaxFlares = 32;
    private const int MaxIds = 64;
    private const int MaxNameLength = 64;
    private const int MaxSentenceLength = 160;
    private const int MaxChannelLength = 24;

    private readonly SenderThrottle orderThrottle = new SenderThrottle(64);
    private readonly SenderThrottle resyncThrottle = new SenderThrottle(64);
    private readonly Dictionary<INetworkPlayer, byte> lastSentSideByPeer = new Dictionary<INetworkPlayer, byte>(16);
    private readonly List<INetworkPlayer> stalePeerScratch = new List<INetworkPlayer>(16);
    private WarSpineService owner;
    private int nextRequestId = 1;
    private float lastResyncRequestAt = -10f;
    private byte lastObservedClientSide;

    internal void Configure(WarSpineService spine) => owner = spine;

    public void ResetForScene()
    {
        orderThrottle.Clear();
        resyncThrottle.Clear();
        lastSentSideByPeer.Clear();
        stalePeerScratch.Clear();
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
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || owner == null ||
            !owner.HasGraph || !NetHub.SceneReady(player) || player.IsHost)
            return;

        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkServer server = network != null ? network.Server : null;
        if (server == null || !server.Active || ReferenceEquals(player, server.LocalPlayer)) return;

        try
        {
            player.Send(new WarGraphMessage
            {
                Protocol = ProtocolVersion,
                Graph = owner.ExportGraph(),
            });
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
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || owner == null ||
            !owner.HasGraph || !NetHub.SceneReady(player) || player.IsHost)
            return;

        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkServer server = network != null ? network.Server : null;
        if (server == null || !server.Active || ReferenceEquals(player, server.LocalPlayer)) return;

        byte peerSide = ResolvePeerSide(player);
        WarModelSnapshot raw = owner.ExportJoinerSnapshot();
        WarAssetsIntelSnapshot intel = owner.Model.ExportAssetsIntelForSide(peerSide);
        WarModelSnapshot filtered = WarReconIntel.FilterSnapshotForViewer(raw, peerSide, intel);
        try
        {
            player.Send(new WarSnapshotMessage
            {
                Protocol = ProtocolVersion,
                Snapshot = filtered,
                Seats = owner.ExportSeats(),
            });
            lastSentSideByPeer[player] = peerSide;
        }
        catch (Exception ex) { ModLog.WarnOnce("WarNet.SendSnapshot", ex); }
    }

    private static bool IsRemote(INetworkPlayer player, NetworkServer server) =>
        NetHub.SceneReady(player) && !player.IsHost &&
        !ReferenceEquals(player, server.LocalPlayer);

    internal bool HasRemotePlayers()
    {
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkServer server = network != null ? network.Server : null;
        if (server == null || !server.Active) return false;
        IReadOnlyList<INetworkPlayer> players = server.AuthenticatedPlayers;
        if (players == null) return false;
        for (int i = 0; i < players.Count; i++)
            if (IsRemote(players[i], server)) return true;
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

        // Always FOW-redact per viewer side including side 0 (unassigned joiners).
        WarModelSnapshot sideZero = null, sideOne = null, sideTwo = null;
        WarSeatSnapshot[] seats = owner.ExportSeats();
        for (int i = 0; i < players.Count; i++)
        {
            INetworkPlayer player = players[i];
            if (!IsRemote(player, server)) continue;
            byte peerSide = ResolvePeerSide(player);
            WarModelSnapshot view = peerSide switch
            {
                0 => sideZero ??= WarReconIntel.FilterSnapshotForViewer(raw, 0, owner.Model.ExportAssetsIntelForSide(0)),
                1 => sideOne ??= WarReconIntel.FilterSnapshotForViewer(raw, 1, owner.Model.ExportAssetsIntelForSide(1)),
                2 => sideTwo ??= WarReconIntel.FilterSnapshotForViewer(raw, 2, owner.Model.ExportAssetsIntelForSide(2)),
                _ => WarReconIntel.FilterSnapshotForViewer(raw, peerSide, owner.Model.ExportAssetsIntelForSide(peerSide)),
            };
            try
            {
                player.Send(new WarSnapshotMessage { Protocol = ProtocolVersion, Snapshot = view, Seats = seats });
                lastSentSideByPeer[player] = peerSide;
            }
            catch (Exception ex) { ModLog.WarnOnce("WarNet.BroadcastSnapshot", ex); }
        }
        PruneDisconnectedPeers(players);
    }

    internal void BroadcastDelta(WarModelDelta delta)
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || delta == null) return;
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkServer server = network != null ? network.Server : null;
        if (server == null || !server.Active) return;

        bool needsFowFilter =
            delta.GroupsChanged || (delta.GroupDeltas != null && delta.GroupDeltas.Length > 0) ||
            delta.AirPackagesChanged || (delta.AirPackageDeltas != null && delta.AirPackageDeltas.Length > 0) ||
            delta.AirDoctrinesChanged ||
            delta.FrontsChanged ||
            (delta.OffensiveDeltas != null && delta.OffensiveDeltas.Length > 0) ||
            delta.ContractsChanged ||
            delta.AssetsIntelChanged ||
            delta.GeneralsChanged || (delta.GeneralDeltas != null && delta.GeneralDeltas.Length > 0) ||
            delta.ReconChanged;

        if (needsFowFilter && owner == null) return;
        IReadOnlyList<INetworkPlayer> players = server.AuthenticatedPlayers;
        if (players == null || players.Count == 0) return;

        WarModelDelta sideZero = null, sideOne = null, sideTwo = null;
        for (int i = 0; i < players.Count; i++)
        {
            INetworkPlayer player = players[i];
            if (!IsRemote(player, server)) continue;

            byte peerSide = ResolvePeerSide(player);
            if (!lastSentSideByPeer.TryGetValue(player, out byte prevSide) || prevSide != peerSide)
            {
                // Peer picked or switched faction (e.g. 0 -> 1 or 1 -> 2): send a fresh FOW-filtered snapshot immediately.
                SendSnapshot(player);
                continue;
            }

            WarModelDelta view;
            if (!needsFowFilter)
            {
                view = delta;
            }
            else
            {
                view = peerSide switch
                {
                    0 => sideZero ??= WarReconIntel.FilterDeltaForViewer(delta, 0, owner.Model, owner.Model.ExportAssetsIntelForSide(0)),
                    1 => sideOne ??= WarReconIntel.FilterDeltaForViewer(delta, 1, owner.Model, owner.Model.ExportAssetsIntelForSide(1)),
                    2 => sideTwo ??= WarReconIntel.FilterDeltaForViewer(delta, 2, owner.Model, owner.Model.ExportAssetsIntelForSide(2)),
                    _ => WarReconIntel.FilterDeltaForViewer(delta, peerSide, owner.Model, owner.Model.ExportAssetsIntelForSide(peerSide)),
                };
            }
            try { player.Send(new WarDeltaMessage { Protocol = ProtocolVersion, Delta = view }); }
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
            for (int i = 0; i < activePlayers.Count; i++)
            {
                if (ReferenceEquals(activePlayers[i], tracked)) { found = true; break; }
            }
            if (!found) stalePeerScratch.Add(tracked);
        }
        for (int i = 0; i < stalePeerScratch.Count; i++)
            lastSentSideByPeer.Remove(stalePeerScratch[i]);
        stalePeerScratch.Clear();
    }

    private byte ResolvePeerSide(INetworkPlayer player)
    {
        if (owner == null || player == null) return 0;
        if (player.TryGetPlayer<Player>(out Player p) && p != null && p.HQ != null)
            return owner.SideOf(p.HQ);
        return 0;
    }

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

    private void RequestResyncFromServer()
    {
        if (GameAccess.IsServer()) return;
        float now = Time.unscaledTime;
        if (now - lastResyncRequestAt < ResyncCooldownSeconds) return;
        lastResyncRequestAt = now;
        SendOrderToServer(new WarOrderMessage
        {
            Action = (byte)WarOrderAction.RequestResync,
        });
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
        if (result.Accepted)
            owner.PublishChanges(Time.unscaledTime);
    }

    internal void ReceiveOrderReply(INetworkPlayer sender, WarOrderReplyMessage reply)
    {
        if (GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        if (reply.Protocol != ProtocolVersion || !NetHub.IsCurrentServerPeer(sender)) return;
        owner.ApplyRemoteOrderReply(reply.Accepted, NetText.Clip(reply.CausalSentence, MaxSentenceLength));
    }

    /// <summary>Host: the joined players whose war side <paramref name="to"/> accepts get the notice.</summary>
    internal void SendNotice(Func<byte, bool> to, HudTone tone, string title, string detail = null, string channel = "theater")
    {
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkServer server = network != null ? network.Server : null;
        if (server == null || !server.Active || string.IsNullOrEmpty(title)) return;
        IReadOnlyList<INetworkPlayer> players = server.AuthenticatedPlayers;
        for (int i = 0; i < players.Count; i++)
            if (IsRemote(players[i], server) && to(ResolvePeerSide(players[i])))
                players[i].Send(Notice(tone, title, detail, channel));
    }

    /// <summary>Host: a notice for one joined player, the pilot it is about. Nothing for the host's own pilot.</summary>
    internal void SendNotice(Player pilot, HudTone tone, string title, string detail = null, string channel = "theater")
    {
        INetworkPlayer peer = pilot != null ? pilot.Owner : null;
        if (!GameAccess.IsServer() || peer == null || peer.IsHost || !NetHub.SceneReady(peer) || string.IsNullOrEmpty(title)) return;
        peer.Send(Notice(tone, title, detail, channel));
    }

    private static WarNoticeMessage Notice(HudTone tone, string title, string detail, string channel) => new WarNoticeMessage
    {
        Protocol = ProtocolVersion,
        Tone = (byte)tone,
        Channel = channel,
        Title = NetText.Clip(title, MaxSentenceLength),
        Detail = NetText.Clip(detail, MaxSentenceLength),
    };

    internal void ReceiveNotice(INetworkPlayer sender, WarNoticeMessage notice)
    {
        if (GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        if (notice.Protocol != ProtocolVersion || !NetHub.IsCurrentServerPeer(sender)) return;
        owner.ApplyRemoteNotice(notice.Tone <= (byte)HudTone.Warning ? (HudTone)notice.Tone : HudTone.Caution,
            NetText.Clip(notice.Channel, MaxChannelLength), NetText.Clip(notice.Title, MaxSentenceLength),
            NetText.Clip(notice.Detail, MaxSentenceLength));
    }

    internal static void WriteNotice(NetworkWriter w, WarNoticeMessage m)
    {
        w.WriteByte(m.Protocol);
        w.WriteByte(m.Tone);
        w.WriteString(NetText.Clip(m.Channel, MaxChannelLength));
        w.WriteString(NetText.Clip(m.Title, MaxSentenceLength));
        w.WriteString(NetText.Clip(m.Detail, MaxSentenceLength));
    }

    internal static WarNoticeMessage ReadNotice(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new WarNoticeMessage { Protocol = protocol };
        return new WarNoticeMessage
        {
            Protocol = protocol,
            Tone = r.ReadByte(),
            Channel = r.ReadString(),
            Title = r.ReadString(),
            Detail = r.ReadString(),
        };
    }

    private static void SendReply(INetworkPlayer target, int requestId, bool accepted, string sentence)
    {
        if (target == null || !target.IsAuthenticated) return;
        target.Send(new WarOrderReplyMessage
        {
            Protocol = ProtocolVersion,
            RequestId = requestId,
            Accepted = accepted,
            CausalSentence = NetText.Clip(sentence, MaxSentenceLength),
        });
    }

    internal static void WriteGraph(NetworkWriter w, WarGraphMessage message)
    {
        w.WriteByte(message.Protocol);
        WarGraphSnapshot g = message.Graph;
        if (g == null)
        {
            w.WritePackedInt32(0);
            w.WritePackedInt32(0);
            w.WritePackedInt32(0);
            return;
        }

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
            float x = r.ReadSingle();
            float z = r.ReadSingle();
            float rad = r.ReadSingle();
            int[] linkIds = ReadInts(r, MaxIds);
            if (linkIds == null || !float.IsFinite(x) || !float.IsFinite(z) || !float.IsFinite(rad))
                return drop;
            zones[i] = new WarZoneStaticSnapshot
            {
                Id = id, Name = name,
                Kind = kind <= (byte)WarZoneKind.OpsSite ? (WarZoneKind)kind : WarZoneKind.Airbase,
                X = x, Z = z, RadiusM = rad, LinkIds = linkIds,
            };
        }

        int lCount = r.ReadPackedInt32();
        if (lCount < 0 || lCount > MaxLinks) return drop;
        var links = lCount > 0 ? new WarLinkStaticSnapshot[lCount] : Array.Empty<WarLinkStaticSnapshot>();
        for (int i = 0; i < lCount; i++)
        {
            int id = r.ReadPackedInt32();
            int za = r.ReadPackedInt32();
            int zb = r.ReadPackedInt32();
            float len = r.ReadSingle();
            bool fallback = r.ReadBooleanExtension();
            WarPoint[] road = ReadDeltaCodedRoadPath(r);
            if (road == null || !float.IsFinite(len)) return drop;
            links[i] = new WarLinkStaticSnapshot
            {
                Id = id, ZoneA = za, ZoneB = zb, LengthM = len,
                IsSeaOrAirFallback = fallback, RoadPath = road,
            };
        }

        return new WarGraphMessage
        {
            Protocol = protocol,
            Graph = new WarGraphSnapshot { GraphId = graphId, Zones = zones, Links = links },
        };
    }

    internal static void WriteSnapshot(NetworkWriter w, WarSnapshotMessage message)
    {
        w.WriteByte(message.Protocol);
        WarModelSnapshot s = message.Snapshot;
        if (s == null)
        {
            w.WritePackedInt32(0); w.WritePackedInt32(0); w.WritePackedInt32(0); w.WritePackedInt32(0); w.WriteSingle(0f);
            for (int k = 0; k < 14; k++) w.WritePackedInt32(0);
            w.WriteString(string.Empty); w.WritePackedInt32(0);
            WriteAssetsIntel(w, default);
            return;
        }
        w.WritePackedInt32(s.GraphId);
        w.WritePackedInt32(s.Revision);
        w.WritePackedInt32(s.TopologyRevision);
        w.WritePackedInt32(s.CountersRevision);
        w.WriteSingle(FiniteOrZero(s.GameTime));
        WriteDynamicZones(w, s.Zones);
        WriteDynamicLinks(w, s.Links);
        WriteFronts(w, s.Fronts);
        WriteGroups(w, s.Groups);
        WriteAirPackages(w, s.AirPackages);
        WriteAirDoctrines(w, s.AirDoctrines);
        WriteGenerals(w, s.Generals);
        WriteReconZones(w, s.ReconZones);
        WriteOffensives(w, s.Offensives);
        WritePools(w, s.Pools);
        WriteEffects(w, s.Effects);
        WriteSeats(w, message.Seats);
        WriteSides(w, s.Sides);
        WriteContracts(w, s.Contracts);
        WriteWorldEvent(w, s.WorldEvent);
        WriteFlares(w, s.Flares);
        WriteAssetsIntel(w, s.AssetsIntel);
    }

    internal static WarSnapshotMessage ReadSnapshot(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        var drop = new WarSnapshotMessage { Protocol = protocol };
        if (protocol != ProtocolVersion) return drop;
        int graphId = r.ReadPackedInt32();
        int revision = r.ReadPackedInt32();
        int topoRev = r.ReadPackedInt32();
        int counterRev = r.ReadPackedInt32();
        float gameTime = r.ReadSingle();
        if (!float.IsFinite(gameTime)) return drop;
        WarZoneSnapshot[] zones = ReadDynamicZones(r);
        WarLinkSnapshot[] links = ReadDynamicLinks(r);
        WarFrontSnapshot[] fronts = ReadFronts(r);
        if (zones == null || links == null || fronts == null) return drop;
        WarGroupSnapshot[] groups = ReadGroups(r);
        WarAirPackageSnapshot[] airPackages = ReadAirPackages(r);
        WarAirDoctrineSnapshot[] airDoctrines = ReadAirDoctrines(r);
        WarGeneralSnapshot[] generals = ReadGenerals(r);
        WarReconZoneSnapshot[] reconZones = ReadReconZones(r);
        WarOffensiveSnapshot[] offensives = ReadOffensives(r);
        WarPoolSnapshot[] pools = ReadPools(r);
        WarEffectSnapshot[] effects = ReadEffects(r);
        WarSeatSnapshot[] seats = ReadSeats(r);
        WarSideSnapshot[] sides = ReadSides(r);
        WarContractSnapshot[] contracts = ReadContracts(r);
        bool worldOk = TryReadWorldEvent(r, out WarWorldEventSnapshot worldEvent);
        WarBattleFlare[] flares = ReadFlares(r);
        WarAssetsIntelSnapshot assetsIntel = ReadAssetsIntel(r);
        if (groups == null || airPackages == null || airDoctrines == null ||
            generals == null || reconZones == null || offensives == null ||
            pools == null || effects == null || seats == null || sides == null ||
            contracts == null || !worldOk || flares == null)
            return drop;
        return new WarSnapshotMessage
        {
            Protocol = protocol, Seats = seats,
            Snapshot = new WarModelSnapshot
            {
                GraphId = graphId, Revision = revision, TopologyRevision = topoRev, CountersRevision = counterRev,
                GameTime = gameTime, Zones = zones, Links = links, Fronts = fronts,
                Groups = groups, AirPackages = airPackages, AirDoctrines = airDoctrines,
                Generals = generals, ReconZones = reconZones, AssetsIntel = assetsIntel,
                Offensives = offensives, Pools = pools, Effects = effects,
                Sides = sides, Contracts = contracts, WorldEvent = worldEvent, Flares = flares,
            },
        };
    }

    internal static void WriteDelta(NetworkWriter w, WarDeltaMessage message)
    {
        w.WriteByte(message.Protocol);
        WarModelDelta d = message.Delta;
        if (d == null)
        {
            w.WritePackedInt32(0); w.WritePackedInt32(0); w.WritePackedInt32(0);
            w.WritePackedInt32(0); w.WritePackedInt32(0); w.WriteSingle(0f);
            for (int k = 0; k < 7; k++) w.WritePackedInt32(0);
            for (int k = 0; k < 12; k++) w.WriteBooleanExtension(false);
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
        for (int i = 0; i < zCount; i++)
        {
            WarZoneDelta zd = d.ZoneDeltas[i];
            WriteZoneWire(w, zd.ZoneId, zd.Owner, zd.Strength, zd.Supply, zd.CaptureHoldSeconds, zd.CandidateOwner);
        }

        int lCount = d.LinkDeltas != null ? Math.Min(d.LinkDeltas.Length, MaxLinks) : 0;
        w.WritePackedInt32(lCount);
        for (int i = 0; i < lCount; i++)
        {
            WarLinkDelta ld = d.LinkDeltas[i];
            WriteLinkWire(w, ld.LinkId, ld.SupplyFlow, ld.EntrenchProgress, ld.FrontRatio);
        }

        WritePools(w, d.Pools);

        int grpCount = d.GroupDeltas != null ? Math.Min(d.GroupDeltas.Length, MaxGroups) : 0;
        w.WritePackedInt32(grpCount);
        for (int i = 0; i < grpCount; i++)
        {
            WarGroupDelta gd = d.GroupDeltas[i];
            w.WritePackedInt32(gd.GroupId);
            w.WritePackedInt32(Quantize2m(gd.X));
            w.WritePackedInt32(Quantize2m(gd.Z));
            w.WriteByte(Quantize01(gd.Readiness));
            w.WriteByte(QuantizeHeading(gd.HeadingDeg));
            w.WriteByte((byte)Math.Clamp(gd.AliveCount, 0, byte.MaxValue));
            w.WriteBooleanExtension(gd.IsSettledHold);
            w.WriteByte(gd.SpottedByMask);
            WriteActivity(w, gd.Activity, gd.DestX, gd.DestZ);
        }

        int airCount = d.AirPackageDeltas != null ? Math.Min(d.AirPackageDeltas.Length, MaxAirPackages) : 0;
        w.WritePackedInt32(airCount);
        for (int i = 0; i < airCount; i++)
        {
            WarAirPackageDelta ad = d.AirPackageDeltas[i];
            w.WritePackedInt32(ad.PackageId);
            w.WriteByte((byte)ad.Phase);
            w.WritePackedInt32(Quantize2m(ad.X));
            w.WritePackedInt32(Quantize2m(ad.Z));
            w.WriteByte(QuantizeHeading(ad.HeadingDeg));
            w.WriteByte((byte)Math.Clamp(ad.AliveCount, 0, byte.MaxValue));
            w.WriteByte(ad.SpottedByMask);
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

        int oCount = d.OffensiveDeltas != null ? Math.Min(d.OffensiveDeltas.Length, MaxOffensives) : 0;
        w.WritePackedInt32(oCount);
        for (int i = 0; i < oCount; i++)
        {
            WarOffensiveDelta od = d.OffensiveDeltas[i];
            w.WritePackedInt32(od.OffensiveId); w.WriteByte((byte)od.Phase);
            w.WriteByte(Quantize01(od.Progress)); w.WriteSingle(FiniteOrZero(od.BuildUpRemainingS));
            w.WriteByte((byte)od.Wait); w.WriteByte(Quantize01(od.Assembled));
        }

        w.WriteBooleanExtension(d.EffectsChanged); if (d.EffectsChanged) WriteEffects(w, d.Effects);
        w.WriteBooleanExtension(d.FrontsChanged); if (d.FrontsChanged) WriteFronts(w, d.Fronts);
        w.WriteBooleanExtension(d.GroupsChanged); if (d.GroupsChanged) WriteGroups(w, d.Groups);
        w.WriteBooleanExtension(d.AirPackagesChanged); if (d.AirPackagesChanged) WriteAirPackages(w, d.AirPackages);
        w.WriteBooleanExtension(d.AirDoctrinesChanged); if (d.AirDoctrinesChanged) WriteAirDoctrines(w, d.AirDoctrines);
        w.WriteBooleanExtension(d.GeneralsChanged); if (d.GeneralsChanged) WriteGenerals(w, d.Generals);
        w.WriteBooleanExtension(d.ReconChanged); if (d.ReconChanged) WriteReconZones(w, d.ReconZones);
        w.WriteBooleanExtension(d.AssetsIntelChanged); if (d.AssetsIntelChanged) WriteAssetsIntel(w, d.AssetsIntel);
        w.WriteBooleanExtension(d.SidesChanged); if (d.SidesChanged) WriteSides(w, d.Sides);
        w.WriteBooleanExtension(d.ContractsChanged); if (d.ContractsChanged) WriteContracts(w, d.Contracts);
        w.WriteBooleanExtension(d.WorldEventChanged); if (d.WorldEventChanged) WriteWorldEvent(w, d.WorldEvent);
        w.WriteBooleanExtension(d.FlaresChanged); if (d.FlaresChanged) WriteFlares(w, d.Flares);
    }

    internal static WarDeltaMessage ReadDelta(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        var drop = new WarDeltaMessage { Protocol = protocol };
        if (protocol != ProtocolVersion) return drop;
        int graphId = r.ReadPackedInt32();
        int baseRev = r.ReadPackedInt32();
        int newRev = r.ReadPackedInt32();
        int topoRev = r.ReadPackedInt32();
        int counterRev = r.ReadPackedInt32();
        float gameTime = r.ReadSingle();
        if (!float.IsFinite(gameTime)) return drop;

        int zCount = r.ReadPackedInt32();
        if (zCount < 0 || zCount > MaxZones) return drop;
        var zoneDeltas = zCount > 0 ? new WarZoneDelta[zCount] : Array.Empty<WarZoneDelta>();
        for (int i = 0; i < zCount; i++)
        {
            if (!TryReadZoneWire(r, out int id, out byte owner, out float strength, out float supply, out float hold, out byte candidate))
                return drop;
            zoneDeltas[i] = new WarZoneDelta { ZoneId = id, Owner = owner, Strength = strength, Supply = supply, CaptureHoldSeconds = hold, CandidateOwner = candidate };
        }

        int lCount = r.ReadPackedInt32();
        if (lCount < 0 || lCount > MaxLinks) return drop;
        var linkDeltas = lCount > 0 ? new WarLinkDelta[lCount] : Array.Empty<WarLinkDelta>();
        for (int i = 0; i < lCount; i++)
        {
            ReadLinkWire(r, out int id, out float flow, out float entrench, out float frontRatio);
            linkDeltas[i] = new WarLinkDelta
            {
                LinkId = id, SupplyFlow = flow, EntrenchProgress = entrench, FrontRatio = frontRatio,
            };
        }

        WarPoolSnapshot[] pools = ReadPools(r); if (pools == null) return drop;

        int grpCount = r.ReadPackedInt32();
        if (grpCount < 0 || grpCount > MaxGroups) return drop;
        var groupDeltas = grpCount > 0 ? new WarGroupDelta[grpCount] : Array.Empty<WarGroupDelta>();
        for (int i = 0; i < grpCount; i++)
        {
            int gid = r.ReadPackedInt32();
            float gx = Dequantize2m(r.ReadPackedInt32());
            float gz = Dequantize2m(r.ReadPackedInt32());
            float gread = Dequantize01(r.ReadByte());
            float ghdg = DequantizeHeading(r.ReadByte());
            int galive = r.ReadByte();
            bool settled = r.ReadBooleanExtension();
            byte mask = r.ReadByte();
            WarGroupActivity activity = ReadActivity(r, out float destX, out float destZ);
            groupDeltas[i] = new WarGroupDelta
            {
                GroupId = gid, X = gx, Z = gz, Readiness = gread, HeadingDeg = ghdg,
                AliveCount = galive, IsSettledHold = settled, SpottedByMask = mask,
                Activity = activity, DestX = destX, DestZ = destZ,
            };
        }

        int airCount = r.ReadPackedInt32();
        if (airCount < 0 || airCount > MaxAirPackages) return drop;
        var airDeltas = airCount > 0 ? new WarAirPackageDelta[airCount] : Array.Empty<WarAirPackageDelta>();
        for (int i = 0; i < airCount; i++)
        {
            int pid = r.ReadPackedInt32();
            byte phase = r.ReadByte();
            float ax = Dequantize2m(r.ReadPackedInt32());
            float az = Dequantize2m(r.ReadPackedInt32());
            float ahdg = DequantizeHeading(r.ReadByte());
            int aalive = r.ReadByte();
            byte mask = r.ReadByte();
            airDeltas[i] = new WarAirPackageDelta
            {
                PackageId = pid,
                Phase = phase <= (byte)WarAirPhase.Rtb ? (WarAirPhase)phase : WarAirPhase.OnStation,
                X = ax, Z = az, HeadingDeg = ahdg, AliveCount = aalive, SpottedByMask = mask,
            };
        }

        int gCount = r.ReadPackedInt32();
        if (gCount < 0 || gCount > MaxGenerals) return drop;
        var genDeltas = gCount > 0 ? new WarGeneralDelta[gCount] : Array.Empty<WarGeneralDelta>();
        for (int i = 0; i < gCount; i++)
        {
            int gid = r.ReadPackedInt32(); byte gstatus = r.ReadByte();
            float gx = Dequantize2m(r.ReadPackedInt32()); float gz = Dequantize2m(r.ReadPackedInt32());
            float geta = r.ReadSingle(); byte mask = r.ReadByte();
            if (!float.IsFinite(geta)) return drop;
            genDeltas[i] = new WarGeneralDelta
            {
                GeneralId = gid,
                Status = gstatus <= (byte)WarGeneralStatus.Kia ? (WarGeneralStatus)gstatus : WarGeneralStatus.Ready,
                X = gx, Z = gz, TransitEtaS = geta, SpottedByMask = mask,
            };
        }

        int oCount = r.ReadPackedInt32();
        if (oCount < 0 || oCount > MaxOffensives) return drop;
        var offDeltas = oCount > 0 ? new WarOffensiveDelta[oCount] : Array.Empty<WarOffensiveDelta>();
        for (int i = 0; i < oCount; i++)
        {
            int offId = r.ReadPackedInt32(); byte phase = r.ReadByte();
            float progress = Dequantize01(r.ReadByte()); float buildUp = r.ReadSingle();
            WarAttackWait wait = ReadAttackWait(r); float assembled = Dequantize01(r.ReadByte());
            if (!float.IsFinite(buildUp)) return drop;
            offDeltas[i] = new WarOffensiveDelta
            {
                OffensiveId = offId,
                Phase = phase <= (byte)WarOffensivePhase.Cooldown ? (WarOffensivePhase)phase : WarOffensivePhase.BuildUp,
                Progress = progress, BuildUpRemainingS = buildUp, Wait = wait, Assembled = assembled,
            };
        }

        bool effectsChanged = r.ReadBooleanExtension(); WarEffectSnapshot[] effects = effectsChanged ? ReadEffects(r) : Array.Empty<WarEffectSnapshot>(); if (effects == null) return drop;
        bool frontsChanged = r.ReadBooleanExtension(); WarFrontSnapshot[] fronts = frontsChanged ? ReadFronts(r) : Array.Empty<WarFrontSnapshot>(); if (fronts == null) return drop;
        bool groupsChanged = r.ReadBooleanExtension(); WarGroupSnapshot[] groups = groupsChanged ? ReadGroups(r) : Array.Empty<WarGroupSnapshot>(); if (groups == null) return drop;
        bool airPkgsChanged = r.ReadBooleanExtension(); WarAirPackageSnapshot[] airPkgs = airPkgsChanged ? ReadAirPackages(r) : Array.Empty<WarAirPackageSnapshot>(); if (airPkgs == null) return drop;
        bool airDocsChanged = r.ReadBooleanExtension(); WarAirDoctrineSnapshot[] airDocs = airDocsChanged ? ReadAirDoctrines(r) : Array.Empty<WarAirDoctrineSnapshot>(); if (airDocs == null) return drop;
        bool generalsChanged = r.ReadBooleanExtension(); WarGeneralSnapshot[] generals = generalsChanged ? ReadGenerals(r) : Array.Empty<WarGeneralSnapshot>(); if (generals == null) return drop;
        bool reconChanged = r.ReadBooleanExtension(); WarReconZoneSnapshot[] recon = reconChanged ? ReadReconZones(r) : Array.Empty<WarReconZoneSnapshot>(); if (recon == null) return drop;
        bool assetsChanged = r.ReadBooleanExtension(); WarAssetsIntelSnapshot assets = assetsChanged ? ReadAssetsIntel(r) : default;
        bool sidesChanged = r.ReadBooleanExtension(); WarSideSnapshot[] sides = sidesChanged ? ReadSides(r) : Array.Empty<WarSideSnapshot>(); if (sides == null) return drop;
        bool contractsChanged = r.ReadBooleanExtension(); WarContractSnapshot[] contracts = contractsChanged ? ReadContracts(r) : Array.Empty<WarContractSnapshot>(); if (contracts == null) return drop;
        bool worldChanged = r.ReadBooleanExtension(); WarWorldEventSnapshot worldEvent = default; if (worldChanged && !TryReadWorldEvent(r, out worldEvent)) return drop;
        bool flaresChanged = r.ReadBooleanExtension(); WarBattleFlare[] flares = flaresChanged ? ReadFlares(r) : Array.Empty<WarBattleFlare>(); if (flares == null) return drop;

        return new WarDeltaMessage
        {
            Protocol = protocol,
            Delta = new WarModelDelta
            {
                GraphId = graphId, BaseRevision = baseRev, NewRevision = newRev,
                TopologyRevision = topoRev, CountersRevision = counterRev, GameTime = gameTime,
                ZoneDeltas = zoneDeltas, LinkDeltas = linkDeltas, Pools = pools,
                GroupDeltas = groupDeltas, AirPackageDeltas = airDeltas,
                GeneralDeltas = genDeltas, OffensiveDeltas = offDeltas,
                EffectsChanged = effectsChanged, Effects = effects,
                FrontsChanged = frontsChanged, Fronts = fronts,
                GroupsChanged = groupsChanged, Groups = groups,
                AirPackagesChanged = airPkgsChanged, AirPackages = airPkgs,
                AirDoctrinesChanged = airDocsChanged, AirDoctrines = airDocs,
                GeneralsChanged = generalsChanged, Generals = generals,
                ReconChanged = reconChanged, ReconZones = recon,
                AssetsIntelChanged = assetsChanged, AssetsIntel = assets,
                SidesChanged = sidesChanged, Sides = sides,
                ContractsChanged = contractsChanged, Contracts = contracts,
                WorldEventChanged = worldChanged, WorldEvent = worldEvent,
                FlaresChanged = flaresChanged, Flares = flares,
            },
        };
    }

    private static void WriteDirective(NetworkWriter w, WarDirective d)
    {
        w.WriteByte((byte)d.Intent);
        w.WriteByte((byte)d.Priority);
        w.WriteByte((byte)d.Support);
        w.WritePackedInt32(d.ObjectiveId);
        w.WriteBooleanExtension(d.AirAssault);
    }

    private static WarDirective ReadDirective(NetworkReader r) => new()
    {
        Intent = (WarIntent)r.ReadByte(),
        Priority = (WarPriority)r.ReadByte(),
        Support = (WarSupport)r.ReadByte(),
        ObjectiveId = r.ReadPackedInt32(),
        AirAssault = r.ReadBooleanExtension(),
    };

    internal static void WriteOrder(NetworkWriter w, WarOrderMessage m)
    {
        w.WriteByte(m.Protocol); w.WriteByte(m.Action); w.WriteByte(m.Side); w.WriteByte(m.Verb);
        w.WritePackedInt32(m.FrontId); w.WritePackedInt32(m.ZoneId); w.WritePackedInt32(m.RegimentId); w.WritePackedInt32(m.TargetFrontId);
        w.WriteByte(m.Posture); w.WriteByte(m.Aggressiveness); w.WriteBooleanExtension(m.IsAirAssault);
        w.WriteByte(m.Doctrine); w.WritePackedInt32(m.ContractId);
        w.WritePackedUInt64(m.TargetPlayerId); w.WritePackedInt32(m.RequestId);
        WriteDirective(w, m.Directive);
        if (m.Action == (byte)WarOrderAction.AdjustProduction)
        {
            w.WritePackedInt32(m.ExpectedCount);
            w.WritePackedInt32(m.FactoryChange);
            w.WriteString(NetText.Clip(m.ProductKey ?? string.Empty, MaxBreakdownLength));
        }
        else if (m.Action == (byte)WarOrderAction.SetCategoryAllocation)
        {
            w.WriteByte(m.Category);
            w.WritePackedInt32(m.FactoryChange);
        }
        else if (m.Action == (byte)WarOrderAction.StartFocus)
        {
            w.WritePackedInt32(m.FocusId);
        }
        else if (m.Action == (byte)WarOrderAction.LockSeat)
        {
            w.WriteBooleanExtension(m.Flag);
        }
        else if (m.Action == (byte)WarOrderAction.DeployGroup)
        {
            w.WriteByte(m.Template);
            w.WriteBooleanExtension(m.Flag);
        }
        else if (m.Action == (byte)WarOrderAction.CommandGroup)
        {
            WriteInts(w, m.GroupIds, WarRules.MaxGroupsPerSide);
            w.WriteByte(m.Mission);
            w.WriteByte(m.Stance);
        }
        else if (m.Action == (byte)WarOrderAction.ExecuteOrder)
        {
            WriteInts(w, m.GroupIds, WarRules.MaxGroupsPerSide);
        }
        else if (m.Action == (byte)WarOrderAction.RejoinFront)
        {
            w.WritePackedInt32(m.BrigadeId);
        }
        else if (m.Action == (byte)WarOrderAction.AssignGeneral)
        {
            w.WritePackedInt32(m.GeneralId);
            w.WriteByte(m.AttachmentKind);
            w.WritePackedInt32(m.AttachmentTargetId);
        }
        else if (m.Action == (byte)WarOrderAction.DrawFrontLine)
        {
            w.WriteBooleanExtension(m.Flag);
            WritePoints(w, m.ControlPoints, MaxFrontControlPoints);
        }
        else if (m.Action == (byte)WarOrderAction.LaunchAirPackage)
        {
            w.WriteByte(m.AirPackageKind);
            w.WritePackedInt32(m.BaseZoneId);
            w.WriteByte(m.FormationSize);
        }
        else if (m.Action == (byte)WarOrderAction.SetAirDoctrine)
        {
            w.WriteByte(m.AirPriority);
            w.WriteByte(m.FormationSize);
        }
        else if (m.Action == (byte)WarOrderAction.ApplyEconomyPreset)
        {
            w.WriteByte(m.EconomyPreset);
        }
    }

    internal static WarOrderMessage ReadOrder(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new WarOrderMessage { Protocol = protocol };
        var order = new WarOrderMessage
        {
            Protocol = protocol, Action = r.ReadByte(), Side = r.ReadByte(), Verb = r.ReadByte(),
            FrontId = r.ReadPackedInt32(), ZoneId = r.ReadPackedInt32(), RegimentId = r.ReadPackedInt32(), TargetFrontId = r.ReadPackedInt32(),
            Posture = r.ReadByte(), Aggressiveness = r.ReadByte(), IsAirAssault = r.ReadBooleanExtension(),
            Doctrine = r.ReadByte(), ContractId = r.ReadPackedInt32(),
            TargetPlayerId = r.ReadPackedUInt64(), RequestId = r.ReadPackedInt32(),
            Directive = ReadDirective(r),
        };
        if (order.Action == (byte)WarOrderAction.AdjustProduction)
        {
            order.ExpectedCount = r.ReadPackedInt32();
            order.FactoryChange = r.ReadPackedInt32();
            order.ProductKey = NetText.Clip(r.ReadString(), MaxBreakdownLength);
        }
        else if (order.Action == (byte)WarOrderAction.SetCategoryAllocation)
        {
            order.Category = r.ReadByte();
            order.FactoryChange = r.ReadPackedInt32();
        }
        else if (order.Action == (byte)WarOrderAction.StartFocus)
        {
            order.FocusId = r.ReadPackedInt32();
        }
        else if (order.Action == (byte)WarOrderAction.LockSeat)
        {
            order.Flag = r.ReadBooleanExtension();
        }
        else if (order.Action == (byte)WarOrderAction.DeployGroup)
        {
            order.Template = r.ReadByte();
            order.Flag = r.ReadBooleanExtension();
        }
        else if (order.Action == (byte)WarOrderAction.CommandGroup)
        {
            order.GroupIds = ReadInts(r, WarRules.MaxGroupsPerSide) ?? Array.Empty<int>();
            order.Mission = r.ReadByte();
            order.Stance = r.ReadByte();
        }
        else if (order.Action == (byte)WarOrderAction.ExecuteOrder)
        {
            order.GroupIds = ReadInts(r, WarRules.MaxGroupsPerSide) ?? Array.Empty<int>();
        }
        else if (order.Action == (byte)WarOrderAction.RejoinFront)
        {
            order.BrigadeId = r.ReadPackedInt32();
        }
        else if (order.Action == (byte)WarOrderAction.AssignGeneral)
        {
            order.GeneralId = r.ReadPackedInt32();
            order.AttachmentKind = r.ReadByte();
            order.AttachmentTargetId = r.ReadPackedInt32();
        }
        else if (order.Action == (byte)WarOrderAction.DrawFrontLine)
        {
            order.Flag = r.ReadBooleanExtension();
            order.ControlPoints = ReadPoints(r, MaxFrontControlPoints) ?? Array.Empty<WarPoint>();
        }
        else if (order.Action == (byte)WarOrderAction.LaunchAirPackage)
        {
            order.AirPackageKind = r.ReadByte();
            order.BaseZoneId = r.ReadPackedInt32();
            order.FormationSize = r.ReadByte();
        }
        else if (order.Action == (byte)WarOrderAction.SetAirDoctrine)
        {
            order.AirPriority = r.ReadByte();
            order.FormationSize = r.ReadByte();
        }
        else if (order.Action == (byte)WarOrderAction.ApplyEconomyPreset)
        {
            order.EconomyPreset = r.ReadByte();
        }
        return order;
    }

    internal static void WriteOrderReply(NetworkWriter w, WarOrderReplyMessage m)
    {
        w.WriteByte(m.Protocol);
        w.WritePackedInt32(m.RequestId);
        w.WriteBooleanExtension(m.Accepted);
        w.WriteString(NetText.Clip(m.CausalSentence, MaxSentenceLength));
    }

    internal static WarOrderReplyMessage ReadOrderReply(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        var drop = new WarOrderReplyMessage { Protocol = protocol };
        if (protocol != ProtocolVersion) return drop;
        return new WarOrderReplyMessage
        {
            Protocol = protocol,
            RequestId = r.ReadPackedInt32(),
            Accepted = r.ReadBooleanExtension(),
            CausalSentence = NetText.Clip(r.ReadString(), MaxSentenceLength),
        };
    }

    private static void WriteDeltaCodedRoadPath(NetworkWriter w, WarPoint[] rawPts)
    {
        WarPoint[] pts = rawPts != null && rawPts.Length > 0
            ? FrontLineGeometry.SubdivideRoadPathForWire(rawPts)
            : Array.Empty<WarPoint>();
        int count = Math.Min(pts.Length, MaxRoadPoints);
        w.WritePackedInt32(count);
        if (count == 0) return;

        int prevX = Quantize2m(pts[0].X);
        int prevZ = Quantize2m(pts[0].Z);
        w.WritePackedInt32(prevX);
        w.WritePackedInt32(prevZ);
        for (int p = 1; p < count; p++)
        {
            int curX = Quantize2m(pts[p].X);
            int curZ = Quantize2m(pts[p].Z);
            short dx = ClampShort(curX - prevX);
            short dz = ClampShort(curZ - prevZ);
            WriteSignedShort(w, dx);
            WriteSignedShort(w, dz);
            prevX += dx;
            prevZ += dz;
        }
    }

    private static WarPoint[] ReadDeltaCodedRoadPath(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxRoadPoints) return null;
        if (count == 0) return Array.Empty<WarPoint>();

        var pts = new WarPoint[count];
        int curX = r.ReadPackedInt32();
        int curZ = r.ReadPackedInt32();
        pts[0] = new WarPoint(Dequantize2m(curX), Dequantize2m(curZ));
        for (int p = 1; p < count; p++)
        {
            curX += ReadSignedShort(r);
            curZ += ReadSignedShort(r);
            pts[p] = new WarPoint(Dequantize2m(curX), Dequantize2m(curZ));
        }
        return pts;
    }

    private static void WriteZoneWire(
        NetworkWriter w, int id, byte owner, float strength, float supply, float holdSeconds, byte candidate)
    {
        w.WritePackedInt32(id);
        w.WriteByte(owner);
        w.WriteByte(Quantize01(strength));
        w.WriteByte(Quantize01(supply));
        w.WriteSingle(FiniteOrZero(holdSeconds));
        w.WriteByte(candidate);
    }

    private static bool TryReadZoneWire(
        NetworkReader r, out int id, out byte owner, out float strength, out float supply, out float hold, out byte candidate)
    {
        id = r.ReadPackedInt32();
        owner = r.ReadByte();
        strength = Dequantize01(r.ReadByte());
        supply = Dequantize01(r.ReadByte());
        hold = r.ReadSingle();
        candidate = r.ReadByte();
        return float.IsFinite(hold);
    }

    private static void WriteLinkWire(NetworkWriter w, int id, float flow, float entrench, float frontRatio)
    {
        w.WritePackedInt32(id);
        w.WriteByte(Quantize01(flow));
        w.WriteByte(Quantize01(entrench));
        w.WriteByte(Quantize01(frontRatio));
    }

    private static void ReadLinkWire(NetworkReader r, out int id, out float flow, out float entrench, out float frontRatio)
    {
        id = r.ReadPackedInt32();
        flow = Dequantize01(r.ReadByte());
        entrench = Dequantize01(r.ReadByte());
        frontRatio = Dequantize01(r.ReadByte());
    }

    private static void WriteDynamicZones(NetworkWriter w, WarZoneSnapshot[] zones)
    {
        int count = zones != null ? Math.Min(zones.Length, MaxZones) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarZoneSnapshot z = zones[i];
            WriteZoneWire(w, z.Id, z.Owner, z.Strength, z.Supply, z.CaptureHoldSeconds, z.CandidateOwner);
        }
    }

    private static WarZoneSnapshot[] ReadDynamicZones(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxZones) return null;
        var list = count > 0 ? new WarZoneSnapshot[count] : Array.Empty<WarZoneSnapshot>();
        for (int i = 0; i < count; i++)
        {
            if (!TryReadZoneWire(r, out int id, out byte owner, out float strength, out float supply, out float hold, out byte candidate))
                return null;
            list[i] = new WarZoneSnapshot
            {
                Id = id, Owner = owner, Strength = strength, Supply = supply,
                CaptureHoldSeconds = hold, CandidateOwner = candidate,
                LinkIds = Array.Empty<int>(),
            };
        }
        return list;
    }

    private static void WriteDynamicLinks(NetworkWriter w, WarLinkSnapshot[] links)
    {
        int count = links != null ? Math.Min(links.Length, MaxLinks) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarLinkSnapshot l = links[i];
            WriteLinkWire(w, l.Id, l.SupplyFlow, l.EntrenchProgress, l.FrontRatio);
        }
    }

    private static WarLinkSnapshot[] ReadDynamicLinks(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxLinks) return null;
        var list = count > 0 ? new WarLinkSnapshot[count] : Array.Empty<WarLinkSnapshot>();
        for (int i = 0; i < count; i++)
        {
            ReadLinkWire(r, out int id, out float flow, out float entrench, out float frontRatio);
            list[i] = new WarLinkSnapshot
            {
                Id = id, SupplyFlow = flow, EntrenchProgress = entrench, FrontRatio = frontRatio,
                RoadPath = Array.Empty<WarPoint>(),
            };
        }
        return list;
    }

    private static void WriteSeats(NetworkWriter w, WarSeatSnapshot[] seats)
    {
        int count = seats != null ? Math.Min(seats.Length, MaxSeats) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarSeatSnapshot s = seats[i];
            w.WriteByte(s.Side);
            w.WriteBooleanExtension(s.HasPlayerSeat);
            w.WritePackedUInt64(s.HolderPlayerId);
            w.WriteString(NetText.Clip(s.HolderName, MaxNameLength));
            w.WriteBooleanExtension(s.SeatLocked);
        }
    }

    private static WarSeatSnapshot[] ReadSeats(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxSeats) return null;
        var list = count > 0 ? new WarSeatSnapshot[count] : Array.Empty<WarSeatSnapshot>();
        for (int i = 0; i < count; i++)
        {
            byte side = r.ReadByte();
            bool hasSeat = r.ReadBooleanExtension();
            ulong holderId = r.ReadPackedUInt64();
            string holderName = NetText.Clip(r.ReadString(), MaxNameLength);
            bool seatLocked = r.ReadBooleanExtension();
            list[i] = new WarSeatSnapshot
            {
                Side = side, HasPlayerSeat = hasSeat, HolderPlayerId = holderId,
                HolderName = holderName, SeatLocked = seatLocked,
            };
        }
        return list;
    }

    private static void WriteFronts(NetworkWriter w, WarFrontSnapshot[] fronts)
    {
        int count = fronts != null ? Math.Min(fronts.Length, MaxFronts) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarFrontSnapshot f = fronts[i];
            w.WritePackedInt32(f.Id); w.WriteByte(f.Side); w.WritePackedInt32(f.ComponentId);
            WriteInts(w, f.LinkIds, MaxIds); WriteInts(w, f.GroupIds, MaxIds);
            w.WritePackedInt32(f.UnitCount);
            w.WriteSingle(FiniteOrZero(f.FacingX)); w.WriteSingle(FiniteOrZero(f.FacingZ));
            w.WriteByte((byte)f.Posture); w.WritePackedInt32(f.CommanderId); w.WritePackedInt32(f.HqZoneId);
            w.WriteByte((byte)f.Aggressiveness); w.WriteString(NetText.Clip(f.PlanSentence, MaxSentenceLength));
            w.WriteString(NetText.Clip(f.CommanderName, MaxNameLength)); w.WriteByte((byte)f.CommanderTrait);
            w.WriteBooleanExtension(f.HqAlive); w.WriteSingle(FiniteOrZero(f.FrozenUntilGameTime));
            WriteDirective(w, f.Directive);
            w.WriteBooleanExtension(f.IsPlayerDrawn);
            w.WriteBooleanExtension(f.IsFallbackLine);
            w.WriteBooleanExtension(f.ExecutePlan);
            w.WritePackedInt32(f.AssignedGeneralId);
            w.WriteByte(Quantize01(f.EntrenchAvg01));
            WritePoints(w, f.ControlPoints, MaxFrontControlPoints);
        }
    }

    private static WarFrontSnapshot[] ReadFronts(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxFronts) return null;
        var list = count > 0 ? new WarFrontSnapshot[count] : Array.Empty<WarFrontSnapshot>();
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadPackedInt32(); byte side = r.ReadByte(); int compId = r.ReadPackedInt32();
            int[] linkIds = ReadInts(r, MaxIds); int[] groupIds = ReadInts(r, MaxIds);
            int unitCount = r.ReadPackedInt32();
            float facingX = r.ReadSingle(); float facingZ = r.ReadSingle();
            byte posture = r.ReadByte(); int cmdId = r.ReadPackedInt32(); int hqZone = r.ReadPackedInt32();
            byte agg = r.ReadByte(); string sentence = NetText.Clip(r.ReadString(), MaxSentenceLength);
            string cmdName = NetText.Clip(r.ReadString(), MaxNameLength); byte trait = r.ReadByte();
            bool hqAlive = r.ReadBooleanExtension(); float frozenUntil = r.ReadSingle();
            WarDirective directive = ReadDirective(r);
            bool isPlayerDrawn = r.ReadBooleanExtension();
            bool isFallback = r.ReadBooleanExtension();
            bool executePlan = r.ReadBooleanExtension();
            int assignedGenId = r.ReadPackedInt32();
            float entrenchAvg = Dequantize01(r.ReadByte());
            WarPoint[] controlPts = ReadPoints(r, MaxFrontControlPoints);
            if (linkIds == null || groupIds == null || controlPts == null ||
                !float.IsFinite(facingX) || !float.IsFinite(facingZ) || !float.IsFinite(frozenUntil) ||
                !directive.IsValid || posture > (byte)WarPosture.Breakthrough || agg > (byte)WarAggressiveness.Rush)
                return null;
            list[i] = new WarFrontSnapshot
            {
                Id = id, Side = side, ComponentId = compId, LinkIds = linkIds,
                RegimentIds = Array.Empty<int>(), GroupIds = groupIds,
                UnitCount = Math.Max(0, unitCount), FacingX = facingX, FacingZ = facingZ,
                Posture = (WarPosture)posture, CommanderId = cmdId, HqZoneId = hqZone,
                Aggressiveness = (WarAggressiveness)agg, Directive = directive,
                PlanSentence = sentence, CommanderName = cmdName,
                CommanderTrait = trait <= (byte)WarCommanderTrait.Quartermaster ? (WarCommanderTrait)trait : WarCommanderTrait.None,
                HqAlive = hqAlive, FrozenUntilGameTime = frozenUntil,
                IsPlayerDrawn = isPlayerDrawn, IsFallbackLine = isFallback, ExecutePlan = executePlan,
                AssignedGeneralId = assignedGenId, EntrenchAvg01 = entrenchAvg, ControlPoints = controlPts,
            };
        }
        return list;
    }

    private static void WriteGroups(NetworkWriter w, WarGroupSnapshot[] groups)
    {
        int count = groups != null ? Math.Min(groups.Length, MaxGroups) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarGroupSnapshot g = groups[i];
            w.WritePackedInt32(g.Id);
            w.WriteByte(g.Side);
            w.WriteString(NetText.Clip(g.Name, MaxNameLength));
            w.WriteByte((byte)g.Template);
            w.WritePackedInt32(g.FrontId);
            w.WritePackedInt32(g.FrontSlotIndex);
            w.WritePackedInt32(g.TargetZoneId);
            w.WriteByte((byte)g.Mission);
            w.WriteByte((byte)g.Stance);
            w.WriteByte(Quantize01(g.Readiness));
            w.WriteByte((byte)Math.Clamp(g.AliveCount, 0, byte.MaxValue));
            w.WriteByte((byte)Math.Clamp(g.MaxCount, 0, byte.MaxValue));
            w.WritePackedInt32(Quantize2m(g.X));
            w.WritePackedInt32(Quantize2m(g.Z));
            w.WriteByte(QuantizeHeading(g.HeadingDeg));
            w.WritePackedInt32(g.LeaderUnitId);
            w.WriteBooleanExtension(g.IsAutoAdopted);
            w.WriteBooleanExtension(g.IsSettledHold);
            w.WriteByte(g.SpottedByMask);
            WriteInts(w, g.UnitIds, MaxGroupUnits);
            WriteActivity(w, g.Activity, g.DestX, g.DestZ);
        }
    }

    private static void WriteActivity(NetworkWriter w, WarGroupActivity activity, float destX, float destZ)
    {
        w.WriteByte((byte)activity);
        w.WritePackedInt32(Quantize2m(destX));
        w.WritePackedInt32(Quantize2m(destZ));
    }

    private static WarGroupActivity ReadActivity(NetworkReader r, out float destX, out float destZ)
    {
        byte activity = r.ReadByte();
        destX = Dequantize2m(r.ReadPackedInt32());
        destZ = Dequantize2m(r.ReadPackedInt32());
        return activity <= (byte)WarGroupActivity.Withdraw ? (WarGroupActivity)activity : WarGroupActivity.Hold;
    }

    private static WarGroupSnapshot[] ReadGroups(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxGroups) return null;
        var list = count > 0 ? new WarGroupSnapshot[count] : Array.Empty<WarGroupSnapshot>();
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadPackedInt32();
            byte side = r.ReadByte();
            string name = NetText.Clip(r.ReadString(), MaxNameLength);
            byte tmpl = r.ReadByte();
            int frontId = r.ReadPackedInt32();
            int slotIdx = r.ReadPackedInt32();
            int targetZone = r.ReadPackedInt32();
            byte mission = r.ReadByte();
            byte stance = r.ReadByte();
            float readiness = Dequantize01(r.ReadByte());
            int alive = r.ReadByte();
            int max = r.ReadByte();
            float x = Dequantize2m(r.ReadPackedInt32());
            float z = Dequantize2m(r.ReadPackedInt32());
            float heading = DequantizeHeading(r.ReadByte());
            int leaderId = r.ReadPackedInt32();
            bool autoAdopted = r.ReadBooleanExtension();
            bool settledHold = r.ReadBooleanExtension();
            byte mask = r.ReadByte();
            int[] unitIds = ReadInts(r, MaxGroupUnits);
            if (unitIds == null) return null;
            WarGroupActivity activity = ReadActivity(r, out float destX, out float destZ);
            list[i] = new WarGroupSnapshot
            {
                Id = id, Side = side, Name = name,
                Template = tmpl < WarBrigadeCatalog.GroupTemplateCount ? (WarGroupTemplate)tmpl : WarGroupTemplate.Mechanized,
                FrontId = frontId, FrontSlotIndex = slotIdx, TargetZoneId = targetZone,
                Mission = mission <= (byte)WarGroupMission.Reserve ? (WarGroupMission)mission : WarGroupMission.Frontline,
                Stance = stance <= (byte)WarGroupStance.HoldFire ? (WarGroupStance)stance : WarGroupStance.Balanced,
                Readiness = readiness, AliveCount = alive, MaxCount = Math.Max(alive, max),
                X = x, Z = z, HeadingDeg = heading, LeaderUnitId = leaderId,
                IsAutoAdopted = autoAdopted, IsSettledHold = settledHold, SpottedByMask = mask,
                UnitIds = unitIds, Activity = activity, DestX = destX, DestZ = destZ,
            };
        }
        return list;
    }

    private static void WriteAirPackages(NetworkWriter w, WarAirPackageSnapshot[] pkgs)
    {
        int count = pkgs != null ? Math.Min(pkgs.Length, MaxAirPackages) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarAirPackageSnapshot p = pkgs[i];
            w.WritePackedInt32(p.Id);
            w.WriteByte(p.Side);
            w.WriteString(NetText.Clip(p.Callsign, MaxNameLength));
            w.WriteByte((byte)p.Kind);
            w.WriteByte((byte)p.Phase);
            w.WriteString(NetText.Clip(p.FormationId, MaxNameLength));
            w.WriteBooleanExtension(p.IsRotary);
            w.WritePackedInt32(p.TargetFrontId);
            w.WritePackedInt32(p.TargetZoneId);
            w.WritePackedInt32(p.BaseZoneId);
            w.WriteByte((byte)Math.Clamp(p.AliveCount, 0, byte.MaxValue));
            w.WriteByte((byte)Math.Clamp(p.PlannedCount, 0, byte.MaxValue));
            w.WritePackedInt32(Quantize2m(p.X));
            w.WritePackedInt32(Quantize2m(p.Z));
            w.WriteByte(QuantizeHeading(p.HeadingDeg));
            w.WritePackedInt32(Quantize2m(p.TargetX));
            w.WritePackedInt32(Quantize2m(p.TargetZ));
            w.WritePackedInt32(p.LeaderUnitId);
            w.WriteBooleanExtension(p.PlayerOrdered);
            w.WriteByte(p.SpottedByMask);
        }
    }

    private static WarAirPackageSnapshot[] ReadAirPackages(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxAirPackages) return null;
        var list = count > 0 ? new WarAirPackageSnapshot[count] : Array.Empty<WarAirPackageSnapshot>();
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadPackedInt32();
            byte side = r.ReadByte();
            string callsign = NetText.Clip(r.ReadString(), MaxNameLength);
            byte kind = r.ReadByte();
            byte phase = r.ReadByte();
            string formId = NetText.Clip(r.ReadString(), MaxNameLength);
            bool isRotary = r.ReadBooleanExtension();
            int frontId = r.ReadPackedInt32();
            int zoneId = r.ReadPackedInt32();
            int baseZoneId = r.ReadPackedInt32();
            int alive = r.ReadByte();
            int planned = r.ReadByte();
            float x = Dequantize2m(r.ReadPackedInt32());
            float z = Dequantize2m(r.ReadPackedInt32());
            float heading = DequantizeHeading(r.ReadByte());
            float tx = Dequantize2m(r.ReadPackedInt32());
            float tz = Dequantize2m(r.ReadPackedInt32());
            int leaderId = r.ReadPackedInt32();
            bool playerOrdered = r.ReadBooleanExtension();
            byte mask = r.ReadByte();
            list[i] = new WarAirPackageSnapshot
            {
                Id = id, Side = side, Callsign = callsign,
                Kind = kind <= (byte)WarAirPackageKind.HeloAirAssault ? (WarAirPackageKind)kind : WarAirPackageKind.CapSweep,
                Phase = phase <= (byte)WarAirPhase.Rtb ? (WarAirPhase)phase : WarAirPhase.OnStation,
                FormationId = formId, IsRotary = isRotary,
                TargetFrontId = frontId, TargetZoneId = zoneId, BaseZoneId = baseZoneId,
                AliveCount = alive, PlannedCount = Math.Max(alive, planned),
                X = x, Z = z, HeadingDeg = heading, TargetX = tx, TargetZ = tz,
                LeaderUnitId = leaderId, PlayerOrdered = playerOrdered, SpottedByMask = mask,
            };
        }
        return list;
    }

    private static void WriteAirDoctrines(NetworkWriter w, WarAirDoctrineSnapshot[] docs)
    {
        int count = docs != null ? Math.Min(docs.Length, MaxAirDoctrines) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarAirDoctrineSnapshot d = docs[i];
            w.WriteByte(d.Side);
            w.WriteByte((byte)d.Priority);
            w.WriteByte((byte)d.FormationSize);
            w.WritePackedInt32(d.ActivePackages);
            w.WritePackedInt32(d.ActiveAircraft);
            w.WritePackedInt32(d.MaxAircraft);
            w.WritePackedInt32(d.ReadyAirframesFixed);
            w.WritePackedInt32(d.ReadyAirframesRotary);
        }
    }

    private static WarAirDoctrineSnapshot[] ReadAirDoctrines(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxAirDoctrines) return null;
        var list = count > 0 ? new WarAirDoctrineSnapshot[count] : Array.Empty<WarAirDoctrineSnapshot>();
        for (int i = 0; i < count; i++)
        {
            byte side = r.ReadByte();
            byte prio = r.ReadByte();
            byte size = r.ReadByte();
            int activePkgs = r.ReadPackedInt32();
            int activeAir = r.ReadPackedInt32();
            int maxAir = r.ReadPackedInt32();
            int readyFixed = r.ReadPackedInt32();
            int readyRotary = r.ReadPackedInt32();
            list[i] = new WarAirDoctrineSnapshot
            {
                Side = side,
                Priority = prio <= (byte)WarAirPriority.AirAssault ? (WarAirPriority)prio : WarAirPriority.Balanced,
                FormationSize = size == (byte)WarFormationSize.Pair2 ? WarFormationSize.Pair2
                    : size == (byte)WarFormationSize.Package6 ? WarFormationSize.Package6
                    : WarFormationSize.Flight4,
                ActivePackages = Math.Max(0, activePkgs),
                ActiveAircraft = Math.Max(0, activeAir),
                MaxAircraft = Math.Max(1, maxAir),
                ReadyAirframesFixed = Math.Max(0, readyFixed),
                ReadyAirframesRotary = Math.Max(0, readyRotary),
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
            w.WritePackedInt32(g.Id); w.WriteByte(g.Side);
            w.WriteString(NetText.Clip(g.Name, MaxNameLength));
            w.WriteString(NetText.Clip(g.RankTitle, MaxNameLength));
            w.WriteByte((byte)g.Trait);
            w.WriteString(NetText.Clip(g.BonusSummary, MaxSentenceLength));
            w.WriteByte((byte)g.PreferredRole);
            w.WriteByte((byte)g.AttachmentKind);
            w.WritePackedInt32(g.AttachmentTargetId);
            w.WriteByte((byte)g.Status);
            w.WritePackedInt32(Quantize2m(g.X)); w.WritePackedInt32(Quantize2m(g.Z));
            w.WritePackedInt32(Quantize2m(g.DestX)); w.WritePackedInt32(Quantize2m(g.DestZ));
            w.WriteSingle(FiniteOrZero(g.TransitEtaS));
            w.WritePackedInt32(g.PhysicalUnitId);
            w.WriteByte(g.SpottedByMask);
            w.WriteSingle(FiniteOrZero(g.LastSpottedGameTime));
        }
    }

    private static WarGeneralSnapshot[] ReadGenerals(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxGenerals) return null;
        var list = count > 0 ? new WarGeneralSnapshot[count] : Array.Empty<WarGeneralSnapshot>();
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadPackedInt32(); byte side = r.ReadByte();
            string name = NetText.Clip(r.ReadString(), MaxNameLength);
            string rank = NetText.Clip(r.ReadString(), MaxNameLength);
            byte trait = r.ReadByte();
            string bonus = NetText.Clip(r.ReadString(), MaxSentenceLength);
            byte pref = r.ReadByte(); byte attachKind = r.ReadByte();
            int attachTarget = r.ReadPackedInt32(); byte status = r.ReadByte();
            float x = Dequantize2m(r.ReadPackedInt32()); float z = Dequantize2m(r.ReadPackedInt32());
            float dx = Dequantize2m(r.ReadPackedInt32()); float dz = Dequantize2m(r.ReadPackedInt32());
            float eta = r.ReadSingle(); int physId = r.ReadPackedInt32();
            byte mask = r.ReadByte(); float lastSpot = r.ReadSingle();
            if (!float.IsFinite(eta) || !float.IsFinite(lastSpot))
                return null;
            list[i] = new WarGeneralSnapshot
            {
                Id = id, Side = side, Name = name, RankTitle = rank,
                Trait = trait <= (byte)WarCommanderTrait.Quartermaster ? (WarCommanderTrait)trait : WarCommanderTrait.None,
                BonusSummary = bonus,
                PreferredRole = pref <= (byte)WarGeneralAttachmentKind.TheaterHq ? (WarGeneralAttachmentKind)pref : WarGeneralAttachmentKind.Front,
                AttachmentKind = attachKind <= (byte)WarGeneralAttachmentKind.TheaterHq ? (WarGeneralAttachmentKind)attachKind : WarGeneralAttachmentKind.Unassigned,
                AttachmentTargetId = attachTarget,
                Status = status <= (byte)WarGeneralStatus.Kia ? (WarGeneralStatus)status : WarGeneralStatus.Ready,
                X = x, Z = z, DestX = dx, DestZ = dz, TransitEtaS = eta,
                PhysicalUnitId = physId, SpottedByMask = mask, LastSpottedGameTime = lastSpot,
            };
        }
        return list;
    }

    private static void WriteReconZones(NetworkWriter w, WarReconZoneSnapshot[] reconZones)
    {
        int count = reconZones != null ? Math.Min(reconZones.Length, MaxZones) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarReconZoneSnapshot rz = reconZones[i];
            w.WriteByte(rz.ViewerSide); w.WritePackedInt32(rz.ZoneId);
            w.WritePackedInt32(rz.EstimatedUnitsMin); w.WritePackedInt32(rz.EstimatedUnitsMax);
            w.WriteSingle(FiniteOrZero(rz.LastObservedGameTime)); w.WriteByte(Quantize01(rz.Confidence01));
            w.WriteByte(rz.TrenchStage); w.WriteByte(rz.UrbanTier);
            w.WritePackedInt32(rz.IntactNests); w.WritePackedInt32(rz.InitialNests);
        }
    }

    private static WarReconZoneSnapshot[] ReadReconZones(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxZones) return null;
        var list = count > 0 ? new WarReconZoneSnapshot[count] : Array.Empty<WarReconZoneSnapshot>();
        for (int i = 0; i < count; i++)
        {
            byte side = r.ReadByte(); int zid = r.ReadPackedInt32();
            int minU = r.ReadPackedInt32(); int maxU = r.ReadPackedInt32();
            float lastObs = r.ReadSingle(); float conf = Dequantize01(r.ReadByte());
            byte trench = r.ReadByte(); byte urban = r.ReadByte();
            int intact = r.ReadPackedInt32(); int initial = r.ReadPackedInt32();
            if (!float.IsFinite(lastObs)) return null;
            list[i] = new WarReconZoneSnapshot
            {
                ViewerSide = side, ZoneId = zid,
                EstimatedUnitsMin = Math.Max(0, minU), EstimatedUnitsMax = Math.Max(0, maxU),
                LastObservedGameTime = lastObs, Confidence01 = conf,
                TrenchStage = trench, UrbanTier = urban,
                IntactNests = Math.Max(0, intact), InitialNests = Math.Max(0, initial),
            };
        }
        return list;
    }

    private static void WriteAssetsIntel(NetworkWriter w, WarAssetsIntelSnapshot a)
    {
        w.WritePackedInt32(a.NavalPatrols);
        w.WritePackedInt32(a.NavalScreens);
        w.WritePackedInt32(a.FriendlyAirSorties);
        w.WritePackedInt32(a.EnemyAirSpotted);
        w.WritePackedInt32(a.ActiveTrenchLines);
        w.WritePackedInt32(a.ActiveUrbanSieges);
    }

    private static WarAssetsIntelSnapshot ReadAssetsIntel(NetworkReader r) => new()
    {
        NavalPatrols = Math.Max(0, r.ReadPackedInt32()),
        NavalScreens = Math.Max(0, r.ReadPackedInt32()),
        FriendlyAirSorties = Math.Max(0, r.ReadPackedInt32()),
        EnemyAirSpotted = Math.Max(0, r.ReadPackedInt32()),
        ActiveTrenchLines = Math.Max(0, r.ReadPackedInt32()),
        ActiveUrbanSieges = Math.Max(0, r.ReadPackedInt32()),
    };

    private static void WritePoints(NetworkWriter w, WarPoint[] pts, int max)
    {
        int count = pts != null ? Math.Min(pts.Length, max) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            w.WriteSingle(FiniteOrZero(pts[i].X));
            w.WriteSingle(FiniteOrZero(pts[i].Z));
        }
    }

    private static WarPoint[] ReadPoints(NetworkReader r, int max)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > max) return null;
        var pts = count > 0 ? new WarPoint[count] : Array.Empty<WarPoint>();
        for (int i = 0; i < count; i++)
        {
            float px = r.ReadSingle();
            float pz = r.ReadSingle();
            if (!float.IsFinite(px) || !float.IsFinite(pz)) return null;
            pts[i] = new WarPoint(px, pz);
        }
        return pts;
    }

    private static void WriteOffensives(NetworkWriter w, WarOffensiveSnapshot[] offensives)
    {
        int count = offensives != null ? Math.Min(offensives.Length, MaxOffensives) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarOffensiveSnapshot o = offensives[i];
            w.WritePackedInt32(o.Id); w.WriteByte(o.Side); w.WritePackedInt32(o.FrontId); WriteInts(w, o.PathZoneIds, 3);
            w.WriteByte((byte)o.Phase); w.WriteByte(Quantize01(o.Progress)); w.WriteSingle(FiniteOrZero(o.BuildUpRemainingS));
            w.WriteBooleanExtension(o.IsAirAssault); w.WriteByte((byte)o.Wait); w.WriteByte(Quantize01(o.Assembled));
        }
    }

    private static WarAttackWait ReadAttackWait(NetworkReader r)
    {
        byte wait = r.ReadByte();
        return wait <= (byte)WarAttackWait.HqFrozen ? (WarAttackWait)wait : WarAttackWait.None;
    }

    private static WarOffensiveSnapshot[] ReadOffensives(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxOffensives) return null;
        var list = count > 0 ? new WarOffensiveSnapshot[count] : Array.Empty<WarOffensiveSnapshot>();
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadPackedInt32(); byte side = r.ReadByte(); int frontId = r.ReadPackedInt32();
            int[] path = ReadInts(r, 3); byte phase = r.ReadByte(); float progress = Dequantize01(r.ReadByte());
            float buildup = r.ReadSingle(); bool air = r.ReadBooleanExtension();
            WarAttackWait wait = ReadAttackWait(r); float assembled = Dequantize01(r.ReadByte());
            if (path == null || !float.IsFinite(buildup)) return null;
            list[i] = new WarOffensiveSnapshot
            {
                Id = id, Side = side, FrontId = frontId, PathZoneIds = path,
                Phase = phase <= (byte)WarOffensivePhase.Cooldown ? (WarOffensivePhase)phase : WarOffensivePhase.BuildUp,
                Progress = progress, BuildUpRemainingS = buildup, IsAirAssault = air, Wait = wait, Assembled = assembled,
            };
        }
        return list;
    }

    private static void WritePools(NetworkWriter w, WarPoolSnapshot[] pools)
    {
        int count = pools != null ? Math.Min(pools.Length, MaxPools) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarPoolSnapshot p = pools[i];
            w.WriteByte(p.Side); w.WriteSingle(FiniteOrZero(p.Balance)); w.WriteSingle(FiniteOrZero(p.IncomePerMin)); w.WriteSingle(FiniteOrZero(p.SpentTotal));
        }
    }

    private static WarPoolSnapshot[] ReadPools(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxPools) return null;
        var list = count > 0 ? new WarPoolSnapshot[count] : Array.Empty<WarPoolSnapshot>();
        for (int i = 0; i < count; i++)
        {
            byte side = r.ReadByte(); float balance = r.ReadSingle(); float income = r.ReadSingle(); float spent = r.ReadSingle();
            if (!float.IsFinite(balance) || !float.IsFinite(income) || !float.IsFinite(spent)) return null;
            list[i] = new WarPoolSnapshot { Side = side, Balance = balance, IncomePerMin = income, SpentTotal = spent };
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
            w.WriteSingle(FiniteOrZero(e.Factor));
            w.WriteSingle(float.IsPositiveInfinity(e.UntilGameTime) ? -1f : FiniteOrZero(e.UntilGameTime));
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
            int id = r.ReadPackedInt32(); string src = NetText.Clip(r.ReadString(), MaxNameLength); byte targetKind = r.ReadByte();
            int targetId = r.ReadPackedInt32(); string stat = NetText.Clip(r.ReadString(), MaxNameLength); byte op = r.ReadByte();
            float factor = r.ReadSingle(); float until = r.ReadSingle(); string label = NetText.Clip(r.ReadString(), MaxNameLength);
            if (!float.IsFinite(factor) || !float.IsFinite(until)) return null;
            list[i] = new WarEffectSnapshot
            {
                Id = id, SourceId = src,
                TargetKind = targetKind <= (byte)WarEffectTargetKind.AirPackage ? (WarEffectTargetKind)targetKind : WarEffectTargetKind.Side,
                TargetId = targetId, Stat = stat,
                Op = op <= (byte)WarEffectOp.Freeze ? (WarEffectOp)op : WarEffectOp.Multiply,
                Factor = factor, UntilGameTime = until < 0f ? float.PositiveInfinity : until, Label = label,
            };
        }
        return list;
    }

    private static void WriteInts(NetworkWriter w, int[] values, int max)
    {
        int count = values != null ? Math.Min(values.Length, max) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
            w.WritePackedInt32(values[i]);
    }

    private static int[] ReadInts(NetworkReader r, int max)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > max) return null;
        var values = count > 0 ? new int[count] : Array.Empty<int>();
        for (int i = 0; i < count; i++)
            values[i] = r.ReadPackedInt32();
        return values;
    }

    private static void WriteFloats(NetworkWriter w, float[] values, int max)
    {
        int count = values != null ? Math.Min(values.Length, max) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
            w.WriteSingle(FiniteOrZero(values[i]));
    }

    private static float[] ReadFloats(NetworkReader r, int max)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > max) return null;
        var values = count > 0 ? new float[count] : Array.Empty<float>();
        for (int i = 0; i < count; i++)
        {
            float v = r.ReadSingle();
            if (!float.IsFinite(v)) return null;
            values[i] = v;
        }
        return values;
    }

    private static void WriteSides(NetworkWriter w, WarSideSnapshot[] sides)
    {
        int count = sides != null ? Math.Min(sides.Length, MaxPools) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarSideSnapshot s = sides[i];
            w.WriteByte(s.Side);
            w.WriteSingle(FiniteOrZero(s.Morale));
            w.WriteByte((byte)s.Doctrine);

            WriteInts(w, s.CategoryPoints, MaxCategories);
            w.WritePackedInt32(s.ActiveFocusId);
            w.WriteSingle(FiniteOrZero(s.ActiveFocusElapsed));
            w.WritePackedUInt64(s.CompletedFocusMask);
            w.WritePackedInt32(s.IntactFactories);
            w.WritePackedInt32(s.DamagedFactories);
            w.WriteSingle(FiniteOrZero(s.SyntheticFactories));
            w.WriteSingle(FiniteOrZero(s.Funds));
            w.WriteSingle(FiniteOrZero(s.IncomePerMin));
            w.WriteSingle(FiniteOrZero(s.UpkeepPerMin));
            w.WriteSingle(FiniteOrZero(s.GdpMillions));
            w.WriteSingle(FiniteOrZero(s.GdpGrowthPctPerMin));
            w.WriteSingle(FiniteOrZero(s.IndustrialEfficiencyPct));
            w.WritePackedInt32(s.ManpowerTotal);
            w.WritePackedInt32(s.ManpowerFielded);
            w.WritePackedInt32(s.ManpowerCasualties);
            w.WriteSingle(FiniteOrZero(s.ManpowerReplenishPerMin));
            WriteInts(w, s.CategoryStocks, MaxCategories);
            WriteInts(w, s.CategoryUnitCounts, MaxCategories);
            int bdCount = s.CategoryBreakdowns != null ? Math.Min(s.CategoryBreakdowns.Length, MaxCategories) : 0;
            w.WritePackedInt32(bdCount);
            for (int b = 0; b < bdCount; b++)
                w.WriteString(NetText.Clip(s.CategoryBreakdowns[b], MaxBreakdownLength));
            WriteFloats(w, s.GdpHistory, MaxHistory);
            WriteFloats(w, s.FundsHistory, MaxHistory);
            WriteFloats(w, s.IndustryHistory, MaxHistory);
            WriteFloats(w, s.ManpowerHistory, MaxHistory);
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
            float morale = r.ReadSingle();
            byte doc = r.ReadByte();
            if (!float.IsFinite(morale)) return null;

            int[] catPts = ReadInts(r, MaxCategories);
            int activeFocusId = r.ReadPackedInt32();
            float activeFocusElapsed = r.ReadSingle();
            ulong completedMask = r.ReadPackedUInt64();
            int intactFac = r.ReadPackedInt32();
            int damagedFac = r.ReadPackedInt32();
            float synthFac = r.ReadSingle();
            float funds = r.ReadSingle();
            float incPerMin = r.ReadSingle();
            float upkeepPerMin = r.ReadSingle();
            float gdp = r.ReadSingle();
            float gdpGrowth = r.ReadSingle();
            float indEff = r.ReadSingle();
            int mpTotal = r.ReadPackedInt32();
            int mpFielded = r.ReadPackedInt32();
            int mpCas = r.ReadPackedInt32();
            float mpRepl = r.ReadSingle();
            int[] catStocks = ReadInts(r, MaxCategories);
            int[] catCounts = ReadInts(r, MaxCategories);
            int bdCount = r.ReadPackedInt32();
            if (catPts == null || catStocks == null || catCounts == null ||
                bdCount < 0 || bdCount > MaxCategories ||
                !float.IsFinite(activeFocusElapsed) || !float.IsFinite(synthFac) ||
                !float.IsFinite(funds) || !float.IsFinite(incPerMin) || !float.IsFinite(upkeepPerMin) ||
                !float.IsFinite(gdp) || !float.IsFinite(gdpGrowth) || !float.IsFinite(indEff) || !float.IsFinite(mpRepl))
                return null;

            var breakdowns = bdCount > 0 ? new string[bdCount] : Array.Empty<string>();
            for (int b = 0; b < bdCount; b++)
                breakdowns[b] = NetText.Clip(r.ReadString(), MaxBreakdownLength);

            float[] gdpHist = ReadFloats(r, MaxHistory);
            float[] fundsHist = ReadFloats(r, MaxHistory);
            float[] indHist = ReadFloats(r, MaxHistory);
            float[] mpHist = ReadFloats(r, MaxHistory);
            if (gdpHist == null || fundsHist == null || indHist == null || mpHist == null)
                return null;

            list[i] = new WarSideSnapshot
            {
                Side = side, Morale = morale,
                Doctrine = doc <= (byte)WarDoctrine.ShadowWar ? (WarDoctrine)doc : WarDoctrine.None,
                CategoryPoints = catPts, ActiveFocusId = activeFocusId, ActiveFocusElapsed = activeFocusElapsed,
                CompletedFocusMask = completedMask, IntactFactories = intactFac, DamagedFactories = damagedFac,
                SyntheticFactories = synthFac, Funds = funds, IncomePerMin = incPerMin, UpkeepPerMin = upkeepPerMin,
                GdpMillions = gdp, GdpGrowthPctPerMin = gdpGrowth, IndustrialEfficiencyPct = indEff,
                ManpowerTotal = mpTotal, ManpowerFielded = mpFielded, ManpowerCasualties = mpCas,
                ManpowerReplenishPerMin = mpRepl, CategoryStocks = catStocks, CategoryUnitCounts = catCounts,
                CategoryBreakdowns = breakdowns, GdpHistory = gdpHist, FundsHistory = fundsHist,
                IndustryHistory = indHist, ManpowerHistory = mpHist,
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
            w.WritePackedInt32(c.TargetZoneId); w.WritePackedInt32(c.TargetFrontId); w.WritePackedInt32(c.TargetLinkId);
            w.WriteString(NetText.Clip(c.SourceTag, MaxNameLength));
            w.WriteString(NetText.Clip(c.Title, MaxNameLength));
            w.WriteString(NetText.Clip(c.Detail, MaxSentenceLength));
            w.WriteString(NetText.Clip(c.TargetName, MaxNameLength));
            w.WritePackedInt32(Quantize2m(c.X)); w.WritePackedInt32(Quantize2m(c.Z)); w.WriteSingle(FiniteOrZero(c.RadiusM));
            w.WritePackedInt32(c.Money); w.WritePackedInt32(c.Xp);
            w.WriteByte(Quantize01(c.Progress)); w.WriteSingle(FiniteOrZero(c.ExpiresAt));
            w.WriteByte((byte)c.Status); w.WritePackedUInt64(c.AcceptedByPlayerId); w.WriteString(NetText.Clip(c.AcceptedByName, MaxNameLength));
        }
    }

    private static WarContractSnapshot[] ReadContracts(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxContracts) return null;
        var list = count > 0 ? new WarContractSnapshot[count] : Array.Empty<WarContractSnapshot>();
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadPackedInt32(); byte side = r.ReadByte(); byte kind = r.ReadByte();
            int tz = r.ReadPackedInt32(); int tf = r.ReadPackedInt32(); int tl = r.ReadPackedInt32();
            string tag = NetText.Clip(r.ReadString(), MaxNameLength);
            string title = NetText.Clip(r.ReadString(), MaxNameLength);
            string detail = NetText.Clip(r.ReadString(), MaxSentenceLength);
            string tname = NetText.Clip(r.ReadString(), MaxNameLength);
            float x = Dequantize2m(r.ReadPackedInt32()); float z = Dequantize2m(r.ReadPackedInt32()); float rad = r.ReadSingle();
            int money = r.ReadPackedInt32(); int xp = r.ReadPackedInt32();
            float prog = Dequantize01(r.ReadByte()); float exp = r.ReadSingle();
            byte status = r.ReadByte(); ulong pid = r.ReadPackedUInt64(); string pname = NetText.Clip(r.ReadString(), MaxNameLength);
            if (!float.IsFinite(rad) || !float.IsFinite(exp)) return null;
            list[i] = new WarContractSnapshot
            {
                Id = id, Side = side, Kind = kind <= (byte)WarContractKind.VipStrike ? (WarContractKind)kind : WarContractKind.Sead,
                TargetZoneId = tz, TargetFrontId = tf, TargetLinkId = tl, SourceTag = tag, Title = title, Detail = detail, TargetName = tname,
                X = x, Z = z, RadiusM = rad, Money = money, Xp = xp, Progress = prog, ExpiresAt = exp,
                Status = status <= (byte)WarContractStatus.Completed ? (WarContractStatus)status : WarContractStatus.Offered,
                AcceptedByPlayerId = pid, AcceptedByName = pname,
            };
        }
        return list;
    }

    private static void WriteWorldEvent(NetworkWriter w, WarWorldEventSnapshot e)
    {
        w.WriteString(NetText.Clip(e.Id, MaxNameLength));
        if (string.IsNullOrEmpty(e.Id)) return;
        w.WriteString(NetText.Clip(e.Title, MaxNameLength));
        w.WriteString(NetText.Clip(e.Summary, MaxSentenceLength));
        w.WriteString(NetText.Clip(e.PosterId, MaxNameLength));
        w.WriteByte(e.TargetSide);
        w.WriteSingle(FiniteOrZero(e.StartedAt));
        w.WriteSingle(FiniteOrZero(e.EndsAt));
    }

    private static bool TryReadWorldEvent(NetworkReader r, out WarWorldEventSnapshot e)
    {
        e = default;
        string id = NetText.Clip(r.ReadString(), MaxNameLength);
        if (string.IsNullOrEmpty(id)) return true;
        string title = NetText.Clip(r.ReadString(), MaxNameLength);
        string summary = NetText.Clip(r.ReadString(), MaxSentenceLength);
        string poster = NetText.Clip(r.ReadString(), MaxNameLength);
        byte targetSide = r.ReadByte();
        float start = r.ReadSingle(); float end = r.ReadSingle();
        if (!float.IsFinite(start) || !float.IsFinite(end)) return false;
        e = new WarWorldEventSnapshot { Id = id, Title = title, Summary = summary, PosterId = poster, TargetSide = targetSide, StartedAt = start, EndsAt = end };
        return true;
    }

    private static void WriteFlares(NetworkWriter w, WarBattleFlare[] flares)
    {
        int count = flares != null ? Math.Min(flares.Length, MaxFlares) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            w.WritePackedInt32(Quantize2m(flares[i].X)); w.WritePackedInt32(Quantize2m(flares[i].Z));
            w.WritePackedInt32(flares[i].ZoneId); w.WriteByte(flares[i].Side); w.WriteSingle(FiniteOrZero(flares[i].UntilGameTime));
        }
    }

    private static WarBattleFlare[] ReadFlares(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxFlares) return null;
        var list = count > 0 ? new WarBattleFlare[count] : Array.Empty<WarBattleFlare>();
        for (int i = 0; i < count; i++)
        {
            float x = Dequantize2m(r.ReadPackedInt32()); float z = Dequantize2m(r.ReadPackedInt32());
            int zid = r.ReadPackedInt32(); byte s = r.ReadByte(); float u = r.ReadSingle();
            if (!float.IsFinite(u)) return null;
            list[i] = new WarBattleFlare { X = x, Z = z, ZoneId = zid, Side = s, UntilGameTime = u };
        }
        return list;
    }

    private static void WriteSignedShort(NetworkWriter w, short v) => w.WriteUInt16(unchecked((ushort)v));
    private static short ReadSignedShort(NetworkReader r) => unchecked((short)r.ReadUInt16());

    private static short ClampShort(int delta) =>
        delta < short.MinValue ? short.MinValue : delta > short.MaxValue ? short.MaxValue : (short)delta;

    private static int Quantize2m(float meters) =>
        float.IsFinite(meters) ? (int)MathF.Round(meters * 0.5f) : 0;

    private static float Dequantize2m(int q) => q * 2f;

    private static byte Quantize01(float v) =>
        !float.IsFinite(v) || v <= 0f ? (byte)0 : v >= 1f ? (byte)255 : (byte)MathF.Round(v * 255f);

    private static float Dequantize01(byte q) => q / 255f;

    private static byte QuantizeHeading(float deg)
    {
        if (!float.IsFinite(deg)) return 0;
        float wrapped = deg % 360f;
        if (wrapped < 0f) wrapped += 360f;
        return (byte)((int)MathF.Round(wrapped * (256f / 360f)) & 0xFF);
    }

    private static float DequantizeHeading(byte q) => q * (360f / 256f);

    private static float FiniteOrZero(float v) => float.IsFinite(v) ? v : 0f;
}
