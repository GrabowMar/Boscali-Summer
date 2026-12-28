using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Command.Domain;

internal sealed class StrGeneralSeatScratch
{
    public readonly List<WarFrontView> Fronts = new List<WarFrontView>(8);
    public readonly List<WarGroupView> Groups = new List<WarGroupView>(48);
    public readonly List<WarAirPackageView> AirPackages = new List<WarAirPackageView>(12);
    public readonly List<WarGeneralView> Generals = new List<WarGeneralView>(12);
    public readonly List<WarZoneView> SpawnZones = new List<WarZoneView>(16);
    public readonly List<StrReportLine> Report = new List<StrReportLine>(8);
    public readonly List<ulong> PlayerIds = new List<ulong>(8);
    public readonly List<string> PlayerNames = new List<string>(8);
}

/// <summary>
/// Reads the war snapshot for the STR board: sorts one side's fronts, battle groups, air packages and generals, names them
/// in words, and works out momentum and how dug in a front is.
/// </summary>
internal static class StrGeneralSeatModel
{
    private const float MomentumEmaTauSeconds = 5f;
    private static byte momentumEmaSide;
    private static float momentumEmaValue = -1f;
    private static float momentumEmaTime = -1f;

    private static readonly Comparison<WarGroupView> ByContactThenFront = CompareGroups;
    private static int sortFrontId;

    public static void ResetMomentumTrend()
    {
        momentumEmaSide = 0;
        momentumEmaValue = -1f;
        momentumEmaTime = -1f;
    }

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

    // Groups in contact first, then the selected front, the other fronts and the rear.
    public static void CollectSideGroups(in WarSnapshotView snap, byte side, int selectedFrontId, List<WarGroupView> into)
    {
        into.Clear();
        if (side == 0 || snap.Groups == null) return;
        for (int i = 0; i < snap.Groups.Length; i++)
        {
            WarGroupView g = snap.Groups[i];
            if (g.Side == side && g.AliveCount > 0) into.Add(g);
        }
        sortFrontId = selectedFrontId;
        into.Sort(ByContactThenFront);
    }

    private static int CompareGroups(WarGroupView a, WarGroupView b)
    {
        int c = InContact(b.Activity).CompareTo(InContact(a.Activity));
        if (c == 0) c = FrontRank(in a).CompareTo(FrontRank(in b));
        if (c == 0) c = TemplateCombatRank(a.Template).CompareTo(TemplateCombatRank(b.Template));
        return c != 0 ? c : a.Id.CompareTo(b.Id);
    }

    private static int FrontRank(in WarGroupView g) =>
        g.FrontId <= 0 ? (g.Mission == WarGroupMission.Reserve ? int.MaxValue - 1 : int.MaxValue)
        : g.FrontId == sortFrontId ? 0 : g.FrontId;

    /// <summary>Fighting, or getting away from a fight.</summary>
    public static bool InContact(WarGroupActivity activity) =>
        activity is WarGroupActivity.Fight or WarGroupActivity.Assault or WarGroupActivity.Withdraw;

    public static bool HeavyLosses(in WarGroupView g) => g.AliveCount * 2 <= g.MaxCount;

    public static bool IsCombatGroup(WarGroupTemplate t) => TemplateCombatRank(t) <= 2;

    private static int TemplateCombatRank(WarGroupTemplate t) => t switch
    {
        WarGroupTemplate.Armor => 0,
        WarGroupTemplate.Mechanized => 1,
        WarGroupTemplate.AssaultRecon => 2,
        WarGroupTemplate.FireSupport => 3,
        WarGroupTemplate.AirDefense => 4,
        _ => 5,
    };

    public static void CollectSideAirPackages(in WarSnapshotView snap, byte side, List<WarAirPackageView> into)
    {
        into.Clear();
        if (side == 0 || snap.AirPackages == null) return;
        for (int i = 0; i < snap.AirPackages.Length; i++)
        {
            WarAirPackageView p = snap.AirPackages[i];
            if (p.Side == side && (p.AliveCount > 0 || p.Phase == WarAirPhase.Launching)) into.Add(p);
        }
        into.Sort((a, b) => a.Id.CompareTo(b.Id));
    }

    public static void CollectSideGenerals(WarGeneralView[] source, in WarSnapshotView snap, byte side, List<WarGeneralView> into)
    {
        into.Clear();
        if (side == 0) return;
        WarGeneralView[] arr = source != null && source.Length > 0 ? source : snap.Generals;
        if (arr == null) return;
        for (int i = 0; i < arr.Length; i++)
        {
            WarGeneralView g = arr[i];
            if (g.Side == side) into.Add(g);
        }
        into.Sort((a, b) => a.Id.CompareTo(b.Id));
    }

    public static void CollectSpawnZones(in WarSnapshotView snap, byte side, List<WarZoneView> into)
    {
        into.Clear();
        if (side == 0 || snap.Zones == null) return;
        for (int i = 0; i < snap.Zones.Count; i++)
        {
            WarZoneView z = snap.Zones[i];
            if (z.Owner != side) continue;
            if (z.Kind == WarZoneKind.Airbase || z.Kind == WarZoneKind.Factory ||
                z.Kind == WarZoneKind.Town || z.Kind == WarZoneKind.Port)
                into.Add(z);
        }
        into.Sort((a, b) =>
        {
            int pa = SpawnPriority(a.Kind);
            int pb = SpawnPriority(b.Kind);
            int c = pa.CompareTo(pb);
            if (c != 0) return c;
            c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return c != 0 ? c : a.Id.CompareTo(b.Id);
        });
    }

    private static int SpawnPriority(WarZoneKind kind) => kind switch
    {
        WarZoneKind.Airbase => 0,
        WarZoneKind.Factory => 1,
        WarZoneKind.Port => 2,
        _ => 3,
    };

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
        return "FRONT #" + frontId.ToString(CultureInfo.InvariantCulture);
    }

    // Disambiguate same-side fronts sharing an HQ zone name by appending -> EnemyZone or compass bearing.
    public static string FrontLabel(in WarSnapshotView snap, WarFrontView front)
    {
        string zoneName = ZoneName(in snap, front.HqZoneId);
        string tag = front.IsFallbackLine ? " [FALLBACK]" : front.IsPlayerDrawn ? " [LINE]" : string.Empty;
        if (string.IsNullOrEmpty(zoneName))
            return "FRONT #" + front.Id.ToString(CultureInfo.InvariantCulture) + tag;

        string disambig = string.Empty;
        if (HasDuplicateHqName(in snap, in front, zoneName))
        {
            string enemyZone = FindOpposingZoneName(in snap, in front);
            if (!string.IsNullOrEmpty(enemyZone))
            {
                disambig = " → " + enemyZone.ToUpperInvariant();
            }
            else if (MathF.Abs(front.FacingX) > 0.01f || MathF.Abs(front.FacingZ) > 0.01f)
            {
                disambig = " (" + CardinalDirection(front.FacingX, front.FacingZ) + ")";
            }
        }

        return "#" + front.Id.ToString(CultureInfo.InvariantCulture) + " · " + zoneName.ToUpperInvariant() + disambig + tag;
    }

    private static bool HasDuplicateHqName(in WarSnapshotView snap, in WarFrontView front, string zoneName)
    {
        if (snap.Fronts == null) return false;
        for (int i = 0; i < snap.Fronts.Count; i++)
        {
            WarFrontView other = snap.Fronts[i];
            if (other.Id == front.Id || other.Side != front.Side) continue;
            if (other.HqZoneId == front.HqZoneId) return true;
            string otherName = ZoneName(in snap, other.HqZoneId);
            if (!string.IsNullOrEmpty(otherName) && string.Equals(otherName, zoneName, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static string FindOpposingZoneName(in WarSnapshotView snap, in WarFrontView front)
    {
        if (front.Directive.ObjectiveId > 0)
        {
            string obj = ZoneName(in snap, front.Directive.ObjectiveId);
            if (!string.IsNullOrEmpty(obj)) return obj;
        }
        if (snap.FrontLines == null || snap.Links == null || snap.Zones == null) return string.Empty;
        for (int fl = 0; fl < snap.FrontLines.Count; fl++)
        {
            WarFrontLineView line = snap.FrontLines[fl];
            if (line.ComponentId != front.ComponentId || line.LinkIds == null) continue;
            for (int k = 0; k < line.LinkIds.Length; k++)
            {
                int linkId = line.LinkIds[k];
                for (int li = 0; li < snap.Links.Count; li++)
                {
                    WarLinkView lk = snap.Links[li];
                    if (lk.Id != linkId) continue;
                    int enemyId = ZoneOwnerOf(in snap, lk.ZoneA) != front.Side ? lk.ZoneA
                        : ZoneOwnerOf(in snap, lk.ZoneB) != front.Side ? lk.ZoneB : 0;
                    if (enemyId > 0)
                    {
                        string name = ZoneName(in snap, enemyId);
                        if (!string.IsNullOrEmpty(name)) return name;
                    }
                    break;
                }
            }
        }
        return string.Empty;
    }

    private static byte ZoneOwnerOf(in WarSnapshotView snap, int zoneId)
    {
        if (snap.Zones == null) return 0;
        for (int i = 0; i < snap.Zones.Count; i++)
            if (snap.Zones[i].Id == zoneId) return snap.Zones[i].Owner;
        return 0;
    }

    private static string CardinalDirection(float fx, float fz)
    {
        if (MathF.Abs(fx) >= MathF.Abs(fz)) return fx >= 0f ? "E" : "W";
        return fz >= 0f ? "N" : "S";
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

    public static bool TryGetFrontCentroid(in WarSnapshotView snap, in WarFrontView front, out float x, out float z)
    {
        if (front.ControlPoints != null && front.ControlPoints.Length > 0)
        {
            float sx = 0f, sz = 0f;
            for (int i = 0; i < front.ControlPoints.Length; i++)
            {
                sx += front.ControlPoints[i].X;
                sz += front.ControlPoints[i].Z;
            }
            x = sx / front.ControlPoints.Length;
            z = sz / front.ControlPoints.Length;
            return true;
        }
        if (snap.FrontLines != null)
        {
            for (int i = 0; i < snap.FrontLines.Count; i++)
            {
                WarFrontLineView fl = snap.FrontLines[i];
                if (fl.ComponentId != front.ComponentId || fl.Points == null || fl.Points.Length == 0) continue;
                WarPoint mid = fl.Points[fl.Points.Length / 2];
                x = mid.X;
                z = mid.Z;
                return true;
            }
        }
        if (front.HqZoneId != 0 && WarState.TryGetZone(front.HqZoneId, out WarZoneView hq))
        {
            x = hq.X;
            z = hq.Z;
            return true;
        }
        x = z = 0f;
        return false;
    }

    public static string PostureLabel(WarPosture posture) => posture switch
    {
        WarPosture.Advance => "ADVANCE",
        WarPosture.Breakthrough => "BREAKTHROUGH",
        WarPosture.FallBack => "FALL BACK",
        _ => "HOLD",
    };

    /// <summary>A front's strength in words. No units count below zero; a trench under 5 % is not worth a word.</summary>
    public static string FrontForces(int groups, int units, int trenchPercent)
    {
        string text = groups <= 0 ? "NO GROUPS" : groups.ToString(CultureInfo.InvariantCulture) + (groups == 1 ? " GROUP" : " GROUPS");
        if (units > 0) text += " · " + units.ToString(CultureInfo.InvariantCulture) + (units == 1 ? " UNIT" : " UNITS");
        if (trenchPercent >= 5) text += " · DUG IN " + trenchPercent.ToString(CultureInfo.InvariantCulture) + "%";
        return text;
    }

    public static string GroupTemplateLabel(WarGroupTemplate t) => t switch
    {
        WarGroupTemplate.Armor => "Armor",
        WarGroupTemplate.Mechanized => "Mechanized",
        WarGroupTemplate.AirDefense => "Air Defense",
        WarGroupTemplate.FireSupport => "Fire Support",
        WarGroupTemplate.AssaultRecon => "Recon / Eng",
        WarGroupTemplate.Logistics => "Logistics",
        _ => "Battle Group",
    };

    public static string GroupTemplateShort(WarGroupTemplate t) => t switch
    {
        WarGroupTemplate.Armor => "ARM",
        WarGroupTemplate.Mechanized => "MECH",
        WarGroupTemplate.AirDefense => "SAM",
        WarGroupTemplate.FireSupport => "FIRES",
        WarGroupTemplate.AssaultRecon => "RCN",
        WarGroupTemplate.Logistics => "LOG",
        _ => "GRP",
    };

    public static string GroupMissionLabel(WarGroupMission m) => m switch
    {
        WarGroupMission.Frontline => "Frontline",
        WarGroupMission.Fallback => "Fallback",
        WarGroupMission.Garrison => "Garrison",
        WarGroupMission.Reserve => "Reserve",
        _ => "Reserve",
    };

    public static string GroupActivityLabel(WarGroupActivity activity) => activity switch
    {
        WarGroupActivity.March => "MARCH",
        WarGroupActivity.Deploy => "DEPLOYING",
        WarGroupActivity.Fight => "IN CONTACT",
        WarGroupActivity.Assault => "ASSAULT",
        WarGroupActivity.Withdraw => "FALLING BACK",
        _ => "HOLDING",
    };

    /// <summary>Whole kilometres a moving group still has to go, at least 1; 0 when it is not going anywhere.</summary>
    public static int KmToGo(in WarGroupView g)
    {
        if (!g.HasDestination || g.Activity is not (WarGroupActivity.March or WarGroupActivity.Assault or WarGroupActivity.Withdraw)) return 0;
        float dx = g.DestX - g.X, dz = g.DestZ - g.Z;
        return Math.Max(1, (int)MathF.Round(MathF.Sqrt(dx * dx + dz * dz) / 1000f));
    }

    /// <summary>Where a group belongs, what it does and where it is heading: "FRONT #3 · MARCH → AGRAPOL 4 KM".</summary>
    public static string GroupLine(in WarSnapshotView snap, in WarGroupView g, int kmToGo)
    {
        string number = g.FrontId > 0 ? " #" + g.FrontId.ToString(CultureInfo.InvariantCulture) : string.Empty;
        string line = g.Mission switch
        {
            WarGroupMission.Frontline => "FRONT" + number,
            WarGroupMission.Fallback => "FALLBACK" + number,
            WarGroupMission.Garrison => ("GARRISON " + ZoneName(in snap, g.TargetZoneId).ToUpperInvariant()).TrimEnd(),
            _ => "RESERVE",
        };
        line += " · " + (g.IsSettledHold && g.Activity == WarGroupActivity.Hold ? "DUG IN" : GroupActivityLabel(g.Activity));
        if (kmToGo <= 0) return line;
        int destination = NearestZoneId(in snap, g.DestX, g.DestZ);
        if (destination != 0 && (g.Mission != WarGroupMission.Garrison || destination != g.TargetZoneId))
            line += " → " + ZoneName(in snap, destination).ToUpperInvariant();
        return line + " " + kmToGo.ToString(CultureInfo.InvariantCulture) + " KM";
    }

    private static int NearestZoneId(in WarSnapshotView snap, float x, float z)
    {
        int bestId = 0;
        float best = float.MaxValue;
        if (snap.Zones == null) return 0;
        for (int i = 0; i < snap.Zones.Count; i++)
        {
            WarZoneView zone = snap.Zones[i];
            float dx = zone.X - x, dz = zone.Z - z, d = dx * dx + dz * dz;
            if (d < best) { best = d; bestId = zone.Id; }
        }
        return bestId;
    }

    public static string GroupStanceShort(WarGroupStance s) => s switch
    {
        WarGroupStance.Aggressive => "AGG",
        WarGroupStance.Defensive => "DEF",
        WarGroupStance.HoldFire => "HOLD FIRE",
        _ => "BAL",
    };

    public static string AirPackageKindLabel(WarAirPackageKind kind) => kind switch
    {
        WarAirPackageKind.CapSweep => "CAP Sweep",
        WarAirPackageKind.CasStrike => "CAS Strike",
        WarAirPackageKind.Sead => "SEAD Flight",
        WarAirPackageKind.EscortedStrike => "Escorted Strike",
        WarAirPackageKind.HeloAttack => "Helo Attack",
        WarAirPackageKind.HeloGunshipEscort => "Gunship Escort",
        WarAirPackageKind.HeloAirAssault => "Air Assault",
        _ => "Air Package",
    };

    public static string AirPackageKindShort(WarAirPackageKind kind) => kind switch
    {
        WarAirPackageKind.CapSweep => "CAP",
        WarAirPackageKind.CasStrike => "CAS",
        WarAirPackageKind.Sead => "SEAD",
        WarAirPackageKind.EscortedStrike => "STRIKE",
        WarAirPackageKind.HeloAttack => "HELO",
        WarAirPackageKind.HeloGunshipEscort => "ESCORT",
        WarAirPackageKind.HeloAirAssault => "ASSAULT",
        _ => "AIR",
    };

    public static string AirPhaseLabel(WarAirPhase phase) => phase switch
    {
        WarAirPhase.Launching => "LAUNCHING",
        WarAirPhase.Ingress => "INGRESS",
        WarAirPhase.OnStation => "ON STATION",
        WarAirPhase.Engaging => "ENGAGING",
        WarAirPhase.Rejoining => "REJOINING",
        WarAirPhase.Rtb => "RTB",
        _ => "ACTIVE",
    };

    public static string FormatDurationMmSs(float seconds)
    {
        int total = Math.Max(0, (int)Math.Ceiling(seconds));
        int min = total / 60;
        int sec = total % 60;
        return min.ToString(CultureInfo.InvariantCulture) + "m " + sec.ToString("00", CultureInfo.InvariantCulture) + "s";
    }

    public static string GeneralStatusLabel(in WarGeneralView g) => g.Status switch
    {
        WarGeneralStatus.Ready => "READY",
        WarGeneralStatus.InTransitRoad => "ROAD " + FormatDurationMmSs(g.TransitEtaS),
        WarGeneralStatus.InTransitAir => "AIR " + FormatDurationMmSs(g.TransitEtaS),
        WarGeneralStatus.Kia => "KIA",
        _ => "READY",
    };

    public static string GeneralAttachmentLabel(in WarSnapshotView snap, in WarGeneralView g)
    {
        switch (g.AttachmentKind)
        {
            case WarGeneralAttachmentKind.TheaterHq:
                return "Theater HQ";
            case WarGeneralAttachmentKind.Front:
            {
                if (g.AttachmentTargetId <= 0) return "Front";
                string label = FrontLabel(in snap, g.AttachmentTargetId);
                return label.StartsWith("#", StringComparison.Ordinal) ? "Front " + label : label;
            }
            case WarGeneralAttachmentKind.Factory:
            {
                string zn = ZoneName(in snap, g.AttachmentTargetId);
                return string.IsNullOrEmpty(zn) ? "Factory #" + g.AttachmentTargetId.ToString(CultureInfo.InvariantCulture) : "Factory " + zn;
            }
            case WarGeneralAttachmentKind.City:
            {
                string zn = ZoneName(in snap, g.AttachmentTargetId);
                return string.IsNullOrEmpty(zn) ? "City #" + g.AttachmentTargetId.ToString(CultureInfo.InvariantCulture) : "City " + zn;
            }
            default:
                return "Unassigned";
        }
    }

    public static float ComputeFrontEntrench01(in WarSnapshotView snap, in WarFrontView front)
    {
        if (front.EntrenchAvg01 > 0.001f) return Math.Clamp(front.EntrenchAvg01, 0f, 1f);
        if (snap.FrontLines == null || snap.Links == null) return 0f;
        float sum = 0f;
        int n = 0;
        for (int fl = 0; fl < snap.FrontLines.Count; fl++)
        {
            WarFrontLineView line = snap.FrontLines[fl];
            if (line.ComponentId != front.ComponentId || (line.SideA != front.Side && line.SideB != front.Side)) continue;
            int[] ids = line.LinkIds;
            for (int k = 0; k < ids.Length; k++)
            {
                for (int li = 0; li < snap.Links.Count; li++)
                {
                    if (snap.Links[li].Id != ids[k]) continue;
                    sum += Math.Clamp(snap.Links[li].EntrenchProgress, 0f, 1f);
                    n++;
                    break;
                }
            }
        }
        return n > 0 ? sum / n : 0f;
    }

    public static int CountFrontGroups(in WarSnapshotView snap, byte side, int frontId, out int aliveUnits, out int maxUnits)
    {
        int count = 0;
        aliveUnits = 0;
        maxUnits = 0;
        if (snap.Groups != null)
        {
            for (int i = 0; i < snap.Groups.Length; i++)
            {
                WarGroupView g = snap.Groups[i];
                if (g.Side != side || g.FrontId != frontId || g.AliveCount <= 0) continue;
                count++;
                aliveUnits += Math.Max(0, g.AliveCount);
                maxUnits += Math.Max(0, g.MaxCount);
            }
        }
        return count;
    }

    public static int PickDefaultFrontId(in WarSnapshotView snap, byte side, int preferredFrontId)
    {
        if (side == 0 || snap.Fronts == null) return 0;
        for (int i = 0; i < snap.Fronts.Count; i++)
        {
            WarFrontView f = snap.Fronts[i];
            if (f.Side == side && f.Id == preferredFrontId) return preferredFrontId;
        }

        for (int i = 0; i < snap.Fronts.Count; i++)
            if (snap.Fronts[i].Side == side && snap.Fronts[i].Directive.Priority == WarPriority.Main)
                return snap.Fronts[i].Id;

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
            int w = f.GroupCount * 16 + f.LinkCount;
            if (w > bestWeight) { bestWeight = w; bestId = f.Id; }
        }
        return bestId;
    }

    public static string DoctrineLabel(WarDoctrine doc) => doc switch
    {
        WarDoctrine.TotalWar => "TOTAL WAR",
        WarDoctrine.Fortress => "FORTRESS",
        WarDoctrine.ShadowWar => "SHADOW WAR",
        _ => "NONE",
    };

    public static string DoctrineEffect(WarDoctrine doc) => doc switch
    {
        WarDoctrine.TotalWar => "2 offensives at once",
        WarDoctrine.Fortress => "2x trench speed · +35% front defense",
        WarDoctrine.ShadowWar => "-30% OP cost",
        _ => "No doctrine enacted",
    };

    // Canonical strength+airbase-weighted Momentum share shared by THEATER tab & StrMapToolbar.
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

    public static int ComputeMomentumPct(in WarSnapshotView snap, byte side) =>
        Math.Clamp((int)Math.Round(ComputeMomentumShare(in snap, side) * 100f), 5, 95);

    // 5s EMA trend eliminates per-tick trend flicker while preserving real directional shifts.
    public static string UpdateMomentumTrend(byte side, float share01, float nowSeconds)
    {
        float clamped = Math.Clamp(share01, 0f, 1f);
        if (side == 0 || momentumEmaSide != side || momentumEmaValue < 0f || momentumEmaTime < 0f || nowSeconds < momentumEmaTime)
        {
            momentumEmaSide = side;
            momentumEmaValue = clamped;
            momentumEmaTime = nowSeconds;
            return clamped >= 0.55f ? "holding" : "steady";
        }

        float dt = nowSeconds - momentumEmaTime;
        if (dt > 0.05f)
        {
            float alpha = 1f - MathF.Exp(-Math.Min(dt, 10f) / MomentumEmaTauSeconds);
            momentumEmaValue += (clamped - momentumEmaValue) * alpha;
            momentumEmaTime = nowSeconds;
        }

        float delta = clamped - momentumEmaValue;
        if (delta >= 0.012f) return "rising";
        if (delta <= -0.012f) return "falling";
        return clamped >= 0.55f ? "holding" : "steady";
    }
}
