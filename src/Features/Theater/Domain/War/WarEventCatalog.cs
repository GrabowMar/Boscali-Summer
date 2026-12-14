using System;
using System.Collections.Generic;
using System.Globalization;

namespace BoscaliSummer.Features.Theater.Domain.War;

internal enum WarEventCategory : byte
{
    Economic = 0,
    Political = 1,
    Hazard = 2,
}

internal enum WarEventTier : byte
{
    Minor = 0,
    Medium = 1,
    Super = 2,
}

internal enum WarEventTarget : byte
{
    All = 0,
    Leading = 1,
    Losing = 2,
}

internal readonly struct WarEventMod
{
    public readonly string Stat;
    public readonly float Factor;
    public readonly string Label;

    public WarEventMod(string stat, float factor, string label)
    {
        Stat = stat;
        Factor = factor;
        Label = label;
    }

    public float ScaledFactor(float strength) =>
        Math.Clamp(1f + (Factor - 1f) * Math.Clamp(strength, 0f, 2f), 0.25f, 3.0f);

    public bool IsPositive
    {
        get
        {
            if (Stat == "ops_cost") return Factor < 1f;
            return Factor > 1f;
        }
    }

    public string FormatChip(float strength)
    {
        float scaled = ScaledFactor(strength);
        int pct = (int)MathF.Round((scaled - 1f) * 100f);
        if (pct == 0) return Label + " 0%";
        string sign = pct > 0 ? "+" : "";
        return Label + " " + sign + pct.ToString(CultureInfo.InvariantCulture) + "%";
    }
}

internal sealed class WarEventDef
{
    public readonly string Id;
    public readonly string Title;
    public readonly string PosterId;
    public readonly WarEventCategory Category;
    public readonly WarEventTier Tier;
    public readonly WarEventTarget Target;
    public readonly float DurationS;
    public readonly string Briefing;
    public readonly WarEventMod[] Modifiers;

    public WarEventDef(
        string id,
        string title,
        string posterId,
        WarEventCategory category,
        WarEventTier tier,
        WarEventTarget target,
        float durationS,
        string briefing,
        params WarEventMod[] modifiers)
    {
        Id = id;
        Title = title;
        PosterId = posterId;
        Category = category;
        Tier = tier;
        Target = target;
        DurationS = durationS;
        Briefing = briefing;
        Modifiers = modifiers ?? Array.Empty<WarEventMod>();
    }

    public string BuildSummary(float strength = 1f)
    {
        if (Modifiers.Length == 0 || strength <= 0.001f) return "Theater wire bulletin (flavor)";
        var parts = new string[Modifiers.Length];
        for (int i = 0; i < Modifiers.Length; i++)
            parts[i] = Modifiers[i].FormatChip(strength);
        return string.Join(" · ", parts);
    }
}

internal struct WarEventDirectorConfig
{
    public bool Enabled;
    public bool SuperEventsEnabled;
    public float EffectStrength;
    public float GapMinSeconds;
    public float GapMaxSeconds;

    public static WarEventDirectorConfig Default => new WarEventDirectorConfig
    {
        Enabled = true,
        SuperEventsEnabled = true,
        EffectStrength = 1f,
        GapMinSeconds = 90f,
        GapMaxSeconds = 210f,
    };
}

internal readonly struct WarEventHistoryEntry
{
    public readonly string Id;
    public readonly string Title;
    public readonly string Summary;
    public readonly string PosterId;
    public readonly byte TargetSide;
    public readonly float StartedAt;
    public readonly float EndsAt;
    public readonly WarEventTier Tier;
    public readonly WarEventCategory Category;

    public WarEventHistoryEntry(
        string id,
        string title,
        string summary,
        string posterId,
        byte targetSide,
        float startedAt,
        float endsAt,
        WarEventTier tier,
        WarEventCategory category)
    {
        Id = id ?? string.Empty;
        Title = title ?? string.Empty;
        Summary = summary ?? string.Empty;
        PosterId = posterId ?? string.Empty;
        TargetSide = targetSide;
        StartedAt = startedAt;
        EndsAt = endsAt;
        Tier = tier;
        Category = category;
    }
}

/// <summary>
/// Curated theater event catalog mapped 1:1 to shipped BoscaliSummer.EventsArt posters in theater.bsa.
/// Pure domain (zero Unity dependency).
/// </summary>
internal static class WarEventCatalog
{
    public static readonly WarEventDef[] All =
    {
        // Indices 0..4 match the original WarTheaterRules sequence for deterministic test compatibility.
        new WarEventDef(
            "fuel_shortage", "Fuel Depot Fire", "fuel_depot_fire",
            WarEventCategory.Hazard, WarEventTier.Medium, WarEventTarget.Leading, 150f,
            "A forward fuel depot is burning and the nearest reserves are rationed. Convoys run lean and support operations carry a surcharge until tankers restore flow.",
            new WarEventMod("supply", 0.80f, "SUPPLY"),
            new WarEventMod("ops_cost", 1.15f, "OPS COST")),

        new WarEventDef(
            "war_bond_drive", "War Bond Drive", "war_bond_drive",
            WarEventCategory.Political, WarEventTier.Minor, WarEventTarget.Losing, 150f,
            "A public subscription drive has oversubscribed and the treasury is releasing proceeds straight to theater command.",
            new WarEventMod("pool_income", 1.35f, "POOL")),

        new WarEventDef(
            "monsoon_season", "Monsoon Logistics", "monsoon_season",
            WarEventCategory.Hazard, WarEventTier.Minor, WarEventTarget.All, 140f,
            "Monsoon squalls have washed out unpaved supply legs and slowed courier sorties across the theater.",
            new WarEventMod("supply", 0.85f, "SUPPLY"),
            new WarEventMod("ops_cost", 1.15f, "OPS COST")),

        new WarEventDef(
            "allied_intervention", "Allied Intervention", "allied_intervention",
            WarEventCategory.Political, WarEventTier.Super, WarEventTarget.Losing, 210f,
            "Coalition heavy airlift and overland freight are crossing the frontier for the hard-pressed side. Emergency credit, munitions, and ground crews reinforce the line.",
            new WarEventMod("readiness", 1.22f, "READINESS"),
            new WarEventMod("pool_income", 1.35f, "POOL"),
            new WarEventMod("ops_cost", 0.78f, "OPS COST")),

        new WarEventDef(
            "partisan_supply_raid", "Partisan Supply Raid", "partisan_supply_raid",
            WarEventCategory.Hazard, WarEventTier.Super, WarEventTarget.Leading, 195f,
            "Saboteurs have hit the leading side's rear freight corridor. Repair crews scramble while front depots run down their buffer stocks.",
            new WarEventMod("supply", 0.72f, "SUPPLY"),
            new WarEventMod("ops_cost", 1.25f, "OPS COST"),
            new WarEventMod("readiness", 0.88f, "READINESS")),

        // Additional Superevents
        new WarEventDef(
            "emergency_appropriation", "Emergency Appropriation", "emergency_appropriation",
            WarEventCategory.Economic, WarEventTier.Super, WarEventTarget.Losing, 210f,
            "The war cabinet has cracked open the national strategic reserve to stabilize the collapsing line. Command pool inflow surges and emergency requisitions clear at priority.",
            new WarEventMod("pool_income", 1.45f, "POOL"),
            new WarEventMod("supply", 1.18f, "SUPPLY"),
            new WarEventMod("ops_cost", 0.82f, "OPS COST")),

        new WarEventDef(
            "frontline_overstretch", "Frontline Overstretch", "frontline_overstretch",
            WarEventCategory.Economic, WarEventTier.Super, WarEventTarget.Leading, 195f,
            "The advancing side has outrun its railheads and forward workshops. Stretched columns burn through spare parts and command bandwidth faster than depots can replenish.",
            new WarEventMod("supply", 0.76f, "SUPPLY"),
            new WarEventMod("readiness", 0.86f, "READINESS"),
            new WarEventMod("ops_cost", 1.22f, "OPS COST")),

        new WarEventDef(
            "munitions_crisis", "Munitions Crisis", "munitions_crisis",
            WarEventCategory.Hazard, WarEventTier.Super, WarEventTarget.All, 200f,
            "A theater-wide shell and missile shortage is draining magazines on both sides. Fire support and strategic assets demand premium command allocation.",
            new WarEventMod("ops_cost", 1.35f, "OPS COST"),
            new WarEventMod("readiness", 0.88f, "READINESS")),

        new WarEventDef(
            "ceasefire_ultimatum", "Ceasefire Ultimatum", "ceasefire_ultimatum",
            WarEventCategory.Political, WarEventTier.Super, WarEventTarget.All, 180f,
            "Diplomatic mediators have set a hard deadline. Both headquarters surge stockpiled materiel to seize leverage before talks lock the map.",
            new WarEventMod("readiness", 1.20f, "READINESS"),
            new WarEventMod("pool_income", 1.25f, "POOL"),
            new WarEventMod("ops_cost", 0.80f, "OPS COST")),

        new WarEventDef(
            "industrial_surge", "Industrial Surge", "industrial_surge",
            WarEventCategory.Economic, WarEventTier.Super, WarEventTarget.All, 210f,
            "Third-shift assembly lines across the rear have cleared their bottlenecks. Fresh hardware, spare engines, and command pool allocations flood the theater.",
            new WarEventMod("pool_income", 1.30f, "POOL"),
            new WarEventMod("supply", 1.20f, "SUPPLY"),
            new WarEventMod("ops_cost", 0.82f, "OPS COST")),

        new WarEventDef(
            "emergency_withdrawal", "Emergency Withdrawal", "emergency_withdrawal",
            WarEventCategory.Hazard, WarEventTier.Super, WarEventTarget.Losing, 180f,
            "The hard-pressed side is pulling exposed depots back to secondary redoubts. Defensive cohesion stiffens while offensive logistics tighten.",
            new WarEventMod("defense", 1.22f, "DEFENSE"),
            new WarEventMod("pool_income", 1.20f, "POOL"),
            new WarEventMod("ops_cost", 1.18f, "OPS COST")),

        // Medium Events
        new WarEventDef(
            "global_supply_chain_crisis", "Supply Chain Crisis", "global_supply_chain_crisis",
            WarEventCategory.Economic, WarEventTier.Medium, WarEventTarget.All, 180f,
            "International freight lanes are backed up for a thousand kilometers. Every spare part and support package carries steep wartime surcharges.",
            new WarEventMod("ops_cost", 1.30f, "OPS COST"),
            new WarEventMod("supply", 0.88f, "SUPPLY")),

        new WarEventDef(
            "diplomatic_sanctions", "Diplomatic Sanctions", "diplomatic_sanctions",
            WarEventCategory.Political, WarEventTier.Medium, WarEventTarget.Leading, 180f,
            "A regional bloc vote has shut neutral ports to the advancing faction, tightening imported electronics and fuel shipments.",
            new WarEventMod("ops_cost", 1.25f, "OPS COST"),
            new WarEventMod("pool_income", 0.85f, "POOL")),

        new WarEventDef(
            "insurance_premium_hike", "War Risk Premiums", "insurance_premium_hike",
            WarEventCategory.Economic, WarEventTier.Medium, WarEventTarget.All, 165f,
            "Maritime underwriters repriced the strait overnight. Private carriers pass the risk premium straight onto theater logistics.",
            new WarEventMod("ops_cost", 1.22f, "OPS COST")),

        new WarEventDef(
            "rail_embargo", "Rail Embargo", "rail_embargo",
            WarEventCategory.Economic, WarEventTier.Medium, WarEventTarget.All, 175f,
            "Freight rail unions have halted war cargo after sabotage on the trunk bridges. Everything moves by road one truck at a time.",
            new WarEventMod("supply", 0.82f, "SUPPLY"),
            new WarEventMod("ops_cost", 1.15f, "OPS COST")),

        new WarEventDef(
            "volunteer_logistics_corps", "Volunteer Logistics Corps", "volunteer_logistics_corps",
            WarEventCategory.Economic, WarEventTier.Medium, WarEventTarget.Losing, 180f,
            "Civilian drivers and regional haulage depots have mobilized to carry ammunition and fuel forward at cost.",
            new WarEventMod("supply", 1.20f, "SUPPLY"),
            new WarEventMod("ops_cost", 0.85f, "OPS COST")),

        new WarEventDef(
            "veteran_contractor_influx", "Veteran Contractors", "veteran_contractor_influx",
            WarEventCategory.Economic, WarEventTier.Medium, WarEventTarget.All, 170f,
            "Retired technicians and radar specialists have taken over rear maintenance, letting regular formations cycle faster.",
            new WarEventMod("readiness", 1.16f, "READINESS"),
            new WarEventMod("ops_cost", 0.86f, "OPS COST")),

        new WarEventDef(
            "black_market_surplus", "Black Market Surplus", "black_market_surplus",
            WarEventCategory.Economic, WarEventTier.Medium, WarEventTarget.All, 150f,
            "Unmarked crates of guidance kits and spare turbines have flooded rear depots. Paperwork is dubious, but support prices plummet.",
            new WarEventMod("ops_cost", 0.72f, "OPS COST")),

        new WarEventDef(
            "strategic_reserve_release", "Strategic Reserve Release", "strategic_reserve_release",
            WarEventCategory.Economic, WarEventTier.Medium, WarEventTarget.All, 170f,
            "Pre-positioned war stocks have been unlocked across both sectors. Requisitions draw from already-paid stockpiles.",
            new WarEventMod("supply", 1.18f, "SUPPLY"),
            new WarEventMod("ops_cost", 0.78f, "OPS COST")),

        new WarEventDef(
            "salvage_boom", "Salvage Boom", "salvage_boom",
            WarEventCategory.Economic, WarEventTier.Medium, WarEventTarget.All, 160f,
            "Field recovery teams are stripping intact avionics and armor plates from wreck corridors faster than depots can catalogue them.",
            new WarEventMod("pool_income", 1.18f, "POOL"),
            new WarEventMod("ops_cost", 0.88f, "OPS COST")),

        new WarEventDef(
            "dockworker_strike", "Dockworker Strike", "dockworker_strike",
            WarEventCategory.Economic, WarEventTier.Medium, WarEventTarget.All, 165f,
            "Port crews walked off the quays over hazard pay. Containerized spares pile up behind stalled cranes.",
            new WarEventMod("supply", 0.84f, "SUPPLY"),
            new WarEventMod("ops_cost", 1.18f, "OPS COST")),

        new WarEventDef(
            "currency_devaluation", "Currency Devaluation", "currency_devaluation",
            WarEventCategory.Economic, WarEventTier.Medium, WarEventTarget.All, 170f,
            "Treasury printing has eroded wartime purchasing power. Support commands pay more for every contracted mission.",
            new WarEventMod("ops_cost", 1.24f, "OPS COST"),
            new WarEventMod("pool_income", 0.90f, "POOL")),

        new WarEventDef(
            "harvest_shortfall", "Transport Competition", "harvest_shortfall",
            WarEventCategory.Economic, WarEventTier.Medium, WarEventTarget.All, 155f,
            "A poor regional harvest forces quartermasters to bid against civil food convoys for scarce heavy trucks.",
            new WarEventMod("supply", 0.88f, "SUPPLY"),
            new WarEventMod("ops_cost", 1.12f, "OPS COST")),

        new WarEventDef(
            "captured_depot", "Captured Supply Depot", "captured_depot",
            WarEventCategory.Economic, WarEventTier.Medium, WarEventTarget.Leading, 150f,
            "Forward reconnaissance overran an intact ordnance park. Captured stocks bolster readiness and trim support expenses.",
            new WarEventMod("supply", 1.16f, "SUPPLY"),
            new WarEventMod("ops_cost", 0.82f, "OPS COST")),

        new WarEventDef(
            "air_corridor_closure", "Air Corridor Closure", "air_corridor_closure",
            WarEventCategory.Hazard, WarEventTier.Medium, WarEventTarget.All, 160f,
            "Neighboring states closed overflight corridors after stray radar locks. Heavy airlifters detour hundreds of kilometers.",
            new WarEventMod("supply", 0.86f, "SUPPLY"),
            new WarEventMod("ops_cost", 1.18f, "OPS COST")),

        new WarEventDef(
            "fuel_rationing", "Fuel Rationing", "fuel_rationing",
            WarEventCategory.Economic, WarEventTier.Medium, WarEventTarget.All, 165f,
            "Refinery damage has forced strict fuel quotas on motorized formations and support batteries.",
            new WarEventMod("supply", 0.82f, "SUPPLY"),
            new WarEventMod("readiness", 0.92f, "READINESS")),

        new WarEventDef(
            "depot_refit", "Forward Depot Refit", "depot_refit",
            WarEventCategory.Economic, WarEventTier.Medium, WarEventTarget.All, 155f,
            "Rear maintenance depots completed modular tool refits, boosting regiment turnaround and field repairs.",
            new WarEventMod("readiness", 1.18f, "READINESS")),

        new WarEventDef(
            "merchant_fleet_charter", "Merchant Fleet Charter", "merchant_fleet_charter",
            WarEventCategory.Economic, WarEventTier.Medium, WarEventTarget.All, 170f,
            "Chartered freighters are running coastal shuttle runs directly into theater harbors, easing supply pressure.",
            new WarEventMod("supply", 1.22f, "SUPPLY"),
            new WarEventMod("ops_cost", 0.88f, "OPS COST")),

        new WarEventDef(
            "parts_standardization", "Parts Standardization", "parts_standardization",
            WarEventCategory.Economic, WarEventTier.Medium, WarEventTarget.All, 175f,
            "Engineering directorates harmonized airframe and vehicle fasteners, cutting depot overhead and support costs.",
            new WarEventMod("ops_cost", 0.84f, "OPS COST"),
            new WarEventMod("readiness", 1.10f, "READINESS")),

        new WarEventDef(
            "emergency_procurement", "Emergency Procurement", "emergency_procurement",
            WarEventCategory.Political, WarEventTier.Medium, WarEventTarget.Losing, 165f,
            "The treasury prepaid an urgent tranche of munitions and EW gear for the hard-pressed command.",
            new WarEventMod("ops_cost", 0.78f, "OPS COST"),
            new WarEventMod("pool_income", 1.20f, "POOL")),

        new WarEventDef(
            "harbor_insurance_spike", "Harbor Risk Spike", "harbor_insurance_spike",
            WarEventCategory.Economic, WarEventTier.Medium, WarEventTarget.All, 155f,
            "Anti-ship alarms around coastal ports sent harbor freight surcharges climbing sharply.",
            new WarEventMod("ops_cost", 1.20f, "OPS COST"),
            new WarEventMod("supply", 0.90f, "SUPPLY")),

        // Minor Events
        new WarEventDef(
            "ceasefire_rumors", "Ceasefire Rumors", "ceasefire_rumors",
            WarEventCategory.Political, WarEventTier.Minor, WarEventTarget.All, 110f,
            "Unconfirmed back-channel talks are circulating on command nets. Staff watch closely, though supply and requisitions hold steady."),

        new WarEventDef(
            "homefront_rally", "Homefront Rally", "homefront_rally",
            WarEventCategory.Political, WarEventTier.Minor, WarEventTarget.All, 120f,
            "Civic rallies in the rear are sending donated stores and fresh recruits toward the logistics depots.",
            new WarEventMod("pool_income", 1.14f, "POOL")),

        new WarEventDef(
            "press_censorship", "Press Censorship", "press_censorship",
            WarEventCategory.Political, WarEventTier.Minor, WarEventTarget.All, 115f,
            "Every theater request now clears a security desk before transmission, adding friction to support authorizations.",
            new WarEventMod("ops_cost", 1.10f, "OPS COST")),

        new WarEventDef(
            "dust_storm", "Dust Storm", "dust_storm",
            WarEventCategory.Hazard, WarEventTier.Minor, WarEventTarget.All, 125f,
            "Fine dust has rolled across forward strips and supply roads, forcing extra filter checks between sorties.",
            new WarEventMod("supply", 0.90f, "SUPPLY"),
            new WarEventMod("ops_cost", 1.10f, "OPS COST")),

        new WarEventDef(
            "holiday_stand_down", "Holiday Stand-Down", "holiday_stand_down",
            WarEventCategory.Political, WarEventTier.Minor, WarEventTarget.All, 110f,
            "An unofficial civic holiday lull lets idle depots release surplus stores at a modest discount.",
            new WarEventMod("ops_cost", 0.90f, "OPS COST")),

        new WarEventDef(
            "scrap_drive", "Scrap Metal Drive", "scrap_drive",
            WarEventCategory.Economic, WarEventTier.Minor, WarEventTarget.All, 120f,
            "Civilian scrap drives have filled the rear rail yards with reclaimed alloy, nudging war production upward.",
            new WarEventMod("pool_income", 1.12f, "POOL"),
            new WarEventMod("ops_cost", 0.92f, "OPS COST")),

        new WarEventDef(
            "quartermaster_audit", "Quartermaster Audit", "quartermaster_audit",
            WarEventCategory.Economic, WarEventTier.Minor, WarEventTarget.All, 115f,
            "An unannounced inventory audit slows procurement paperwork until the ledgers reconcile.",
            new WarEventMod("ops_cost", 1.10f, "OPS COST")),

        new WarEventDef(
            "forward_workshop", "Forward Workshop", "forward_workshop",
            WarEventCategory.Economic, WarEventTier.Minor, WarEventTarget.All, 120f,
            "Field mechanics stood up mobile machining vans behind the front, trimming turnaround on minor repairs.",
            new WarEventMod("readiness", 1.10f, "READINESS"),
            new WarEventMod("ops_cost", 0.92f, "OPS COST")),

        new WarEventDef(
            "local_donations", "Local Donations", "local_donations",
            WarEventCategory.Political, WarEventTier.Minor, WarEventTarget.All, 115f,
            "Town councils behind the line pooled fuel drums and field rations for passing convoys.",
            new WarEventMod("supply", 1.10f, "SUPPLY")),

        new WarEventDef(
            "radio_relay_lease", "Commercial Relay Lease", "radio_relay_lease",
            WarEventCategory.Political, WarEventTier.Minor, WarEventTarget.All, 120f,
            "Civil microwave relays have been leased into the command net, shaving latency off support coordination.",
            new WarEventMod("ops_cost", 0.90f, "OPS COST")),

        new WarEventDef(
            "stocktaking_hold", "Depot Stocktaking", "stocktaking_hold",
            WarEventCategory.Economic, WarEventTier.Minor, WarEventTarget.All, 110f,
            "Quartermasters froze non-urgent warehouse transfers for a half-shift inventory count.",
            new WarEventMod("supply", 0.92f, "SUPPLY")),
    };

    private static readonly Dictionary<string, WarEventDef> ById = BuildLookup();

    private static Dictionary<string, WarEventDef> BuildLookup()
    {
        var map = new Dictionary<string, WarEventDef>(All.Length + 4, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < All.Length; i++) map[All[i].Id] = All[i];
        // Legacy aliases from the 5-event prototype
        map["monsoon_logistics"] = All[2];
        map["arms_airlift"] = All[3];
        map["partisan_raid"] = All[4];
        return map;
    }

    public static WarEventDef Find(string id) =>
        !string.IsNullOrEmpty(id) && ById.TryGetValue(id, out WarEventDef def) ? def : null;

    public static string CategoryLabel(WarEventCategory category) => category switch
    {
        WarEventCategory.Political => "POLITICAL",
        WarEventCategory.Hazard => "HAZARD",
        _ => "ECONOMIC",
    };

    public static string TierLabel(WarEventTier tier) => tier switch
    {
        WarEventTier.Super => "SUPEREVENT",
        WarEventTier.Medium => "MEDIUM",
        _ => "MINOR",
    };

    public static string TargetLabel(WarEventTarget target) => target switch
    {
        WarEventTarget.Leading => "LEADING SIDE",
        WarEventTarget.Losing => "HARD-PRESSED",
        _ => "ALL THEATER",
    };
}
