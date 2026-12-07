using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Domain;

internal enum SeatStep : byte
{
    Verbs = 0,
    PickFront = 1,
    PickPosture = 2,
    PickTarget = 3,
    PickRegiment = 4,
    PickDestFront = 5,
    PickAggressiveness = 6,
    Appoint = 7,
}

internal enum OpsStep : byte
{
    PickZone = 0,
    PickAction = 1,
}

internal readonly struct StrFrontSitrepRow
{
    public readonly int FrontId;
    public readonly string Name;
    public readonly string PostureText;
    public readonly string TempoText;
    public readonly string ForceText;
    public readonly AvState State;

    public StrFrontSitrepRow(int frontId, string name, string postureText, string tempoText, string forceText, AvState state)
    {
        FrontId = frontId;
        Name = name ?? string.Empty;
        PostureText = postureText ?? string.Empty;
        TempoText = tempoText ?? string.Empty;
        ForceText = forceText ?? string.Empty;
        State = state;
    }
}

internal readonly struct StrOpsSiteRow
{
    public readonly int ZoneId;
    public readonly string SiteLabel;
    public readonly string ZoneName;
    public readonly string StatusText;
    public readonly string HealthText;
    public readonly AvState State;

    public StrOpsSiteRow(int zoneId, string siteLabel, string zoneName, string statusText, string healthText, AvState state)
    {
        ZoneId = zoneId;
        SiteLabel = siteLabel ?? string.Empty;
        ZoneName = zoneName ?? string.Empty;
        StatusText = statusText ?? string.Empty;
        HealthText = healthText ?? string.Empty;
        State = state;
    }
}

internal sealed class StrGeneralSeatScratch
{
    public readonly List<WarFrontView> Fronts = new List<WarFrontView>(8);
    public readonly List<WarRegimentView> Regiments = new List<WarRegimentView>(16);
    public readonly List<WarZoneView> Zones = new List<WarZoneView>(16);
    public readonly List<WarZoneView> OpsZones = new List<WarZoneView>(16);
    public readonly List<WarOpsActionChoice> OpsActions = new List<WarOpsActionChoice>(4);
    public readonly List<StrFrontSitrepRow> FrontRows = new List<StrFrontSitrepRow>(8);
    public readonly List<StrOpsSiteRow> SiteRows = new List<StrOpsSiteRow>(16);
    public readonly List<WarEffectView> ActiveEffects = new List<WarEffectView>(16);
    public readonly List<int> ZoneIds = new List<int>(16);
    public readonly Dictionary<int, int> ZoneIndexById = new Dictionary<int, int>(64);
    public readonly Dictionary<int, int> LinkIndexById = new Dictionary<int, int>(128);
    public readonly Dictionary<int, int> BfsDepth = new Dictionary<int, int>(32);
    public readonly Queue<int> BfsQueue = new Queue<int>(32);
    public readonly List<ulong> PlayerIds = new List<ulong>(4);
    public readonly List<string> PlayerNames = new List<string>(4);
}

internal static class StrGeneralSeatModel
{
    public static void CollectSideFronts(in WarSnapshotView snap, byte side, List<WarFrontView> into)
    {
        into.Clear();
        if (side == 0 || snap.Fronts == null) return;
        for (int i = 0; i < snap.Fronts.Count; i++)
        {
            WarFrontView f = snap.Fronts[i];
            if (f.Side == side) into.Add(f);
        }
        into.Sort((a, b) => a.Id.CompareTo(b.Id));
    }

    public static void CollectSideRegiments(in WarSnapshotView snap, byte side, List<WarRegimentView> into)
    {
        into.Clear();
        if (side == 0 || snap.Regiments == null) return;
        for (int i = 0; i < snap.Regiments.Count; i++)
        {
            WarRegimentView r = snap.Regiments[i];
            if (r.Side == side) into.Add(r);
        }
        into.Sort((a, b) =>
        {
            int c = a.FrontId.CompareTo(b.FrontId);
            return c != 0 ? c : a.Id.CompareTo(b.Id);
        });
    }

    public static string FrontLabel(in WarSnapshotView snap, int frontId)
    {
        if (snap.Fronts != null)
        {
            for (int i = 0; i < snap.Fronts.Count; i++)
            {
                if (snap.Fronts[i].Id == frontId)
                    return FrontLabel(in snap, snap.Fronts[i]);
            }
        }
        return "FRONT " + frontId;
    }

    public static string FrontLabel(in WarSnapshotView snap, WarFrontView front)
    {
        string zoneName = ZoneName(in snap, front.HqZoneId);
        if (!string.IsNullOrEmpty(zoneName))
            return front.Id + " · " + zoneName.ToUpperInvariant();
        return "FRONT " + front.Id;
    }

    public static string ZoneName(in WarSnapshotView snap, int zoneId)
    {
        if (zoneId == 0) return string.Empty;
        if (snap.Zones != null)
        {
            for (int i = 0; i < snap.Zones.Count; i++)
            {
                if (snap.Zones[i].Id == zoneId)
                    return snap.Zones[i].Name;
            }
        }
        return WarState.TryGetZone(zoneId, out WarZoneView z) ? z.Name : string.Empty;
    }

    public static string PostureLabel(WarPosture posture) => posture switch
    {
        WarPosture.Attack => "ATTACK",
        WarPosture.FallBack => "FALL BACK",
        _ => "HOLD",
    };

    public static string AggressivenessLabel(WarAggressiveness agg) => agg switch
    {
        WarAggressiveness.Careful => "CAREFUL",
        WarAggressiveness.Rush => "RUSH",
        _ => "BALANCED",
    };

    public static string RoleLabel(WarRegimentRole role) => role switch
    {
        WarRegimentRole.Strike => "STRIKE",
        WarRegimentRole.Reserve => "RESV",
        _ => "LINE",
    };

    public static int PickDefaultFrontId(in WarSnapshotView snap, byte side, int preferredFrontId)
    {
        if (side == 0 || snap.Fronts == null) return 0;
        bool hasPreferred = false;
        for (int i = 0; i < snap.Fronts.Count; i++)
        {
            WarFrontView f = snap.Fronts[i];
            if (f.Side == side && f.Id == preferredFrontId) { hasPreferred = true; break; }
        }
        if (hasPreferred) return preferredFrontId;

        if (snap.Offensives != null)
        {
            for (int i = 0; i < snap.Offensives.Count; i++)
            {
                WarOffensiveView off = snap.Offensives[i];
                if (off.Side == side && off.Phase != WarOffensivePhase.Cooldown && off.FrontId != 0)
                    return off.FrontId;
            }
        }

        int bestId = 0;
        int bestWeight = -1;
        for (int i = 0; i < snap.Fronts.Count; i++)
        {
            WarFrontView f = snap.Fronts[i];
            if (f.Side != side) continue;
            int w = f.RegimentCount * 16 + f.LinkCount;
            if (w > bestWeight) { bestWeight = w; bestId = f.Id; }
        }
        return bestId;
    }

    public static string FindActivePlanSentence(in WarSnapshotView snap, byte side)
    {
        if (side == 0 || snap.Fronts == null) return string.Empty;

        int activeFrontId = 0;
        if (snap.Offensives != null)
        {
            for (int i = 0; i < snap.Offensives.Count; i++)
            {
                WarOffensiveView off = snap.Offensives[i];
                if (off.Side == side && off.Phase != WarOffensivePhase.Cooldown)
                {
                    activeFrontId = off.FrontId;
                    break;
                }
            }
        }

        string best = string.Empty;
        int bestWeight = -1;
        for (int i = 0; i < snap.Fronts.Count; i++)
        {
            WarFrontView f = snap.Fronts[i];
            if (f.Side != side || string.IsNullOrWhiteSpace(f.PlanSentence)) continue;
            if (f.Id == activeFrontId) return f.PlanSentence;
            int w = f.RegimentCount * 16 + f.LinkCount;
            if (w > bestWeight) { bestWeight = w; best = f.PlanSentence; }
        }
        return best;
    }

    public static void CollectReachableEnemyZones(
        in WarSnapshotView snap,
        byte side,
        int frontId,
        StrGeneralSeatScratch scratch,
        List<WarZoneView> into)
    {
        into.Clear();
        if (side == 0 || frontId == 0 || snap.Zones == null || snap.Links == null || snap.Fronts == null)
            return;

        int componentId = -1;
        for (int i = 0; i < snap.Fronts.Count; i++)
        {
            WarFrontView f = snap.Fronts[i];
            if (f.Id == frontId && f.Side == side) { componentId = f.ComponentId; break; }
        }
        if (componentId < 0) return;

        scratch.ZoneIndexById.Clear();
        for (int i = 0; i < snap.Zones.Count; i++)
            scratch.ZoneIndexById[snap.Zones[i].Id] = i;

        scratch.LinkIndexById.Clear();
        for (int i = 0; i < snap.Links.Count; i++)
            scratch.LinkIndexById[snap.Links[i].Id] = i;

        scratch.BfsDepth.Clear();
        scratch.BfsQueue.Clear();
        scratch.ZoneIds.Clear();

        if (snap.FrontLines != null)
        {
            for (int fl = 0; fl < snap.FrontLines.Count; fl++)
            {
                WarFrontLineView line = snap.FrontLines[fl];
                if (line.ComponentId != componentId || (line.SideA != side && line.SideB != side)) continue;
                int[] linkIds = line.LinkIds;
                for (int i = 0; i < linkIds.Length; i++)
                {
                    if (!scratch.LinkIndexById.TryGetValue(linkIds[i], out int li)) continue;
                    WarLinkView link = snap.Links[li];
                    TrySeedEnemyZone(snap, scratch, link.ZoneA, side);
                    TrySeedEnemyZone(snap, scratch, link.ZoneB, side);
                }
            }
        }

        while (scratch.BfsQueue.Count > 0)
        {
            int curId = scratch.BfsQueue.Dequeue();
            int d = scratch.BfsDepth[curId];
            if (d >= 3) continue;

            for (int i = 0; i < snap.Links.Count; i++)
            {
                WarLinkView link = snap.Links[i];
                int nextId = link.ZoneA == curId ? link.ZoneB : link.ZoneB == curId ? link.ZoneA : 0;
                if (nextId == 0 || scratch.BfsDepth.ContainsKey(nextId)) continue;
                if (!scratch.ZoneIndexById.TryGetValue(nextId, out int nIdx)) continue;
                if (snap.Zones[nIdx].Owner == side) continue;
                scratch.BfsDepth[nextId] = d + 1;
                scratch.BfsQueue.Enqueue(nextId);
                scratch.ZoneIds.Add(nextId);
            }
        }

        for (int i = 0; i < scratch.ZoneIds.Count; i++)
        {
            if (scratch.ZoneIndexById.TryGetValue(scratch.ZoneIds[i], out int idx))
                into.Add(snap.Zones[idx]);
        }
    }

    private static void TrySeedEnemyZone(in WarSnapshotView snap, StrGeneralSeatScratch scratch, int zoneId, byte side)
    {
        if (scratch.BfsDepth.ContainsKey(zoneId)) return;
        if (!scratch.ZoneIndexById.TryGetValue(zoneId, out int zIdx)) return;
        if (snap.Zones[zIdx].Owner == side) return;
        scratch.BfsDepth[zoneId] = 1;
        scratch.BfsQueue.Enqueue(zoneId);
        scratch.ZoneIds.Add(zoneId);
    }

    public static bool TryFindZoneAtWorldPoint(
        in WarSnapshotView snap,
        byte side,
        float worldX,
        float worldZ,
        bool hostileOnly,
        out WarZoneView bestZone)
    {
        bestZone = default;
        if (snap.Zones == null) return false;
        float bestDistSq = float.MaxValue;
        bool found = false;
        for (int i = 0; i < snap.Zones.Count; i++)
        {
            WarZoneView z = snap.Zones[i];
            if (hostileOnly && z.Owner == side) continue;
            float dx = z.X - worldX;
            float dz = z.Z - worldZ;
            float distSq = dx * dx + dz * dz;
            float radius = Math.Max(z.RadiusM * 1.6f, 6500f);
            if (distSq <= radius * radius && distSq < bestDistSq)
            {
                bestDistSq = distSq;
                bestZone = z;
                found = true;
            }
        }
        return found;
    }

    public static bool TryFindFrontAtWorldPoint(
        in WarSnapshotView snap,
        byte side,
        float worldX,
        float worldZ,
        out WarFrontView bestFront)
    {
        bestFront = default;
        if (snap.Fronts == null) return false;
        const float maxDistSq = 10000f * 10000f;
        float bestDistSq = maxDistSq;
        bool found = false;

        for (int i = 0; i < snap.Fronts.Count; i++)
        {
            WarFrontView f = snap.Fronts[i];
            if (f.Side != side) continue;

            if (snap.FrontLines != null)
            {
                for (int fl = 0; fl < snap.FrontLines.Count; fl++)
                {
                    WarFrontLineView line = snap.FrontLines[fl];
                    if (line.ComponentId != f.ComponentId || (line.SideA != side && line.SideB != side)) continue;
                    WarPoint[] pts = line.Points;
                    for (int p = 0; p < pts.Length; p++)
                    {
                        float dx = pts[p].X - worldX;
                        float dz = pts[p].Z - worldZ;
                        float d2 = dx * dx + dz * dz;
                        if (d2 < bestDistSq)
                        {
                            bestDistSq = d2;
                            bestFront = f;
                            found = true;
                        }
                    }
                }
            }

            if (snap.Zones != null)
            {
                for (int z = 0; z < snap.Zones.Count; z++)
                {
                    if (snap.Zones[z].Id != f.HqZoneId) continue;
                    float dx = snap.Zones[z].X - worldX;
                    float dz = snap.Zones[z].Z - worldZ;
                    float d2 = dx * dx + dz * dz;
                    if (d2 < bestDistSq)
                    {
                        bestDistSq = d2;
                        bestFront = f;
                        found = true;
                    }
                    break;
                }
            }
        }

        return found;
    }

    public static bool TryFindZoneById(in WarSnapshotView snap, int zoneId, out WarZoneView zone)
    {
        zone = default;
        if (zoneId == 0) return false;
        if (snap.Zones != null)
        {
            for (int i = 0; i < snap.Zones.Count; i++)
            {
                if (snap.Zones[i].Id == zoneId)
                {
                    zone = snap.Zones[i];
                    return true;
                }
            }
        }
        return WarState.TryGetZone(zoneId, out zone);
    }

    public static bool HasAnyOpsAtZone(byte side, in WarZoneView zone, bool availableOnly)
    {
        if (side == 0 || zone.Id == 0) return false;
        IReadOnlyList<WarOpsActionChoice> actions = WarState.GetOpsActionsAt(side, zone.Id, 0, 0, zone.X, zone.Z);
        if (actions == null || actions.Count == 0) return false;
        if (!availableOnly) return true;
        for (int i = 0; i < actions.Count; i++)
        {
            if (actions[i].Available) return true;
        }
        return false;
    }

    public static bool HasAvailableOpsAtZone(byte side, in WarSnapshotView snap, int zoneId) =>
        TryFindZoneById(in snap, zoneId, out WarZoneView zone) &&
        HasAnyOpsAtZone(side, in zone, availableOnly: true);

    public static void CollectOpsTargetZones(in WarSnapshotView snap, byte side, List<WarZoneView> into)
    {
        into.Clear();
        if (side == 0 || snap.Zones == null) return;

        for (int i = 0; i < snap.Zones.Count; i++)
        {
            WarZoneView z = snap.Zones[i];
            if (HasAnyOpsAtZone(side, in z, availableOnly: true))
                into.Add(z);
        }

        if (into.Count == 0)
        {
            for (int i = 0; i < snap.Zones.Count; i++)
            {
                WarZoneView z = snap.Zones[i];
                if (HasAnyOpsAtZone(side, in z, availableOnly: false))
                    into.Add(z);
            }
        }

        into.Sort((a, b) =>
        {
            int ha = a.Owner != side ? 0 : 1;
            int hb = b.Owner != side ? 0 : 1;
            int c = ha.CompareTo(hb);
            return c != 0 ? c : a.Id.CompareTo(b.Id);
        });
    }

    public static void CollectOpsActionsAtZone(
        byte side,
        in WarZoneView zone,
        List<WarOpsActionChoice> into,
        int maxCount = 4)
    {
        into.Clear();
        if (side == 0 || zone.Id == 0 || maxCount <= 0) return;

        IReadOnlyList<WarOpsActionChoice> raw = WarState.GetOpsActionsAt(side, zone.Id, 0, 0, zone.X, zone.Z);
        if (raw == null || raw.Count == 0) return;

        // Pick one available action per family first so all 4 OPS families stay represented.
        for (int fam = 0; fam < 4 && into.Count < maxCount; fam++)
        {
            for (int i = 0; i < raw.Count; i++)
            {
                if (raw[i].Available && (int)raw[i].Family == fam)
                {
                    into.Add(raw[i]);
                    break;
                }
            }
        }

        for (int i = 0; i < raw.Count && into.Count < maxCount; i++)
        {
            if (raw[i].Available && !ContainsAction(into, raw[i].ActionId))
                into.Add(raw[i]);
        }

        if (into.Count > 0) return;

        for (int i = 0; i < raw.Count && into.Count < maxCount; i++)
            into.Add(raw[i]);
    }

    private static bool ContainsAction(List<WarOpsActionChoice> list, WarOpsActionId id)
    {
        for (int i = 0; i < list.Count; i++)
            if (list[i].ActionId == id) return true;
        return false;
    }

    public static string CommanderTraitText(WarCommanderTrait trait) => trait switch
    {
        WarCommanderTrait.Spearhead => "SPEARHEAD (+20% ATK)",
        WarCommanderTrait.Engineer => "ENGINEER (+25% TRENCH, +15% DEF)",
        WarCommanderTrait.Signal => "SIGNAL (+15% SUPPLY)",
        WarCommanderTrait.Quartermaster => "QUARTERMASTER (+15% RDY)",
        _ => "STANDARD",
    };

    public static string DoctrineLabel(WarDoctrine doc) => doc switch
    {
        WarDoctrine.TotalWar => "TOTAL WAR",
        WarDoctrine.Fortress => "FORTRESS",
        WarDoctrine.ShadowWar => "SHADOW WAR",
        _ => "NONE",
    };

    public static string DoctrineArtKey(WarDoctrine doc) => doc switch
    {
        WarDoctrine.TotalWar => "doctrine_total_war",
        WarDoctrine.Fortress => "doctrine_fortress",
        WarDoctrine.ShadowWar => "doctrine_shadow_war",
        _ => string.Empty,
    };

    public static float ComputeMomentumShare(in WarSnapshotView snap, byte side)
    {
        if (snap.Zones == null || snap.Zones.Count == 0 || side == 0) return 0.5f;
        float friendly = 0f, hostile = 0f;
        for (int i = 0; i < snap.Zones.Count; i++)
        {
            WarZoneView z = snap.Zones[i];
            if (z.Owner == 0) continue;
            float w = (z.Kind == WarZoneKind.Airbase ? 1.8f : 1.0f) * (0.45f + 0.55f * Math.Clamp(z.Strength, 0f, 1f));
            if (z.Owner == side) friendly += w;
            else hostile += w;
        }
        float sum = friendly + hostile;
        return sum > 0.01f ? Math.Clamp(friendly / sum, 0.05f, 0.95f) : 0.5f;
    }

    public static string OpsActionButtonLabel(in WarOpsActionChoice choice)
    {
        string label = string.IsNullOrWhiteSpace(choice.Label)
            ? choice.ActionId.ToString().ToUpperInvariant()
            : choice.Label.Trim().ToUpperInvariant();
        int cost = (int)Math.Round(choice.Cost);
        return cost > 0 ? label + " · " + cost : label;
    }

    public static string FormatCommanderName(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName)) return "COMMANDER";
        string upper = rawName.Trim().ToUpperInvariant();
        if (upper.StartsWith("GEN.", StringComparison.Ordinal) || upper.StartsWith("GEN ", StringComparison.Ordinal))
            return upper;
        return "GEN. " + upper;
    }

    public static string OpsFamilyLabel(WarOpsFamily family) => family switch
    {
        WarOpsFamily.Fires => "FIRES",
        WarOpsFamily.Space => "SPACE",
        WarOpsFamily.Cyber => "CYBER",
        WarOpsFamily.Sof => "SOF",
        _ => "OPS",
    };

    public static string OpsSiteKindLabel(WarOpsSiteKind kind) => kind switch
    {
        WarOpsSiteKind.Artillery => "ARTILLERY",
        WarOpsSiteKind.LaunchPad => "LAUNCH PAD",
        WarOpsSiteKind.Satellite => "SATELLITE",
        WarOpsSiteKind.EwTruck => "EW UNIT",
        WarOpsSiteKind.DataCenter => "CYBER NODE",
        WarOpsSiteKind.SofCamp => "SOF BASE",
        _ => "OPS SITE",
    };

    public static void ComputeSideOverview(
        in WarSnapshotView snap,
        byte side,
        out float avgSupply01,
        out float avgReadiness01,
        out int activeOffensives,
        out int ownedZones,
        out int totalZones)
    {
        avgSupply01 = 0f;
        avgReadiness01 = 0f;
        activeOffensives = 0;
        ownedZones = 0;
        totalZones = snap.Zones != null ? snap.Zones.Count : 0;

        if (side == 0) return;

        if (snap.Zones != null)
        {
            float supplySum = 0f;
            for (int i = 0; i < snap.Zones.Count; i++)
            {
                WarZoneView z = snap.Zones[i];
                if (z.Owner != side) continue;
                ownedZones++;
                supplySum += Math.Clamp(z.Supply, 0f, 1f);
            }
            if (ownedZones > 0) avgSupply01 = supplySum / ownedZones;
        }

        if (snap.Regiments != null)
        {
            int regCount = 0;
            float rdySum = 0f;
            for (int i = 0; i < snap.Regiments.Count; i++)
            {
                WarRegimentView r = snap.Regiments[i];
                if (r.Side != side) continue;
                regCount++;
                rdySum += Math.Clamp(r.Readiness, 0f, 1f);
            }
            if (regCount > 0) avgReadiness01 = rdySum / regCount;
        }

        if (snap.Offensives != null)
        {
            for (int i = 0; i < snap.Offensives.Count; i++)
            {
                WarOffensiveView off = snap.Offensives[i];
                if (off.Side == side && off.Phase != WarOffensivePhase.Cooldown)
                    activeOffensives++;
            }
        }
    }

    public static void CollectFrontSitrep(
        in WarSnapshotView snap,
        byte side,
        List<WarFrontView> fronts,
        List<StrFrontSitrepRow> into)
    {
        into.Clear();
        if (side == 0 || fronts == null) return;
        for (int i = 0; i < fronts.Count; i++)
        {
            WarFrontView f = fronts[i];
            if (f.Side != side) continue;

            string zoneName = ZoneName(in snap, f.HqZoneId);
            string frontName = string.IsNullOrEmpty(zoneName)
                ? "FRONT " + f.Id.ToString(CultureInfo.InvariantCulture)
                : f.Id.ToString(CultureInfo.InvariantCulture) + " · " + zoneName.ToUpperInvariant();

            string posture = PostureLabel(f.Posture);
            string tempo = AggressivenessLabel(f.Aggressiveness);
            string force = f.RegimentCount.ToString(CultureInfo.InvariantCulture) + " REG";
            AvState st = !f.HqAlive ? AvState.Danger : AvState.Info;

            if (snap.Offensives != null)
            {
                for (int o = 0; o < snap.Offensives.Count; o++)
                {
                    WarOffensiveView off = snap.Offensives[o];
                    if (off.Side != side || off.FrontId != f.Id || off.Phase == WarOffensivePhase.Cooldown) continue;
                    int pct = (int)Math.Round(Math.Clamp(off.Progress, 0f, 1f) * 100f);
                    posture = off.Phase == WarOffensivePhase.BuildUp ? "STAGE " + pct + "%" : "PUSH " + pct + "%";
                    if (f.HqAlive) st = AvState.Ready;
                    break;
                }
            }

            if (st == AvState.Info && f.Posture == WarPosture.FallBack) st = AvState.Caution;
            into.Add(new StrFrontSitrepRow(f.Id, frontName, posture, tempo, force, st));
        }
    }

    public static void CollectOpsSiteRows(
        in WarSnapshotView snap,
        byte side,
        List<StrOpsSiteRow> into,
        out int aliveCount,
        out int totalCount,
        out float avgHealth01)
    {
        into.Clear();
        aliveCount = 0;
        totalCount = 0;
        avgHealth01 = 0f;
        if (side == 0) return;

        IReadOnlyList<WarOpsSiteView> sites = WarState.OpsSites;
        if (sites == null || sites.Count == 0) return;

        float healthSum = 0f;
        for (int i = 0; i < sites.Count; i++)
        {
            WarOpsSiteView s = sites[i];
            if (s.Side != side) continue;
            totalCount++;
            float hp = s.Alive ? Math.Clamp(s.Health01, 0f, 1f) : 0f;
            if (s.Alive)
            {
                aliveCount++;
                healthSum += hp;
            }

            string zoneName = ZoneName(in snap, s.ZoneId);
            if (string.IsNullOrEmpty(zoneName)) zoneName = "SECTOR";
            else zoneName = zoneName.ToUpperInvariant();

            bool busy = s.Alive && !string.IsNullOrWhiteSpace(s.ActiveActionLabel);
            string status = !s.Alive ? "DESTROYED" : busy ? s.ActiveActionLabel.Trim().ToUpperInvariant() : "READY";
            string hpText = s.Alive ? AvNum.PercentWhole(hp) : "0%";
            AvState st = !s.Alive ? AvState.Danger : busy ? AvState.Ready : hp < 0.5f ? AvState.Caution : AvState.Info;
            into.Add(new StrOpsSiteRow(s.ZoneId, OpsSiteKindLabel(s.Kind), zoneName, status, hpText, st));
        }

        if (aliveCount > 0) avgHealth01 = healthSum / aliveCount;
        into.Sort((a, b) =>
        {
            int ra = a.State == AvState.Danger ? 2 : a.State == AvState.Ready ? 0 : 1;
            int rb = b.State == AvState.Danger ? 2 : b.State == AvState.Ready ? 0 : 1;
            int c = ra.CompareTo(rb);
            return c != 0 ? c : string.Compare(a.SiteLabel, b.SiteLabel, StringComparison.Ordinal);
        });
    }

    public static void CollectActiveEffects(
        in WarSnapshotView snap,
        List<WarEffectView> into,
        out int liveCount)
    {
        into.Clear();
        liveCount = 0;
        if (snap.Effects == null) return;
        float now = snap.GameTime;
        for (int i = 0; i < snap.Effects.Count; i++)
        {
            WarEffectView e = snap.Effects[i];
            if (e.UntilGameTime > 0f && e.UntilGameTime <= now) continue;
            liveCount++;
            into.Add(e);
        }
    }

    public static void CountActiveContracts(
        in WarSnapshotView snap,
        byte side,
        out int offered,
        out int active)
    {
        offered = 0;
        active = 0;
        if (side == 0 || snap.Contracts == null) return;
        for (int i = 0; i < snap.Contracts.Count; i++)
        {
            WarContractView c = snap.Contracts[i];
            if (c.Side != side) continue;
            if (c.Status == WarContractStatus.Offered) offered++;
            else if (c.Status == WarContractStatus.Active) active++;
        }
    }
}
