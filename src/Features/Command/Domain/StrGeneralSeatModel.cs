using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Domain;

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

internal sealed class StrGeneralSeatScratch
{
    public readonly List<WarFrontView> Fronts = new List<WarFrontView>(8);
    public readonly List<WarRegimentView> Regiments = new List<WarRegimentView>(16);
    public readonly List<WarRegimentView> FrontRegiments = new List<WarRegimentView>(8);
    public readonly List<WarBrigadeView> Brigades = new List<WarBrigadeView>(24);
    public readonly List<WarBrigadeView> FrontBrigades = new List<WarBrigadeView>(16);
    public readonly List<WarGeneralView> Generals = new List<WarGeneralView>(12);
    public readonly List<WarZoneView> Zones = new List<WarZoneView>(16);
    public readonly List<WarZoneView> SpawnZones = new List<WarZoneView>(16);
    public readonly List<WarZoneView> FriendlyFactories = new List<WarZoneView>(12);
    public readonly List<WarZoneView> FriendlyCities = new List<WarZoneView>(16);
    public readonly List<StrFrontSitrepRow> FrontRows = new List<StrFrontSitrepRow>(8);
    public readonly List<StrFrontSitrepRow> DestRows = new List<StrFrontSitrepRow>(8);
    public readonly List<WarFrontView> EnemyFronts = new List<WarFrontView>(8);
    public readonly List<StrFrontSitrepRow> EnemyFrontRows = new List<StrFrontSitrepRow>(8);
    public readonly List<WarOffensiveRow> Offensives = new List<WarOffensiveRow>(8);
    public readonly List<WarModifierRow> Modifiers = new List<WarModifierRow>(24);
    public readonly List<WarModifierRow> FriendlyModifiers = new List<WarModifierRow>(16);
    public readonly List<WarModifierRow> EnemyModifiers = new List<WarModifierRow>(16);
    public readonly List<WarReconZoneView> ReconZones = new List<WarReconZoneView>(32);
    public readonly List<WarSpottedGeneralView> SpottedGenerals = new List<WarSpottedGeneralView>(12);
    public readonly List<int> ZoneIds = new List<int>(16);
    public readonly Dictionary<int, int> ZoneIndexById = new Dictionary<int, int>(64);
    public readonly Dictionary<int, int> LinkIndexById = new Dictionary<int, int>(128);
    public readonly Dictionary<int, int> BfsDepth = new Dictionary<int, int>(32);
    public readonly Queue<int> BfsQueue = new Queue<int>(32);
    public readonly List<ulong> PlayerIds = new List<ulong>(8);
    public readonly List<string> PlayerNames = new List<string>(8);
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

    public static void CollectSideBrigades(in WarSnapshotView snap, byte side, List<WarBrigadeView> into)
    {
        into.Clear();
        if (side == 0 || snap.Brigades == null) return;
        for (int i = 0; i < snap.Brigades.Length; i++)
        {
            WarBrigadeView b = snap.Brigades[i];
            if (b.Side == side) into.Add(b);
        }
        into.Sort((a, b) =>
        {
            int c = a.FrontId.CompareTo(b.FrontId);
            return c != 0 ? c : a.Id.CompareTo(b.Id);
        });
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

    public static void CollectFriendlyZonesByKind(in WarSnapshotView snap, byte side, WarZoneKind kind, List<WarZoneView> into)
    {
        into.Clear();
        if (side == 0 || snap.Zones == null) return;
        for (int i = 0; i < snap.Zones.Count; i++)
        {
            WarZoneView z = snap.Zones[i];
            if (z.Owner == side && z.Kind == kind) into.Add(z);
        }
        into.Sort((a, b) =>
        {
            int c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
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
        return "FRONT #" + frontId.ToString(CultureInfo.InvariantCulture);
    }

    public static string FrontLabel(in WarSnapshotView snap, WarFrontView front)
    {
        string zoneName = ZoneName(in snap, front.HqZoneId);
        string tag = front.IsFallbackLine ? " [FALLBACK]" : front.IsPlayerDrawn ? " [LINE]" : string.Empty;
        if (!string.IsNullOrEmpty(zoneName))
            return "#" + front.Id.ToString(CultureInfo.InvariantCulture) + " · " + zoneName.ToUpperInvariant() + tag;
        return "FRONT #" + front.Id.ToString(CultureInfo.InvariantCulture) + tag;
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
        if (front.HqZoneId != 0 && WarState.TryGetZone(front.HqZoneId, out WarZoneView hq))
        {
            x = hq.X;
            z = hq.Z;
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
        x = z = 0f;
        return false;
    }

    public static string PostureLabel(WarPosture posture) => posture switch
    {
        WarPosture.Attack => "ADVANCE",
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

    public static string ZoneKindLabel(WarZoneKind kind) => kind switch
    {
        WarZoneKind.Airbase => "AIRBASE",
        WarZoneKind.Factory => "FACTORY",
        WarZoneKind.Port => "PORT",
        WarZoneKind.OpsSite => "OPS SITE",
        _ => "CITY",
    };

    public static string BrigadeTemplateLabel(WarBrigadeTemplate t) => t switch
    {
        WarBrigadeTemplate.Armored => "Armored",
        WarBrigadeTemplate.Mech => "Mechanized",
        WarBrigadeTemplate.Recon => "Recon",
        WarBrigadeTemplate.ShoradSam => "SHORAD / SAM",
        WarBrigadeTemplate.Artillery => "Artillery",
        WarBrigadeTemplate.Engineer => "Engineer",
        WarBrigadeTemplate.UrbanAssault => "Urban Assault",
        WarBrigadeTemplate.ConvoyEscort => "Convoy Escort",
        WarBrigadeTemplate.Logistics => "Logistics",
        _ => "Brigade",
    };

    public static string BrigadeTemplateShort(WarBrigadeTemplate t) => t switch
    {
        WarBrigadeTemplate.Armored => "ARM",
        WarBrigadeTemplate.Mech => "MECH",
        WarBrigadeTemplate.Recon => "RCN",
        WarBrigadeTemplate.ShoradSam => "SAM",
        WarBrigadeTemplate.Artillery => "ARTY",
        WarBrigadeTemplate.Engineer => "ENG",
        WarBrigadeTemplate.UrbanAssault => "URB",
        WarBrigadeTemplate.ConvoyEscort => "ESC",
        WarBrigadeTemplate.Logistics => "LOG",
        _ => "BDE",
    };

    public static string BrigadeMissionLabel(WarBrigadeMission m) => m switch
    {
        WarBrigadeMission.Frontline => "Frontline",
        WarBrigadeMission.Fallback => "Fallback",
        WarBrigadeMission.Garrison => "Garrison",
        WarBrigadeMission.Patrol => "Patrol",
        WarBrigadeMission.ConvoyEscort => "Convoy Escort",
        WarBrigadeMission.FireSupport => "Fire Support",
        WarBrigadeMission.Reserve => "Reserve",
        WarBrigadeMission.MicroOverride => "MICRO OVERRIDE",
        _ => "Reserve",
    };

    public static string BrigadeStanceLabel(WarBrigadeStance s) => s switch
    {
        WarBrigadeStance.Aggressive => "AGGRESSIVE",
        WarBrigadeStance.HoldFire => "HOLD FIRE",
        WarBrigadeStance.Defensive => "DEFENSIVE",
        _ => "BALANCED",
    };

    public static string CategoryShortLabel(WarProductionCategory cat) => cat switch
    {
        WarProductionCategory.Economy => "ECON",
        WarProductionCategory.Resources => "RES",
        WarProductionCategory.LightAir => "L-AIR",
        WarProductionCategory.HeavyRotaryAir => "H-AIR",
        WarProductionCategory.ArmorMech => "ARMOR",
        _ => "SAM/S",
    };

    public static string CategoryDefaultName(WarProductionCategory cat) => cat switch
    {
        WarProductionCategory.Economy => "Economy",
        WarProductionCategory.Resources => "Resources",
        WarProductionCategory.LightAir => "Fighters / Light Air",
        WarProductionCategory.HeavyRotaryAir => "Heavy / Rotary Air",
        WarProductionCategory.ArmorMech => "Armor & Mech",
        _ => "SAM / Support",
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
        WarGeneralStatus.InTransitRoad => "ROAD TRANSIT " + FormatDurationMmSs(g.TransitEtaS),
        WarGeneralStatus.InTransitAir => "AIR TRANSIT " + FormatDurationMmSs(g.TransitEtaS),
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

    public static string FindGeneralName(IReadOnlyList<WarGeneralView> generals, int generalId, string fallback)
    {
        if (generalId > 0 && generals != null)
        {
            for (int i = 0; i < generals.Count; i++)
            {
                if (generals[i].Id == generalId)
                {
                    string prefix = string.IsNullOrWhiteSpace(generals[i].RankTitle) ? string.Empty : generals[i].RankTitle.Trim() + " ";
                    return prefix + generals[i].Name;
                }
            }
        }
        return !string.IsNullOrWhiteSpace(fallback) ? FormatCommanderName(fallback) : "Unassigned";
    }

    public static string FormatReconEstimate(in WarReconZoneView r)
    {
        if (r.EstimatedUnitsMax <= 0 && r.Confidence01 <= 0.01f) return "Unknown";
        if (r.EstimatedUnitsMin == r.EstimatedUnitsMax)
            return r.EstimatedUnitsMin.ToString(CultureInfo.InvariantCulture);
        return "~" + r.EstimatedUnitsMin.ToString(CultureInfo.InvariantCulture) + "–" +
               r.EstimatedUnitsMax.ToString(CultureInfo.InvariantCulture);
    }

    public static string FormatReconAge(float gameTime, float lastObserved)
    {
        if (lastObserved <= 0f) return "UNSEEN";
        float age = Math.Max(0f, gameTime - lastObserved);
        if (age < 5f) return "LIVE";
        if (age < 90f) return ((int)Math.Round(age)).ToString(CultureInfo.InvariantCulture) + "s ago";
        int mins = (int)Math.Floor(age / 60f);
        return mins.ToString(CultureInfo.InvariantCulture) + "m ago";
    }

    public static string TrenchStageLabel(byte stage, float progress01)
    {
        int pct = (int)Math.Round(Math.Clamp(progress01, 0f, 1f) * 100f);
        if (stage == 0 && pct <= 0) return "None";
        if (stage == 0) return "Digging " + pct.ToString(CultureInfo.InvariantCulture) + "%";
        string name = stage switch
        {
            1 => "T1 Scrapes",
            2 => "T2 Trenches",
            3 => "T3 Bunkers",
            _ => "T" + stage.ToString(CultureInfo.InvariantCulture) + " Fortified",
        };
        return pct > 0 ? name + " (" + pct.ToString(CultureInfo.InvariantCulture) + "%)" : name;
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

    public static float ComputeFrontSupply01(in WarSnapshotView snap, in WarFrontView front)
    {
        if (front.HqZoneId != 0 && WarState.TryGetZone(front.HqZoneId, out WarZoneView hq))
            return Math.Clamp(hq.Supply, 0f, 1f);
        if (snap.FrontLines != null && snap.Links != null)
        {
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
                        sum += Math.Clamp(snap.Links[li].SupplyFlow, 0f, 1f);
                        n++;
                        break;
                    }
                }
            }
            if (n > 0) return sum / n;
        }
        return 0f;
    }

    public static int CountFrontBrigades(in WarSnapshotView snap, byte side, int frontId, out int aliveUnits, out int maxUnits)
    {
        int count = 0;
        aliveUnits = 0;
        maxUnits = 0;
        if (snap.Brigades != null)
        {
            for (int i = 0; i < snap.Brigades.Length; i++)
            {
                WarBrigadeView b = snap.Brigades[i];
                if (b.Side != side || b.FrontId != frontId) continue;
                count++;
                aliveUnits += Math.Max(0, b.AliveCount);
                maxUnits += Math.Max(0, b.MaxCount);
            }
        }
        return count;
    }

    public static void CountSideForces(
        in WarSnapshotView snap,
        byte side,
        out int airbasesAndCities,
        out int brigades,
        out int vehicles)
    {
        airbasesAndCities = 0;
        brigades = 0;
        vehicles = 0;
        if (side == 0) return;

        if (snap.Zones != null)
        {
            for (int i = 0; i < snap.Zones.Count; i++)
            {
                WarZoneView z = snap.Zones[i];
                if (z.Owner == side && (z.Kind == WarZoneKind.Airbase || z.Kind == WarZoneKind.Town))
                    airbasesAndCities++;
            }
        }

        if (snap.Brigades != null && snap.Brigades.Length > 0)
        {
            for (int i = 0; i < snap.Brigades.Length; i++)
            {
                WarBrigadeView b = snap.Brigades[i];
                if (b.Side != side) continue;
                brigades++;
                vehicles += Math.Max(0, b.AliveCount);
            }
        }
        else if (snap.Regiments != null)
        {
            for (int i = 0; i < snap.Regiments.Count; i++)
            {
                WarRegimentView r = snap.Regiments[i];
                if (r.Side != side) continue;
                brigades++;
                vehicles += Math.Max(0, r.UnitCount);
            }
        }
    }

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
            if (f.Directive.Priority == WarPriority.Main) return f.PlanSentence;
            int w = f.Id == activeFrontId ? int.MaxValue : f.RegimentCount * 16 + f.LinkCount;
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

            if (f.ControlPoints != null)
            {
                for (int p = 0; p < f.ControlPoints.Length; p++)
                {
                    float dx = f.ControlPoints[p].X - worldX;
                    float dz = f.ControlPoints[p].Z - worldZ;
                    float d2 = dx * dx + dz * dz;
                    if (d2 < bestDistSq)
                    {
                        bestDistSq = d2;
                        bestFront = f;
                        found = true;
                    }
                }
            }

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

    public static string DoctrineEffect(WarDoctrine doc) => doc switch
    {
        WarDoctrine.TotalWar => "2 offensives at once · high-tempo push",
        WarDoctrine.Fortress => "2x trench speed · +35% front defense",
        WarDoctrine.ShadowWar => "-30% OPS pool cost · covert posture",
        _ => "No doctrine enacted",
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

    public static string FormatCommanderName(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName)) return "COMMANDER";
        string upper = rawName.Trim().ToUpperInvariant();
        if (upper.StartsWith("GEN.", StringComparison.Ordinal) || upper.StartsWith("GEN ", StringComparison.Ordinal))
            return upper;
        return "GEN. " + upper;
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

            string frontName = FrontLabel(in snap, f);
            string posture = PostureLabel(f.Posture);
            string tempo = AggressivenessLabel(f.Aggressiveness);
            int bdeCount = CountFrontBrigades(in snap, side, f.Id, out _, out _);
            string force = bdeCount > 0
                ? bdeCount.ToString(CultureInfo.InvariantCulture) + " BDE"
                : f.RegimentCount.ToString(CultureInfo.InvariantCulture) + " REG";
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
