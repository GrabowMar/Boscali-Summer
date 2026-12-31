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
using BoscaliSummer.Features.Support.Domain;

namespace BoscaliSummer.Features.Support.Runtime;

internal struct OpsLaunchWire
{
    public byte Side;
    public float X, Z, Start, End;
}

internal struct OpsSatelliteWire
{
    public byte Side;
    public byte Tier;
    public float StationX, StationZ;
    public float BurnFromX, BurnFromZ;
    public float BurnStart, BurnEnd;
    public float BurnCooldownUntil;
    public float DazzledUntil;
}

/// <summary>A jam or hack over the ground: JAM RADAR, AD NET DOWN or BLACKOUT. Both sides get it, for the pilots who fly through it.</summary>
internal struct OpsJamWire
{
    public WarOpsActionId Action;
    public byte JammerSide;
    public int ZoneId;
    public float X;
    public float Z;
    public float RadiusM;
    public float UntilGameTime;
}

/// <summary>One module of a FOB as peers see it: its radial plot (to lay out the field kit) and its truck.</summary>
internal struct OpsModuleWire
{
    public byte Module;
    /// <summary>OpsService.ModuleEnRoute, ModuleStanding, ModuleLost or ModuleOut (out on, or back from, a mission).</summary>
    public byte State;
    public sbyte PlotRing;
    public sbyte PlotSide;
    public float PlotX, PlotZ, PlotYaw;
    /// <summary>Persistent id of the module's truck; 0 = none.</summary>
    public uint TruckId;
    /// <summary>Game time an inbound truck should park; 0 = not inbound.</summary>
    public float Eta;

    public OpsPlot Plot => new OpsPlot((OpsModule)Module, PlotRing, PlotSide, PlotX, PlotZ, PlotYaw);
}

/// <summary>A FOB as peers see it. Every peer gets every base (their art stands in the world); Tracked says
/// whether the peer's side has found it, which is all an enemy base's map marker may show.</summary>
internal sealed class OpsBaseWire
{
    public int Id;
    public ulong Owner;
    public string OwnerName = string.Empty;
    public byte Side;
    public float X, Z, Heading;
    public int Seed, ZoneId;
    public bool Moving, Tracked;
    /// <summary>Game time the last inbound truck should park; 0 = none inbound.</summary>
    public float Until;
    /// <summary>What stands, as the host counts it (returning trucks count).</summary>
    public OpsDoctrineState Doctrine;
    /// <summary>Live perimeter defenders (emplacements + security escorts) currently alive vs deployed.</summary>
    public byte DefendersAlive, DefendersTotal;
    /// <summary>12-bit mask of damaged localized field-work seats (bits 0..11 of OpsBaseLayout.WorkSlots).</summary>
    public ushort BreachedMask;
    /// <summary>What the owner's authorizations let this base do, as the host resolved it (grades; every tier cleared for AI).</summary>
    public OpsAuthority Authority = OpsAuthority.Cleared;
    public OpsModuleWire[] Modules = Array.Empty<OpsModuleWire>();
    /// <summary>The base's OPS site ids by WarOpsSiteKind; 0 = none.</summary>
    public int[] SiteIds = Array.Empty<int>();
    /// <summary>For the owner's side only: how far its data centre was traced at <see cref="TraceAt"/> (<see cref="OpsTrace"/>).</summary>
    public float Trace, TraceAt;
    /// <summary>For the owner's side only: where its SOF team waits in the field, and until when. TeamUntil 0 = no team.</summary>
    public float TeamX, TeamZ, TeamUntil;

    /// <summary>What the base is doing, read from its modules. <paramref name="scratch"/> is reused, so no list is allocated.</summary>
    public OpsFobStatus Status(List<OpsFobModule> scratch)
    {
        scratch.Clear();
        for (int i = 0; i < Modules.Length; i++)
        {
            OpsModuleWire m = Modules[i];
            scratch.Add(new OpsFobModule((OpsModule)m.Module, m.State == OpsService.ModuleStanding || m.State == OpsService.ModuleOut,
                m.State == OpsService.ModuleEnRoute, m.Eta));
        }
        return OpsFobStatus.Read(scratch, Moving);
    }

    public bool TryGetModule(OpsModule module, out OpsModuleWire m)
    {
        for (int i = 0; i < Modules.Length; i++)
        {
            if (Modules[i].Module != (byte)module) continue;
            m = Modules[i];
            return true;
        }
        m = default;
        return false;
    }

    /// <summary>Levels built per branch line, the skill line last, lost ones too (they keep their slot); returns the core level built.</summary>
    public byte BuiltLevels(byte[] levels)
    {
        Array.Clear(levels, 0, levels.Length);
        byte core = 0;
        for (int i = 0; i < Modules.Length; i++)
        {
            ref readonly OpsModuleDef d = ref OpsDoctrine.Def((OpsModule)Modules[i].Module);
            if (d.IsCore) { if (d.Level > core) core = d.Level; }
            else if (d.Branch < levels.Length && d.Level > levels[d.Branch]) levels[d.Branch] = d.Level;
        }
        return core;
    }
}

internal readonly struct OpsLedgerWire
{
    public readonly ulong Owner;
    public readonly float Balance;
    public readonly float Cap;
    public readonly float RankPerMin;
    public readonly float FobPerMin;
    public readonly byte Rank;

    public float TotalPerMin => RankPerMin + FobPerMin;

    public OpsLedgerWire(ulong owner, float balance, float cap, float rankPerMin, float fobPerMin, byte rank)
    {
        Owner = owner;
        Balance = balance;
        Cap = cap;
        RankPerMin = rankPerMin;
        FobPerMin = fobPerMin;
        Rank = rank;
    }

    /// <summary>
    /// This ledger with its own income run on for a while: how a client keeps the last snapshot current, and how the
    /// host tells whether clients still show the right balance.
    /// </summary>
    public OpsLedgerWire After(float seconds) =>
        new OpsLedgerWire(Owner, OpsEconomy.AdvanceOp(Balance, Cap, TotalPerMin, seconds), Cap, RankPerMin, FobPerMin, Rank);
}

[NetworkMessage]
internal struct OpsSnapshotMessage
{
    public byte Protocol;
    public int Revision;
    public bool OpsWithoutFob;
    public WarOpsSiteView[] Sites;
    public OpsJamWire[] Jams;
    public OpsBaseWire[] Bases;
    public OpsLaunchWire[] Launches;
    public OpsSatelliteWire[] Satellites;
    public OpsLedgerWire[] Ledgers;
}

[NetworkMessage]
internal struct OpsCallRequestMessage
{
    public byte Protocol;
    public byte Side;
    public byte ActionId;
    public byte Mode;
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
    /// <summary>The answer to the player's own call or order, not news.</summary>
    public bool Answer;
    /// <summary>A call went through (its answer chimes); a notice about the player's FOB leaves it false.</summary>
    public bool Accepted;
    /// <summary><see cref="HudTone"/> of the line.</summary>
    public byte Tone;
    public string CausalSentence;
}

/// <summary>A player's order to their own FOB; the host finds the base from the sender.</summary>
[NetworkMessage]
internal struct OpsBaseOrderMessage
{
    public byte Protocol;
    public byte Side;
    /// <summary>OpsService.OrderFound, OrderBuild, OrderRelocate, OrderDismantle, OrderReinforce, OrderRepositionSat or OrderDroneTruck.</summary>
    public byte Order;
    public byte Module;
    /// <summary>Where to found or move the base; 0,0 = let the host pick.</summary>
    public float X;
    public float Z;
}

/// <summary>
/// Multiplayer messages of the OPS board: the host sends each side its own picture, late joiners included, and checks and
/// answers clients' mission calls and FOB orders.
/// </summary>
internal sealed class OpsNet : ISceneService
{
    public const byte ProtocolVersion = 14;
    private const int MaxLaunches = 16;
    private const int MaxSatellites = 16;
    private const int MaxLedgers = 64;

    private const float CallIntervalSeconds = 0.35f;
    private const int MaxSites = 128;
    private const int MaxJams = 32;
    private const int MaxBases = 48;
    private const int MaxSiteKinds = 6;
    private const int MaxNameLength = 24;
    private const int MaxLabelLength = 32;
    private const int MaxSentenceLength = 160;

    private readonly SenderThrottle callThrottle = new SenderThrottle(64);
    private readonly Dictionary<byte, OpsSnapshotMessage> sideSnapshots = new Dictionary<byte, OpsSnapshotMessage>(4);
    private OpsService owner;

    internal void Configure(OpsService service) => owner = service;

    public void ResetForScene()
    {
        callThrottle.Clear();
    }

    internal void OnClientState(bool active)
    {
        if (!active && !GameAccess.IsServer() && owner != null)
            owner.ClearRemoteState();
    }

    internal void OnServerState(bool active)
    {
        if (!active) callThrottle.Clear();
    }

    internal void OnPeerDisconnected(INetworkPlayer peer)
    {
        if (peer == null) return;
        callThrottle.Remove(NetChannels.PeerKey(peer));
        if (peer.TryGetPlayer<Player>(out Player p) && p != null)
        {
            ulong id = PlayerIdentity.Of(p);
            if (id != PlayerIdentity.None) callThrottle.Remove(id);
        }
    }

    internal void OnServerAuthenticated(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || player == null || player.IsHost || owner == null) return;
        SendSnapshotTo(player);
        if (NetHub.Live != null) NetHub.Live.ScheduleJoinReplay(player, SendSnapshotTo, 2.0f, 8.0f);
    }

    internal void SendSnapshotTo(INetworkPlayer player)
    {
        if (TryGetPeerSide(player, out byte peerSide)) player.Send(BuildSnapshotForSide(peerSide));
    }

    /// <summary>The side a remote player may see (0 = none yet). False for the host itself and for peers not ready to receive.</summary>
    private bool TryGetPeerSide(INetworkPlayer player, out byte peerSide)
    {
        peerSide = 0;
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || owner == null ||
            player == null || !player.IsAuthenticated || !player.IsConnected || player.IsHost)
            return false;

        NetworkManagerNuclearOption net = GameAccess.NetworkManagerOrNull;
        NetworkServer server = net != null ? net.Server : null;
        if (server == null || !server.Active || ReferenceEquals(player, server.LocalPlayer)) return false;

        if (player.TryGetPlayer<Player>(out Player p) && p != null && p.HQ != null)
            peerSide = owner.SideOf(p.HQ);
        return true;
    }

    internal void BroadcastSnapshots()
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        NetworkManagerNuclearOption net = GameAccess.NetworkManagerOrNull;
        NetworkServer server = net != null ? net.Server : null;
        if (server == null || !server.Active) return;

        // Everyone on a side gets the same picture, so each side's is built once per broadcast.
        sideSnapshots.Clear();
        IReadOnlyList<INetworkPlayer> players = server.AuthenticatedPlayers;
        for (int i = 0; i < players.Count; i++)
        {
            if (!TryGetPeerSide(players[i], out byte peerSide)) continue;
            if (!sideSnapshots.TryGetValue(peerSide, out OpsSnapshotMessage msg))
                sideSnapshots[peerSide] = msg = BuildSnapshotForSide(peerSide);
            players[i].Send(msg);
        }
        sideSnapshots.Clear();
    }

    private OpsSnapshotMessage BuildSnapshotForSide(byte peerSide) => new OpsSnapshotMessage
    {
        Protocol = ProtocolVersion,
        Revision = owner.OpsRevision,
        OpsWithoutFob = SupportFrontState.OpsWithoutFob,
        Sites = owner.ExportSitesForSide(peerSide),
        Jams = owner.ExportActiveJams(),
        Bases = owner.ExportBasesForSide(peerSide),
        Launches = owner.ExportLaunches(peerSide),
        Satellites = owner.ExportSatellitesForSide(peerSide),
        Ledgers = owner.ExportLedgersForSide(peerSide),
    };

    internal bool SendCallRequest(
        byte side, WarOpsActionId actionId, int zoneId, int linkId, int unitId, float x, float z, byte mode)
    {
        if (GameAccess.IsServer() || side == 0 || !float.IsFinite(x) || !float.IsFinite(z)) return false;
        NetworkManagerNuclearOption net = GameAccess.NetworkManagerOrNull;
        NetworkClient client = net != null ? net.Client : null;
        if (!NetHub.CanSendToServer(client)) return false;

        client.Player.Send(new OpsCallRequestMessage
        {
            Protocol = ProtocolVersion,
            Side = side,
            ActionId = (byte)actionId,
            Mode = mode,
            ZoneId = zoneId,
            LinkId = linkId,
            UnitId = unitId,
            X = x,
            Z = z,
        });
        return true;
    }

    internal bool SendBaseOrder(byte side, byte order, byte module, float x, float z)
    {
        if (GameAccess.IsServer() || side == 0 || !float.IsFinite(x) || !float.IsFinite(z)) return false;
        NetworkManagerNuclearOption net = GameAccess.NetworkManagerOrNull;
        NetworkClient client = net != null ? net.Client : null;
        if (!NetHub.CanSendToServer(client)) return false;

        client.Player.Send(new OpsBaseOrderMessage
        {
            Protocol = ProtocolVersion,
            Side = side,
            Order = order,
            Module = module,
            X = x,
            Z = z,
        });
        return true;
    }

    internal void ReceiveSnapshot(INetworkPlayer sender, OpsSnapshotMessage msg)
    {
        if (GameAccess.IsServer() || !MissionManager.IsRunning || !MissionProfile.AllowsModule("support") || owner == null) return;
        if (msg.Protocol != ProtocolVersion || !NetHub.IsCurrentServerPeer(sender)) return;
        owner.ApplyRemoteSnapshot(msg.Revision, msg.Sites, msg.Jams, msg.Bases, msg.Launches, msg.Satellites, msg.OpsWithoutFob, msg.Ledgers);
    }

    internal void ReceiveCallRequest(INetworkPlayer sender, OpsCallRequestMessage msg)
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || !MissionProfile.AllowsModule("support") || owner == null) return;
        if (msg.Protocol != ProtocolVersion || !NetChannels.TryResolveSender(sender, out Player player) || player.HQ == null) return;

        float now = Time.unscaledTime;
        callThrottle.Prune(now);
        if (!callThrottle.Allow(NetChannels.SenderKey(sender, player), now, CallIntervalSeconds))
        {
            SendReply(sender, false, "OPS rate-limited. Wait a moment");
            return;
        }

        byte playerSide = owner.SideOf(player.HQ);
        if (playerSide == 0 || msg.Side != playerSide)
        {
            SendReply(sender, false, "Cannot call OPS for another faction");
            return;
        }

        if (!OpsOrders.Valid((WarOpsActionId)msg.ActionId, msg.Mode) || !float.IsFinite(msg.X) || !float.IsFinite(msg.Z))
        {
            SendReply(sender, false, "Invalid OPS parameters");
            return;
        }

        WarOpsResult res = owner.ExecuteActionFromNet(
            playerSide, PlayerIdentity.Of(player), (WarOpsActionId)msg.ActionId, msg.ZoneId, msg.LinkId, msg.UnitId, msg.X, msg.Z, msg.Mode);
        SendReply(sender, res.Accepted, res.CausalSentence);
    }

    /// <summary>Host: a line for one client's HUD, through the message that answers their calls.</summary>
    internal void SendNotice(Player player, HudTone tone, string msg)
    {
        if (player != null && !string.IsNullOrEmpty(msg)) SendReply(player.Owner, false, msg, tone);
    }

    /// <summary>Host: the same line for every joined player on the sides <paramref name="to"/> picks, but <paramref name="told"/>.</summary>
    internal void SendSideNotice(Func<byte, bool> to, HudTone tone, string msg, ulong told, bool chime)
    {
        if (!GameAccess.IsServer() || string.IsNullOrEmpty(msg)) return;
        NetworkManagerNuclearOption net = GameAccess.NetworkManagerOrNull;
        NetworkServer server = net != null ? net.Server : null;
        if (server == null || !server.Active) return;
        IReadOnlyList<INetworkPlayer> players = server.AuthenticatedPlayers;
        for (int i = 0; i < players.Count; i++)
        {
            if (!TryGetPeerSide(players[i], out byte side) || side == 0 || !to(side)) continue;
            if (told != PlayerIdentity.None && players[i].TryGetPlayer<Player>(out Player p) && p != null && PlayerIdentity.Of(p) == told) continue;
            SendReply(players[i], chime, msg, tone);
        }
    }

    internal void ReceiveBaseOrder(INetworkPlayer sender, OpsBaseOrderMessage msg)
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || !MissionProfile.AllowsModule("support") || owner == null) return;
        if (msg.Protocol != ProtocolVersion || !NetChannels.TryResolveSender(sender, out Player player) || player.HQ == null) return;

        float now = Time.unscaledTime;
        callThrottle.Prune(now);
        if (!callThrottle.Allow(NetChannels.SenderKey(sender, player), now, CallIntervalSeconds))
        {
            SendReply(sender, false, "OPS rate-limited. Wait a moment");
            return;
        }

        byte playerSide = owner.SideOf(player.HQ);
        if (playerSide == 0 || msg.Side != playerSide)
        {
            SendReply(sender, false, "Cannot order another faction's FOB");
            return;
        }
        if (!float.IsFinite(msg.X) || !float.IsFinite(msg.Z))
        {
            SendReply(sender, false, "Invalid FOB order");
            return;
        }

        ulong id = PlayerIdentity.Of(player);
        string displayName = NetText.Clip(player.GetDisplayName(PlayerNameContext.ChatOrLeaderboard), MaxNameLength);
        bool accepted = owner.BaseOrderServer(playerSide, id, displayName,
            msg.Order, msg.Module, msg.X, msg.Z, out string sentence);
        SendReply(sender, accepted, sentence);
    }

    internal void ReceiveCallReply(INetworkPlayer sender, OpsCallReplyMessage reply)
    {
        if (GameAccess.IsServer() || !MissionManager.IsRunning || !MissionProfile.AllowsModule("support") || owner == null) return;
        if (reply.Protocol != ProtocolVersion || !NetHub.IsCurrentServerPeer(sender)) return;
        owner.ApplyRemoteReply(reply.Answer, reply.Accepted, reply.Tone <= (byte)HudTone.Warning ? (HudTone)reply.Tone : HudTone.Caution,
            NetText.Clip(reply.CausalSentence, MaxSentenceLength));
    }

    private static void SendReply(INetworkPlayer peer, bool accepted, string sentence, HudTone? tone = null)
    {
        if (peer == null || !peer.IsAuthenticated || !peer.IsConnected) return;
        peer.Send(new OpsCallReplyMessage
        {
            Protocol = ProtocolVersion,
            Answer = tone == null,
            Accepted = accepted,
            Tone = (byte)(tone ?? (accepted ? HudTone.Ready : HudTone.Caution)),
            CausalSentence = NetText.Clip(sentence, MaxSentenceLength),
        });
    }

    internal static void WriteSnapshot(NetworkWriter w, OpsSnapshotMessage msg)
    {
        w.WriteByte(msg.Protocol);
        w.WritePackedInt32(msg.Revision);
        w.WriteBoolean(msg.OpsWithoutFob);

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
            w.WriteSingle(FiniteOrZero(s.ActiveUntil));
            w.WriteSingle(FiniteOrZero(s.CooldownUntil));
            w.WriteSingle(FiniteOrZero(s.RebuildAt));
            w.WriteBoolean(s.RebuildPriority);
            w.WriteSingle(FiniteOrZero(s.TargetX));
            w.WriteSingle(FiniteOrZero(s.TargetZ));
            w.WriteByte(s.Stage);
            w.WriteByte(s.Tier);
            w.WriteByte(s.Phase);
            w.WriteSingle(FiniteOrZero(s.PhaseUntil));
            w.WriteByte((byte)s.ActiveAction);
            w.WriteByte(s.Mode);
            w.WriteSingle(FiniteOrZero(s.ActiveFrom));
            w.WriteSingle(FiniteOrZero(s.TargetRadiusM));
            w.WriteSingle(FiniteOrZero(s.EffectAt));
            w.WritePackedUInt32(s.TargetUnit);
        }

        OpsJamWire[] jams = msg.Jams ?? Array.Empty<OpsJamWire>();
        int jc = Math.Min(jams.Length, MaxJams);
        w.WritePackedInt32(jc);
        for (int i = 0; i < jc; i++)
        {
            OpsJamWire j = jams[i];
            w.WriteByte((byte)j.Action);
            w.WriteByte(j.JammerSide);
            w.WritePackedInt32(j.ZoneId);
            w.WriteSingle(FiniteOrZero(j.X));
            w.WriteSingle(FiniteOrZero(j.Z));
            w.WriteSingle(FiniteOrZero(j.RadiusM));
            w.WriteSingle(FiniteOrZero(j.UntilGameTime));
        }

        OpsBaseWire[] bases = msg.Bases ?? Array.Empty<OpsBaseWire>();
        int bc = Math.Min(bases.Length, MaxBases);
        w.WritePackedInt32(bc);
        for (int i = 0; i < bc; i++) WriteBase(w, bases[i]);
        int lc = Math.Min(msg.Launches?.Length ?? 0, MaxLaunches);
        w.WriteByte((byte)lc);
        for (int i = 0; i < lc; i++)
        {
            OpsLaunchWire a = msg.Launches[i];
            w.WriteByte(a.Side);
            w.WriteSingle(FiniteOrZero(a.X));
            w.WriteSingle(FiniteOrZero(a.Z));
            w.WriteSingle(FiniteOrZero(a.Start));
            w.WriteSingle(FiniteOrZero(a.End));
        }

        int satC = Math.Min(msg.Satellites?.Length ?? 0, MaxSatellites);
        w.WriteByte((byte)satC);
        for (int i = 0; i < satC; i++)
        {
            OpsSatelliteWire sat = msg.Satellites[i];
            w.WriteByte(sat.Side);
            w.WriteByte(sat.Tier);
            w.WriteSingle(FiniteOrZero(sat.StationX));
            w.WriteSingle(FiniteOrZero(sat.StationZ));
            w.WriteSingle(FiniteOrZero(sat.BurnFromX));
            w.WriteSingle(FiniteOrZero(sat.BurnFromZ));
            w.WriteSingle(FiniteOrZero(sat.BurnStart));
            w.WriteSingle(FiniteOrZero(sat.BurnEnd));
            w.WriteSingle(FiniteOrZero(sat.BurnCooldownUntil));
            w.WriteSingle(FiniteOrZero(sat.DazzledUntil));
        }

        OpsLedgerWire[] ledgers = msg.Ledgers ?? Array.Empty<OpsLedgerWire>();
        int ledC = Math.Min(ledgers.Length, MaxLedgers);
        w.WriteByte((byte)ledC);
        for (int i = 0; i < ledC; i++)
        {
            OpsLedgerWire l = ledgers[i];
            w.WriteUInt64(l.Owner);
            w.WriteSingle(FiniteOrZero(l.Balance));
            w.WriteSingle(FiniteOrZero(l.Cap));
            w.WriteSingle(FiniteOrZero(l.RankPerMin));
            w.WriteSingle(FiniteOrZero(l.FobPerMin));
            w.WriteByte(l.Rank);
        }
    }

    private static void WriteBase(NetworkWriter w, OpsBaseWire b)
    {
        w.WritePackedInt32(b.Id);
        w.WriteUInt64(b.Owner);
        w.WriteString(NetText.Clip(b.OwnerName, MaxNameLength));
        w.WriteByte(b.Side);
        w.WriteSingle(FiniteOrZero(b.X));
        w.WriteSingle(FiniteOrZero(b.Z));
        w.WriteSingle(FiniteOrZero(b.Heading));
        w.WriteInt32(b.Seed);
        w.WritePackedInt32(b.ZoneId);
        w.WriteBoolean(b.Moving);
        w.WriteBoolean(b.Tracked);
        w.WriteSingle(FiniteOrZero(b.Until));
        OpsDoctrineState d = b.Doctrine;
        w.WriteByte(d.Core);
        w.WriteByte(d.Fires);
        w.WriteByte(d.Space);
        w.WriteByte(d.Cyber);
        w.WriteByte(d.Sof);
        w.WriteByte(d.Built);
        w.WriteByte(d.Skill);
        w.WriteByte(d.Fortify);
        w.WriteByte(d.Security);
        w.WriteByte(b.DefendersAlive);
        w.WriteByte(b.DefendersTotal);
        w.WriteUInt16(b.BreachedMask);
        OpsAuthority auth = b.Authority ?? OpsAuthority.Cleared;
        w.WriteByte(auth.Space);
        w.WriteByte(auth.Cyber);
        w.WriteByte(auth.Sof);
        w.WriteByte((byte)(auth.C2Up ? 1 : 0));
        OpsModuleWire[] modules = b.Modules ?? Array.Empty<OpsModuleWire>();
        int mc = Math.Min(modules.Length, OpsDoctrine.ModuleCount);
        w.WriteByte((byte)mc);
        for (int i = 0; i < mc; i++)
        {
            OpsModuleWire m = modules[i];
            w.WriteByte(m.Module);
            w.WriteByte(m.State);
            w.WriteSByte(m.PlotRing);
            w.WriteSByte(m.PlotSide);
            w.WriteSingle(FiniteOrZero(m.PlotX));
            w.WriteSingle(FiniteOrZero(m.PlotZ));
            w.WriteSingle(FiniteOrZero(m.PlotYaw));
            w.WriteUInt32(m.TruckId);
            w.WriteSingle(FiniteOrZero(m.Eta));
        }
        int[] siteIds = b.SiteIds ?? Array.Empty<int>();
        int sc = Math.Min(siteIds.Length, MaxSiteKinds);
        w.WriteByte((byte)sc);
        for (int i = 0; i < sc; i++) w.WritePackedInt32(siteIds[i]);
        w.WriteSingle(FiniteOrZero(b.Trace));
        w.WriteSingle(FiniteOrZero(b.TraceAt));
        w.WriteSingle(FiniteOrZero(b.TeamX));
        w.WriteSingle(FiniteOrZero(b.TeamZ));
        w.WriteSingle(FiniteOrZero(b.TeamUntil));
    }

    private static bool TryReadBase(NetworkReader r, out OpsBaseWire b)
    {
        b = new OpsBaseWire
        {
            Id = r.ReadPackedInt32(),
            Owner = r.ReadUInt64(),
            OwnerName = NetText.Clip(r.ReadString(), MaxNameLength) ?? string.Empty,
            Side = r.ReadByte(),
            X = FiniteOrZero(r.ReadSingle()),
            Z = FiniteOrZero(r.ReadSingle()),
            Heading = FiniteOrZero(r.ReadSingle()),
            Seed = r.ReadInt32(),
            ZoneId = r.ReadPackedInt32(),
            Moving = r.ReadBoolean(),
            Tracked = r.ReadBoolean(),
            Until = FiniteOrZero(r.ReadSingle()),
        };
        byte core = Level(r.ReadByte()), fires = Level(r.ReadByte()), space = Level(r.ReadByte());
        byte cyber = Level(r.ReadByte()), sof = Level(r.ReadByte()), built = Math.Min(r.ReadByte(), (byte)OpsDoctrine.ModuleCount);
        byte skill = Level(r.ReadByte()), fortify = Level(r.ReadByte()), security = Level(r.ReadByte());
        b.Doctrine = new OpsDoctrineState(core, fires, space, cyber, sof, built, skill, fortify, security);
        b.DefendersAlive = r.ReadByte();
        b.DefendersTotal = r.ReadByte();
        if (b.DefendersAlive > b.DefendersTotal) b.DefendersAlive = b.DefendersTotal;
        b.BreachedMask = (ushort)(r.ReadUInt16() & ((1 << OpsBaseLayout.WorkSlotCount) - 1));
        b.Authority = OpsAuthority.Of(r.ReadByte(), r.ReadByte(), r.ReadByte());
        if (r.ReadByte() != 0) b.Authority = b.Authority.WithC2();
        int mc = r.ReadByte();
        if (mc > OpsDoctrine.ModuleCount) return false;
        var modules = mc > 0 ? new OpsModuleWire[mc] : Array.Empty<OpsModuleWire>();
        int kept = 0;
        uint seenModMask = 0u;
        for (int i = 0; i < mc; i++)
        {
            var m = new OpsModuleWire
            {
                Module = r.ReadByte(),
                State = r.ReadByte(),
                PlotRing = r.ReadSByte(),
                PlotSide = r.ReadSByte(),
                PlotX = FiniteOrZero(r.ReadSingle()),
                PlotZ = FiniteOrZero(r.ReadSingle()),
                PlotYaw = FiniteOrZero(r.ReadSingle()),
                TruckId = r.ReadUInt32(),
                Eta = FiniteOrZero(r.ReadSingle()),
            };
            if (OpsDoctrine.IsValid(m.Module) && m.State <= OpsService.ModuleOut && (seenModMask & (1u << m.Module)) == 0u)
            {
                seenModMask |= 1u << m.Module;
                modules[kept++] = m;
            }
        }
        if (kept < modules.Length) Array.Resize(ref modules, kept);
        b.Modules = modules;
        int sc = r.ReadByte();
        if (sc > MaxSiteKinds) return false;
        var siteIds = new int[MaxSiteKinds];
        for (int i = 0; i < sc; i++) siteIds[i] = r.ReadPackedInt32();
        b.SiteIds = siteIds;
        b.Trace = FiniteOrZero(r.ReadSingle());
        b.TraceAt = FiniteOrZero(r.ReadSingle());
        b.TeamX = FiniteOrZero(r.ReadSingle());
        b.TeamZ = FiniteOrZero(r.ReadSingle());
        b.TeamUntil = FiniteOrZero(r.ReadSingle());
        return true;
    }

    private static byte Level(byte v) => Math.Min(v, OpsDoctrine.MaxLevel);

    internal static OpsSnapshotMessage ReadSnapshot(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        var drop = new OpsSnapshotMessage { Protocol = protocol };
        if (protocol != ProtocolVersion) return drop;

        int rev = r.ReadPackedInt32();
        bool opsWithoutFob = r.ReadBoolean();
        // A clamped count would leave unread records in the next field. Reject the entire snapshot.
        int sc = r.ReadPackedInt32();
        if ((uint)sc > MaxSites) return default;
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
            float activeUntil = r.ReadSingle();
            float cooldownUntil = r.ReadSingle();
            float rebuildAt = r.ReadSingle();
            bool rebuildPriority = r.ReadBoolean();
            float tx = r.ReadSingle();
            float tz = r.ReadSingle();
            byte stage = r.ReadByte();
            byte tier = r.ReadByte();
            byte phase = r.ReadByte();
            float phaseUntil = r.ReadSingle();
            WarOpsActionId action = (WarOpsActionId)r.ReadByte();
            byte mode = r.ReadByte();
            float activeFrom = FiniteOrZero(r.ReadSingle());
            float targetRadius = FiniteOrZero(r.ReadSingle());
            float effectAt = FiniteOrZero(r.ReadSingle());
            uint targetUnit = r.ReadPackedUInt32();
            sites[i] = new WarOpsSiteView(
                id,
                side,
                kind <= (byte)WarOpsSiteKind.SofCamp ? (WarOpsSiteKind)kind : WarOpsSiteKind.EwTruck,
                fam <= (byte)WarOpsFamily.Sof ? (WarOpsFamily)fam : WarOpsFamily.Cyber,
                zoneId,
                FiniteOrZero(x),
                FiniteOrZero(z),
                float.IsFinite(hp) ? Math.Clamp(hp, 0f, 1f) : 0f,
                alive,
                label,
                FiniteOrZero(activeUntil),
                FiniteOrZero(cooldownUntil),
                FiniteOrZero(rebuildAt),
                rebuildPriority,
                FiniteOrZero(tx),
                FiniteOrZero(tz),
                stage <= 3 ? stage : (byte)0,
                Math.Min(tier, (byte)3),
                phase <= WarOpsSiteView.PhaseMoving ? phase : WarOpsSiteView.PhaseReady,
                FiniteOrZero(phaseUntil), action, OpsOrders.Valid(action, mode) ? mode : (byte)0, activeFrom,
                targetRadius, effectAt, targetUnit);
        }

        int jc = r.ReadPackedInt32();
        if ((uint)jc > MaxJams) return default;
        var jams = jc > 0 ? new OpsJamWire[jc] : Array.Empty<OpsJamWire>();
        for (int i = 0; i < jc; i++)
        {
            var action = (WarOpsActionId)r.ReadByte();
            byte side = r.ReadByte();
            int zoneId = r.ReadPackedInt32();
            float x = r.ReadSingle();
            float z = r.ReadSingle();
            float rad = r.ReadSingle();
            float until = r.ReadSingle();
            jams[i] = new OpsJamWire
            {
                Action = action is WarOpsActionId.AdNetDown or WarOpsActionId.CommsBlackout ? action : WarOpsActionId.JamRadar,
                JammerSide = side,
                ZoneId = zoneId,
                X = FiniteOrZero(x),
                Z = FiniteOrZero(z),
                RadiusM = float.IsFinite(rad) ? Math.Max(0f, rad) : 5000f,
                UntilGameTime = FiniteOrZero(until),
            };
        }

        int bc = r.ReadPackedInt32();
        if ((uint)bc > MaxBases) return default;
        var bases = bc > 0 ? new OpsBaseWire[bc] : Array.Empty<OpsBaseWire>();
        for (int i = 0; i < bc; i++)
            if (!TryReadBase(r, out bases[i])) return default;

        int lc = r.ReadByte();
        if (lc > MaxLaunches) return default;
        var launches = lc > 0 ? new OpsLaunchWire[lc] : Array.Empty<OpsLaunchWire>();
        for (int i = 0; i < lc; i++)
            launches[i] = new OpsLaunchWire
            {
                Side = r.ReadByte(), X = FiniteOrZero(r.ReadSingle()), Z = FiniteOrZero(r.ReadSingle()),
                Start = FiniteOrZero(r.ReadSingle()), End = FiniteOrZero(r.ReadSingle()),
            };

        int satC = r.ReadByte();
        if (satC > MaxSatellites) return default;
        var satellites = satC > 0 ? new OpsSatelliteWire[satC] : Array.Empty<OpsSatelliteWire>();
        for (int i = 0; i < satC; i++)
            satellites[i] = new OpsSatelliteWire
            {
                Side = r.ReadByte(),
                Tier = Math.Min(r.ReadByte(), OpsDoctrine.MaxLevel),
                StationX = FiniteOrZero(r.ReadSingle()),
                StationZ = FiniteOrZero(r.ReadSingle()),
                BurnFromX = FiniteOrZero(r.ReadSingle()),
                BurnFromZ = FiniteOrZero(r.ReadSingle()),
                BurnStart = FiniteOrZero(r.ReadSingle()),
                BurnEnd = FiniteOrZero(r.ReadSingle()),
                BurnCooldownUntil = FiniteOrZero(r.ReadSingle()),
                DazzledUntil = FiniteOrZero(r.ReadSingle()),
            };

        int ledC = r.ReadByte();
        if (ledC > MaxLedgers) return default;
        var ledgers = ledC > 0 ? new OpsLedgerWire[ledC] : Array.Empty<OpsLedgerWire>();
        for (int i = 0; i < ledC; i++)
        {
            ulong owner = r.ReadUInt64();
            float balance = MathF.Max(0f, FiniteOrZero(r.ReadSingle()));
            float cap = MathF.Max(0f, FiniteOrZero(r.ReadSingle()));
            float rankPerMin = MathF.Max(0f, FiniteOrZero(r.ReadSingle()));
            float fobPerMin = MathF.Max(0f, FiniteOrZero(r.ReadSingle()));
            byte rank = Math.Min(r.ReadByte(), (byte)OpsEconomy.MaxRank);
            ledgers[i] = new OpsLedgerWire(owner, balance, cap, rankPerMin, fobPerMin, rank);
        }

        return new OpsSnapshotMessage
        {
            Protocol = protocol, Revision = rev, OpsWithoutFob = opsWithoutFob,
            Sites = sites, Jams = jams, Bases = bases, Launches = launches, Satellites = satellites,
            Ledgers = ledgers,
        };
    }

    internal static void WriteCallRequest(NetworkWriter w, OpsCallRequestMessage m)
    {
        w.WriteByte(m.Protocol);
        w.WriteByte(m.Side);
        w.WriteByte(m.ActionId);
        w.WriteByte(m.Mode);
        w.WritePackedInt32(m.ZoneId);
        w.WritePackedInt32(m.LinkId);
        w.WritePackedInt32(m.UnitId);
        w.WriteSingle(FiniteOrZero(m.X));
        w.WriteSingle(FiniteOrZero(m.Z));
    }

    internal static OpsCallRequestMessage ReadCallRequest(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new OpsCallRequestMessage { Protocol = protocol };
        return new OpsCallRequestMessage
        {
            Protocol = protocol, Side = r.ReadByte(), ActionId = r.ReadByte(), Mode = r.ReadByte(),
            ZoneId = r.ReadPackedInt32(), LinkId = r.ReadPackedInt32(), UnitId = r.ReadPackedInt32(),
            X = r.ReadSingle(), Z = r.ReadSingle(),
        };
    }

    internal static void WriteCallReply(NetworkWriter w, OpsCallReplyMessage m)
    {
        w.WriteByte(m.Protocol);
        w.WriteBoolean(m.Answer);
        w.WriteBoolean(m.Accepted);
        w.WriteByte(m.Tone);
        w.WriteString(NetText.Clip(m.CausalSentence, MaxSentenceLength));
    }

    internal static OpsCallReplyMessage ReadCallReply(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new OpsCallReplyMessage { Protocol = protocol };
        return new OpsCallReplyMessage
        {
            Protocol = protocol,
            Answer = r.ReadBoolean(),
            Accepted = r.ReadBoolean(),
            Tone = r.ReadByte(),
            CausalSentence = NetText.Clip(r.ReadString(), MaxSentenceLength),
        };
    }

    internal static void WriteBaseOrder(NetworkWriter w, OpsBaseOrderMessage m)
    {
        w.WriteByte(m.Protocol);
        w.WriteByte(m.Side);
        w.WriteByte(m.Order);
        w.WriteByte(m.Module);
        w.WriteSingle(FiniteOrZero(m.X));
        w.WriteSingle(FiniteOrZero(m.Z));
    }

    internal static OpsBaseOrderMessage ReadBaseOrder(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new OpsBaseOrderMessage { Protocol = protocol };
        return new OpsBaseOrderMessage
        {
            Protocol = protocol,
            Side = r.ReadByte(),
            Order = r.ReadByte(),
            Module = r.ReadByte(),
            X = r.ReadSingle(),
            Z = r.ReadSingle(),
        };
    }

    private static float FiniteOrZero(float v) => float.IsFinite(v) ? v : 0f;
}
