using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Support.Domain.Cyber;
using NuclearOption.Networking;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Domain.Sof;

namespace BoscaliSummer.Features.Support.Runtime;

internal sealed partial class CyberService
{
    private const float RevealPulseSeconds = 20f;

    private sealed class RevealJob { public Unit Truck; public FactionHQ Enemy; public float Until, Next; }

    private readonly CyberRadarScaler scaler = new CyberRadarScaler();
    private readonly List<RevealJob> reveals = new List<RevealJob>(4);

    private readonly List<Unit> radarUnits = new List<Unit>();
    private float nextRadarScan;

    internal bool BlocksLive { get; private set; }

    partial void ResetEffects()
    {
        scaler.RestoreAll();
        reveals.Clear();
        radarUnits.Clear();
        nextRadarScan = 0f;
        BlocksLive = false;
    }

    partial void TickEffects(float now)
    {
        bool live = false;
        foreach (var pair in factions)
            if (pair.Value.Desk.Effects.AnyShareBlock(now) || pair.Value.Desk.Effects.AnyLaunchBlock(now)) { live = true; break; }
        BlocksLive = live;
        ApplyRadarEffects(now);
        RunReveals(now);
    }

    internal float BirdCooldownFactor(FactionHQ victim) => EffectFold(victim, (book, key, now) => book.CooldownFactor(key, now), true);

    internal float BirdOpticalFactor(FactionHQ victim) => EffectFold(victim, (book, key, now) => book.OpticalFactor(key, now), false);

    internal float TraceFactorOf(FactionHQ victim) => EffectFold(victim, (book, key, now) => book.TraceFactor(key, now), true);

    private float EffectFold(FactionHQ victim, Func<CyberEffectBook, int, float, float> read, bool max)
    {
        if (victim == null || factions.Count == 0) return 1f;
        int key = manager.FactionKeyOf(victim);
        float now = SupportManager.MissionNow(), f = 1f;
        foreach (var pair in factions)
        {
            if (pair.Value.Owner == victim) continue;
            float v = read(pair.Value.Desk.Effects, key, now);
            f = max ? Mathf.Max(f, v) : Mathf.Min(f, v);
        }
        return f;
    }

    internal bool LaunchBlocked(Unit shooter)
    {
        if (factions.Count == 0 || shooter == null || shooter is Aircraft || shooter is Missile || shooter.NetworkHQ == null) return false;
        float now = SupportManager.MissionNow();
        bool any = false;
        foreach (var pair in factions) if (pair.Value.Desk.Effects.AnyLaunchBlock(now)) { any = true; break; }
        if (!any) return false;
        bool sam = shooter.definition is VehicleDefinition d && (d.vehicleType == VehicleType.R_SAM || d.vehicleType == VehicleType.IR_SAM);
        GlobalPosition p = shooter.transform.position.ToGlobalPosition();
        int key = manager.FactionKeyOf(shooter.NetworkHQ);
        foreach (var pair in factions)
            if (pair.Value.Owner != shooter.NetworkHQ && pair.Value.Desk.Effects.LaunchBlocked(key, sam, (float)p.x, (float)p.z, now)) return true;
        return false;
    }

    internal bool ShareBlocked(Unit detectorUnit)
    {
        if (factions.Count == 0 || detectorUnit == null || detectorUnit is Aircraft || detectorUnit is Missile || detectorUnit.NetworkHQ == null) return false;
        float now = SupportManager.MissionNow();
        bool any = false;
        foreach (var pair in factions) if (pair.Value.Desk.Effects.AnyShareBlock(now)) { any = true; break; }
        if (!any) return false;
        GlobalPosition p = detectorUnit.transform.position.ToGlobalPosition();
        int key = manager.FactionKeyOf(detectorUnit.NetworkHQ);
        foreach (var pair in factions)
            if (pair.Value.Owner != detectorUnit.NetworkHQ && pair.Value.Desk.Effects.ShareBlocked(key, (float)p.x, (float)p.z, now)) return true;
        return false;
    }

    private void ApplyRadarEffects(float now)
    {
        bool any = false;
        foreach (var pair in factions) if (pair.Value.Desk.Effects.Count > 0) { any = true; break; }
        if (!any && !scaler.Active) return;
        List<Unit> all = UnitRegistry.allUnits;
        if (all == null || all.Count > MaximumScanUnits) { scaler.RestoreAll(); return; }

        if (radarUnits.Count == 0 || now >= nextRadarScan)
        {
            nextRadarScan = now + 5f;
            radarUnits.Clear();
            for (int i = 0; i < all.Count; i++)
            {
                Unit unit = all[i];
                if (unit != null && unit.NetworkHQ != null && !(unit is Aircraft) && !(unit is Missile) && unit.radar is Radar r && r != null) radarUnits.Add(unit);
            }
        }
        scaler.Begin();
        for (int i = 0; i < radarUnits.Count; i++)
        {
            Unit unit = radarUnits[i];
            if (unit == null || unit.disabled || unit.NetworkHQ == null || !(unit.radar is Radar radar) || radar == null) continue;
            int victim = manager.FactionKeyOf(unit.NetworkHQ);
            GlobalPosition p = unit.transform.position.ToGlobalPosition();
            float factor = 1f;
            foreach (var pair in factions)
            {
                if (pair.Value.Owner == unit.NetworkHQ) continue;
                factor = Mathf.Min(factor, pair.Value.Desk.Effects.RadarRangeFactor(victim, unit.persistentID.Id, (float)p.x, (float)p.z, now));
            }
            scaler.Apply(radar, factor);
        }
        scaler.End();
    }

    partial void RevealTraced(FactionCyber f, CyberEvent e)
    {
        if (e.Kind != CyberEventKind.Traced) return;
        foreach (AnchorSlot slot in f.Slots)
        {
            if (slot.Kind != AnchorKind.EwTruck || f.Anchors.RevealUntil(slot.Index) <= SupportManager.MissionNow() || slot.Unit == null) continue;
            var hqs = FactionRegistry.GetAllHQs();
            if (hqs == null) continue;

            for (int r = reveals.Count - 1; r >= 0; r--) if (reveals[r].Truck == slot.Unit) reveals.RemoveAt(r);
            foreach (FactionHQ enemy in hqs)
                if (enemy != null && enemy != f.Owner && reveals.Count < 16)
                    reveals.Add(new RevealJob { Truck = slot.Unit, Enemy = enemy, Until = f.Anchors.RevealUntil(slot.Index), Next = 0f });
        }
        Plugin.Logger?.LogInfo("[Support.Cyber] " + f.Owner.name + " intrusion " + e.Intrusion + " TRACED: the source truck is revealed for 120 s.");
    }

    private void RunReveals(float now)
    {
        for (int i = reveals.Count - 1; i >= 0; i--)
        {
            RevealJob job = reveals[i];
            if (now >= job.Until || job.Truck == null || job.Truck.disabled || job.Enemy == null) { reveals.RemoveAt(i); continue; }
            if (now < job.Next) continue;
            job.Next = now + RevealPulseSeconds;
            try { job.Enemy.RpcUpdateTrackingInfo(job.Truck.persistentID); }
            catch (Exception e) { Plugin.Logger?.LogWarning("[Support.Cyber] Trace reveal refused: " + e.Message); }
        }
    }
}

internal sealed partial class CyberService
{
    private sealed partial class FactionCyber
    {
        public readonly List<KeyValuePair<int, CyberEvent>> Ring = new List<KeyValuePair<int, CyberEvent>>(3);
        public int EventSeq;

        public readonly CyberStateData Base = new CyberStateData();
        public readonly List<ulong> BaseIntrusionOps = new List<ulong>(3), BaseEventOps = new List<ulong>(3);
        public int BaseRound;
    }

    partial void RecordEvent(FactionCyber f, CyberEvent e)
    {
        f.Ring.Add(new KeyValuePair<int, CyberEvent>(++f.EventSeq, e));
        while (f.Ring.Count > CyberWire.MaxEvents) f.Ring.RemoveAt(0);
    }

    internal bool FillState(Player viewer, CyberStateData into, int round = 0)
    {
        into.Active = false; into.DataCenterUp = false; into.IntrusionCap = 0; into.HeldTotal = 0;
        into.Anchors.Clear(); into.Nodes.Clear(); into.Intrusions.Clear(); into.Events.Clear(); into.Breaches.Clear(); into.PurgeEndsAt = into.PurgeReadyAt = 0f;
        if (viewer == null || viewer.HQ == null || manager == null || manager.Settings == null || !manager.Settings.CyberEnabled.Value ||
            !factions.TryGetValue(viewer.HQ, out FactionCyber f)) return false;
        if (round == 0 || f.BaseRound != round) { BuildBase(f); f.BaseRound = round; }
        CyberStateData b = f.Base;
        into.Active = b.Active; into.DataCenterUp = b.DataCenterUp; into.IntrusionCap = b.IntrusionCap; into.HeldTotal = b.HeldTotal;
        into.Anchors.AddRange(b.Anchors); into.Nodes.AddRange(b.Nodes); into.Breaches.AddRange(b.Breaches);
        into.PurgeEndsAt = b.PurgeEndsAt; into.PurgeReadyAt = b.PurgeReadyAt;
        ulong viewerId = PlayerIdentity.Of(viewer);
        for (int i = 0; i < b.Intrusions.Count; i++)
        {
            CyberIntrusionRow row = b.Intrusions[i];
            bool own = f.BaseIntrusionOps[i] == viewerId;
            row.Own = own;
            if (own) row.Operator = "";
            into.Intrusions.Add(row);
        }
        for (int i = 0; i < b.Events.Count; i++)
        {
            CyberEventRow row = b.Events[i];
            row.Own = f.BaseEventOps[i] == viewerId;
            into.Events.Add(row);
        }
        return true;
    }

    private void BuildBase(FactionCyber f)
    {
        CyberStateData into = f.Base;
        into.Anchors.Clear(); into.Nodes.Clear(); into.Intrusions.Clear(); into.Events.Clear(); into.Breaches.Clear();
        f.BaseIntrusionOps.Clear(); f.BaseEventOps.Clear();
        float now = SupportManager.MissionNow();
        CyberDesk desk = f.Desk;
        into.Active = true;
        into.DataCenterUp = f.Anchors.DataCenterUp;
        into.IntrusionCap = (byte)Math.Min(CyberNetwork.MaxIntrusions, CyberRules.IntrusionCap(manager.HumanCount(f.Owner)));
        into.HeldTotal = (byte)Math.Min(CyberRules.MaxHeldPerFaction, desk.Network.Engaged);
        into.PurgeEndsAt = desk.PurgeEndsAt > now ? desk.PurgeEndsAt : 0f;
        into.PurgeReadyAt = desk.PurgeReadyAt > now ? desk.PurgeReadyAt : 0f;
        foreach (CyberBreach br in desk.Breaches)
        {
            if (into.Breaches.Count >= CyberWire.MaxBreaches) break;
            into.Breaches.Add(new CyberBreachRow { Kind = br.Kind, X = br.X, Z = br.Z });
        }
        foreach (AnchorSlot slot in f.Slots)
        {
            if (into.Anchors.Count >= CyberWire.MaxAnchors || !f.Anchors.TryPosition(slot.Kind, slot.Index, out float x, out float z)) continue;

            bool packing = slot.PackUntil > 0f;
            into.Anchors.Add(new CyberAnchorRow { Kind = slot.Kind, Health = packing ? AnchorHealth.Live : f.Anchors.Health(slot.Kind, slot.Index), Packing = packing, X = x, Z = z,
                LockUntil = slot.Kind == AnchorKind.EwTruck && f.Anchors.TruckLocked(slot.Index, now) ? f.Anchors.LockUntil(slot.Index) : 0f });
        }
        foreach (CyberNode n in desk.Visible)
        {
            if (into.Nodes.Count >= CyberWire.MaxNodes) break;
            bool held = desk.Network.Holds(n.Id);
            into.Nodes.Add(new CyberNodeRow { Id = n.Id, Kind = n.Kind, X = n.X, Z = n.Z, Held = held, Hopping = !held && desk.Network.IsEngaged(n.Id), Exploit = CyberRules.Exploit(n.Kind),
                Purging = held && VictimPurging(n.Victim, now) });
        }
        foreach (CyberIntrusion x in desk.Network.Active)
        {
            if (into.Intrusions.Count >= CyberWire.MaxIntrusions) break;
            f.BaseIntrusionOps.Add(x.Operator);
            var held = new int[Math.Min(x.HeldCount, CyberWire.MaxHeld)];
            for (int i = 0; i < held.Length; i++) held[i] = x.Held[i].NodeId;

            into.Intrusions.Add(new CyberIntrusionRow { Id = x.Id, Truck = x.Truck, HopTarget = x.HopTarget, Own = false, Phase = x.Phase,
                Trace = (byte)Mathf.Clamp(Mathf.RoundToInt(x.Trace * 0.5f) * 2, 0, 100), HopSeconds = (byte)Mathf.Clamp(Mathf.RoundToInt(x.HopEndsAt - x.HopStartedAt), 0, 255),
                HopEndsAt = x.HopTarget != 0 ? x.HopEndsAt : 0f, Held = held, Operator = manager.PlayerLabel(f.Owner, x.Operator) });
        }
        for (int i = 0; i < f.Ring.Count && into.Events.Count < CyberWire.MaxEvents; i++)
        {
            CyberEvent e = f.Ring[i].Value;
            into.Events.Add(new CyberEventRow { Seq = f.Ring[i].Key, Kind = e.Kind, Node = e.Node, Reason = e.Reason, NodeId = e.NodeId, Own = false });
            f.BaseEventOps.Add(e.Operator);
        }
    }
}

internal sealed partial class CyberService
{
    private const float NodeRefreshSeconds = 10f;
    private readonly List<Unit> enemyUplinks = new List<Unit>(8), enemyCenters = new List<Unit>(4);

    private sealed partial class FactionCyber
    {
        public readonly List<NodeObservation> Observed = new List<NodeObservation>(64);
        public readonly CyberObservations Observations = new CyberObservations();
        public float NextNodeRefresh;
    }

    partial void TickNodes(FactionCyber f, float now)
    {
        if (now < f.NextNodeRefresh) return;
        f.NextNodeRefresh = now + NodeRefreshSeconds;
        CollectEnemyAnchors(f.Owner);
        f.Observations.Build(f.Owner, manager.FactionKeyOf, IsAnchor, enemyUplinks, enemyCenters, f.Observed);
        f.Desk.Refresh(f.Observed);
    }

    private bool IsAnchor(Unit unit) => IsAnchorUnit(unit) || (space != null && space.Spawner.Owns(unit)) || (manager != null && manager.Sof != null && manager.Sof.IsCampUnit(unit));

    private void CollectEnemyAnchors(FactionHQ viewer)
    {
        enemyUplinks.Clear(); enemyCenters.Clear();
        foreach (var pair in factions)
        {
            if (pair.Key == viewer) continue;
            foreach (AnchorSlot s in pair.Value.Slots) if (s.Kind == AnchorKind.DataCenter && s.Unit != null) enemyCenters.Add(s.Unit);
        }
        if (space == null) return;
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs == null) return;
        foreach (FactionHQ hq in hqs)
        {
            if (hq == null || hq == viewer) continue;
            foreach (Unit unit in space.UplinksFor(hq)) if (unit != null) enemyUplinks.Add(unit);
        }
    }

    internal bool HoldsAnyNode(FactionHQ owner)
    {
        if (!TryDesk(owner, out CyberDesk desk)) return false;
        foreach (CyberIntrusion x in desk.Network.Active) if (x.HeldCount > 0) return true;
        return false;
    }

    internal CyberResult Verb(Player player, CyberVerb verb, int target)
    {
        if (!GameAccess.IsServer() || player == null || player.HQ == null || manager == null || manager.Settings == null || !manager.Settings.Enabled.Value ||
            !manager.Settings.CyberEnabled.Value || !factions.TryGetValue(player.HQ, out FactionCyber f)) return new CyberResult(CyberOutcome.Unavailable);
        ulong op = PlayerIdentity.Of(player);
        if (op == PlayerIdentity.None) return new CyberResult(CyberOutcome.Unavailable);
        return verb == CyberVerb.Hop ? f.Desk.Hop(op, target) : verb == CyberVerb.Burn ? f.Desk.Burn(op, target) : verb == CyberVerb.Purge ? f.Desk.Purge(op) : f.Desk.Drop(op, target);
    }
}

internal sealed partial class CyberService
{
    private int opsEffectSerial;

    internal event Action<FactionHQ, CyberEvent, int> Observed;

    internal bool DataCenterUp(FactionHQ owner) => TryDesk(owner, out CyberDesk desk) && desk.Anchors.DataCenterUp;

    internal bool TryNodeTarget(FactionHQ owner, int nodeId, out OpTarget target)
    {
        target = default;
        if (!TryDesk(owner, out CyberDesk desk)) return false;
        foreach (CyberNode n in desk.Visible)
            if (n.Id == nodeId && n.Kind == NodeKind.SamC2) { target = new OpTarget(n.Id, n.X, n.Z, n.Victim); return true; }
        return false;
    }

    internal bool EnemyTruckWithin(int victimKey, float x, float z, float metres)
    {
        if (victimKey == 0) return false;
        var trucks = new List<EwSource>(AnchorRules.MaxTrucks);
        foreach (var pair in factions)
        {
            if (manager.FactionKeyOf(pair.Key) != victimKey) continue;
            pair.Value.Anchors.CopyTrucks(trucks);
            foreach (EwSource t in trucks) if (CyberGraph.InReach(t.X, t.Z, x, z, metres)) return true;
        }
        return false;
    }

    internal bool AddSamNetFail(FactionHQ owner, in OpTarget target, float seconds)
    {
        if (!TryDesk(owner, out CyberDesk desk) || !float.IsFinite(seconds) || seconds <= 0f) return false;
        float now = SupportManager.MissionNow();
        int id = 1000000 + (++opsEffectSerial);
        bool added = desk.Effects.Add(new CyberEffect(EffectKind.SamBlock, EffectSource.Package, id, manager.FactionKeyOf(owner), target.Victim, target.X, target.Z, 3000f, 0u, 1f, now + seconds));
        if (added) BlocksLive = true;
        return added;
    }

    private int VictimOf(FactionCyber f, CyberEvent e)
    {
        if (e.Kind != CyberEventKind.NodeHeld || e.Node != NodeKind.DataCenter) return 0;
        foreach (CyberNode n in f.Desk.Visible) if (n.Id == e.NodeId) return n.Victim;
        return 0;
    }
}

internal sealed partial class CyberService
{
    private readonly Dictionary<uint, float> recentKills = new Dictionary<uint, float>(16);

    internal static float ExploitDuration(FactionHQ owner, float seconds, float ceiling) =>
        Active != null && owner != null && Active.HoldsAnyNode(owner) ? System.Math.Min(seconds * CyberPackages.ExploitDurationFactor, ceiling) : seconds;

    partial void ResetPackages() => recentKills.Clear();

    internal bool FirePackage(FactionHQ owner, TaskedLaunchJob job)
    {
        if (!factions.TryGetValue(owner, out FactionCyber f) || !CyberPackages.TryOfAction(job.Action, out PackageDef def)) return false;
        bool exploit = CyberRules.Exploit(def.Node);
        CyberEffect e = CyberPackages.Package(def, job.CallId, job.Aim.X, job.Aim.Z, f.Key, exploit, SupportManager.MissionNow());
        if (!f.Desk.Effects.Add(e)) return false;
        BlocksLive = true;
        Plugin.Logger?.LogInfo("[Support.Cyber] " + def.Label + " fired by " + job.Pilot + " at " + job.Aim.X.ToString("0") + "," + job.Aim.Z.ToString("0") + ".");
        return true;
    }

    private int perkEffectSerial;

    internal bool StartPerkEffect(FactionHQ owner, SupportActionId package, GlobalPosition at, float power, float durationBonus = 1f)
    {
        if (!GameAccess.IsServer() || owner == null || !factions.TryGetValue(owner, out FactionCyber f) || !CyberPackages.TryOfAction(package, out PackageDef def)) return false;
        bool exploit = CyberRules.Exploit(def.Node);
        int id = -(1 + (perkEffectSerial++ & 0x3FFFFFFF));
        CyberEffect e = CyberPackages.Package(def, id, (float)at.x, (float)at.z, f.Key, exploit, SupportManager.MissionNow(), power, durationBonus);
        if (!f.Desk.Effects.Add(e)) return false;
        BlocksLive = true;
        Plugin.Logger?.LogInfo("[Support.Cyber] " + def.Label + " perk at " + ((float)at.x).ToString("0") + "," + ((float)at.z).ToString("0") + " for " + ((int)(e.Until - SupportManager.MissionNow())) + " s.");
        return true;
    }

    internal void NoteKill(Unit target)
    {
        if (!GameAccess.IsServer() || factions.Count == 0 || target == null || target.NetworkHQ == null || target.persistentID.Id == 0) return;
        float now = SupportManager.MissionNow();
        if (recentKills.TryGetValue(target.persistentID.Id, out float at) && now - at < 5f) return;
        foreach (var pair in factions)
        {
            FactionCyber f = pair.Value;
            if (f.Owner == target.NetworkHQ) continue;
            foreach (CyberIntrusion x in f.Desk.Network.Active)
                foreach (HeldNode h in x.Held)
                    if (f.Desk.Ids.TryKey(h.NodeId, out NodeKind kind, out uint key) && key == target.persistentID.Id && kind != NodeKind.Relay)
                    {
                        if (recentKills.Count > 64) recentKills.Clear();
                        recentKills[target.persistentID.Id] = now;
                        manager.CyberAssist(f.Owner, x.Operator, 5f);
                        return;
                    }
        }
    }
}

internal sealed partial class CyberService
{
    internal bool IsAnchorUnit(Unit unit)
    {
        if (spawner.Owns(unit)) return true;
        if (unit == null) return false;
        foreach (var pair in factions)
            if (pair.Key == unit.NetworkHQ)
                foreach (AnchorSlot slot in pair.Value.Slots)
                    if (slot.Unit == unit) return true;
        return false;
    }

    internal bool HoldsNodeNear(FactionHQ owner, float x, float z, float metres)
    {
        if (!TryDesk(owner, out CyberDesk desk)) return false;
        foreach (CyberNode n in desk.Visible)
            if (desk.Network.Holds(n.Id) && CyberGraph.InReach(n.X, n.Z, x, z, metres)) return true;
        return false;
    }

    internal bool AddTraceCut(FactionHQ owner, int sourceId, float seconds)
    {
        if (!TryDesk(owner, out CyberDesk desk)) return false;
        return desk.Effects.Add(CyberPackages.Tap(manager.FactionKeyOf(owner), sourceId, seconds, SupportManager.MissionNow()));
    }

    internal int EnemyIntrusionCount(FactionHQ viewer)
    {
        int n = 0;
        foreach (var pair in factions) if (pair.Key != viewer) n += pair.Value.Desk.Network.Active.Count;
        return n;
    }

    internal void CollectEnemyAnchors(FactionHQ viewer, List<KeyValuePair<AnchorSub, Unit>> into)
    {
        foreach (var pair in factions)
        {
            if (pair.Key == viewer) continue;
            foreach (AnchorSlot s in pair.Value.Slots)
                if (s.Unit != null) into.Add(new KeyValuePair<AnchorSub, Unit>(s.Kind == AnchorKind.EwTruck ? AnchorSub.EwTruck : AnchorSub.DataCenter, s.Unit));
        }
    }
}

internal sealed partial class CyberService
{
    internal bool TryBestSamNode(FactionHQ owner, out int nodeId)
    {
        nodeId = 0;
        if (!TryDesk(owner, out CyberDesk desk)) return false;
        float bestFront = float.PositiveInfinity;
        foreach (CyberNode n in desk.Visible)
            if (n.Kind == NodeKind.SamC2 && (nodeId == 0 || n.FrontDistance < bestFront || (n.FrontDistance == bestFront && n.Id < nodeId))) { nodeId = n.Id; bestFront = n.FrontDistance; }
        return nodeId != 0;
    }
}
