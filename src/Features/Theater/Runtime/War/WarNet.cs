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

[NetworkMessage]
internal struct WarSnapshotMessage
{
    public byte Protocol;
    public WarModelSnapshot Snapshot;
}

[NetworkMessage]
internal struct WarDeltaMessage
{
    public byte Protocol;
    public WarModelDelta Delta;
}

internal sealed class WarNet : MonoBehaviour, ISceneService
{
    internal const byte ProtocolVersion = 1;

    private const int MaxZones = 128;
    private const int MaxLinks = 512;
    private const int MaxRoadPoints = 256;
    private const int MaxFronts = 64;
    private const int MaxRegiments = 256;
    private const int MaxOffensives = 64;
    private const int MaxPools = 16;
    private const int MaxEffects = 256;
    private const int MaxIds = 64;
    private const int MaxNameLength = 64;
    private const int MaxSentenceLength = 160;

    private WarSpineService owner;

    internal void Configure(WarSpineService spine) => owner = spine;

    public void ResetForScene() => StopAllCoroutines();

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

    internal void ReceiveSnapshot(INetworkPlayer _, WarSnapshotMessage message)
    {
        if (GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        if (message.Protocol != ProtocolVersion || message.Snapshot == null) return;
        owner.ApplyRemoteSnapshot(message.Snapshot);
    }

    internal void ReceiveDelta(INetworkPlayer _, WarDeltaMessage message)
    {
        if (GameAccess.IsServer() || !MissionManager.IsRunning || owner == null) return;
        if (message.Protocol != ProtocolVersion || message.Delta == null) return;
        owner.ApplyRemoteDelta(message.Delta);
    }

    internal static void WriteSnapshot(NetworkWriter w, WarSnapshotMessage message)
    {
        w.WriteByte(message.Protocol);
        WarModelSnapshot s = message.Snapshot;
        if (s == null)
        {
            w.WritePackedInt32(0);
            w.WriteSingle(0f);
            w.WritePackedInt32(0);
            w.WritePackedInt32(0);
            w.WritePackedInt32(0);
            w.WritePackedInt32(0);
            w.WritePackedInt32(0);
            w.WritePackedInt32(0);
            w.WritePackedInt32(0);
            return;
        }

        w.WritePackedInt32(s.Revision);
        w.WriteSingle(FiniteOrZero(s.GameTime));

        WriteZones(w, s.Zones);
        WriteLinks(w, s.Links);
        WriteFronts(w, s.Fronts);
        WriteRegiments(w, s.Regiments);
        WriteOffensives(w, s.Offensives);
        WritePools(w, s.Pools);
        WriteEffects(w, s.Effects);
    }

    internal static WarSnapshotMessage ReadSnapshot(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        var drop = new WarSnapshotMessage { Protocol = protocol };
        if (protocol != ProtocolVersion) return drop;

        int revision = r.ReadPackedInt32();
        float gameTime = r.ReadSingle();
        if (!float.IsFinite(gameTime)) return drop;

        WarZoneSnapshot[] zones = ReadZones(r);
        WarLinkSnapshot[] links = ReadLinks(r);
        WarFrontSnapshot[] fronts = ReadFronts(r);
        WarRegimentSnapshot[] regiments = ReadRegiments(r);
        WarOffensiveSnapshot[] offensives = ReadOffensives(r);
        WarPoolSnapshot[] pools = ReadPools(r);
        WarEffectSnapshot[] effects = ReadEffects(r);

        if (zones == null || links == null || fronts == null || regiments == null ||
            offensives == null || pools == null || effects == null)
            return drop;

        return new WarSnapshotMessage
        {
            Protocol = protocol,
            Snapshot = new WarModelSnapshot
            {
                Revision = revision,
                GameTime = gameTime,
                Zones = zones,
                Links = links,
                Fronts = fronts,
                Regiments = regiments,
                Offensives = offensives,
                Pools = pools,
                Effects = effects,
            },
        };
    }

    internal static void WriteDelta(NetworkWriter w, WarDeltaMessage message)
    {
        w.WriteByte(message.Protocol);
        WarModelDelta d = message.Delta;
        if (d == null)
        {
            w.WritePackedInt32(0);
            w.WritePackedInt32(0);
            w.WriteSingle(0f);
            w.WritePackedInt32(0);
            w.WritePackedInt32(0);
            w.WritePackedInt32(0);
            w.WriteBooleanExtension(false);
            w.WriteBooleanExtension(false);
            return;
        }

        w.WritePackedInt32(d.BaseRevision);
        w.WritePackedInt32(d.NewRevision);
        w.WriteSingle(FiniteOrZero(d.GameTime));

        int zCount = d.ZoneDeltas != null ? Math.Min(d.ZoneDeltas.Length, MaxZones) : 0;
        w.WritePackedInt32(zCount);
        for (int i = 0; i < zCount; i++)
        {
            WarZoneDelta zd = d.ZoneDeltas[i];
            w.WritePackedInt32(zd.ZoneId);
            w.WriteByte(zd.Owner);
            w.WriteSingle(FiniteOrZero(zd.Strength));
            w.WriteSingle(FiniteOrZero(zd.Supply));
            w.WriteSingle(FiniteOrZero(zd.CaptureHoldSeconds));
            w.WriteByte(zd.CandidateOwner);
        }

        int lCount = d.LinkDeltas != null ? Math.Min(d.LinkDeltas.Length, MaxLinks) : 0;
        w.WritePackedInt32(lCount);
        for (int i = 0; i < lCount; i++)
        {
            WarLinkDelta ld = d.LinkDeltas[i];
            w.WritePackedInt32(ld.LinkId);
            w.WriteSingle(FiniteOrZero(ld.SupplyFlow));
        }

        WritePools(w, d.Pools);
        w.WriteBooleanExtension(d.EffectsChanged);
        if (d.EffectsChanged) WriteEffects(w, d.Effects);
        w.WriteBooleanExtension(d.FrontsChanged);
        if (d.FrontsChanged) WriteFronts(w, d.Fronts);
    }

    internal static WarDeltaMessage ReadDelta(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        var drop = new WarDeltaMessage { Protocol = protocol };
        if (protocol != ProtocolVersion) return drop;

        int baseRev = r.ReadPackedInt32();
        int newRev = r.ReadPackedInt32();
        float gameTime = r.ReadSingle();
        if (!float.IsFinite(gameTime)) return drop;

        int zCount = r.ReadPackedInt32();
        if (zCount < 0 || zCount > MaxZones) return drop;
        var zoneDeltas = zCount > 0 ? new WarZoneDelta[zCount] : Array.Empty<WarZoneDelta>();
        for (int i = 0; i < zCount; i++)
        {
            int id = r.ReadPackedInt32();
            byte owner = r.ReadByte();
            float strength = r.ReadSingle();
            float supply = r.ReadSingle();
            float hold = r.ReadSingle();
            byte candidate = r.ReadByte();
            if (!float.IsFinite(strength) || !float.IsFinite(supply) || !float.IsFinite(hold)) return drop;
            zoneDeltas[i] = new WarZoneDelta
            {
                ZoneId = id,
                Owner = owner,
                Strength = strength,
                Supply = supply,
                CaptureHoldSeconds = hold,
                CandidateOwner = candidate,
            };
        }

        int lCount = r.ReadPackedInt32();
        if (lCount < 0 || lCount > MaxLinks) return drop;
        var linkDeltas = lCount > 0 ? new WarLinkDelta[lCount] : Array.Empty<WarLinkDelta>();
        for (int i = 0; i < lCount; i++)
        {
            int id = r.ReadPackedInt32();
            float flow = r.ReadSingle();
            if (!float.IsFinite(flow)) return drop;
            linkDeltas[i] = new WarLinkDelta { LinkId = id, SupplyFlow = flow };
        }

        WarPoolSnapshot[] pools = ReadPools(r);
        if (pools == null) return drop;

        bool effectsChanged = r.ReadBooleanExtension();
        WarEffectSnapshot[] effects = effectsChanged ? ReadEffects(r) : Array.Empty<WarEffectSnapshot>();
        if (effects == null) return drop;

        bool frontsChanged = r.ReadBooleanExtension();
        WarFrontSnapshot[] fronts = frontsChanged ? ReadFronts(r) : Array.Empty<WarFrontSnapshot>();
        if (fronts == null) return drop;

        return new WarDeltaMessage
        {
            Protocol = protocol,
            Delta = new WarModelDelta
            {
                BaseRevision = baseRev,
                NewRevision = newRev,
                GameTime = gameTime,
                ZoneDeltas = zoneDeltas,
                LinkDeltas = linkDeltas,
                Pools = pools,
                EffectsChanged = effectsChanged,
                Effects = effects,
                FrontsChanged = frontsChanged,
                Fronts = fronts,
            },
        };
    }

    private static void WriteZones(NetworkWriter w, WarZoneSnapshot[] zones)
    {
        int count = zones != null ? Math.Min(zones.Length, MaxZones) : 0;
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++)
        {
            WarZoneSnapshot z = zones[i];
            w.WritePackedInt32(z.Id);
            w.WriteString(NetText.Clip(z.Name, MaxNameLength));
            w.WriteByte((byte)z.Kind);
            w.WriteSingle(FiniteOrZero(z.X));
            w.WriteSingle(FiniteOrZero(z.Z));
            w.WriteSingle(FiniteOrZero(z.RadiusM));
            w.WriteByte(z.Owner);
            w.WriteSingle(FiniteOrZero(z.Strength));
            w.WriteSingle(FiniteOrZero(z.Supply));
            w.WriteSingle(FiniteOrZero(z.CaptureHoldSeconds));
            w.WriteByte(z.CandidateOwner);
            WriteInts(w, z.LinkIds, MaxIds);
        }
    }

    private static WarZoneSnapshot[] ReadZones(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxZones) return null;
        var list = count > 0 ? new WarZoneSnapshot[count] : Array.Empty<WarZoneSnapshot>();
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadPackedInt32();
            string name = NetText.Clip(r.ReadString(), MaxNameLength);
            byte kind = r.ReadByte();
            float x = r.ReadSingle();
            float z = r.ReadSingle();
            float radius = r.ReadSingle();
            byte owner = r.ReadByte();
            float strength = r.ReadSingle();
            float supply = r.ReadSingle();
            float hold = r.ReadSingle();
            byte candidate = r.ReadByte();
            int[] linkIds = ReadInts(r, MaxIds);
            if (linkIds == null || !float.IsFinite(x) || !float.IsFinite(z) ||
                !float.IsFinite(radius) || !float.IsFinite(strength) ||
                !float.IsFinite(supply) || !float.IsFinite(hold))
                return null;
            list[i] = new WarZoneSnapshot
            {
                Id = id,
                Name = name,
                Kind = kind <= (byte)WarZoneKind.OpsSite ? (WarZoneKind)kind : WarZoneKind.Airbase,
                X = x,
                Z = z,
                RadiusM = radius,
                Owner = owner,
                Strength = strength,
                Supply = supply,
                CaptureHoldSeconds = hold,
                CandidateOwner = candidate,
                LinkIds = linkIds,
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
            w.WritePackedInt32(l.Id);
            w.WritePackedInt32(l.ZoneA);
            w.WritePackedInt32(l.ZoneB);
            w.WriteSingle(FiniteOrZero(l.LengthM));
            w.WriteSingle(FiniteOrZero(l.SupplyFlow));
            w.WriteBooleanExtension(l.IsSeaOrAirFallback);
            int pts = l.RoadPath != null ? Math.Min(l.RoadPath.Length, MaxRoadPoints) : 0;
            w.WritePackedInt32(pts);
            for (int p = 0; p < pts; p++)
            {
                w.WriteSingle(FiniteOrZero(l.RoadPath[p].X));
                w.WriteSingle(FiniteOrZero(l.RoadPath[p].Z));
            }
        }
    }

    private static WarLinkSnapshot[] ReadLinks(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxLinks) return null;
        var list = count > 0 ? new WarLinkSnapshot[count] : Array.Empty<WarLinkSnapshot>();
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadPackedInt32();
            int za = r.ReadPackedInt32();
            int zb = r.ReadPackedInt32();
            float len = r.ReadSingle();
            float flow = r.ReadSingle();
            bool fallback = r.ReadBooleanExtension();
            int ptsCount = r.ReadPackedInt32();
            if (ptsCount < 0 || ptsCount > MaxRoadPoints || !float.IsFinite(len) || !float.IsFinite(flow)) return null;
            var pts = ptsCount > 0 ? new WarPoint[ptsCount] : Array.Empty<WarPoint>();
            for (int p = 0; p < ptsCount; p++)
            {
                float px = r.ReadSingle();
                float pz = r.ReadSingle();
                if (!float.IsFinite(px) || !float.IsFinite(pz)) return null;
                pts[p] = new WarPoint(px, pz);
            }
            list[i] = new WarLinkSnapshot
            {
                Id = id,
                ZoneA = za,
                ZoneB = zb,
                LengthM = len,
                SupplyFlow = flow,
                IsSeaOrAirFallback = fallback,
                RoadPath = pts,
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
            w.WritePackedInt32(f.Id);
            w.WriteByte(f.Side);
            w.WritePackedInt32(f.ComponentId);
            WriteInts(w, f.LinkIds, MaxIds);
            WriteInts(w, f.RegimentIds, MaxIds);
            w.WriteByte((byte)f.Posture);
            w.WritePackedInt32(f.CommanderId);
            w.WritePackedInt32(f.HqZoneId);
            w.WriteByte((byte)f.Aggressiveness);
            w.WriteString(NetText.Clip(f.PlanSentence, MaxSentenceLength));
        }
    }

    private static WarFrontSnapshot[] ReadFronts(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxFronts) return null;
        var list = count > 0 ? new WarFrontSnapshot[count] : Array.Empty<WarFrontSnapshot>();
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadPackedInt32();
            byte side = r.ReadByte();
            int compId = r.ReadPackedInt32();
            int[] linkIds = ReadInts(r, MaxIds);
            int[] regIds = ReadInts(r, MaxIds);
            byte posture = r.ReadByte();
            int cmdId = r.ReadPackedInt32();
            int hqZone = r.ReadPackedInt32();
            byte agg = r.ReadByte();
            string sentence = NetText.Clip(r.ReadString(), MaxSentenceLength);
            if (linkIds == null || regIds == null) return null;
            list[i] = new WarFrontSnapshot
            {
                Id = id,
                Side = side,
                ComponentId = compId,
                LinkIds = linkIds,
                RegimentIds = regIds,
                Posture = posture <= (byte)WarPosture.FallBack ? (WarPosture)posture : WarPosture.Hold,
                CommanderId = cmdId,
                HqZoneId = hqZone,
                Aggressiveness = agg <= (byte)WarAggressiveness.Rush ? (WarAggressiveness)agg : WarAggressiveness.Balanced,
                PlanSentence = sentence,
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
            w.WritePackedInt32(reg.Id);
            w.WriteByte(reg.Side);
            WriteInts(w, reg.UnitIds, MaxIds);
            w.WritePackedInt32(reg.FrontId);
            w.WriteByte((byte)reg.Role);
            w.WriteSingle(FiniteOrZero(reg.Readiness));
            w.WritePackedInt32(reg.ZoneId);
            w.WritePackedInt32(reg.TargetFrontId);
            w.WriteSingle(FiniteOrZero(reg.EtaSeconds));
        }
    }

    private static WarRegimentSnapshot[] ReadRegiments(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxRegiments) return null;
        var list = count > 0 ? new WarRegimentSnapshot[count] : Array.Empty<WarRegimentSnapshot>();
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadPackedInt32();
            byte side = r.ReadByte();
            int[] unitIds = ReadInts(r, MaxIds);
            int frontId = r.ReadPackedInt32();
            byte role = r.ReadByte();
            float readiness = r.ReadSingle();
            int zoneId = r.ReadPackedInt32();
            int targetFront = r.ReadPackedInt32();
            float eta = r.ReadSingle();
            if (unitIds == null || !float.IsFinite(readiness) || !float.IsFinite(eta)) return null;
            list[i] = new WarRegimentSnapshot
            {
                Id = id,
                Side = side,
                UnitIds = unitIds,
                FrontId = frontId,
                Role = role <= (byte)WarRegimentRole.Reserve ? (WarRegimentRole)role : WarRegimentRole.Line,
                Readiness = readiness,
                ZoneId = zoneId,
                TargetFrontId = targetFront,
                EtaSeconds = eta,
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
            w.WritePackedInt32(o.Id);
            w.WriteByte(o.Side);
            w.WritePackedInt32(o.FrontId);
            WriteInts(w, o.PathZoneIds, 3);
            w.WriteByte((byte)o.Phase);
            w.WriteSingle(FiniteOrZero(o.Progress));
            w.WriteSingle(FiniteOrZero(o.BuildUpRemainingS));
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
            int id = r.ReadPackedInt32();
            byte side = r.ReadByte();
            int frontId = r.ReadPackedInt32();
            int[] path = ReadInts(r, 3);
            byte phase = r.ReadByte();
            float progress = r.ReadSingle();
            float buildup = r.ReadSingle();
            bool air = r.ReadBooleanExtension();
            if (path == null || !float.IsFinite(progress) || !float.IsFinite(buildup)) return null;
            list[i] = new WarOffensiveSnapshot
            {
                Id = id,
                Side = side,
                FrontId = frontId,
                PathZoneIds = path,
                Phase = phase <= (byte)WarOffensivePhase.Cooldown ? (WarOffensivePhase)phase : WarOffensivePhase.BuildUp,
                Progress = progress,
                BuildUpRemainingS = buildup,
                IsAirAssault = air,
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
            w.WriteByte(p.Side);
            w.WriteSingle(FiniteOrZero(p.Balance));
            w.WriteSingle(FiniteOrZero(p.IncomePerMin));
            w.WriteSingle(FiniteOrZero(p.SpentTotal));
        }
    }

    private static WarPoolSnapshot[] ReadPools(NetworkReader r)
    {
        int count = r.ReadPackedInt32();
        if (count < 0 || count > MaxPools) return null;
        var list = count > 0 ? new WarPoolSnapshot[count] : Array.Empty<WarPoolSnapshot>();
        for (int i = 0; i < count; i++)
        {
            byte side = r.ReadByte();
            float balance = r.ReadSingle();
            float income = r.ReadSingle();
            float spent = r.ReadSingle();
            if (!float.IsFinite(balance) || !float.IsFinite(income) || !float.IsFinite(spent)) return null;
            list[i] = new WarPoolSnapshot
            {
                Side = side,
                Balance = balance,
                IncomePerMin = income,
                SpentTotal = spent,
            };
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
            w.WritePackedInt32(e.Id);
            w.WriteString(NetText.Clip(e.SourceId, MaxNameLength));
            w.WriteByte((byte)e.TargetKind);
            w.WritePackedInt32(e.TargetId);
            w.WriteString(NetText.Clip(e.Stat, MaxNameLength));
            w.WriteByte((byte)e.Op);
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
            int id = r.ReadPackedInt32();
            string src = NetText.Clip(r.ReadString(), MaxNameLength);
            byte targetKind = r.ReadByte();
            int targetId = r.ReadPackedInt32();
            string stat = NetText.Clip(r.ReadString(), MaxNameLength);
            byte op = r.ReadByte();
            float factor = r.ReadSingle();
            float until = r.ReadSingle();
            string label = NetText.Clip(r.ReadString(), MaxNameLength);
            if (!float.IsFinite(factor) || !float.IsFinite(until)) return null;
            list[i] = new WarEffectSnapshot
            {
                Id = id,
                SourceId = src,
                TargetKind = targetKind <= (byte)WarEffectTargetKind.Unit ? (WarEffectTargetKind)targetKind : WarEffectTargetKind.Side,
                TargetId = targetId,
                Stat = stat,
                Op = op <= (byte)WarEffectOp.Freeze ? (WarEffectOp)op : WarEffectOp.Multiply,
                Factor = factor,
                UntilGameTime = until < 0f ? float.PositiveInfinity : until,
                Label = label,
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

    private static float FiniteOrZero(float v) => float.IsFinite(v) ? v : 0f;
}
