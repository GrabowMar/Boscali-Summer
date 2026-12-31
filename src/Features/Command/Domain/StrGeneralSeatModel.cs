using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Command.Domain;

internal sealed class StrGeneralSeatScratch
{
    public readonly List<WarSectorView> Sectors = new List<WarSectorView>(16);
    public readonly List<WarGroupView> Groups = new List<WarGroupView>(48);
    public readonly List<WarGeneralView> Generals = new List<WarGeneralView>(12);
    public readonly List<WarContractView> Contracts = new List<WarContractView>(12);
    public readonly List<ulong> PlayerIds = new List<ulong>(8);
    public readonly List<string> PlayerNames = new List<string>(8);
}

/// <summary>
/// Reads the war snapshot for the STR board: sorts strategic sectors, army groups, generals, and contracts,
/// formats strict-ASCII labels, and computes strength-weighted momentum.
/// </summary>
internal static class StrGeneralSeatModel
{
    private const float MomentumEmaTauSeconds = 5f;
    private static byte momentumEmaSide;
    private static float momentumEmaValue = -1f;
    private static float momentumEmaTime = -1f;

    private static readonly Comparison<WarSectorView> BySectorUrgency = CompareSectors;
    private static readonly Comparison<WarGroupView> ByContactThenSector = CompareGroups;
    private static byte sortSide;
    private static int sortSectorId;

    public static void ResetMomentumTrend()
    {
        momentumEmaSide = 0;
        momentumEmaValue = -1f;
        momentumEmaTime = -1f;
    }

    public static void CollectSectors(in WarSnapshotView snap, byte side, List<WarSectorView> into)
    {
        into.Clear();
        if (snap.Sectors == null) return;
        for (int i = 0; i < snap.Sectors.Count; i++)
            into.Add(snap.Sectors[i]);
        sortSide = side;
        into.Sort(BySectorUrgency);
    }

    private static int CompareSectors(WarSectorView a, WarSectorView b)
    {
        int c = b.IsContested.CompareTo(a.IsContested);
        if (c == 0)
        {
            int ra = SectorSortRank(in a, sortSide);
            int rb = SectorSortRank(in b, sortSide);
            c = ra.CompareTo(rb);
        }
        return c != 0 ? c : a.Id.CompareTo(b.Id);
    }

    private static int SectorSortRank(in WarSectorView s, byte side)
    {
        if (side != 0 && s.Owner == side) return 0;
        if (s.Owner == 0) return 1;
        return 2;
    }

    public static void CollectSideGroups(in WarSnapshotView snap, byte side, int selectedSectorId, List<WarGroupView> into)
    {
        into.Clear();
        if (side == 0 || snap.Groups == null) return;
        for (int i = 0; i < snap.Groups.Length; i++)
        {
            WarGroupView g = snap.Groups[i];
            if (g.Side == side && g.AliveCount > 0) into.Add(g);
        }
        sortSectorId = selectedSectorId;
        into.Sort(ByContactThenSector);
    }

    private static int CompareGroups(WarGroupView a, WarGroupView b)
    {
        int c = InContact(b.Activity).CompareTo(InContact(a.Activity));
        if (c == 0) c = SectorRank(in a).CompareTo(SectorRank(in b));
        if (c == 0) c = TemplateCombatRank(a.Template).CompareTo(TemplateCombatRank(b.Template));
        return c != 0 ? c : a.Id.CompareTo(b.Id);
    }

    private static int SectorRank(in WarGroupView g) =>
        g.AssignedSectorId > 0 && g.AssignedSectorId == sortSectorId ? 0
        : g.AssignedSectorId > 0 ? g.AssignedSectorId
        : g.Mission == WarGroupMission.Reserve ? int.MaxValue - 1 : int.MaxValue;

    public static void CollectSideContracts(in WarSnapshotView snap, byte side, List<WarContractView> into)
    {
        into.Clear();
        if (side == 0 || snap.Contracts == null) return;
        for (int i = 0; i < snap.Contracts.Count; i++)
        {
            WarContractView c = snap.Contracts[i];
            if (c.Side == side && c.Status != WarContractStatus.Completed) into.Add(c);
        }
        into.Sort((a, b) =>
        {
            int c = (b.Status == WarContractStatus.Active).CompareTo(a.Status == WarContractStatus.Active);
            if (c == 0) c = b.Money.CompareTo(a.Money);
            return c != 0 ? c : a.Id.CompareTo(b.Id);
        });
    }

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

    public static string SectorName(in WarSnapshotView snap, int sectorId)
    {
        if (sectorId == 0) return string.Empty;
        if (snap.Sectors != null)
        {
            for (int i = 0; i < snap.Sectors.Count; i++)
                if (snap.Sectors[i].Id == sectorId)
                    return snap.Sectors[i].Name;
        }
        return snap.TryGetSector(sectorId, out WarSectorView s) ? s.Name : string.Empty;
    }

    public static string ZoneName(in WarSnapshotView snap, int zoneId)
    {
        if (zoneId == 0) return string.Empty;
        if (snap.Zones != null)
        {
            for (int i = 0; i < snap.Zones.Count; i++)
                if (snap.Zones[i].Id == zoneId)
                    return snap.Zones[i].Name;
        }
        return WarState.TryGetZone(zoneId, out WarZoneView z) ? z.Name : string.Empty;
    }

    public static string GroupTemplateLabel(WarGroupTemplate t) => t switch
    {
        WarGroupTemplate.Armor => "Armor",
        WarGroupTemplate.Mechanized => "Mechanized",
        WarGroupTemplate.AirDefense => "Air Defense",
        WarGroupTemplate.FireSupport => "Fire Support",
        WarGroupTemplate.AssaultRecon => "Recon / Eng",
        WarGroupTemplate.Logistics => "Logistics",
        _ => "Army Group",
    };

    public static string GroupTemplateShort(WarGroupTemplate t) => t switch
    {
        WarGroupTemplate.Armor => "ARM",
        WarGroupTemplate.Mechanized => "MECH",
        WarGroupTemplate.AirDefense => "SHORAD",
        WarGroupTemplate.FireSupport => "ARTY",
        WarGroupTemplate.AssaultRecon => "RECON",
        WarGroupTemplate.Logistics => "LOGI",
        _ => "GRP",
    };

    public static string SectorOrderLabel(WarSectorOrderKind order) => order switch
    {
        WarSectorOrderKind.Attack => "ATTACK",
        WarSectorOrderKind.Reserve => "RESERVE",
        _ => "GARRISON",
    };

    public static string GroupTask(in WarSnapshotView snap, in WarGroupView g)
    {
        string place = g.AssignedSectorId > 0
            ? SectorName(in snap, g.AssignedSectorId).ToUpperInvariant()
            : ZoneName(in snap, g.TargetZoneId).ToUpperInvariant();
        string task = g.AssignedSectorId > 0
            ? SectorOrderLabel(g.SectorOrder)
            : g.Mission switch
            {
                WarGroupMission.Garrison => "GARRISON",
                WarGroupMission.Reserve => "RESERVE",
                _ => "ACTIVE",
            };
        return place.Length == 0 ? task : task + " " + place;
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

    public static int KmToGo(in WarGroupView g)
    {
        if (!g.HasDestination || g.Activity is not (WarGroupActivity.March or WarGroupActivity.Assault or WarGroupActivity.Withdraw)) return 0;
        float dx = g.DestX - g.X, dz = g.DestZ - g.Z;
        return Math.Max(1, (int)MathF.Round(MathF.Sqrt(dx * dx + dz * dz) / 1000f));
    }

    public static string GroupLine(in WarSnapshotView snap, in WarGroupView g, int kmToGo)
    {
        string task = GroupTask(in snap, in g);
        string act = g.IsSettledHold && g.Activity == WarGroupActivity.Hold ? "DUG IN" : GroupActivityLabel(g.Activity);
        string line = task.Length > 0 ? task + " | " + act : act;
        return kmToGo > 0 ? line + " " + kmToGo.ToString(CultureInfo.InvariantCulture) + " KM" : line;
    }

    public static string GroupStanceShort(WarGroupStance s) => s switch
    {
        WarGroupStance.Aggressive => "AGG",
        WarGroupStance.Defensive => "DEF",
        WarGroupStance.HoldFire => "HOLD",
        _ => "BAL",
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
            case WarGeneralAttachmentKind.Sector:
            {
                string sn = SectorName(in snap, g.AttachmentTargetId);
                return sn.Length > 0 ? "Sector " + sn : "Sector #" + g.AttachmentTargetId.ToString(CultureInfo.InvariantCulture);
            }
            case WarGeneralAttachmentKind.Group:
            {
                if (snap.Groups != null)
                {
                    for (int i = 0; i < snap.Groups.Length; i++)
                        if (snap.Groups[i].Id == g.AttachmentTargetId)
                            return snap.Groups[i].Name;
                }
                return "Group #" + g.AttachmentTargetId.ToString(CultureInfo.InvariantCulture);
            }
            default:
                return "Unassigned";
        }
    }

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
