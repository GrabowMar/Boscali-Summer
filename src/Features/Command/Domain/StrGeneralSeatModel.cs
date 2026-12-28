using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Command.Domain;

/// <summary>One line of the objective list.</summary>
internal readonly struct StrObjectiveRow
{
    public readonly WarObjectiveView View;
    public readonly WarObjectiveState State;
    /// <summary>The state in capitals.</summary>
    public readonly string Tag;
    public bool IsMain => View.Directive.Priority == WarPriority.Main;

    public StrObjectiveRow(in WarObjectiveView view, WarObjectiveState state, string tag)
    {
        View = view;
        State = state;
        Tag = tag;
    }
}

internal sealed class StrGeneralSeatScratch
{
    public readonly List<StrObjectiveRow> Objectives = new List<StrObjectiveRow>(24);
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

    private static readonly Comparison<StrObjectiveRow> ByUrgency = (a, b) =>
    {
        int c = b.IsMain.CompareTo(a.IsMain);
        if (c == 0) c = ((int)a.State).CompareTo((int)b.State);
        return c != 0 ? c : a.View.ZoneId.CompareTo(b.View.ZoneId);
    };
    private static readonly Comparison<WarGroupView> ByContactThenTown = CompareGroups;
    private static int sortZoneId;

    public static void ResetMomentumTrend()
    {
        momentumEmaSide = 0;
        momentumEmaValue = -1f;
        momentumEmaTime = -1f;
    }

    /// <summary>The side's objectives: the main effort first, then the most urgent.</summary>
    public static void CollectObjectives(in WarSnapshotView snap, byte side, List<StrObjectiveRow> into)
    {
        into.Clear();
        if (side == 0 || snap.Objectives == null) return;
        for (int i = 0; i < snap.Objectives.Count; i++)
        {
            WarObjectiveView o = snap.Objectives[i];
            if (o.Side != side) continue;
            WarObjectiveState state = WarObjectiveStatus.Read(in snap, in o, out string tag);
            into.Add(new StrObjectiveRow(in o, state, tag));
        }
        into.Sort(ByUrgency);
    }

    /// <summary>The town the panel talks about: the picked one while it is an objective, else the first of the list.</summary>
    public static int PickObjective(List<StrObjectiveRow> objectives, int pickedZoneId)
    {
        for (int i = 0; i < objectives.Count; i++)
            if (objectives[i].View.ZoneId == pickedZoneId) return pickedZoneId;
        return objectives.Count > 0 ? objectives[0].View.ZoneId : 0;
    }

    // Groups in contact first, then the selected town's, the other towns' and the rear.
    public static void CollectSideGroups(in WarSnapshotView snap, byte side, int selectedZoneId, List<WarGroupView> into)
    {
        into.Clear();
        if (side == 0 || snap.Groups == null) return;
        for (int i = 0; i < snap.Groups.Length; i++)
        {
            WarGroupView g = snap.Groups[i];
            if (g.Side == side && g.AliveCount > 0) into.Add(g);
        }
        sortZoneId = selectedZoneId;
        into.Sort(ByContactThenTown);
    }

    private static int CompareGroups(WarGroupView a, WarGroupView b)
    {
        int c = InContact(b.Activity).CompareTo(InContact(a.Activity));
        if (c == 0) c = TownRank(in a).CompareTo(TownRank(in b));
        if (c == 0) c = TemplateCombatRank(a.Template).CompareTo(TemplateCombatRank(b.Template));
        return c != 0 ? c : a.Id.CompareTo(b.Id);
    }

    private static int TownRank(in WarGroupView g) =>
        g.TargetZoneId > 0 && g.TargetZoneId == sortZoneId ? 0
        : g.Mission == WarGroupMission.Objective ? g.TargetZoneId
        : g.Mission == WarGroupMission.Reserve ? int.MaxValue - 1 : int.MaxValue;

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

    /// <summary>Who stands at a town in words, as far as we know: "2 GROUPS · ENEMY STRONG", at a town we hold also "DUG IN 40%".</summary>
    public static string Forces(in WarObjectiveView o)
    {
        string text = o.GroupCount <= 0 ? "NO GROUPS" : o.GroupCount.ToString(CultureInfo.InvariantCulture) + (o.GroupCount == 1 ? " GROUP" : " GROUPS");
        int enemy = EnemyLevel(in o), trench = TrenchPercent(in o);
        if (enemy > 0 || o.Task == WarObjectiveTask.Seize) text += " · ENEMY " + EnemyWords[enemy];
        if (trench > 0 && o.Task == WarObjectiveTask.Hold) text += " · DUG IN " + trench.ToString(CultureInfo.InvariantCulture) + "%";
        return text;
    }

    private static readonly string[] EnemyWords = { "NOT SEEN", "LIGHT", "MEDIUM", "STRONG", "MASSED" };

    /// <summary>Known enemy strength in the steps of the threat map, 0-4.</summary>
    public static int EnemyLevel(in WarObjectiveView o) =>
        o.EnemyPower <= 0f ? 0 : o.EnemyPower < 7f ? 1 : o.EnemyPower < 16f ? 2 : o.EnemyPower < 32f ? 3 : 4;

    /// <summary>A trench under 5 % is not worth a word.</summary>
    public static int TrenchPercent(in WarObjectiveView o)
    {
        int percent = (int)MathF.Round(Math.Clamp(o.Entrench01, 0f, 1f) * 100f);
        return percent < 5 ? 0 : percent;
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

    /// <summary>Where a group belongs, in capitals: a bare town is one it holds.</summary>
    public static string GroupTask(in WarSnapshotView snap, in WarGroupView g)
    {
        string town = ZoneName(in snap, g.TargetZoneId).ToUpperInvariant();
        string task = g.Mission switch
        {
            WarGroupMission.Garrison => "GARRISON",
            WarGroupMission.Reserve => "RESERVE",
            _ => town.Length == 0 || WarIntel.ZoneOwner(in snap, g.TargetZoneId) == g.Side ? string.Empty : "ATTACK",
        };
        return task.Length == 0 ? town : town.Length == 0 ? task : task + " " + town;
    }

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

    /// <summary>Where a group belongs and what it does: "ATTACK AGRAPOL · MARCH 4 KM".</summary>
    public static string GroupLine(in WarSnapshotView snap, in WarGroupView g, int kmToGo)
    {
        string task = GroupTask(in snap, in g);
        string line = (task.Length > 0 ? task + " · " : string.Empty) +
            (g.IsSettledHold && g.Activity == WarGroupActivity.Hold ? "DUG IN" : GroupActivityLabel(g.Activity));
        return kmToGo > 0 ? line + " " + kmToGo.ToString(CultureInfo.InvariantCulture) + " KM" : line;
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
            case WarGeneralAttachmentKind.Objective:
                return "Commands " + ZoneName(in snap, g.AttachmentTargetId);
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
        WarDoctrine.Fortress => "2x trench speed · +35% defense",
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
