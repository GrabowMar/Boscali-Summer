using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Runtime;

[NetworkMessage]
internal struct ProgressionSubmit
{
    public byte Protocol, Perk;
    public uint Scene, Token;
    public int Generation;
}

[NetworkMessage]
internal struct ProgressionSnapshot
{
    public const byte Snapshot = 0, Unlocked = 1, Denied = 2;

    public byte Protocol, EarnedPoints, Rank, Result, MaximumPoints, EngineMap;
    public uint PerkMask, Scene, Token, PlaneId;
    public int Score, Generation, ScorePerPoint;
}

[NetworkMessage]
internal struct PlaneTuneRequest
{
    public byte Protocol, Mode;
    public uint AircraftId;
}

[NetworkMessage]
internal struct PlaneTuneState
{
    public byte Protocol, Mode, Accepted;
    public uint AircraftId;
}

[NetworkMessage]
internal struct CrestSubmit
{
    public byte Protocol, Shape, Division, Charge, Accent, Field, Second, Ink, Number, Paint;
}

[NetworkMessage]
internal struct CrestState
{
    public byte Protocol, Shape, Division, Charge, Accent, Field, Second, Ink, Number, Paint;
    public ulong Owner;
}

/// <summary>
/// Network messages for skill unlocks, engine map changes and squadron crests on tails; the host checks each request and
/// replays crests and engine maps to late joiners.
/// </summary>
internal sealed class ProgressionNet : MonoBehaviour
{
    internal const byte ProtocolVersion = 8, QueryOnly = byte.MaxValue;
    private const float QueryInterval = 1f, IntentInterval = 0.25f, CrestHostInterval = 2f, CrestPublishInterval = 2.5f;
    private const int MaximumSenders = 64, MaximumGreeted = 64;

    private ProgressionManager manager;
    private float nextCrestPublish;
    private uint scene, token;
    private ulong requestedPlayer;
    private FactionHQ requestedHq;
    private readonly Dictionary<ulong, float> lastTuneChange = new Dictionary<ulong, float>();
    private readonly Dictionary<uint, byte> tunes = new Dictionary<uint, byte>();
    private readonly List<uint> staleTunes = new List<uint>(16);
    private readonly SenderThrottle nextQuery = new SenderThrottle(MaximumSenders);
    private readonly SenderThrottle nextIntent = new SenderThrottle(MaximumSenders);
    internal readonly CrestBoard Crests = new CrestBoard();
    private readonly SenderThrottle nextCrest = new SenderThrottle(MaximumSenders);
    private readonly HashSet<INetworkPlayer> greeted = new HashSet<INetworkPlayer>();
    private readonly List<KeyValuePair<ulong, CrestBoard.Entry>> replay = new List<KeyValuePair<ulong, CrestBoard.Entry>>(CrestBoard.Capacity);
    private bool crestPublished;
    private EmblemDesign publishedDesign;
    private EmblemPaint publishedPaint;

    internal void ResetScene()
    {
        scene++; requestedPlayer = PlayerIdentity.None; requestedHq = null;
        lastTuneChange.Clear(); tunes.Clear(); nextQuery.Clear(); nextIntent.Clear();
        nextCrest.Clear(); greeted.Clear(); crestPublished = false;
        // A joining client loads its mission after the host's join replay: keep those crests while connected.
        if (!ConnectedClient()) Crests.Clear();
    }

    private static bool ConnectedClient()
    {
        NetworkClient client = GameAccess.IsServer() ? null : Client();
        return client != null && client.Active && client.IsConnected;
    }

    internal bool HasTunes => tunes.Count > 0;
    internal byte TuneFor(Aircraft aircraft) => aircraft != null && tunes.TryGetValue(aircraft.persistentID.Id, out byte mode) ? mode : (byte)0;

    internal void AcceptSnapshotTune(uint aircraftId, byte mode)
    {
        if (aircraftId == 0 || !PlaneEngineMap.IsDefined(mode)) return;
        StoreTune(aircraftId, mode);
    }

    private void StoreTune(uint aircraftId, byte mode)
    {
        if (tunes.Count >= 128 && !tunes.ContainsKey(aircraftId))
        {
            PruneStaleTunes();
            if (tunes.Count >= 128) return;
        }
        tunes[aircraftId] = mode;
    }

    private void PruneStaleTunes()
    {
        staleTunes.Clear();
        foreach (KeyValuePair<uint, byte> pair in tunes)
        {
            var id = new PersistentID { Id = pair.Key };
            if (!UnitRegistry.TryGetUnit<Aircraft>(id, out Aircraft aircraft) || aircraft == null || aircraft.disabled)
                staleTunes.Add(pair.Key);
        }
        for (int i = 0; i < staleTunes.Count; i++) tunes.Remove(staleTunes[i]);
        staleTunes.Clear();
    }

    public void Configure(ProgressionManager progression, ModuleContext ctx)
    {
        manager = progression;
        ctx.BindPeerAuth(OnClientAuthenticated);
        ctx.BindPeerDisconnect(OnPeerDisconnected);
        NetHub.ServerStateChanged -= OnServerState;
        NetHub.ServerStateChanged += OnServerState;
        NetHub.ClientStateChanged -= OnClientState;
        NetHub.ClientStateChanged += OnClientState;
        ctx.OnTeardown(Teardown);
        NetworkManagerNuclearOption nm = GameAccess.NetworkManagerOrNull;
        if (nm != null && nm.Server != null && nm.Server.Active) OnServerState(true);
        ctx.AddNetMessage<ProgressionSubmit>(WriteSubmit, ReadSubmit, onServer: ReceiveSubmit);
        ctx.AddNetMessage<ProgressionSnapshot>(WriteSnapshot, ReadSnapshot, onClient: ReceiveSnapshot);
        ctx.AddNetMessage<PlaneTuneRequest>(WriteTuneRequest, ReadTuneRequest, onServer: ReceivePlaneTune);
        ctx.AddNetMessage<PlaneTuneState>(WriteTuneState, ReadTuneState, onClient: ReceivePlaneTuneState);
        ctx.AddNetMessage<CrestSubmit>(WriteCrestSubmit, ReadCrestSubmit, onServer: ReceiveCrestSubmit);
        ctx.AddNetMessage<CrestState>(WriteCrestState, ReadCrestState, onClient: ReceiveCrestState);
    }

    internal void Teardown()
    {
        NetHub.ServerStateChanged -= OnServerState;
        NetHub.ClientStateChanged -= OnClientState;
        ResetScene();
    }

    private void OnServerState(bool active)
    {
        greeted.Clear();
        if (!active)
        {
            nextCrest.Clear();
            Crests.Clear();
            crestPublished = false;
        }
    }

    private void OnClientState(bool active)
    {
        if (active || GameAccess.IsServer()) return;
        // Scene rebinds preserve the join replay, a disconnected server must not.
        Crests.Clear();
        crestPublished = false;
    }

    private void OnPeerDisconnected(INetworkPlayer player)
    {
        if (player == null) return;
        greeted.Remove(player);
        ulong peerKey = NetChannels.PeerKey(player);
        nextQuery.Remove(peerKey);
        nextIntent.Remove(peerKey);
        nextCrest.Remove(peerKey);
        if (player.TryGetPlayer<Player>(out Player p) && p != null)
        {
            ulong id = PlayerIdentity.Of(p);
            if (id != PlayerIdentity.None)
            {
                nextQuery.Remove(id);
                nextIntent.Remove(id);
                nextCrest.Remove(id);
                lastTuneChange.Remove(id);
            }
        }
        var hub = NetHub.Live;
        while (Crests.RemovePublisher(player, out ulong owner))
            if (hub != null) hub.Broadcast(CrestStateOf(owner, EmblemDesign.Default, EmblemPaint.Off), excludeLocalPlayer: true);
    }

    private void ReplayCrests(INetworkPlayer sender)
    {
        if (greeted.Count >= MaximumGreeted) greeted.Clear();
        if (!greeted.Add(sender)) return;
        Crests.CopyTo(replay);
        try
        {
            for (int i = 0; i < replay.Count; i++)
                SendTo(sender, CrestStateOf(replay[i].Key, replay[i].Value.Design, replay[i].Value.Paint));
        }
        finally { replay.Clear(); }
    }

    private void OnClientAuthenticated(INetworkPlayer sender)
    {
        if (!GameAccess.IsServer() || sender == null || !sender.IsConnected || !sender.IsAuthenticated || sender.IsHost) return;
        if (CrestActive) ReplayCrests(sender);
        if (ProgressionActive && tunes.Count > 0)
        {
            staleTunes.Clear();
            foreach (KeyValuePair<uint, byte> pair in tunes)
            {
                var id = new PersistentID { Id = pair.Key };
                if (!UnitRegistry.TryGetUnit<Aircraft>(id, out Aircraft aircraft) || aircraft == null || aircraft.disabled)
                {
                    staleTunes.Add(pair.Key);
                    continue;
                }
                if (PlaneEngineMap.IsDefined(pair.Value))
                    SendTo(sender, new PlaneTuneState { Protocol = ProtocolVersion, AircraftId = pair.Key, Mode = pair.Value, Accepted = 1 });
            }
            for (int i = 0; i < staleTunes.Count; i++) tunes.Remove(staleTunes[i]);
            staleTunes.Clear();
        }
    }

    private static bool ProgressionActive =>
        MissionProfile.AllowsModule("progression") && (WingSettings.Instance == null || WingSettings.Instance.ProgressionEnabled.Value);

    private static bool CrestActive => ProgressionActive || MissionProfile.AllowsModule("squad");

    internal void RequestPlaneTune(Aircraft aircraft, int mode)
    {
        if (!ProgressionActive || aircraft == null || mode < 0 || mode > byte.MaxValue || !PlaneEngineMap.IsDefined((byte)mode) ||
            !GameManager.GetLocalPlayer<Player>(out Player local) || local == null || local.Aircraft != aircraft) return;
        if (GameAccess.IsServer())
        {
            manager.ReportTune(ApplyPlaneTune(local, aircraft.persistentID.Id, (byte)mode), aircraft.persistentID.Id);
            return;
        }
        NetworkClient client = Client();
        if (NetHub.Live != null && NetHub.CanSendToServer(client))
            NetHub.Live.SendToServer(new PlaneTuneRequest { Protocol = ProtocolVersion, AircraftId = aircraft.persistentID.Id, Mode = (byte)mode });
    }

    private void ReceivePlaneTune(INetworkPlayer sender, PlaneTuneRequest request)
    {
        if (!ProgressionActive || !GameAccess.IsServer() || request.Protocol != ProtocolVersion || sender == null ||
            !sender.IsConnected || !sender.IsAuthenticated || !sender.TryGetPlayer<Player>(out Player player) || player == null ||
            !Allow(nextIntent, NetChannels.SenderKey(sender, player), IntentInterval)) return;
        if (!ApplyPlaneTune(player, request.AircraftId, request.Mode))
            SendTo(sender, new PlaneTuneState { Protocol = ProtocolVersion, AircraftId = request.AircraftId, Mode = request.Mode, Accepted = 0 });
    }

    private bool ApplyPlaneTune(Player player, uint aircraftId, byte mode)
    {
        Aircraft aircraft = player != null ? player.Aircraft : null;
        if (aircraft == null || aircraft.persistentID.Id != aircraftId || aircraft.disabled ||
            !aircraft.IsLanded() || !PlaneEngineMap.IsDefined(mode)) return false;
        ulong owner = PlayerIdentity.Of(player);
        if (lastTuneChange.TryGetValue(owner, out float last) && Time.unscaledTime - last < 2f) return false;
        if (lastTuneChange.Count >= 128) lastTuneChange.Clear();
        lastTuneChange[owner] = Time.unscaledTime;
        StoreTune(aircraftId, mode);
        if (NetHub.Live != null)
            NetHub.Live.Broadcast(new PlaneTuneState { Protocol = ProtocolVersion, AircraftId = aircraftId, Mode = mode, Accepted = 1 }, excludeLocalPlayer: true);
        return true;
    }

    private void ReceivePlaneTuneState(INetworkPlayer sender, PlaneTuneState applied)
    {
        if (!ProgressionActive || GameAccess.IsServer() || !NetHub.IsCurrentServerPeer(sender) || applied.Protocol != ProtocolVersion) return;
        if (applied.Accepted == 0) { manager.ReportTune(false, applied.AircraftId); return; }
        if (!PlaneEngineMap.IsDefined(applied.Mode)) return;
        StoreTune(applied.AircraftId, applied.Mode);
        var id = new PersistentID { Id = applied.AircraftId };
        UnitRegistry.TryGetUnit<Aircraft>(id, out Aircraft aircraft);
        if (aircraft != null && GameManager.GetLocalPlayer<Player>(out Player local) && local != null && local.Aircraft == aircraft)
            manager.ReportTune(true, applied.AircraftId);
    }

    internal void PublishCrest(EmblemDesign design, EmblemPaint paint)
    {
        if (!CrestActive) return;
        if (paint == EmblemPaint.Off) design = EmblemDesign.Default;
        if (crestPublished && Time.unscaledTime < nextCrestPublish) return;
        if (!GameManager.GetLocalPlayer<Player>(out Player local) || local == null) return;
        ulong owner = PlayerIdentity.Of(local);
        if (owner == PlayerIdentity.None) return;
        bool same = crestPublished && design == publishedDesign && paint == publishedPaint;
        if (same && (GameAccess.IsServer() || (paint == EmblemPaint.Off ? !Crests.TryGet(owner, out _)
                : Crests.TryGet(owner, out CrestBoard.Entry echo) && echo.Design == design && echo.Paint == paint))) return;
        if (GameAccess.IsServer()) AcceptCrest(owner, design, paint);
        else
        {
            NetworkClient client = Client();
            if (NetHub.Live == null || !NetHub.CanSendToServer(client)) return;
            NetHub.Live.SendToServer(new CrestSubmit
            {
                Protocol = ProtocolVersion, Paint = (byte)paint,
                Shape = design.Shape, Division = design.Division, Charge = design.Charge, Accent = design.Accent,
                Field = design.Field, Second = design.Second, Ink = design.Ink, Number = design.Number,
            });
        }
        crestPublished = true; publishedDesign = design; publishedPaint = paint;
        nextCrestPublish = Time.unscaledTime + (same ? CrestPublishInterval * 4f : CrestPublishInterval);
    }

    private void AcceptCrest(ulong owner, EmblemDesign design, EmblemPaint paint, INetworkPlayer publisher = null)
    {
        if (!Crests.Set(owner, design, paint, publisher)) return;
        if (NetHub.Live != null)
            NetHub.Live.Broadcast(CrestStateOf(owner, design, paint), excludeLocalPlayer: true);
    }

    private static void SendTo<T>(INetworkPlayer player, T message)
    {
        if (NetHub.Live != null) NetHub.Live.SendTo(player, message);
        else player.Send(message);
    }

    private static NetworkClient Client() { NetworkManagerNuclearOption n = GameAccess.NetworkManagerOrNull; return n != null ? n.Client : null; }

    private static CrestState CrestStateOf(ulong owner, EmblemDesign design, EmblemPaint paint) =>
        new CrestState
        {
            Protocol = ProtocolVersion, Owner = owner, Paint = (byte)paint,
            Shape = design.Shape, Division = design.Division, Charge = design.Charge, Accent = design.Accent,
            Field = design.Field, Second = design.Second, Ink = design.Ink, Number = design.Number,
        };

    private void ReceiveCrestSubmit(INetworkPlayer sender, CrestSubmit submit)
    {
        if (!CrestActive || !GameAccess.IsServer() || submit.Protocol != ProtocolVersion || sender == null || !sender.IsConnected || !sender.IsAuthenticated ||
            !sender.TryGetPlayer<Player>(out Player player) || player == null) return;
        ulong owner = PlayerIdentity.Of(player);
        if (owner == PlayerIdentity.None || !CrestBoard.TryDecode(submit.Shape, submit.Division, submit.Charge,
                submit.Accent, submit.Field, submit.Second, submit.Ink, submit.Number, submit.Paint,
                out EmblemDesign design, out EmblemPaint paint) || !Allow(nextCrest, owner, CrestHostInterval)) return;
        AcceptCrest(owner, design, paint, sender);
        if (sender.SceneIsReady && sender.HasCharacter) ReplayCrests(sender);
    }

    private void ReceiveCrestState(INetworkPlayer sender, CrestState state)
    {
        if (!CrestActive || GameAccess.IsServer() || !NetHub.IsCurrentServerPeer(sender) ||
            state.Protocol != ProtocolVersion || state.Owner == PlayerIdentity.None ||
            !CrestBoard.TryDecode(state.Shape, state.Division, state.Charge, state.Accent, state.Field,
                state.Second, state.Ink, state.Number, state.Paint, out EmblemDesign design, out EmblemPaint paint)) return;
        Crests.Set(state.Owner, design, paint);
    }

    public void Submit(byte authorizationId)
    {
        if (!ProgressionActive) return;
        if (!GameManager.GetLocalPlayer<Player>(out Player local) || local == null) { manager.ReportOffline(); return; }
        if (GameAccess.IsServer()) { manager.Apply(manager.Handle(local, authorizationId), PlayerIdentity.Of(local)); return; }
        NetworkClient client = Client();
        if (NetHub.Live == null || !NetHub.CanSendToServer(client))
        { manager.ReportOffline(); return; }
        requestedPlayer = PlayerIdentity.Of(local); requestedHq = local.HQ;
        NetHub.Live.SendToServer(new ProgressionSubmit
        {
            Protocol = ProtocolVersion, Perk = authorizationId, Scene = scene, Token = ++token, Generation = manager.Generation(local),
        });
    }

    private void ReceiveSubmit(INetworkPlayer sender, ProgressionSubmit submit)
    {
        if (!ProgressionActive || !GameAccess.IsServer() ||
            sender == null || !sender.IsConnected || !sender.IsAuthenticated || !sender.TryGetPlayer<Player>(out Player player) || player == null) return;
        ulong playerId = PlayerIdentity.Of(player);
        if (playerId == PlayerIdentity.None || !Allow(submit.Perk == QueryOnly ? nextQuery : nextIntent, playerId,
                submit.Perk == QueryOnly ? QueryInterval : IntentInterval)) return;
        if (submit.Protocol != ProtocolVersion || (submit.Perk != QueryOnly && !AuthorizationCatalog.IsDefined(submit.Perk))) return;
        bool oldCareer = submit.Perk != QueryOnly && submit.Generation != manager.Generation(player);
        ProgressionSnapshot snapshot = manager.Handle(player, oldCareer ? QueryOnly : submit.Perk);
        if (oldCareer) snapshot.Result = ProgressionSnapshot.Denied;
        snapshot.Scene = submit.Scene; snapshot.Token = submit.Token;
        SendTo(sender, snapshot);
    }

    private bool Allow(SenderThrottle limits, ulong id, float interval)
    {
        float now = Time.unscaledTime;
        nextQuery.Prune(now); nextIntent.Prune(now); nextCrest.Prune(now);
        return limits.Allow(id, now, interval);
    }

    private void ReceiveSnapshot(INetworkPlayer sender, ProgressionSnapshot snapshot)
    {
        if (!ProgressionActive || GameAccess.IsServer() || !NetHub.IsCurrentServerPeer(sender) ||
            snapshot.Protocol != ProtocolVersion || snapshot.Scene != scene || snapshot.Token != token) return;
        if (snapshot.EarnedPoints > 20 || snapshot.MaximumPoints > 20) return;
        if (!PlaneEngineMap.IsDefined(snapshot.EngineMap)) snapshot.EngineMap = PlaneEngineMap.Stock;
        ulong localId = GameManager.GetLocalPlayer<Player>(out Player local) && local != null ? PlayerIdentity.Of(local) : PlayerIdentity.None;
        if (localId == PlayerIdentity.None || localId != requestedPlayer || local.HQ != requestedHq) return;
        manager.Apply(snapshot, localId);
    }

    private static void WriteSubmit(NetworkWriter writer, ProgressionSubmit value)
    {
        writer.WriteByte(value.Protocol); writer.WriteByte(value.Perk);
        writer.WritePackedUInt32(value.Scene); writer.WritePackedUInt32(value.Token); writer.WritePackedInt32(value.Generation);
    }

    private static ProgressionSubmit ReadSubmit(NetworkReader reader)
    {
        byte protocol = reader.ReadByte();
        if (protocol != ProtocolVersion) return new ProgressionSubmit { Protocol = protocol };
        return new ProgressionSubmit
        {
            Protocol = protocol, Perk = reader.ReadByte(), Scene = reader.ReadPackedUInt32(),
            Token = reader.ReadPackedUInt32(), Generation = reader.ReadPackedInt32(),
        };
    }

    private static void WriteSnapshot(NetworkWriter writer, ProgressionSnapshot value)
    {
        writer.WriteByte(value.Protocol); writer.WritePackedUInt32(value.PerkMask); writer.WritePackedInt32(value.Score);
        writer.WriteByte(value.EarnedPoints); writer.WriteByte(value.Rank); writer.WriteByte(value.Result);
        writer.WritePackedInt32(value.Generation); writer.WritePackedUInt32(value.Scene); writer.WritePackedUInt32(value.Token);
        writer.WritePackedInt32(value.ScorePerPoint); writer.WriteByte(value.MaximumPoints);
        writer.WritePackedUInt32(value.PlaneId); writer.WriteByte(value.EngineMap);
    }

    private static ProgressionSnapshot ReadSnapshot(NetworkReader reader)
    {
        byte protocol = reader.ReadByte();
        if (protocol != ProtocolVersion) return new ProgressionSnapshot { Protocol = protocol };
        return new ProgressionSnapshot
        {
            Protocol = protocol, PerkMask = reader.ReadPackedUInt32(), Score = reader.ReadPackedInt32(),
            EarnedPoints = reader.ReadByte(), Rank = reader.ReadByte(), Result = reader.ReadByte(),
            Generation = reader.ReadPackedInt32(), Scene = reader.ReadPackedUInt32(), Token = reader.ReadPackedUInt32(),
            ScorePerPoint = reader.ReadPackedInt32(), MaximumPoints = reader.ReadByte(),
            PlaneId = reader.ReadPackedUInt32(), EngineMap = reader.ReadByte(),
        };
    }

    private static void WriteTuneRequest(NetworkWriter writer, PlaneTuneRequest value)
    { writer.WriteByte(value.Protocol); writer.WritePackedUInt32(value.AircraftId); writer.WriteByte(value.Mode); }

    private static PlaneTuneRequest ReadTuneRequest(NetworkReader reader)
    {
        byte protocol = reader.ReadByte();
        if (protocol != ProtocolVersion) return new PlaneTuneRequest { Protocol = protocol };
        return new PlaneTuneRequest { Protocol = protocol, AircraftId = reader.ReadPackedUInt32(), Mode = reader.ReadByte() };
    }

    private static void WriteTuneState(NetworkWriter writer, PlaneTuneState value)
    { writer.WriteByte(value.Protocol); writer.WritePackedUInt32(value.AircraftId); writer.WriteByte(value.Mode); writer.WriteByte(value.Accepted); }

    private static PlaneTuneState ReadTuneState(NetworkReader reader)
    {
        byte protocol = reader.ReadByte();
        if (protocol != ProtocolVersion) return new PlaneTuneState { Protocol = protocol };
        return new PlaneTuneState { Protocol = protocol, AircraftId = reader.ReadPackedUInt32(), Mode = reader.ReadByte(), Accepted = reader.ReadByte() };
    }

    private static void WriteCrestSubmit(NetworkWriter writer, CrestSubmit value)
    {
        writer.WriteByte(value.Protocol);
        writer.WriteByte(value.Shape); writer.WriteByte(value.Division); writer.WriteByte(value.Charge);
        writer.WriteByte(value.Accent); writer.WriteByte(value.Field); writer.WriteByte(value.Second);
        writer.WriteByte(value.Ink); writer.WriteByte(value.Number); writer.WriteByte(value.Paint);
    }

    private static CrestSubmit ReadCrestSubmit(NetworkReader reader)
    {
        byte protocol = reader.ReadByte();
        if (protocol != ProtocolVersion) return new CrestSubmit { Protocol = protocol };
        return new CrestSubmit
        {
            Protocol = protocol, Shape = reader.ReadByte(), Division = reader.ReadByte(), Charge = reader.ReadByte(),
            Accent = reader.ReadByte(), Field = reader.ReadByte(), Second = reader.ReadByte(),
            Ink = reader.ReadByte(), Number = reader.ReadByte(), Paint = reader.ReadByte(),
        };
    }

    private static void WriteCrestState(NetworkWriter writer, CrestState value)
    {
        writer.WriteByte(value.Protocol); writer.WritePackedUInt64(value.Owner);
        writer.WriteByte(value.Shape); writer.WriteByte(value.Division); writer.WriteByte(value.Charge);
        writer.WriteByte(value.Accent); writer.WriteByte(value.Field); writer.WriteByte(value.Second);
        writer.WriteByte(value.Ink); writer.WriteByte(value.Number); writer.WriteByte(value.Paint);
    }

    private static CrestState ReadCrestState(NetworkReader reader)
    {
        byte protocol = reader.ReadByte();
        if (protocol != ProtocolVersion) return new CrestState { Protocol = protocol };
        return new CrestState
        {
            Protocol = protocol, Owner = reader.ReadPackedUInt64(), Shape = reader.ReadByte(), Division = reader.ReadByte(), Charge = reader.ReadByte(),
            Accent = reader.ReadByte(), Field = reader.ReadByte(), Second = reader.ReadByte(),
            Ink = reader.ReadByte(), Number = reader.ReadByte(), Paint = reader.ReadByte(),
        };
    }
}
