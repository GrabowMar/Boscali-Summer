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

namespace BoscaliSummer.Features.Support.Runtime;

internal struct OpsJamWire
{
    public byte JammerSide;
    public int ZoneId;
    public float X;
    public float Z;
    public float RadiusM;
    public float UntilGameTime;
}

[NetworkMessage]
internal struct OpsSnapshotMessage
{
    public byte Protocol;
    public int Revision;
    public WarOpsSiteView[] Sites;
    public OpsJamWire[] Jams;
}

[NetworkMessage]
internal struct OpsCallRequestMessage
{
    public byte Protocol;
    public byte Side;
    public byte ActionId;
    public int ZoneId;
    public int LinkId;
    public int UnitId;
    public float X;
    public float Z;
}

[NetworkMessage]
internal struct OpsCallReplyMessage
{
    public byte Protocol;
    public bool Accepted;
    public string CausalSentence;
}

[NetworkMessage]
internal struct OpsRebuildRequestMessage
{
    public byte Protocol;
    public byte Side;
    public int SiteId;
}

internal sealed class OpsNet : MonoBehaviour, ISceneService
{
    internal const byte ProtocolVersion = 1;

    private const float CallIntervalSeconds = 0.35f;
    private const int MaxSites = 64;
    private const int MaxJams = 32;
    private const int MaxLabelLength = 32;
    private const int MaxSentenceLength = 160;

    private readonly SenderThrottle callThrottle = new SenderThrottle(64);
    private OpsService owner;

    internal void Configure(OpsService service) => owner = service;

    public void ResetForScene()
    {
        StopAllCoroutines();
        callThrottle.Clear();
    }

    private void OnDestroy() => ResetForScene();

    internal void OnClientState(bool active)
    {
        if (!active && !GameAccess.IsServer() && owner != null)
            owner.ClearRemoteState();
    }

    internal void OnServerAuthenticated(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || player == null || player.IsHost || owner == null) return;
        SendSnapshotTo(player);
        StartCoroutine(SendLateJoinSnapshot(player));
    }

    private IEnumerator SendLateJoinSnapshot(INetworkPlayer player)
    {
        yield return new WaitForSecondsRealtime(2.0f);
        SendSnapshotTo(player);
    }

    internal void SendSnapshotTo(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || owner == null ||
            player == null || !player.IsAuthenticated || !player.IsConnected || player.IsHost)
            return;

        NetworkManagerNuclearOption net = GameAccess.NetworkManagerOrNull;
        NetworkServer server = net != null ? net.Server : null;
        if (server == null || !server.Active || ReferenceEquals(player, server.LocalPlayer)) return;

        byte peerSide = 0;
        if (player.TryGetPlayer<Player>(out Player p) && p != null && p.HQ != null)
            peerSide = owner.SideOf(p.HQ);

        player.Send(BuildSnapshotForSide(peerSide));
    }

    internal void BroadcastSnapshots()
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        NetworkManagerNuclearOption net = GameAccess.NetworkManagerOrNull;
        NetworkServer server = net != null ? net.Server : null;
        if (server == null || !server.Active) return;

        IReadOnlyList<INetworkPlayer> players = server.AuthenticatedPlayers;
        for (int i = 0; i < players.Count; i++)
            SendSnapshotTo(players[i]);
    }

    private OpsSnapshotMessage BuildSnapshotForSide(byte peerSide) => new OpsSnapshotMessage
    {
        Protocol = ProtocolVersion,
        Revision = owner.OpsRevision,
        Sites = owner.ExportSitesForSide(peerSide),
        Jams = owner.ExportActiveJams(),
    };

    internal bool SendCallRequest(
        byte side, WarOpsActionId actionId, int zoneId, int linkId, int unitId, float x, float z)
    {
        if (GameAccess.IsServer()) return false;
        NetworkManagerNuclearOption net = GameAccess.NetworkManagerOrNull;
        NetworkClient client = net != null ? net.Client : null;
        if (client == null || !client.Active || !client.IsConnected ||
            client.Player == null || !client.Player.IsAuthenticated)
            return false;

        client.Player.Send(new OpsCallRequestMessage
        {
            Protocol = ProtocolVersion,
            Side = side,
            ActionId = (byte)actionId,
            ZoneId = zoneId,
            LinkId = linkId,
            UnitId = unitId,
            X = FiniteOrZero(x),
            Z = FiniteOrZero(z),
        });
        return true;
    }

    internal bool SendRebuildRequest(byte side, int siteId)
    {
        if (GameAccess.IsServer() || side == 0 || siteId <= 0) return false;
        NetworkManagerNuclearOption net = GameAccess.NetworkManagerOrNull;
        NetworkClient client = net != null ? net.Client : null;
        if (client == null || !client.Active || !client.IsConnected ||
            client.Player == null || !client.Player.IsAuthenticated)
            return false;

        client.Player.Send(new OpsRebuildRequestMessage
        {
            Protocol = ProtocolVersion,
            Side = side,
            SiteId = siteId,
        });
        return true;
    }

    internal void ReceiveSnapshot(INetworkPlayer _, OpsSnapshotMessage msg)
    {
        if (GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        if (msg.Protocol != ProtocolVersion) return;
        owner.ApplyRemoteSnapshot(msg.Revision, msg.Sites, msg.Jams);
    }

    internal void ReceiveCallRequest(INetworkPlayer sender, OpsCallRequestMessage msg)
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        if (msg.Protocol != ProtocolVersion || sender == null || !sender.IsAuthenticated || !sender.IsConnected) return;
        if (!sender.TryGetPlayer<Player>(out Player player) || player == null || player.HQ == null) return;

        float now = Time.unscaledTime;
        callThrottle.Prune(now);
        if (!callThrottle.Allow(PlayerIdentity.Of(player), now, CallIntervalSeconds))
        {
            SendReply(sender, false, "OPS rate-limited — wait a moment");
            return;
        }

        byte playerSide = owner.SideOf(player.HQ);
        if (playerSide == 0 || msg.Side != playerSide)
        {
            SendReply(sender, false, "Cannot call OPS for another faction");
            return;
        }

        if (msg.ActionId > (byte)WarOpsActionId.WatchPost || !float.IsFinite(msg.X) || !float.IsFinite(msg.Z))
        {
            SendReply(sender, false, "Invalid OPS parameters");
            return;
        }

        WarOpsResult res = owner.ExecuteActionFromNet(
            playerSide, (WarOpsActionId)msg.ActionId, msg.ZoneId, msg.LinkId, msg.UnitId, msg.X, msg.Z);
        SendReply(sender, res.Accepted, res.CausalSentence);
        if (res.Accepted) BroadcastSnapshots();
    }

    internal void ReceiveRebuildRequest(INetworkPlayer sender, OpsRebuildRequestMessage msg)
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        if (msg.Protocol != ProtocolVersion || sender == null || !sender.IsAuthenticated || !sender.IsConnected) return;
        if (!sender.TryGetPlayer<Player>(out Player player) || player == null || player.HQ == null) return;

        float now = Time.unscaledTime;
        callThrottle.Prune(now);
        if (!callThrottle.Allow(PlayerIdentity.Of(player), now, CallIntervalSeconds))
        {
            SendReply(sender, false, "OPS rate-limited — wait a moment");
            return;
        }

        byte playerSide = owner.SideOf(player.HQ);
        if (playerSide == 0 || msg.Side != playerSide)
        {
            SendReply(sender, false, "Cannot rebuild another faction's site");
            return;
        }

        if (msg.SiteId <= 0)
        {
            SendReply(sender, false, "Invalid OPS site");
            return;
        }

        bool accepted = owner.RequestPriorityRebuildFromNet(playerSide, msg.SiteId, out string sentence);
        SendReply(sender, accepted, sentence);
        if (accepted) BroadcastSnapshots();
    }

    internal void ReceiveCallReply(INetworkPlayer _, OpsCallReplyMessage reply)
    {
        if (GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        if (reply.Protocol != ProtocolVersion) return;
        owner.ApplyRemoteReply(reply.Accepted, NetText.Clip(reply.CausalSentence, MaxSentenceLength));
    }

    private static void SendReply(INetworkPlayer peer, bool accepted, string sentence)
    {
        if (peer == null || !peer.IsAuthenticated) return;
        peer.Send(new OpsCallReplyMessage
        {
            Protocol = ProtocolVersion,
            Accepted = accepted,
            CausalSentence = NetText.Clip(sentence, MaxSentenceLength),
        });
    }

    internal static void WriteSnapshot(NetworkWriter w, OpsSnapshotMessage msg)
    {
        w.WriteByte(msg.Protocol);
        w.WritePackedInt32(msg.Revision);

        WarOpsSiteView[] sites = msg.Sites ?? Array.Empty<WarOpsSiteView>();
        int sc = Math.Min(sites.Length, MaxSites);
        w.WritePackedInt32(sc);
        for (int i = 0; i < sc; i++)
        {
            WarOpsSiteView s = sites[i];
            w.WritePackedInt32(s.Id);
            w.WriteByte(s.Side);
            w.WriteByte((byte)s.Kind);
            w.WriteByte((byte)s.Family);
            w.WritePackedInt32(s.ZoneId);
            w.WriteSingle(FiniteOrZero(s.X));
            w.WriteSingle(FiniteOrZero(s.Z));
            w.WriteSingle(FiniteOrZero(s.Health01));
            w.WriteBoolean(s.Alive);
            w.WriteString(NetText.Clip(s.ActiveActionLabel, MaxLabelLength));
        }

        OpsJamWire[] jams = msg.Jams ?? Array.Empty<OpsJamWire>();
        int jc = Math.Min(jams.Length, MaxJams);
        w.WritePackedInt32(jc);
        for (int i = 0; i < jc; i++)
        {
            OpsJamWire j = jams[i];
            w.WriteByte(j.JammerSide);
            w.WritePackedInt32(j.ZoneId);
            w.WriteSingle(FiniteOrZero(j.X));
            w.WriteSingle(FiniteOrZero(j.Z));
            w.WriteSingle(FiniteOrZero(j.RadiusM));
            w.WriteSingle(FiniteOrZero(j.UntilGameTime));
        }
    }

    internal static OpsSnapshotMessage ReadSnapshot(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        var drop = new OpsSnapshotMessage { Protocol = protocol };
        if (protocol != ProtocolVersion) return drop;

        int rev = r.ReadPackedInt32();
        int sc = Math.Clamp(r.ReadPackedInt32(), 0, MaxSites);
        var sites = sc > 0 ? new WarOpsSiteView[sc] : Array.Empty<WarOpsSiteView>();
        for (int i = 0; i < sc; i++)
        {
            int id = r.ReadPackedInt32();
            byte side = r.ReadByte();
            byte kind = r.ReadByte();
            byte fam = r.ReadByte();
            int zoneId = r.ReadPackedInt32();
            float x = r.ReadSingle();
            float z = r.ReadSingle();
            float hp = r.ReadSingle();
            bool alive = r.ReadBoolean();
            string label = NetText.Clip(r.ReadString(), MaxLabelLength);
            sites[i] = new WarOpsSiteView(
                id,
                side,
                kind <= (byte)WarOpsSiteKind.SofCamp ? (WarOpsSiteKind)kind : WarOpsSiteKind.EwTruck,
                fam <= (byte)WarOpsFamily.Sof ? (WarOpsFamily)fam : WarOpsFamily.Cyber,
                zoneId,
                float.IsFinite(x) ? x : 0f,
                float.IsFinite(z) ? z : 0f,
                float.IsFinite(hp) ? Math.Clamp(hp, 0f, 1f) : 0f,
                alive,
                label);
        }

        int jc = Math.Clamp(r.ReadPackedInt32(), 0, MaxJams);
        var jams = jc > 0 ? new OpsJamWire[jc] : Array.Empty<OpsJamWire>();
        for (int i = 0; i < jc; i++)
        {
            byte side = r.ReadByte();
            int zoneId = r.ReadPackedInt32();
            float x = r.ReadSingle();
            float z = r.ReadSingle();
            float rad = r.ReadSingle();
            float until = r.ReadSingle();
            jams[i] = new OpsJamWire
            {
                JammerSide = side,
                ZoneId = zoneId,
                X = float.IsFinite(x) ? x : 0f,
                Z = float.IsFinite(z) ? z : 0f,
                RadiusM = float.IsFinite(rad) ? Math.Max(0f, rad) : 5000f,
                UntilGameTime = float.IsFinite(until) ? until : 0f,
            };
        }

        return new OpsSnapshotMessage { Protocol = protocol, Revision = rev, Sites = sites, Jams = jams };
    }

    internal static void WriteCallRequest(NetworkWriter w, OpsCallRequestMessage m)
    {
        w.WriteByte(m.Protocol);
        w.WriteByte(m.Side);
        w.WriteByte(m.ActionId);
        w.WritePackedInt32(m.ZoneId);
        w.WritePackedInt32(m.LinkId);
        w.WritePackedInt32(m.UnitId);
        w.WriteSingle(FiniteOrZero(m.X));
        w.WriteSingle(FiniteOrZero(m.Z));
    }

    internal static OpsCallRequestMessage ReadCallRequest(NetworkReader r) => new OpsCallRequestMessage
    {
        Protocol = r.ReadByte(),
        Side = r.ReadByte(),
        ActionId = r.ReadByte(),
        ZoneId = r.ReadPackedInt32(),
        LinkId = r.ReadPackedInt32(),
        UnitId = r.ReadPackedInt32(),
        X = r.ReadSingle(),
        Z = r.ReadSingle(),
    };

    internal static void WriteCallReply(NetworkWriter w, OpsCallReplyMessage m)
    {
        w.WriteByte(m.Protocol);
        w.WriteBoolean(m.Accepted);
        w.WriteString(NetText.Clip(m.CausalSentence, MaxSentenceLength));
    }

    internal static OpsCallReplyMessage ReadCallReply(NetworkReader r) => new OpsCallReplyMessage
    {
        Protocol = r.ReadByte(),
        Accepted = r.ReadBoolean(),
        CausalSentence = NetText.Clip(r.ReadString(), MaxSentenceLength),
    };

    internal static void WriteRebuildRequest(NetworkWriter w, OpsRebuildRequestMessage m)
    {
        w.WriteByte(m.Protocol);
        w.WriteByte(m.Side);
        w.WritePackedInt32(m.SiteId);
    }

    internal static OpsRebuildRequestMessage ReadRebuildRequest(NetworkReader r) => new OpsRebuildRequestMessage
    {
        Protocol = r.ReadByte(),
        Side = r.ReadByte(),
        SiteId = r.ReadPackedInt32(),
    };

    private static float FiniteOrZero(float v) => float.IsFinite(v) ? v : 0f;
}
