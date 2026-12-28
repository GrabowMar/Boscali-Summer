using System;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

internal struct GamemodeStatus
{
    public GameModeKind Mode;
    public GamemodePhase Phase;
    public int Leg, TransportingTeam, Score0, Score1, Winner, Cargo, Kills, Streak;   // the last two: Fuzzball, the asking pilot's own
    public float Remaining;
    public string Route, Instruction;
}

[NetworkMessage]
internal struct GamemodeQuery
{
    public byte Protocol;
    public uint Scene, Token, Mission;
    public GameModeKind Mode;
}

[NetworkMessage]
internal struct GamemodeReply
{
    public byte Protocol;
    public uint Scene, Token, Mission;
    public GamemodeStatus Status;
}

/// <summary>
/// Brings the game mode's score, clock and instructions from the host to each player: clients ask about once a second and
/// late joiners get it pushed after they join.
/// </summary>
internal sealed class GamemodeNet
{
    internal const byte ProtocolVersion = 2;
    private const float PollSeconds = 1f, StaleSeconds = 5f;
    private const int MaximumLateJoinPeers = 64;
    private static uint nextMission = unchecked((uint)Environment.TickCount);
    private readonly GamemodeRuntime runtime;
    private readonly SenderThrottle replies = new SenderThrottle();
    private readonly System.Collections.Generic.List<LateJoinPeer> lateJoin = new System.Collections.Generic.List<LateJoinPeer>(16);
    private uint scene, token, hostMission, knownMission, requestedMission;
    private float lastQuery = -10f, lastApplied = -10f, nextPrune;
    private bool pending, fresh;
    private object observedMission;
    private GameModeKind observedMode;
    private NetworkClient requestedClient;
    private INetworkPlayer requestedPeer;
    private FactionHQ requestedHq;

    private struct LateJoinPeer
    {
        public INetworkPlayer Peer;
        public float NextAt;
        public int Left;
    }

    public GamemodeNet(GamemodeRuntime owner)
    {
        runtime = owner;
        ResetScene();
    }

    public void ResetScene()
    {
        scene++;
        if (++nextMission == 0) nextMission++;
        hostMission = nextMission;
        knownMission = requestedMission = 0;
        pending = fresh = false;
        requestedClient = null;
        requestedPeer = null;
        requestedHq = null;
        observedMission = MissionManager.CurrentMission;
        observedMode = GamemodeRuntime.Kind;
        lastQuery = lastApplied = -10f;
        replies.Clear();
        lateJoin.Clear();
        if (runtime != null) runtime.Apply(default);
    }

    internal void OnPeerAuthenticated(INetworkPlayer peer)
    {
        if (runtime == null || !GameAccess.IsServer() || peer == null || !peer.IsAuthenticated ||
            GamemodeRuntime.Kind == GameModeKind.None)
            return;
        float now = Time.unscaledTime;
        for (int i = 0; i < lateJoin.Count; i++)
        {
            if (ReferenceEquals(lateJoin[i].Peer, peer))
            {
                lateJoin[i] = new LateJoinPeer { Peer = peer, NextAt = now + 1f, Left = 2 };
                return;
            }
        }
        if (lateJoin.Count >= MaximumLateJoinPeers) lateJoin.RemoveAt(0);
        lateJoin.Add(new LateJoinPeer { Peer = peer, NextAt = now + 1f, Left = 2 });
    }

    internal void OnPeerDisconnected(INetworkPlayer peer)
    {
        if (peer != null)
        {
            for (int i = lateJoin.Count - 1; i >= 0; i--)
                if (ReferenceEquals(lateJoin[i].Peer, peer)) lateJoin.RemoveAt(i);
            replies.Remove(NetChannels.PeerKey(peer));
            if (peer.TryGetPlayer<Player>(out Player player) && player != null)
            {
                ulong id = PlayerIdentity.Of(player);
                if (id != PlayerIdentity.None) replies.Remove(id);
            }
        }
        replies.Prune(Time.unscaledTime);
    }

    public void Tick(float now)
    {
        if (runtime == null) return;
        if (now >= nextPrune)
        {
            nextPrune = now + 0.5f;
            replies.Prune(now);
        }
        GameModeKind mode = GamemodeRuntime.Kind;
        if (!ReferenceEquals(observedMission, MissionManager.CurrentMission) || observedMode != mode) ResetScene();
        if (mode == GameModeKind.None)
        {
            lateJoin.Clear();
            if (fresh) Clear();
            return;
        }
        if (GameAccess.IsServer() && lateJoin.Count > 0) PumpLateJoin(now);
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkClient client = network != null ? network.Client : null;
        GameManager.GetLocalPlayer<Player>(out Player player);
        bool changed = requestedClient != null && (!ReferenceEquals(client, requestedClient) || !requestedClient.Active ||
            !requestedClient.IsConnected || !ReferenceEquals(requestedClient.Player, requestedPeer) || (player != null ? player.HQ : null) != requestedHq);
        if (changed) ResetScene();
        if (fresh && now - lastApplied >= StaleSeconds) Clear();
        if (pending && now - lastQuery >= 2f) pending = false;
        if (!pending && now - lastQuery >= PollSeconds) Request(player);
    }

    private void PumpLateJoin(float now)
    {
        for (int i = lateJoin.Count - 1; i >= 0; i--)
        {
            LateJoinPeer entry = lateJoin[i];
            if (entry.Peer == null || !entry.Peer.IsAuthenticated || !entry.Peer.IsConnected)
            {
                lateJoin.RemoveAt(i);
                continue;
            }
            if (now < entry.NextAt) continue;
            if (!entry.Peer.TryGetPlayer<Player>(out Player joiner) || joiner == null)
            {
                entry.NextAt = now + 1f;
                if (--entry.Left <= 0) lateJoin.RemoveAt(i);
                else lateJoin[i] = entry;
                continue;
            }
            if (NetHub.Live != null)
            {
                NetHub.Live.SendTo(entry.Peer, new GamemodeReply
                {
                    Protocol = ProtocolVersion, Scene = 0, Token = 0, Mission = hostMission,
                    Status = runtime.Snapshot(joiner)
                });
            }
            if (--entry.Left <= 0) lateJoin.RemoveAt(i);
            else
            {
                entry.NextAt = now + 2f;
                lateJoin[i] = entry;
            }
        }
    }

    private void Request(Player player)
    {
        lastQuery = Time.unscaledTime;
        if (GameAccess.IsServer())
        {
            runtime.Apply(runtime.Snapshot(player));
            fresh = true;
            lastApplied = lastQuery;
            return;
        }
        NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
        NetworkClient client = networkManager != null ? networkManager.Client : null;
        if (client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated || NetHub.Live == null) return;
        requestedClient = client;
        requestedPeer = client.Player;
        requestedHq = player != null ? player.HQ : null;
        requestedMission = knownMission;
        pending = true;
        NetHub.Live.SendToServer(new GamemodeQuery
        {
            Protocol = ProtocolVersion, Scene = scene, Token = ++token, Mission = requestedMission, Mode = GamemodeRuntime.Kind
        });
    }

    internal void ReceiveQuery(INetworkPlayer sender, GamemodeQuery query)
    {
        if (runtime == null || !GameAccess.IsServer() || query.Protocol != ProtocolVersion ||
            query.Mode == GameModeKind.None || query.Mode != GamemodeRuntime.Kind || sender == null ||
            !sender.IsAuthenticated || !sender.IsConnected || !sender.TryGetPlayer<Player>(out Player player) || player == null ||
            !replies.Allow(PlayerIdentity.Of(player), Time.unscaledTime, 0.75f)) return;

        for (int i = lateJoin.Count - 1; i >= 0; i--)
            if (ReferenceEquals(lateJoin[i].Peer, sender)) lateJoin.RemoveAt(i);

        if (NetHub.Live != null)
            NetHub.Live.SendTo(sender, new GamemodeReply
            {
                Protocol = ProtocolVersion, Scene = query.Scene, Token = query.Token, Mission = hostMission,
                Status = runtime.Snapshot(player)
            });
    }

    internal void ReceiveReply(INetworkPlayer sender, GamemodeReply reply)
    {
        NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
        NetworkClient client = networkManager != null ? networkManager.Client : null;
        GameManager.GetLocalPlayer<Player>(out Player player);
        if (runtime == null || GameAccess.IsServer() || !ReferenceEquals(observedMission, MissionManager.CurrentMission) ||
            reply.Protocol != ProtocolVersion || reply.Mission == 0 || reply.Status.Mode == GameModeKind.None ||
            reply.Status.Mode != GamemodeRuntime.Kind || client == null || !client.Active || !client.IsConnected ||
            sender == null || !sender.IsAuthenticated || !sender.IsConnected || !ReferenceEquals(sender, client.Player))
            return;

        bool push = reply.Scene == 0 && reply.Token == 0;
        if (!push)
        {
            if (!pending || reply.Scene != scene || reply.Token != token ||
                !ReferenceEquals(client, requestedClient) || !ReferenceEquals(sender, requestedPeer) ||
                (player != null ? player.HQ : null) != requestedHq)
                return;
            pending = false;
            if (reply.Mission != requestedMission)
            {
                knownMission = reply.Mission;
                Clear();
                return;
            }
        }
        else
        {
            pending = false;
        }
        knownMission = reply.Mission;
        runtime.Apply(reply.Status);
        lastApplied = Time.unscaledTime;
        fresh = true;
    }

    private void Clear()
    {
        fresh = false;
        if (runtime != null) runtime.Apply(default);
    }

    internal static void WriteQuery(NetworkWriter w, GamemodeQuery v)
    {
        w.WriteByte(v.Protocol); w.WritePackedUInt32(v.Scene); w.WritePackedUInt32(v.Token);
        w.WritePackedUInt32(v.Mission); w.WriteByte((byte)v.Mode);
    }

    internal static GamemodeQuery ReadQuery(NetworkReader r) => new GamemodeQuery
    {
        Protocol = r.ReadByte(), Scene = r.ReadPackedUInt32(), Token = r.ReadPackedUInt32(),
        Mission = r.ReadPackedUInt32(), Mode = (GameModeKind)r.ReadByte()
    };

    internal static void WriteReply(NetworkWriter w, GamemodeReply v)
    {
        w.WriteByte(v.Protocol); w.WritePackedUInt32(v.Scene); w.WritePackedUInt32(v.Token); w.WritePackedUInt32(v.Mission);
        GamemodeStatus s = v.Status;
        w.WriteByte((byte)s.Mode); w.WriteByte((byte)s.Phase); w.WritePackedInt32(s.Leg);
        w.WritePackedInt32(s.TransportingTeam); w.WritePackedInt32(s.Score0); w.WritePackedInt32(s.Score1);
        w.WritePackedInt32(s.Winner); w.WritePackedInt32(s.Cargo); w.WritePackedInt32(s.Kills); w.WritePackedInt32(s.Streak);
        w.WriteSingle(s.Remaining);
        WriteText(w, s.Route, 160); WriteText(w, s.Instruction, 256);
    }

    internal static GamemodeReply ReadReply(NetworkReader r)
    {
        var v = new GamemodeReply
        {
            Protocol = r.ReadByte(), Scene = r.ReadPackedUInt32(), Token = r.ReadPackedUInt32(), Mission = r.ReadPackedUInt32()
        };
        if (v.Protocol != ProtocolVersion) return new GamemodeReply { Protocol = 0 };
        GameModeKind mode = (GameModeKind)r.ReadByte();
        GamemodePhase phase = (GamemodePhase)r.ReadByte();
        int leg = r.ReadPackedInt32();
        int transportingTeam = r.ReadPackedInt32();
        int score0 = r.ReadPackedInt32();
        int score1 = r.ReadPackedInt32();
        int winner = r.ReadPackedInt32();
        int cargo = r.ReadPackedInt32();
        int kills = r.ReadPackedInt32();
        int streak = r.ReadPackedInt32();
        float remaining = r.ReadSingle();
        if (!TryReadText(r, 160, out string route) || !TryReadText(r, 256, out string instruction))
            return new GamemodeReply { Protocol = 0 };

        v.Status = new GamemodeStatus
        {
            Mode = mode, Phase = phase, Leg = leg,
            TransportingTeam = transportingTeam, Score0 = score0, Score1 = score1,
            Winner = winner, Cargo = cargo, Kills = kills, Streak = streak, Remaining = remaining,
            Route = route, Instruction = instruction
        };
        GamemodeStatus s = v.Status;
        if (s.Mode < GameModeKind.None || s.Mode > GameModeKind.Heavyweight ||
            s.Phase < GamemodePhase.Running || s.Phase > GamemodePhase.Finished ||
            s.Leg < 0 || s.Leg > 2 || s.TransportingTeam < -1 || s.TransportingTeam > 1 ||
            s.Winner < -1 || s.Winner > 1 || s.Score0 < 0 || s.Score1 < 0 || s.Cargo < 0 || s.Kills < 0 || s.Streak < 0 ||
            !float.IsFinite(s.Remaining) || s.Remaining < 0f || s.Remaining > GamemodeRules.FuzzballSeconds)
            return new GamemodeReply { Protocol = 0 };
        return v;
    }

    private static void WriteText(NetworkWriter writer, string value, int limit)
    {
        string text = NetText.Clip(value, limit);
        writer.WritePackedUInt32((uint)text.Length);
        foreach (char c in text) writer.WritePackedUInt32(c);
    }

    private static bool TryReadText(NetworkReader reader, int limit, out string text)
    {
        text = string.Empty;
        uint count = reader.ReadPackedUInt32();
        if (count > limit) return false;
        if (count == 0) return true;
        var chars = new char[(int)count];
        for (int i = 0; i < chars.Length; i++)
        {
            uint code = reader.ReadPackedUInt32();
            if (code > char.MaxValue) return false;
            chars[i] = (char)code;
        }
        text = new string(chars);
        return true;
    }
}
