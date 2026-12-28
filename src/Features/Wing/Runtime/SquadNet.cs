using System;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>Client to host. <c>HasPilot</c> carries the saved pilot the player picked, with the first queries of a war only.</summary>
[NetworkMessage]
internal struct SquadQuery
{
    public byte Protocol;
    public uint Scene, Token, Revision;
    public bool HasPilot;
    public byte Persona;
    public string Name, Callsign, Background;
}

[NetworkMessage]
internal struct SquadSnapshot
{
    public byte Protocol;
    public uint Scene, Token, Event;
    public PilotView Pilot;
    public bool Hunt;
    public byte Heat;
    public const byte NoHeat = 255;
    public int Bonus, Origin, ActiveIndex, HuntId, War;
    public string Status, Speaker, Chatter;
    public EnemyWingView[] Wings;
    public uint Revision;
    public bool Unchanged;
}

/// <summary>
/// Polls the host for the local player's pilot, HEAT and enemy ace wings, sends the saved pilot they picked to fly, and
/// brings the ace aircraft marks to joined players.
/// </summary>
internal sealed class SquadNet : MonoBehaviour
{
    internal const byte ProtocolVersion = 5;
    private const float FastPoll = 1f, IdlePoll = 5f;
    private SquadManager manager;
    private readonly SenderThrottle nextReply = new SenderThrottle();
    private float lastQuery = -10f;
    private uint scene, token;
    private bool pending, declared;
    private FactionHQ requestedHq;

    internal void Configure(SquadManager owner, ModuleContext ctx)
    {
        manager = owner;
        ctx.BindPeerAuth(OnClientAuthenticated);
        ctx.BindPeerDisconnect(OnPeerDisconnected);
        ctx.Every(0.5f, TickMaintenance, subsystem: "squad", label: "SquadNet");
        ctx.OnTeardown(ResetScene);
        ctx.AddNetMessage<SquadQuery>(WriteQuery, ReadQuery, onServer: ReceiveQuery);
        ctx.AddNetMessage<SquadSnapshot>(WriteSnapshot, ReadSnapshot, onClient: ReceiveSnapshot);
        ctx.AddNetMessage<AceMarksMessage>(AceMarkNet.Write, AceMarkNet.Read,
            onClient: NetChannels.ServerBroadcastHandler<AceMarksMessage>("Squad.AceMarks",
                m => { if (m.Protocol == AceMarkNet.ProtocolVersion) manager.ApplyMarks(m); }, "squad"));
    }

    internal void ResetScene() { ResetClient(); nextReply.Clear(); }
    private void ResetClient() { scene++; pending = declared = false; requestedHq = null; lastQuery = -10f; }

    private void OnPeerDisconnected(INetworkPlayer peer)
    {
        if (peer == null) return;
        nextReply.Remove(NetChannels.PeerKey(peer));
        if (peer.TryGetPlayer<Player>(out Player player) && player != null)
        {
            ulong id = PlayerIdentity.Of(player);
            if (id != PlayerIdentity.None) nextReply.Remove(id);
        }
    }

    private void OnClientAuthenticated(INetworkPlayer sender)
    {
        if (!MissionProfile.AllowsModule("squad") || !GameAccess.IsServer() || !MissionManager.IsRunning ||
            sender == null || !sender.IsAuthenticated || sender.IsHost ||
            !sender.TryGetPlayer<Player>(out Player player) || player == null || player.HQ == null) return;
        SquadSnapshot snapshot = manager.Snapshot(player);
        snapshot.Scene = 0; snapshot.Token = 0;
        if (NetHub.Live != null) NetHub.Live.SendTo(sender, snapshot);
        else sender.Send(snapshot);
    }

    private void TickMaintenance()
    {
        float now = Time.unscaledTime;
        if (pending && now - lastQuery > 5f) { pending = false; manager.ClearLocal("Squad host link unavailable."); }
        nextReply.Prune(now);
    }

    internal void Request(bool fast)
    {
        if (!MissionProfile.AllowsModule("squad")) return;
        if (!GameManager.GetLocalPlayer<Player>(out Player player) || player == null || player.HQ == null)
        { manager.ClearLocal("Join a faction to receive squad intelligence."); return; }
        bool server = GameAccess.IsServer();
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkClient client = server || network == null ? null : network.Client;
        if (!server && (client == null || !client.Active || !client.IsConnected ||
            client.Player == null || !client.Player.IsAuthenticated || NetHub.Live == null))
        { manager.ClearLocal("Squad host link unavailable."); return; }
        if (requestedHq != player.HQ) { ResetClient(); requestedHq = player.HQ; manager.ClearLocal("Receiving squad intelligence."); }
        if (pending || Time.unscaledTime - lastQuery < (fast || server ? FastPoll : IdlePoll)) return;
        lastQuery = Time.unscaledTime;
        if (server)
        {
            SquadSnapshot local = manager.Snapshot(player);
            if (local.Revision != manager.AppliedRevision) manager.Apply(local, PlayerIdentity.Of(player));
            return;
        }
        pending = true;
        var query = new SquadQuery { Protocol = ProtocolVersion, Scene = scene, Token = ++token, Revision = manager.AppliedRevision };
        CustomPilotRecord saved = declared ? null : WingSavedPilots.Picked();
        if (saved != null)
        {
            query.HasPilot = true;
            query.Name = saved.Name; query.Callsign = saved.Callsign; query.Background = saved.Background; query.Persona = (byte)saved.Persona;
        }
        NetHub.Live.SendToServer(query);
    }

    private void ReceiveQuery(INetworkPlayer sender, SquadQuery query)
    {
        if (!MissionProfile.AllowsModule("squad") || !GameAccess.IsServer() || !MissionManager.IsRunning ||
            !NetChannels.TryResolveSender(sender, out Player player)) return;
        ulong id = PlayerIdentity.Of(player);
        float now = Time.unscaledTime;
        if (id == PlayerIdentity.None || !nextReply.Allow(id, now, 0.75f) || query.Protocol != ProtocolVersion) return;
        if (query.HasPilot && !sender.IsHost)
            manager.Declare(player, PlayerPilot.Accept(query.Name, query.Callsign, query.Persona, query.Background));
        SquadSnapshot snapshot = manager.Snapshot(player);
        if (query.Revision != 0 && query.Revision == snapshot.Revision)
            snapshot = new SquadSnapshot { Protocol = ProtocolVersion, Revision = snapshot.Revision, Unchanged = true };
        snapshot.Scene = query.Scene; snapshot.Token = query.Token;
        if (NetHub.Live != null) NetHub.Live.SendTo(sender, snapshot);
        else sender.Send(snapshot);
        if (NetHub.Live != null) NetHub.Live.SendTo(sender, manager.MarksFor(player));
    }

    private void ReceiveSnapshot(INetworkPlayer sender, SquadSnapshot snapshot)
    {
        if (!MissionProfile.AllowsModule("squad") || GameAccess.IsServer() || !NetHub.IsCurrentServerPeer(sender) ||
            snapshot.Protocol != ProtocolVersion ||
            !GameManager.GetLocalPlayer<Player>(out Player local) || local == null || local.HQ == null) return;
        bool initialPush = snapshot.Scene == 0 && snapshot.Token == 0 && manager.AppliedRevision == 0 &&
            (requestedHq == null || requestedHq == local.HQ);
        if (initialPush)
        {
            requestedHq = local.HQ;
            if (!snapshot.Unchanged) manager.Apply(snapshot, PlayerIdentity.Of(local));
            return;
        }
        if (!pending || snapshot.Scene != scene || snapshot.Token != token || local.HQ != requestedHq) return;
        pending = false;
        declared = true; // the pick of a war is the one at its start; later changes are for the next war
        if (!snapshot.Unchanged) manager.Apply(snapshot, PlayerIdentity.Of(local));
    }

    private static void WriteText(NetworkWriter w, string text) => w.WriteString(NetText.Clip(text, 192));
    private static string ReadText(NetworkReader r) => NetText.Clip(r.ReadString(), 192);
    private static int ReadInt(NetworkReader r, int maximum, ref bool valid)
    {
        int value = r.ReadPackedInt32();
        if (value < 0 || value > maximum) valid = false;
        return value;
    }

    private static void WriteQuery(NetworkWriter w, SquadQuery v)
    {
        w.WriteByte(v.Protocol); w.WritePackedUInt32(v.Scene); w.WritePackedUInt32(v.Token); w.WriteUInt32(v.Revision);
        w.WriteByte(v.HasPilot ? (byte)1 : (byte)0);
        if (!v.HasPilot) return;
        w.WriteByte(v.Persona); WriteText(w, v.Name); WriteText(w, v.Callsign); w.WriteString(NetText.Clip(v.Background, PilotText.BioChars));
    }

    private static SquadQuery ReadQuery(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new SquadQuery { Protocol = protocol };
        var v = new SquadQuery { Protocol = protocol, Scene = r.ReadPackedUInt32(), Token = r.ReadPackedUInt32(), Revision = r.ReadUInt32() };
        if (r.ReadByte() != 1) return v;
        v.HasPilot = true;
        v.Persona = r.ReadByte(); v.Name = ReadText(r); v.Callsign = ReadText(r); v.Background = NetText.Clip(r.ReadString(), PilotText.BioChars);
        return v;
    }

    private static void WriteSnapshot(NetworkWriter w, SquadSnapshot v)
    {
        w.WriteByte(v.Protocol); w.WritePackedUInt32(v.Scene); w.WritePackedUInt32(v.Token);
        w.WriteUInt32(v.Revision); w.WriteByte(v.Unchanged ? (byte)1 : (byte)0);
        if (v.Unchanged) return;
        w.WritePackedUInt32(v.Event);
        WriteText(w, v.Pilot.Name); WriteText(w, v.Pilot.Callsign); WriteText(w, v.Pilot.Status);
        w.WriteString(NetText.Clip(v.Pilot.Background, PilotText.BioChars));
        w.WriteByte(v.Pilot.Respawns ? (byte)1 : (byte)0); w.WritePackedInt32(v.Pilot.Deaths); w.WritePackedInt32(v.Pilot.Generation);
        w.WriteByte((byte)v.Pilot.Persona); w.WritePackedInt32(v.War);
        w.WriteByte(v.Hunt ? (byte)1 : (byte)0); w.WriteByte(v.Heat); w.WritePackedInt32(v.Bonus); w.WritePackedInt32(v.Origin);
        w.WritePackedInt32(v.ActiveIndex + 1); w.WritePackedInt32(v.HuntId);
        WriteText(w, v.Status); WriteText(w, v.Speaker); WriteText(w, v.Chatter);
        int count = Math.Min(8, v.Wings?.Length ?? 0); w.WriteByte((byte)count);
        for (int i = 0; i < count; i++)
        {
            EnemyWingView wing = v.Wings[i];
            WriteText(w, wing.Symbol); WriteText(w, wing.WingName); WriteText(w, wing.AceName);
            w.WritePackedInt32(wing.Tier); WriteText(w, wing.Skill); WriteText(w, wing.Status);
            w.WritePackedInt32(wing.MembersAlive); w.WritePackedInt32(wing.MemberCount);
            WriteText(w, wing.TargetName); w.WritePackedInt32(wing.Returns);
            w.WritePackedInt32(wing.AbilityMask);
        }
    }

    private static SquadSnapshot ReadSnapshot(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new SquadSnapshot { Protocol = protocol };
        var v = new SquadSnapshot
        {
            Protocol = protocol, Scene = r.ReadPackedUInt32(), Token = r.ReadPackedUInt32(),
            Revision = r.ReadUInt32(), Unchanged = r.ReadByte() == 1,
        };
        if (v.Unchanged) return v;
        bool valid = true;
        v.Event = r.ReadPackedUInt32();
        string name = ReadText(r), callsign = ReadText(r), status = ReadText(r), background = NetText.Clip(r.ReadString(), PilotText.BioChars);
        bool respawns = r.ReadByte() == 1; int deaths = ReadInt(r, 10000, ref valid), generation = ReadInt(r, 10001, ref valid);
        int persona = r.ReadByte(); v.War = ReadInt(r, int.MaxValue, ref valid);
        v.Pilot = new PilotView(name, callsign, status, respawns, deaths, generation, background, persona);
        v.Hunt = r.ReadByte() == 1; v.Heat = r.ReadByte(); if (v.Heat > 100 && v.Heat != SquadSnapshot.NoHeat) valid = false; v.Bonus = ReadInt(r, 20, ref valid); v.Origin = ReadInt(r, int.MaxValue, ref valid);
        v.ActiveIndex = ReadInt(r, 8, ref valid) - 1; v.HuntId = ReadInt(r, int.MaxValue, ref valid);
        v.Status = ReadText(r); v.Speaker = ReadText(r); v.Chatter = ReadText(r);
        int count = r.ReadByte();
        if (!valid || count > 8 || v.ActiveIndex >= count) return default;
        v.Wings = new EnemyWingView[count];
        for (int i = 0; i < count; i++)
        {
            string symbol = ReadText(r), wing = ReadText(r), ace = ReadText(r); int tier = ReadInt(r, 5, ref valid);
            string skill = ReadText(r), state = ReadText(r); int alive = ReadInt(r, 4, ref valid), members = ReadInt(r, 4, ref valid);
            string target = ReadText(r); int returns = ReadInt(r, 3, ref valid);
            int abilities = ReadInt(r, 15, ref valid);
            if (!valid || alive > members) return default;
            v.Wings[i] = new EnemyWingView(symbol, wing, ace, tier, skill, state, alive, members, target, returns, abilities);
        }
        return v;
    }
}
