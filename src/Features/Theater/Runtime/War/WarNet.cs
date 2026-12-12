using System;
using System.Collections;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Features.Theater.Runtime.War;

internal struct WarSeatSnapshot
{
    public byte Side;
    public bool HasPlayerSeat;
    public ulong HolderPlayerId;
    public string HolderName;
}

// Only products missing from the authored mission need an explicit, unmodified cycle time.
internal struct WarExtraProduct
{
    public byte Side;
    public string Key;
    public float Interval;
}

[NetworkMessage]
internal struct WarSnapshotMessage
{
    public byte Protocol;
    public WarModelSnapshot Snapshot;
    public WarSeatSnapshot[] Seats;
    public int[] IdleFactories;
    public WarExtraProduct[] ExtraProducts;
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
    PickCabinetChoice = 5,
    AcceptContract = 6,
    CancelContract = 7,
    AdjustProduction = 8,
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
    public int CardSerial;
    public int ChoiceIndex;
    public int ContractId;
    public int ExpectedCount;
    public int FactoryChange;
    public string ProductKey;
    public ulong TargetPlayerId;
    public int RequestId;
    public WarDirective Directive;
}

[NetworkMessage]
internal struct WarOrderReplyMessage
{
    public byte Protocol;
    public int RequestId;
    public bool Accepted;
    public string CausalSentence;
}

internal sealed class WarNet : MonoBehaviour, ISceneService
{
    internal const byte ProtocolVersion = 6;
    private const int MaxIdleFactories = 4096;
    private const int MaxExtraProducts = 1024;

    private const float OrderIntervalSeconds = 0.25f;
    private const int MaxSeats = 16;

    private const int MaxZones = 128;
    private const int MaxLinks = 512;
    private const int MaxRoadPoints = 256;
    private const int MaxFronts = 64;
    private const int MaxRegiments = 256;
    private const int MaxOffensives = 64;
    private const int MaxPools = 16;
    private const int MaxEffects = 256;
    private const int MaxContracts = 64;
    private const int MaxFlares = 32;
    private const int MaxChoices = 4;
    private const int MaxIds = 64;
    private const int MaxNameLength = 64;
    private const int MaxSentenceLength = 160;

    private readonly SenderThrottle orderThrottle = new SenderThrottle(64);
    private WarSpineService owner;
    private int nextRequestId = 1;

    internal void Configure(WarSpineService spine) => owner = spine;

    public void ResetForScene()
    {
        StopAllCoroutines();
        orderThrottle.Clear();
        nextRequestId = 1;
    }

    private void OnDestroy() => ResetForScene();

    internal void OnClientState(bool active)
    {
        if (!active && !GameAccess.IsServer() && owner != null)
            owner.ClearRemoteView();
    }

    internal void OnServerAuthenticated(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || player == null || player.IsHost || owner == null) return;
        SendSnapshot(player);
        StartCoroutine(SendLateJoinSnapshot(player));
    }

    private IEnumerator SendLateJoinSnapshot(INetworkPlayer player)
    {
        yield return new WaitForSecondsRealtime(2.5f);
        SendSnapshot(player);
    }

    internal void SendSnapshot(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || owner == null ||
            !owner.HasGraph || player == null || !player.IsAuthenticated || player.IsHost)
            return;

        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkServer server = network != null ? network.Server : null;
        if (server == null || !server.Active || ReferenceEquals(player, server.LocalPlayer)) return;

        player.Send(new WarSnapshotMessage
        {
            Protocol = ProtocolVersion,
            Snapshot = owner.ExportSnapshot(),
            Seats = owner.ExportSeats(),
            IdleFactories = owner.ExportIdleFactories(),
            ExtraProducts = owner.ExportExtraProducts(),
        });
    }

    internal void BroadcastSnapshot()
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || owner == null || !owner.HasGraph) return;
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkServer server = network != null ? network.Server : null;
        if (server == null || !server.Active) return;

        server.SendToAll(new WarSnapshotMessage
        {
            Protocol = ProtocolVersion,
            Snapshot = owner.ExportSnapshot(),
            Seats = owner.ExportSeats(),
            IdleFactories = owner.ExportIdleFactories(),
            ExtraProducts = owner.ExportExtraProducts(),
        }, authenticatedOnly: true, excludeLocalPlayer: true);
    }

    internal void BroadcastDelta(WarModelDelta delta)
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || delta == null) return;
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkServer server = network != null ? network.Server : null;
        if (server == null || !server.Active) return;

        server.SendToAll(new WarDeltaMessage
        {
            Protocol = ProtocolVersion,
            Delta = delta,
        }, authenticatedOnly: true, excludeLocalPlayer: true);
    }

    internal bool SendOrderToServer(WarOrderMessage msg)
    {
        if (GameAccess.IsServer()) return false;
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkClient client = network != null ? network.Client : null;
        if (client == null || !client.Active || !client.IsConnected ||
            client.Player == null || !client.Player.IsAuthenticated)
            return false;

        msg.Protocol = ProtocolVersion;
        msg.RequestId = nextRequestId >= int.MaxValue ? 1 : nextRequestId++;
        client.Player.Send(msg);
        return true;
    }

    internal void ReceiveSnapshot(INetworkPlayer _, WarSnapshotMessage message)
    {
        if (GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        if (message.Protocol != ProtocolVersion || message.Snapshot == null) return;
        owner.ApplyRemoteSnapshot(message.Snapshot, message.Seats, message.IdleFactories, message.ExtraProducts);
    }

    internal void ReceiveDelta(INetworkPlayer _, WarDeltaMessage message)
    {
        if (GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        if (message.Protocol != ProtocolVersion || message.Delta == null) return;
        owner.ApplyRemoteDelta(message.Delta);
    }

    internal void ReceiveOrder(INetworkPlayer sender, WarOrderMessage msg)
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        if (msg.Protocol != ProtocolVersion || sender == null || !sender.IsAuthenticated || !sender.IsConnected) return;
        if (!sender.TryGetPlayer<Player>(out Player player) || player == null || player.HQ == null) return;

        float now = Time.unscaledTime;
        orderThrottle.Prune(now);
        ulong senderId = PlayerIdentity.Of(player);
        if (!orderThrottle.Allow(senderId, now, OrderIntervalSeconds))
        {
            SendReply(sender, msg.RequestId, false, "Order rate-limited — wait a moment");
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
            BroadcastSnapshot();
    }

    internal void ReceiveOrderReply(INetworkPlayer _, WarOrderReplyMessage reply)
    {
        if (GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        if (reply.Protocol != ProtocolVersion) return;
        owner.ApplyRemoteOrderReply(reply.Accepted, NetText.Clip(reply.CausalSentence, MaxSentenceLength));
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

    internal static void WriteSnapshot(NetworkWriter w, WarSnapshotMessage message)
    {
        w.WriteByte(message.Protocol);
        WarModelSnapshot s = message.Snapshot;
        if (s == null)
        {
            w.WritePackedInt32(0); w.WriteSingle(0f);
            for (int k = 0; k < 10; k++) w.WritePackedInt32(0);
            w.WriteString(string.Empty); w.WritePackedInt32(0);
            w.WritePackedInt32(0); w.WritePackedInt32(0);
            return;
        }
        w.WritePackedInt32(s.Revision); w.WriteSingle(FiniteOrZero(s.GameTime));
        WriteZones(w, s.Zones); WriteLinks(w, s.Links); WriteFronts(w, s.Fronts);
        WriteRegiments(w, s.Regiments); WriteOffensives(w, s.Offensives);
        WritePools(w, s.Pools); WriteEffects(w, s.Effects); WriteSeats(w, message.Seats);
        WriteSides(w, s.Sides); WriteContracts(w, s.Contracts);
        WriteWorldEvent(w, s.WorldEvent); WriteFlares(w, s.Flares);
        int count = Math.Min(message.IdleFactories?.Length ?? 0, MaxIdleFactories);
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++) w.WritePackedInt32(message.IdleFactories[i]);
        int extra = Math.Min(message.ExtraProducts?.Length ?? 0, MaxExtraProducts);
        w.WritePackedInt32(extra);
        for (int i = 0; i < extra; i++)
        {
            WarExtraProduct p = message.ExtraProducts[i];
            w.WriteByte(p.Side);
            w.WriteString(p.Key);
            w.WriteSingle(p.Interval);
        }
    }

    internal static WarSnapshotMessage ReadSnapshot(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        var drop = new WarSnapshotMessage { Protocol = protocol };
        if (protocol != ProtocolVersion) return drop;
        int revision = r.ReadPackedInt32(); float gameTime = r.ReadSingle();
        if (!float.IsFinite(gameTime)) return drop;
        WarZoneSnapshot[] zones = ReadZones(r); WarLinkSnapshot[] links = ReadLinks(r);
        WarFrontSnapshot[] fronts = ReadFronts(r);
        if (fronts == null) return drop;
        WarRegimentSnapshot[] regiments = ReadRegiments(r);
        WarOffensiveSnapshot[] offensives = ReadOffensives(r); WarPoolSnapshot[] pools = ReadPools(r);
        WarEffectSnapshot[] effects = ReadEffects(r); WarSeatSnapshot[] seats = ReadSeats(r);
        WarSideSnapshot[] sides = ReadSides(r); WarContractSnapshot[] contracts = ReadContracts(r);
        bool worldOk = TryReadWorldEvent(r, out WarWorldEventSnapshot worldEvent);
        WarBattleFlare[] flares = ReadFlares(r);
        if (zones == null || links == null || regiments == null || offensives == null ||
            pools == null || effects == null || seats == null || sides == null || contracts == null || !worldOk || flares == null)
            return drop;
        int idleCount = r.ReadPackedInt32();
        if (idleCount < 0 || idleCount > MaxIdleFactories) return drop;
        int[] idle = idleCount == 0 ? Array.Empty<int>() : new int[idleCount];
        for (int i = 0; i < idleCount; i++) idle[i] = r.ReadPackedInt32();
        int extraCount = r.ReadPackedInt32();
        if (extraCount < 0 || extraCount > MaxExtraProducts) return drop;
        var extra = extraCount == 0 ? Array.Empty<WarExtraProduct>() : new WarExtraProduct[extraCount];
        for (int i = 0; i < extra.Length; i++)
        {
            byte side = r.ReadByte();
            string key = r.ReadString();
            float interval = r.ReadSingle();
            if (side == 0 || string.IsNullOrWhiteSpace(key) || key.Length > 128 ||
                !float.IsFinite(interval) || interval <= 0f) return drop;
            extra[i] = new WarExtraProduct { Side = side, Key = key, Interval = interval };
        }
        return new WarSnapshotMessage
        {
            Protocol = protocol, Seats = seats, IdleFactories = idle, ExtraProducts = extra,
            Snapshot = new WarModelSnapshot
            {
                Revision = revision, GameTime = gameTime, Zones = zones, Links = links, Fronts = fronts,
                Regiments = regiments, Offensives = offensives, Pools = pools, Effects = effects,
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
            w.WritePackedInt32(0); w.WritePackedInt32(0); w.WriteSingle(0f);
            for (int k = 0; k < 5; k++) w.WritePackedInt32(0);
            for (int k = 0; k < 6; k++) w.WriteBooleanExtension(false);
            return;
        }
        w.WritePackedInt32(d.BaseRevision); w.WritePackedInt32(d.NewRevision); w.WriteSingle(FiniteOrZero(d.GameTime));
        int zCount = d.ZoneDeltas != null ? Math.Min(d.ZoneDeltas.Length, MaxZones) : 0;
        w.WritePackedInt32(zCount);
        for (int i = 0; i < zCount; i++)
        {
            WarZoneDelta zd = d.ZoneDeltas[i];
            w.WritePackedInt32(zd.ZoneId); w.WriteByte(zd.Owner);
            w.WriteSingle(FiniteOrZero(zd.Strength)); w.WriteSingle(FiniteOrZero(zd.Supply));
            w.WriteSingle(FiniteOrZero(zd.CaptureHoldSeconds)); w.WriteByte(zd.CandidateOwner);
        }
        int lCount = d.LinkDeltas != null ? Math.Min(d.LinkDeltas.Length, MaxLinks) : 0;
        w.WritePackedInt32(lCount);
        for (int i = 0; i < lCount; i++)
        {
            WarLinkDelta ld = d.LinkDeltas[i];
            w.WritePackedInt32(ld.LinkId); w.WriteSingle(FiniteOrZero(ld.SupplyFlow)); w.WriteSingle(FiniteOrZero(ld.EntrenchProgress));
        }
        WritePools(w, d.Pools);
        int rCount = d.RegimentDeltas != null ? Math.Min(d.RegimentDeltas.Length, MaxRegiments) : 0;
        w.WritePackedInt32(rCount);
        for (int i = 0; i < rCount; i++)
        {
            WarRegimentDelta rd = d.RegimentDeltas[i];
            w.WritePackedInt32(rd.RegimentId); w.WriteSingle(FiniteOrZero(rd.Readiness)); w.WriteSingle(FiniteOrZero(rd.EtaSeconds));
        }
        int oCount = d.OffensiveDeltas != null ? Math.Min(d.OffensiveDeltas.Length, MaxOffensives) : 0;
        w.WritePackedInt32(oCount);
        for (int i = 0; i < oCount; i++)
        {
            WarOffensiveDelta od = d.OffensiveDeltas[i];
            w.WritePackedInt32(od.OffensiveId); w.WriteByte((byte)od.Phase);
            w.WriteSingle(FiniteOrZero(od.Progress)); w.WriteSingle(FiniteOrZero(od.BuildUpRemainingS));
        }
        w.WriteBooleanExtension(d.EffectsChanged); if (d.EffectsChanged) WriteEffects(w, d.Effects);
        w.WriteBooleanExtension(d.FrontsChanged); if (d.FrontsChanged) WriteFronts(w, d.Fronts);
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
        int baseRev = r.ReadPackedInt32(); int newRev = r.ReadPackedInt32(); float gameTime = r.ReadSingle();
        if (!float.IsFinite(gameTime)) return drop;
        int zCount = r.ReadPackedInt32();
        if (zCount < 0 || zCount > MaxZones) return drop;
        var zoneDeltas = zCount > 0 ? new WarZoneDelta[zCount] : Array.Empty<WarZoneDelta>();
        for (int i = 0; i < zCount; i++)
        {
            int id = r.ReadPackedInt32(); byte owner = r.ReadByte();
            float strength = r.ReadSingle(); float supply = r.ReadSingle(); float hold = r.ReadSingle(); byte candidate = r.ReadByte();
            if (!float.IsFinite(strength) || !float.IsFinite(supply) || !float.IsFinite(hold)) return drop;
            zoneDeltas[i] = new WarZoneDelta { ZoneId = id, Owner = owner, Strength = strength, Supply = supply, CaptureHoldSeconds = hold, CandidateOwner = candidate };
        }
        int lCount = r.ReadPackedInt32();
        if (lCount < 0 || lCount > MaxLinks) return drop;
        var linkDeltas = lCount > 0 ? new WarLinkDelta[lCount] : Array.Empty<WarLinkDelta>();
        for (int i = 0; i < lCount; i++)
        {
            int id = r.ReadPackedInt32(); float flow = r.ReadSingle(); float entrench = r.ReadSingle();
            if (!float.IsFinite(flow) || !float.IsFinite(entrench)) return drop;
            linkDeltas[i] = new WarLinkDelta { LinkId = id, SupplyFlow = flow, EntrenchProgress = entrench };
        }
        WarPoolSnapshot[] pools = ReadPools(r); if (pools == null) return drop;
        int rCount = r.ReadPackedInt32();
        if (rCount < 0 || rCount > MaxRegiments) return drop;
        var regDeltas = rCount > 0 ? new WarRegimentDelta[rCount] : Array.Empty<WarRegimentDelta>();
        for (int i = 0; i < rCount; i++)
        {
            int regId = r.ReadPackedInt32(); float readiness = r.ReadSingle(); float eta = r.ReadSingle();
            if (!float.IsFinite(readiness) || !float.IsFinite(eta)) return drop;
            regDeltas[i] = new WarRegimentDelta { RegimentId = regId, Readiness = readiness, EtaSeconds = eta };
        }
        int oCount = r.ReadPackedInt32();
        if (oCount < 0 || oCount > MaxOffensives) return drop;
        var offDeltas = oCount > 0 ? new WarOffensiveDelta[oCount] : Array.Empty<WarOffensiveDelta>();
        for (int i = 0; i < oCount; i++)
        {
            int offId = r.ReadPackedInt32(); byte phase = r.ReadByte(); float progress = r.ReadSingle(); float buildUp = r.ReadSingle();
            if (!float.IsFinite(progress) || !float.IsFinite(buildUp)) return drop;
            offDeltas[i] = new WarOffensiveDelta { OffensiveId = offId, Phase = phase <= (byte)WarOffensivePhase.Cooldown ? (WarOffensivePhase)phase : WarOffensivePhase.BuildUp, Progress = progress, BuildUpRemainingS = buildUp };
        }
        bool effectsChanged = r.ReadBooleanExtension(); WarEffectSnapshot[] effects = effectsChanged ? ReadEffects(r) : Array.Empty<WarEffectSnapshot>(); if (effects == null) return drop;
        bool frontsChanged = r.ReadBooleanExtension(); WarFrontSnapshot[] fronts = frontsChanged ? ReadFronts(r) : Array.Empty<WarFrontSnapshot>(); if (fronts == null) return drop;
        bool sidesChanged = r.ReadBooleanExtension(); WarSideSnapshot[] sides = sidesChanged ? ReadSides(r) : Array.Empty<WarSideSnapshot>(); if (sides == null) return drop;
        bool contractsChanged = r.ReadBooleanExtension(); WarContractSnapshot[] contracts = contractsChanged ? ReadContracts(r) : Array.Empty<WarContractSnapshot>(); if (contracts == null) return drop;
        bool worldChanged = r.ReadBooleanExtension(); WarWorldEventSnapshot worldEvent = default; if (worldChanged && !TryReadWorldEvent(r, out worldEvent)) return drop;
        bool flaresChanged = r.ReadBooleanExtension(); WarBattleFlare[] flares = flaresChanged ? ReadFlares(r) : Array.Empty<WarBattleFlare>(); if (flares == null) return drop;
        return new WarDeltaMessage
        {
            Protocol = protocol,
            Delta = new WarModelDelta
            {
                BaseRevision = baseRev, NewRevision = newRev, GameTime = gameTime,
                ZoneDeltas = zoneDeltas, LinkDeltas = linkDeltas, Pools = pools, RegimentDeltas = regDeltas, OffensiveDeltas = offDeltas,
                EffectsChanged = effectsChanged, Effects = effects, FrontsChanged = frontsChanged, Fronts = fronts,
                SidesChanged = sidesChanged, Sides = sides, ContractsChanged = contractsChanged, Contracts = contracts,
                WorldEventChanged = worldChanged, WorldEvent = worldEvent, FlaresChanged = flaresChanged, Flares = flares,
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
        w.WriteByte(m.Doctrine); w.WritePackedInt32(m.CardSerial); w.WritePackedInt32(m.ChoiceIndex); w.WritePackedInt32(m.ContractId);
        w.WritePackedUInt64(m.TargetPlayerId); w.WritePackedInt32(m.RequestId);
        WriteDirective(w, m.Directive);
        if (m.Action == (byte)WarOrderAction.AdjustProduction)
        {
            w.WritePackedInt32(m.ExpectedCount);
            w.WritePackedInt32(m.FactoryChange);
            w.WriteString(m.ProductKey ?? string.Empty);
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
            Doctrine = r.ReadByte(), CardSerial = r.ReadPackedInt32(), ChoiceIndex = r.ReadPackedInt32(), ContractId = r.ReadPackedInt32(),
            TargetPlayerId = r.ReadPackedUInt64(), RequestId = r.ReadPackedInt32(),
            Directive = ReadDirective(r),
        };
        if (order.Action == (byte)WarOrderAction.AdjustProduction)
        {
            order.ExpectedCount = r.ReadPackedInt32();
            order.FactoryChange = r.ReadPackedInt32();
            order.ProductKey = r.ReadString();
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
            list[i] = new WarSeatSnapshot
            {
                Side = side,
                HasPlayerSeat = hasSeat,
                HolderPlayerId = holderId,
                HolderName = holderName,
            };
        }
        return list;
    }

    private static void WriteZones(NetworkWriter w, WarZoneSnapshot[] zones)
    {
        int count = zones != null ? Math.Min(zones.Length, MaxZones) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarZoneSnapshot z = zones[i];
            w.WritePackedInt32(z.Id); w.WriteString(NetText.Clip(z.Name, MaxNameLength)); w.WriteByte((byte)z.Kind);
            w.WriteSingle(FiniteOrZero(z.X)); w.WriteSingle(FiniteOrZero(z.Z)); w.WriteSingle(FiniteOrZero(z.RadiusM));
            w.WriteByte(z.Owner); w.WriteSingle(FiniteOrZero(z.Strength)); w.WriteSingle(FiniteOrZero(z.Supply));
            w.WriteSingle(FiniteOrZero(z.CaptureHoldSeconds)); w.WriteByte(z.CandidateOwner); WriteInts(w, z.LinkIds, MaxIds);
        }
    }

    private static WarZoneSnapshot[] ReadZones(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxZones) return null;
        var list = count > 0 ? new WarZoneSnapshot[count] : Array.Empty<WarZoneSnapshot>();
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadPackedInt32(); string name = NetText.Clip(r.ReadString(), MaxNameLength); byte kind = r.ReadByte();
            float x = r.ReadSingle(); float z = r.ReadSingle(); float radius = r.ReadSingle(); byte owner = r.ReadByte();
            float strength = r.ReadSingle(); float supply = r.ReadSingle(); float hold = r.ReadSingle(); byte candidate = r.ReadByte();
            int[] linkIds = ReadInts(r, MaxIds);
            if (linkIds == null || !float.IsFinite(x) || !float.IsFinite(z) || !float.IsFinite(radius) || !float.IsFinite(strength) || !float.IsFinite(supply) || !float.IsFinite(hold))
                return null;
            list[i] = new WarZoneSnapshot
            {
                Id = id, Name = name, Kind = kind <= (byte)WarZoneKind.OpsSite ? (WarZoneKind)kind : WarZoneKind.Airbase,
                X = x, Z = z, RadiusM = radius, Owner = owner, Strength = strength, Supply = supply,
                CaptureHoldSeconds = hold, CandidateOwner = candidate, LinkIds = linkIds,
            };
        }
        return list;
    }

    private static void WriteLinks(NetworkWriter w, WarLinkSnapshot[] links)
    {
        int count = links != null ? Math.Min(links.Length, MaxLinks) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarLinkSnapshot l = links[i];
            w.WritePackedInt32(l.Id); w.WritePackedInt32(l.ZoneA); w.WritePackedInt32(l.ZoneB);
            w.WriteSingle(FiniteOrZero(l.LengthM)); w.WriteSingle(FiniteOrZero(l.SupplyFlow));
            w.WriteBooleanExtension(l.IsSeaOrAirFallback); w.WriteSingle(FiniteOrZero(l.EntrenchProgress));
            int pts = l.RoadPath != null ? Math.Min(l.RoadPath.Length, MaxRoadPoints) : 0;
            w.WritePackedInt32(pts);
            for (int p = 0; p < pts; p++) { w.WriteSingle(FiniteOrZero(l.RoadPath[p].X)); w.WriteSingle(FiniteOrZero(l.RoadPath[p].Z)); }
        }
    }

    private static WarLinkSnapshot[] ReadLinks(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxLinks) return null;
        var list = count > 0 ? new WarLinkSnapshot[count] : Array.Empty<WarLinkSnapshot>();
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadPackedInt32(); int za = r.ReadPackedInt32(); int zb = r.ReadPackedInt32();
            float len = r.ReadSingle(); float flow = r.ReadSingle(); bool fallback = r.ReadBooleanExtension(); float entrench = r.ReadSingle();
            int ptsCount = r.ReadPackedInt32();
            if (ptsCount < 0 || ptsCount > MaxRoadPoints || !float.IsFinite(len) || !float.IsFinite(flow) || !float.IsFinite(entrench)) return null;
            var pts = ptsCount > 0 ? new WarPoint[ptsCount] : Array.Empty<WarPoint>();
            for (int p = 0; p < ptsCount; p++)
            {
                float px = r.ReadSingle(); float pz = r.ReadSingle();
                if (!float.IsFinite(px) || !float.IsFinite(pz)) return null;
                pts[p] = new WarPoint(px, pz);
            }
            list[i] = new WarLinkSnapshot { Id = id, ZoneA = za, ZoneB = zb, LengthM = len, SupplyFlow = flow, IsSeaOrAirFallback = fallback, EntrenchProgress = entrench, RoadPath = pts };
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
            WriteInts(w, f.LinkIds, MaxIds); WriteInts(w, f.RegimentIds, MaxIds);
            w.WriteByte((byte)f.Posture); w.WritePackedInt32(f.CommanderId); w.WritePackedInt32(f.HqZoneId);
            w.WriteByte((byte)f.Aggressiveness); w.WriteString(NetText.Clip(f.PlanSentence, MaxSentenceLength));
            w.WriteString(NetText.Clip(f.CommanderName, MaxNameLength)); w.WriteByte((byte)f.CommanderTrait);
            w.WriteBooleanExtension(f.HqAlive); w.WriteSingle(FiniteOrZero(f.FrozenUntilGameTime));
            WriteDirective(w, f.Directive);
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
            int[] linkIds = ReadInts(r, MaxIds); int[] regIds = ReadInts(r, MaxIds);
            byte posture = r.ReadByte(); int cmdId = r.ReadPackedInt32(); int hqZone = r.ReadPackedInt32();
            byte agg = r.ReadByte(); string sentence = NetText.Clip(r.ReadString(), MaxSentenceLength);
            string cmdName = NetText.Clip(r.ReadString(), MaxNameLength); byte trait = r.ReadByte();
            bool hqAlive = r.ReadBooleanExtension(); float frozenUntil = r.ReadSingle();
            WarDirective directive = ReadDirective(r);
            if (linkIds == null || regIds == null || !float.IsFinite(frozenUntil) || !directive.IsValid ||
                posture > (byte)WarPosture.FallBack || agg > (byte)WarAggressiveness.Rush) return null;
            list[i] = new WarFrontSnapshot
            {
                Id = id, Side = side, ComponentId = compId, LinkIds = linkIds, RegimentIds = regIds,
                Posture = (WarPosture)posture,
                CommanderId = cmdId, HqZoneId = hqZone,
                Aggressiveness = (WarAggressiveness)agg, Directive = directive,
                PlanSentence = sentence, CommanderName = cmdName,
                CommanderTrait = trait <= (byte)WarCommanderTrait.Quartermaster ? (WarCommanderTrait)trait : WarCommanderTrait.None,
                HqAlive = hqAlive, FrozenUntilGameTime = frozenUntil,
            };
        }
        return list;
    }

    private static void WriteRegiments(NetworkWriter w, WarRegimentSnapshot[] regiments)
    {
        int count = regiments != null ? Math.Min(regiments.Length, MaxRegiments) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarRegimentSnapshot reg = regiments[i];
            w.WritePackedInt32(reg.Id); w.WriteByte(reg.Side); WriteInts(w, reg.UnitIds, MaxIds);
            w.WritePackedInt32(reg.FrontId); w.WriteByte((byte)reg.Role); w.WriteSingle(FiniteOrZero(reg.Readiness));
            w.WritePackedInt32(reg.ZoneId); w.WritePackedInt32(reg.TargetFrontId); w.WriteSingle(FiniteOrZero(reg.EtaSeconds));
        }
    }

    private static WarRegimentSnapshot[] ReadRegiments(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxRegiments) return null;
        var list = count > 0 ? new WarRegimentSnapshot[count] : Array.Empty<WarRegimentSnapshot>();
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadPackedInt32(); byte side = r.ReadByte(); int[] unitIds = ReadInts(r, MaxIds);
            int frontId = r.ReadPackedInt32(); byte role = r.ReadByte(); float readiness = r.ReadSingle();
            int zoneId = r.ReadPackedInt32(); int targetFront = r.ReadPackedInt32(); float eta = r.ReadSingle();
            if (unitIds == null || !float.IsFinite(readiness) || !float.IsFinite(eta)) return null;
            list[i] = new WarRegimentSnapshot
            {
                Id = id, Side = side, UnitIds = unitIds, FrontId = frontId,
                Role = role <= (byte)WarRegimentRole.Reserve ? (WarRegimentRole)role : WarRegimentRole.Line,
                Readiness = readiness, ZoneId = zoneId, TargetFrontId = targetFront, EtaSeconds = eta,
            };
        }
        return list;
    }

    private static void WriteOffensives(NetworkWriter w, WarOffensiveSnapshot[] offensives)
    {
        int count = offensives != null ? Math.Min(offensives.Length, MaxOffensives) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarOffensiveSnapshot o = offensives[i];
            w.WritePackedInt32(o.Id); w.WriteByte(o.Side); w.WritePackedInt32(o.FrontId); WriteInts(w, o.PathZoneIds, 3);
            w.WriteByte((byte)o.Phase); w.WriteSingle(FiniteOrZero(o.Progress)); w.WriteSingle(FiniteOrZero(o.BuildUpRemainingS));
            w.WriteBooleanExtension(o.IsAirAssault);
        }
    }

    private static WarOffensiveSnapshot[] ReadOffensives(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxOffensives) return null;
        var list = count > 0 ? new WarOffensiveSnapshot[count] : Array.Empty<WarOffensiveSnapshot>();
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadPackedInt32(); byte side = r.ReadByte(); int frontId = r.ReadPackedInt32();
            int[] path = ReadInts(r, 3); byte phase = r.ReadByte(); float progress = r.ReadSingle();
            float buildup = r.ReadSingle(); bool air = r.ReadBooleanExtension();
            if (path == null || !float.IsFinite(progress) || !float.IsFinite(buildup)) return null;
            list[i] = new WarOffensiveSnapshot
            {
                Id = id, Side = side, FrontId = frontId, PathZoneIds = path,
                Phase = phase <= (byte)WarOffensivePhase.Cooldown ? (WarOffensivePhase)phase : WarOffensivePhase.BuildUp,
                Progress = progress, BuildUpRemainingS = buildup, IsAirAssault = air,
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
                TargetKind = targetKind <= (byte)WarEffectTargetKind.Unit ? (WarEffectTargetKind)targetKind : WarEffectTargetKind.Side,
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
            WarCabinetCardSnapshot c = s.Card;
            w.WritePackedInt32(c.Serial);
            if (c.Serial <= 0) continue;
            w.WriteByte((byte)c.Kind);
            w.WriteByte(c.Side);
            w.WriteString(NetText.Clip(c.Title, MaxNameLength));
            w.WriteString(NetText.Clip(c.Prompt, MaxSentenceLength));
            w.WriteString(NetText.Clip(c.ArtKey, MaxNameLength));
            w.WriteSingle(FiniteOrZero(c.ExpiresAt));
            w.WritePackedInt32(c.DefaultChoice);
            w.WritePackedInt32(c.ChosenIndex);
            w.WriteString(NetText.Clip(c.ChosenBy, MaxNameLength));
            int cc = c.Choices != null ? Math.Min(c.Choices.Length, MaxChoices) : 0;
            w.WritePackedInt32(cc);
            for (int j = 0; j < cc; j++)
            {
                w.WriteString(NetText.Clip(c.Choices[j].Label, MaxNameLength));
                w.WriteString(NetText.Clip(c.Choices[j].Summary, MaxSentenceLength));
            }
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
            int serial = r.ReadPackedInt32();
            WarCabinetCardSnapshot card = default;
            if (serial > 0)
            {
                byte kind = r.ReadByte();
                byte cSide = r.ReadByte();
                string title = NetText.Clip(r.ReadString(), MaxNameLength);
                string prompt = NetText.Clip(r.ReadString(), MaxSentenceLength);
                string art = NetText.Clip(r.ReadString(), MaxNameLength);
                float exp = r.ReadSingle();
                int def = r.ReadPackedInt32();
                int chosen = r.ReadPackedInt32();
                string chosenBy = NetText.Clip(r.ReadString(), MaxNameLength);
                int cc = r.ReadPackedInt32();
                if (!float.IsFinite(exp) || cc < 0 || cc > MaxChoices) return null;
                var choices = cc > 0 ? new WarCabinetChoiceSnapshot[cc] : Array.Empty<WarCabinetChoiceSnapshot>();
                for (int j = 0; j < cc; j++)
                    choices[j] = new WarCabinetChoiceSnapshot { Label = NetText.Clip(r.ReadString(), MaxNameLength), Summary = NetText.Clip(r.ReadString(), MaxSentenceLength) };
                card = new WarCabinetCardSnapshot
                {
                    Serial = serial, Kind = kind <= (byte)WarCabinetCardKind.HqLost ? (WarCabinetCardKind)kind : WarCabinetCardKind.BaseLost,
                    Side = cSide, Title = title, Prompt = prompt, ArtKey = art, ExpiresAt = exp, DefaultChoice = def, ChosenIndex = chosen, ChosenBy = chosenBy, Choices = choices,
                };
            }
            list[i] = new WarSideSnapshot { Side = side, Morale = morale, Doctrine = doc <= (byte)WarDoctrine.ShadowWar ? (WarDoctrine)doc : WarDoctrine.None, Card = card };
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
            w.WriteSingle(FiniteOrZero(c.X)); w.WriteSingle(FiniteOrZero(c.Z)); w.WriteSingle(FiniteOrZero(c.RadiusM));
            w.WritePackedInt32(c.Money); w.WritePackedInt32(c.Xp);
            w.WriteSingle(FiniteOrZero(c.Progress)); w.WriteSingle(FiniteOrZero(c.ExpiresAt));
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
            float x = r.ReadSingle(); float z = r.ReadSingle(); float rad = r.ReadSingle();
            int money = r.ReadPackedInt32(); int xp = r.ReadPackedInt32();
            float prog = r.ReadSingle(); float exp = r.ReadSingle();
            byte status = r.ReadByte(); ulong pid = r.ReadPackedUInt64(); string pname = NetText.Clip(r.ReadString(), MaxNameLength);
            if (!float.IsFinite(x) || !float.IsFinite(z) || !float.IsFinite(rad) || !float.IsFinite(prog) || !float.IsFinite(exp)) return null;
            list[i] = new WarContractSnapshot
            {
                Id = id, Side = side, Kind = kind <= (byte)WarContractKind.InterceptAsatSof ? (WarContractKind)kind : WarContractKind.Sead,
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
            w.WriteSingle(FiniteOrZero(flares[i].X)); w.WriteSingle(FiniteOrZero(flares[i].Z));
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
            float x = r.ReadSingle(); float z = r.ReadSingle(); int zid = r.ReadPackedInt32(); byte s = r.ReadByte(); float u = r.ReadSingle();
            if (!float.IsFinite(x) || !float.IsFinite(z) || !float.IsFinite(u)) return null;
            list[i] = new WarBattleFlare { X = x, Z = z, ZoneId = zid, Side = s, UntilGameTime = u };
        }
        return list;
    }

    private static float FiniteOrZero(float v) => float.IsFinite(v) ? v : 0f;
}
