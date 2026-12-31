using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

internal readonly struct WarGeneralEffectSpec
{
    public readonly string Stat;
    public readonly WarEffectOp Op;
    public readonly float Factor;
    public readonly string Label;
    public readonly bool ForceSideScope;

    public WarGeneralEffectSpec(string stat, WarEffectOp op, float factor, string label, bool forceSideScope = false)
    {
        Stat = stat ?? string.Empty;
        Op = op;
        Factor = factor;
        Label = label ?? string.Empty;
        ForceSideScope = forceSideScope;
    }
}

internal sealed class WarGeneralDef
{
    public int SlotIndex { get; }
    public string BdfName { get; }
    public string PalaName { get; }
    public string RankTitle { get; }
    public WarCommanderTrait Trait { get; }
    public WarGeneralAttachmentKind PreferredRole { get; }
    public string BonusSummary { get; }
    public WarGeneralEffectSpec[] PreferredEffects { get; }
    public WarGeneralEffectSpec[] FallbackEffects { get; }

    public WarGeneralDef(
        int slotIndex,
        string bdfName,
        string palaName,
        string rankTitle,
        WarCommanderTrait trait,
        WarGeneralAttachmentKind preferredRole,
        string bonusSummary,
        WarGeneralEffectSpec[] preferredEffects,
        WarGeneralEffectSpec[] fallbackEffects)
    {
        SlotIndex = slotIndex;
        BdfName = bdfName ?? string.Empty;
        PalaName = palaName ?? string.Empty;
        RankTitle = rankTitle ?? string.Empty;
        Trait = trait;
        PreferredRole = preferredRole;
        BonusSummary = bonusSummary ?? string.Empty;
        PreferredEffects = preferredEffects ?? Array.Empty<WarGeneralEffectSpec>();
        FallbackEffects = fallbackEffects ?? Array.Empty<WarGeneralEffectSpec>();
    }
}

/// <summary>
/// Curated fixed roster of 7 named officers per faction (no recruitment, no XP, permanent KIA).
/// </summary>
internal static class WarGeneralCatalog
{
    public const int RosterSizePerSide = 7;
    public const float RoadTransitSpeedMps = 18f;
    public const float AirTransitSpeedMps = 65f;
    public const float MinRoadTransitSeconds = 12f;
    public const float MaxRoadTransitSeconds = 180f;
    public const float MinAirTransitSeconds = 10f;
    public const float MaxAirTransitSeconds = 90f;
    public const float InstantArrivalRadiusM = 250f;

    private static readonly WarGeneralDef[] Roster =
    {
        new WarGeneralDef(
            1, "M. Lindholm", "V. Krol", "GEN",
            WarCommanderTrait.Quartermaster, WarGeneralAttachmentKind.TheaterHq,
            "+12% Pool Income / +8% Supply (Theater HQ)",
            new[]
            {
                new WarGeneralEffectSpec("pool_income", WarEffectOp.Multiply, 1.12f, "Theater HQ (+12% Pool)", forceSideScope: true),
                new WarGeneralEffectSpec("supply", WarEffectOp.Multiply, 1.08f, "Theater HQ (+8% Supply)", forceSideScope: true),
            },
            new[]
            {
                new WarGeneralEffectSpec("supply", WarEffectOp.Multiply, 1.08f, "Staff Officer (+8% Supply)"),
            }),

        new WarGeneralDef(
            2, "A. Voss", "D. Rask", "LT GEN",
            WarCommanderTrait.Spearhead, WarGeneralAttachmentKind.Group,
            "+20% Attack Power (Army Group)",
            new[]
            {
                new WarGeneralEffectSpec("attack_power", WarEffectOp.Multiply, 1.20f, "Spearhead (+20% Attack)"),
            },
            new[]
            {
                new WarGeneralEffectSpec("attack_power", WarEffectOp.Multiply, 1.08f, "Spearhead (+8% Attack)"),
            }),

        new WarGeneralDef(
            3, "I. Brandt", "T. Straka", "MAJ GEN",
            WarCommanderTrait.Engineer, WarGeneralAttachmentKind.Sector,
            "+30% Trench Speed / +18% Defense (Sector)",
            new[]
            {
                new WarGeneralEffectSpec("trench_speed", WarEffectOp.Multiply, 1.30f, "Engineer (+30% Trench)"),
                new WarGeneralEffectSpec("defense", WarEffectOp.Multiply, 1.18f, "Engineer (+18% Defense)"),
            },
            new[]
            {
                new WarGeneralEffectSpec("defense", WarEffectOp.Multiply, 1.10f, "Engineer (+10% Defense)"),
            }),

        new WarGeneralDef(
            4, "R. Sato", "N. Varga", "MAJ GEN",
            WarCommanderTrait.Signal, WarGeneralAttachmentKind.Group,
            "+20% Supply Flow / +10% Attack (Group / Sector)",
            new[]
            {
                new WarGeneralEffectSpec("supply", WarEffectOp.Multiply, 1.20f, "Signal (+20% Supply)"),
                new WarGeneralEffectSpec("attack_power", WarEffectOp.Multiply, 1.10f, "Signal (+10% Attack)"),
            },
            new[]
            {
                new WarGeneralEffectSpec("supply", WarEffectOp.Multiply, 1.10f, "Signal (+10% Supply)"),
            }),

        new WarGeneralDef(
            5, "E. Mercer", "K. Dorn", "BRIG GEN",
            WarCommanderTrait.Spearhead, WarGeneralAttachmentKind.Group,
            "+15% Attack / +15% Defense (Group / Sector)",
            new[]
            {
                new WarGeneralEffectSpec("attack_power", WarEffectOp.Multiply, 1.15f, "Siege Master (+15% Attack)"),
                new WarGeneralEffectSpec("defense", WarEffectOp.Multiply, 1.15f, "Siege Master (+15% Defense)"),
            },
            new[]
            {
                new WarGeneralEffectSpec("defense", WarEffectOp.Multiply, 1.15f, "Siege Defense (+15% Defense)"),
            }),

        new WarGeneralDef(
            6, "P. Keller", "J. Marek", "MAJ GEN",
            WarCommanderTrait.Quartermaster, WarGeneralAttachmentKind.Sector,
            "+20% Factory Output / +10% Pool (Industrial Sector)",
            new[]
            {
                new WarGeneralEffectSpec("factory_output", WarEffectOp.Multiply, 1.20f, "Industrialist (+20% Factory)"),
                new WarGeneralEffectSpec("pool_income", WarEffectOp.Multiply, 1.10f, "Industrialist (+10% Pool)", forceSideScope: true),
            },
            new[]
            {
                new WarGeneralEffectSpec("pool_income", WarEffectOp.Multiply, 1.06f, "Quartermaster (+6% Pool)", forceSideScope: true),
            }),

        new WarGeneralDef(
            7, "S. Reyes", "L. Corvo", "BRIG GEN",
            WarCommanderTrait.Engineer, WarGeneralAttachmentKind.Sector,
            "+25% Sector Defense / +20% Air Defense (Garrison Sector)",
            new[]
            {
                new WarGeneralEffectSpec("defense", WarEffectOp.Multiply, 1.25f, "Garrison Cmd (+25% Defense)"),
                new WarGeneralEffectSpec("air_defense", WarEffectOp.Multiply, 1.20f, "Garrison Cmd (+20% Air Def)"),
            },
            new[]
            {
                new WarGeneralEffectSpec("defense", WarEffectOp.Multiply, 1.12f, "Garrison Cmd (+12% Defense)"),
            }),
    };

    public static int MakeGeneralId(byte side, int slotIndex) => side * 100 + slotIndex;

    public static WarGeneralDef FindDefById(int generalId)
    {
        int slot = generalId % 100;
        if (slot < 1 || slot > Roster.Length) return null;
        return Roster[slot - 1];
    }

    public static WarGeneralEffectSpec[] GetActiveEffects(WarGeneral general, bool sectorMatchesSpecialty = true)
    {
        if (general == null || general.Status != WarGeneralStatus.Ready ||
            general.AttachmentKind == WarGeneralAttachmentKind.Unassigned)
            return Array.Empty<WarGeneralEffectSpec>();

        WarGeneralDef def = FindDefById(general.Id);
        if (def == null) return Array.Empty<WarGeneralEffectSpec>();
        int slot = general.Id % 100;
        // Signal (4) and Siege Master (5) grant full preferred bonuses on either Group or Sector posts.
        bool roleOk = general.AttachmentKind == def.PreferredRole ||
            ((slot == 4 || slot == 5) && general.AttachmentKind == WarGeneralAttachmentKind.Sector);
        if (roleOk && general.AttachmentKind == WarGeneralAttachmentKind.Sector)
            roleOk = sectorMatchesSpecialty;
        return roleOk ? def.PreferredEffects : def.FallbackEffects;
    }

    /// <summary>Slot 6 wants an Industrial/Plant sector; Slot 7 wants an Urban/Airbase/Port sector; other Sector officers match any sector.</summary>
    public static bool MatchesSectorSpecialty(int generalId, bool hasFactoryOrPlant, bool hasUrbanOrHub) => (generalId % 100) switch
    {
        6 => hasFactoryOrPlant,
        7 => hasUrbanOrHub,
        _ => true,
    };

    public static string EffectSourceKey(int generalId) => "cmd:gen:" + generalId;

    public static float ComputeTransitSeconds(float fromX, float fromZ, float toX, float toZ, bool isAir)
    {
        float dx = toX - fromX;
        float dz = toZ - fromZ;
        float dist = MathF.Sqrt(dx * dx + dz * dz);
        if (!float.IsFinite(dist) || dist <= InstantArrivalRadiusM)
            return 0f;

        if (isAir)
            return Math.Clamp(dist / AirTransitSpeedMps, MinAirTransitSeconds, MaxAirTransitSeconds);
        return Math.Clamp(dist / RoadTransitSpeedMps, MinRoadTransitSeconds, MaxRoadTransitSeconds);
    }

    public static bool EnsureSideGenerals(WarModel model, byte side, bool? isPrimevaOverride = null)
    {
        if (model == null || side == 0) return false;
        bool primeva = isPrimevaOverride ?? WarGroupCatalog.IsPrimevaSide(side);
        bool addedAny = false;

        // Locate initial HQ coordinates (first owned Airbase, else first owned zone)
        float hqX = 0f, hqZ = 0f;
        bool foundHq = false;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if (z.Owner != side) continue;
            if (!foundHq || z.Kind == WarZoneKind.Airbase)
            {
                hqX = z.X;
                hqZ = z.Z;
                foundHq = true;
                if (z.Kind == WarZoneKind.Airbase) break;
            }
        }

        for (int i = 0; i < Roster.Length; i++)
        {
            WarGeneralDef def = Roster[i];
            int id = MakeGeneralId(side, def.SlotIndex);
            if (model.FindGeneral(id) != null) continue;

            string name = primeva ? def.PalaName : def.BdfName;
            if (side > 2) name = $"{name} ({side})";

            var general = new WarGeneral(
                id,
                side,
                name,
                def.RankTitle,
                def.Trait,
                def.BonusSummary,
                def.PreferredRole,
                WarGeneralAttachmentKind.Unassigned,
                attachmentTargetId: 0,
                WarGeneralStatus.Ready,
                hqX,
                hqZ);
            model.UpsertGeneral(general);
            addedAny = true;
        }

        return addedAny;
    }
}
