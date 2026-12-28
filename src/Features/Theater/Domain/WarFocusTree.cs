using System;
using System.Globalization;
using System.Text;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

internal sealed class WarSideFocusState
{
    public int ActiveFocusId;
    public float ActiveElapsedSec;
    public ulong CompletedMask;
}

/// <summary>What a focus gives. Stats before <see cref="Synthetic"/> last for the war; the rest are paid once on completion.</summary>
internal enum WarFocusStat : byte
{
    FactoryRate, ResourceYield, Income, LightAir, HeavyAir, ArmorMech, SamSupport, Replacements,
    Attack, Defense, Readiness, Supply, Entrench, OpsIncome, OpsCost, Offensives,
    Synthetic, OpsPoints, Morale, Reserves,
}

internal sealed class WarFocusNodeDef
{
    public int Id;          // the saved CompletedMask bit: never renumber
    public byte Lane, Tier; // nodes sharing a lane and tier are one either-or pick; tier t opens once tier t-1 is done
    public int DurationSec;
    public string Title, Lore, Effects;
    public (WarFocusStat Stat, float Amount)[] Bonuses;

    public float Amount(WarFocusStat stat)
    {
        float sum = 0f;
        for (int i = 0; i < Bonuses.Length; i++)
            if (Bonuses[i].Stat == stat) sum += Bonuses[i].Amount;
        return sum;
    }
}

/// <summary>
/// National focus trees of BDF and PALA: every focus with its bonuses, which are locked or excluded, starting and
/// completing one, faction traits, and the AI's next pick.
/// </summary>
internal static class WarFocusTree
{
    public const int FocusCountPerSide = 22;
    public const byte Industry = 0, Air = 1, Ground = 2;

    private const WarFocusStat Factory = WarFocusStat.FactoryRate, Yield = WarFocusStat.ResourceYield, Income = WarFocusStat.Income,
        LightAir = WarFocusStat.LightAir, HeavyAir = WarFocusStat.HeavyAir, Armor = WarFocusStat.ArmorMech, Sam = WarFocusStat.SamSupport,
        Replacements = WarFocusStat.Replacements, Attack = WarFocusStat.Attack, Defense = WarFocusStat.Defense,
        Readiness = WarFocusStat.Readiness, Supply = WarFocusStat.Supply, Entrench = WarFocusStat.Entrench,
        OpsIncome = WarFocusStat.OpsIncome, OpsCost = WarFocusStat.OpsCost, Offensives = WarFocusStat.Offensives,
        Synthetic = WarFocusStat.Synthetic, OpsPoints = WarFocusStat.OpsPoints, Morale = WarFocusStat.Morale, Reserves = WarFocusStat.Reserves;

    // Each faction's own standing bonus, in force from the first minute.
    private static readonly (WarFocusStat, float)[] BdfTrait = { (LightAir, .05f), (Income, .05f) };
    private static readonly (WarFocusStat, float)[] PalaTrait = { (Armor, .05f), (Replacements, .05f) };

    private static readonly string[] StatNames =
    {
        "factory output", "resource yield", "income", "light air output", "heavy air output", "armor output", "air defense output",
        "replacements", "attack", "defense", "readiness", "supply", "entrenching", "OPS income", "OPS cost", "offensive slot",
        "synthetic plants", "OPS points", "morale", "reserves",
    };

    private static readonly WarFocusNodeDef[] BdfNodes =
    {
        N(1, Industry, 0, 45, "Rearmament Act", "Coastal shipyards and municipal workshops build for the military.", (Factory, .10f), (Synthetic, .5f)),
        N(2, Industry, 1, 60, "Hydro-Refineries", "Tidal synthesis complexes open across the inner bays.", (Synthetic, 1.5f), (Yield, .15f)),
        N(3, Industry, 1, 60, "Strip-Mining", "Deep-seam dredgers strip the outer islands for raw ore.", (Yield, .35f), (OpsIncome, .12f)),
        N(4, Industry, 2, 55, "Liberty Bonds", "Maritime trade bonds keep airframe procurement funded.", (Income, .20f), (Morale, 5f)),
        N(5, Industry, 3, 70, "Arsenal Automation", "Robotic gantries raise throughput in the surviving plants.", (Factory, .18f), (Synthetic, 1f)),
        N(6, Industry, 3, 60, "Civil Guard Draft", "Coastal reserve registries supply replacements to the front.", (Replacements, .30f), (Reserves, 2500f)),
        N(7, Industry, 4, 85, "Arsenal of Liberty", "Refineries, logistics and airframe plants answer to one defense authority.", (Factory, .25f), (Synthetic, 2f), (Yield, .15f)),

        N(8, Air, 0, 45, "Joint Air Wing", "Standard airbase turnarounds and forward rearming.", (LightAir, .12f), (HeavyAir, .12f), (Morale, 3f)),
        N(9, Air, 1, 60, "Interceptor Wing", "Light fighters and fast scrambles for contested skies.", (LightAir, .20f), (Readiness, .10f)),
        N(10, Air, 1, 60, "Heavy Strike", "Long-range strike, EW and rotary expeditionary wings.", (HeavyAir, .25f), (Attack, .12f)),
        N(11, Air, 2, 65, "Escort Drones", "Loyal-wingman drones fly patrol and interdiction sorties.", (LightAir, .15f), (Attack, .08f)),
        N(12, Air, 2, 65, "Spectrum Dominance", "Jamming pods link to the cyber and artillery targeting nets.", (OpsCost, -.15f), (Supply, .15f)),
        N(13, Air, 3, 75, "Orbital Telemetry", "Airbases link into low-orbit radar and mover tracking.", (OpsIncome, .20f), (OpsCost, -.10f)),
        N(14, Air, 4, 75, "Wild Weasels", "SEAD flights open enemy SAM corridors ahead of offensives.", (Attack, .15f), (OpsPoints, 40f)),
        N(15, Air, 5, 90, "Air Mastery", "Fighters, tiltwings and orbital assets coordinate air operations.", (LightAir, .20f), (HeavyAir, .20f), (Attack, .15f), (Morale, 10f)),

        N(16, Ground, 0, 45, "Logistics Corps", "Convoy escorts on the coast roads and forward ammunition dumps.", (Supply, .12f), (Replacements, .10f)),
        N(17, Ground, 1, 55, "Sapper Brigades", "Earthmovers and bunker kits for every group that holds ground.", (Entrench, .25f), (Defense, .10f)),
        N(18, Ground, 2, 65, "Mechanized Corps", "Fast tank and IFV spearheads exploit coastal breakthroughs.", (Armor, .20f), (Attack, .15f), (Readiness, .10f)),
        N(19, Ground, 2, 65, "SAM Bastions", "Ports and ridges are fortified with radar-guided SAM sites.", (Sam, .25f), (Defense, .25f), (Entrench, .30f)),
        N(20, Ground, 3, 70, "Linebreakers", "Assault staffs run several offensives at once.", (Armor, .15f), (Attack, .10f), (Offensives, 1f)),
        N(21, Ground, 3, 70, "Air-Defense Grid", "SPAAGs, medium SAMs and convoy radar pickets on one net.", (Sam, .20f), (Defense, .20f), (Supply, .15f)),
        N(22, Ground, 4, 90, "Combined Arms", "Air and ground battle management across every battle group.", (Attack, .15f), (Defense, .15f), (Readiness, .15f)),
    };

    private static readonly WarFocusNodeDef[] PalaNodes =
    {
        N(1, Industry, 0, 45, "Five-Year Plan", "Heavy combines run round-the-clock wartime quotas.", (Factory, .12f), (Synthetic, 1f)),
        N(2, Industry, 1, 60, "Heavy Foundries", "Steelworks and armored hull lines across the inland basins.", (Factory, .20f), (Armor, .15f)),
        N(3, Industry, 1, 60, "Basin Drilling", "Deep oilfields and rare-earth smelters under priority guard.", (Yield, .40f), (Synthetic, 1.5f)),
        N(4, Industry, 2, 55, "War Requisition", "Regional surpluses go straight to the war budget.", (Income, .25f)),
        N(5, Industry, 3, 65, "Labor Brigades", "Drafted technical reserves sustain high-tempo attrition.", (Replacements, .35f), (Reserves, 3500f)),
        N(6, Industry, 3, 70, "Coal-to-Fuel", "Synthetic fuel and alloy plants that run without imports.", (Synthetic, 2f), (Yield, .20f)),
        N(7, Industry, 4, 85, "War Machine", "The Primeva heartland converts to war production.", (Factory, .25f), (Synthetic, 2.5f), (Supply, .15f)),

        N(8, Air, 0, 45, "Air Directorate", "Central squadron allocation and rugged forward strips.", (LightAir, .12f), (HeavyAir, .12f), (Morale, 3f)),
        N(9, Air, 1, 60, "Mass Interceptors", "High-volume Ifrit and Revoker assembly lines.", (LightAir, .22f), (Readiness, .10f)),
        N(10, Air, 1, 60, "Darkreach Command", "Stealth bomber and heavy rotary strike wings.", (HeavyAir, .25f), (Attack, .15f)),
        N(11, Air, 2, 65, "Forward Strips", "Rugged fighters fly from highway and desert strips.", (LightAir, .15f), (Readiness, .10f)),
        N(12, Air, 2, 65, "Electronic Barrage", "Ground EW brigades jam ahead of every strike.", (OpsCost, -.15f), (Attack, .08f)),
        N(13, Air, 3, 75, "ASAT Shield", "Anti-satellite batteries and hardened strategic datalinks.", (OpsCost, -.15f), (OpsIncome, .20f)),
        N(14, Air, 4, 75, "Deep Strike", "Hit supply hubs and command posts behind the front.", (Attack, .15f), (OpsPoints, 50f)),
        N(15, Air, 5, 90, "Storm-Front Skies", "Sortie volume and heavy strike overwhelm enemy airspace.", (LightAir, .20f), (HeavyAir, .20f), (Attack, .15f), (Morale, 10f)),

        N(16, Ground, 0, 45, "Rail & Convoy Net", "Hardened inland supply corridors and depot resupply.", (Supply, .18f), (Replacements, .10f)),
        N(17, Ground, 1, 55, "Massed Armor", "Tank and mechanized battalions merge into breakthrough corps.", (Armor, .15f), (Attack, .10f)),
        N(18, Ground, 2, 65, "Shock Army", "Multi-axis armored thrusts at several towns at once.", (Attack, .22f), (Offensives, 1f)),
        N(19, Ground, 2, 65, "Firestorm Wall", "Long-range SAMs and dug-in artillery defend every sector.", (Sam, .25f), (Defense, .25f), (Entrench, .35f)),
        N(20, Ground, 3, 70, "Tank Armies", "Tank and heavy IFV surges sustain the offensive.", (Armor, .20f), (Readiness, .15f)),
        N(21, Ground, 3, 70, "SAM Umbrella", "Mass-built long-range radar SAMs and mobile flak screens.", (Sam, .25f), (Defense, .20f)),
        N(22, Ground, 4, 90, "Continental March", "Armor, artillery and air defense advance together.", (Attack, .15f), (Defense, .15f), (Replacements, .20f)),
    };

    public static WarFocusNodeDef[] GetNodesForSide(byte side) =>
        side == 2 ? PalaNodes : BdfNodes;

    public static WarFocusNodeDef FindNode(byte side, int focusId)
    {
        WarFocusNodeDef[] nodes = GetNodesForSide(side);
        for (int i = 0; i < nodes.Length; i++)
            if (nodes[i].Id == focusId) return nodes[i];
        return null;
    }

    public static bool IsCompleted(ulong mask, int focusId) =>
        focusId >= 1 && focusId <= 64 && (mask & (1UL << (focusId - 1))) != 0UL;

    public static ulong WithCompleted(ulong mask, int focusId) =>
        focusId >= 1 && focusId <= 64 ? (mask | (1UL << (focusId - 1))) : mask;

    public static WarFocusStatus EvaluateNodeStatus(WarSideFocusState state, WarFocusNodeDef[] nodes, WarFocusNodeDef node)
    {
        if (state == null || node == null) return WarFocusStatus.Locked;
        if (IsCompleted(state.CompletedMask, node.Id)) return WarFocusStatus.Completed;
        if (state.ActiveFocusId == node.Id) return WarFocusStatus.Active;

        bool opened = node.Tier == 0;
        for (int i = 0; i < nodes.Length; i++)
        {
            WarFocusNodeDef n = nodes[i];
            if (n.Lane != node.Lane || n.Id == node.Id) continue;
            bool done = IsCompleted(state.CompletedMask, n.Id);
            if (n.Tier == node.Tier && (done || state.ActiveFocusId == n.Id)) return WarFocusStatus.MutuallyExcluded;
            if (n.Tier + 1 == node.Tier && done) opened = true;
        }
        return opened ? WarFocusStatus.Available : WarFocusStatus.Locked;
    }

    public static WarOrderResult StartFocus(WarModel model, byte side, int focusId)
    {
        if (model == null || side == 0)
            return new WarOrderResult(false, "Focus tree unavailable");
        WarFocusNodeDef node = FindNode(side, focusId);
        if (node == null)
            return new WarOrderResult(false, "Unknown focus");

        WarSideFocusState focus = model.GetOrCreateSideState(side).Focus;
        if (focus.ActiveFocusId != 0)
        {
            WarFocusNodeDef active = FindNode(side, focus.ActiveFocusId);
            return new WarOrderResult(false, $"Already pursuing {active?.Title ?? "a focus"}");
        }

        switch (EvaluateNodeStatus(focus, GetNodesForSide(side), node))
        {
            case WarFocusStatus.Completed:
                return new WarOrderResult(false, $"{node.Title} already completed");
            case WarFocusStatus.MutuallyExcluded:
                return new WarOrderResult(false, $"{node.Title} is closed. Its rival was chosen");
            case WarFocusStatus.Locked:
                return new WarOrderResult(false, $"{node.Title} needs the focus above it first");
        }

        focus.ActiveFocusId = node.Id;
        focus.ActiveElapsedSec = 0f;
        model.MarkDirty();
        return new WarOrderResult(true, $"Focus started: {node.Title} ({node.DurationSec}s)");
    }

    public static bool TickFocus(WarModel model, byte side, float dtSeconds)
    {
        if (model == null || side == 0 || dtSeconds <= 0f) return false;
        WarSideState st = model.GetOrCreateSideState(side);
        WarSideFocusState focus = st.Focus;
        if (focus.ActiveFocusId == 0) return false;

        WarFocusNodeDef node = FindNode(side, focus.ActiveFocusId);
        if (node == null)
        {
            focus.ActiveFocusId = 0;
            focus.ActiveElapsedSec = 0f;
            return true;
        }

        focus.ActiveElapsedSec += dtSeconds;
        if (focus.ActiveElapsedSec < node.DurationSec)
            return false;

        CompleteFocus(model, side, st, node);
        return true;
    }

    private static void CompleteFocus(WarModel model, byte side, WarSideState st, WarFocusNodeDef node)
    {
        st.Focus.CompletedMask = WithCompleted(st.Focus.CompletedMask, node.Id);
        st.Focus.ActiveFocusId = 0;
        st.Focus.ActiveElapsedSec = 0f;

        float synthetic = node.Amount(Synthetic), points = node.Amount(OpsPoints), morale = node.Amount(Morale);
        int reserves = (int)node.Amount(Reserves);
        if (synthetic > 0f)
            st.Production.SyntheticCapacity += synthetic;
        if (reserves > 0)
            st.Economy.ManpowerTotal += reserves;
        if (points > 0f && model.TryGetPool(side, out Pool pool))
        {
            pool.Balance += points;
            model.SetPool(side, pool);
        }
        if (MathF.Abs(morale) > 0.01f)
        {
            WarTheaterRules.AdjustMorale(model, side, morale);
            WarTheaterRules.SyncMoraleEffect(model, side, model.GetMorale(side));
        }

        SyncFocusEffects(model, side, st.Focus.CompletedMask);
        WarCategoryProduction.RecomputeDerivedMetrics(model, side);
        model.MarkDirty();
    }

    // The effect stat each lasting bonus writes, in WarFocusStat order; the one-shot payouts from Synthetic on have none.
    private static readonly string[] StatKeys =
    {
        "factory_output", "resource_yield", "income", "light_air", "heavy_air", "armor_output", "sam_output", "replacements",
        "attack_power", "defense", "readiness", "supply", "trench_speed", "pool_income", "ops_cost", "max_offensives",
    };

    /// <summary>Puts the faction trait and the completed focuses into the war's effects list: one effect per stat and source.</summary>
    public static void SyncFocusEffects(WarModel model, byte side, ulong completedMask)
    {
        if (model == null || side == 0) return;
        var sum = new float[StatKeys.Length];
        Accumulate(sum, side == 2 ? PalaTrait : BdfTrait);
        WriteEffects(model, "trait:side:" + side, side, sum, "Faction trait");
        Array.Clear(sum, 0, sum.Length);
        WarFocusNodeDef[] nodes = GetNodesForSide(side);
        for (int i = 0; i < nodes.Length; i++)
            if (IsCompleted(completedMask, nodes[i].Id)) Accumulate(sum, nodes[i].Bonuses);
        WriteEffects(model, "focus:side:" + side, side, sum, "National focus");
    }

    private static void Accumulate(float[] sum, (WarFocusStat Stat, float Amount)[] bonuses)
    {
        for (int i = 0; i < bonuses.Length; i++)
            if ((int)bonuses[i].Stat < sum.Length) sum[(int)bonuses[i].Stat] += bonuses[i].Amount;
    }

    private static void WriteEffects(WarModel model, string source, byte side, float[] sum, string label)
    {
        model.RemoveEffectsBySource(source);
        for (int i = 0; i < sum.Length; i++)
        {
            if (MathF.Abs(sum[i]) < 1e-4f) continue;
            bool slots = i == (int)WarFocusStat.Offensives;
            model.AddOrUpdateEffect(new Effect(model.AllocateEffectId(), source, WarEffectTargetKind.Side, side, StatKeys[i],
                slots ? WarEffectOp.Add : WarEffectOp.Multiply,
                slots ? MathF.Round(sum[i]) : MathF.Max(0.45f, 1f + sum[i]), // 0.45: the old OPS cost floor
                float.PositiveInfinity, label));
        }
    }

    public static WarFocusTreeView BuildView(WarModel model, byte side)
    {
        if (model == null || side == 0)
            return new WarFocusTreeView { Nodes = Array.Empty<WarFocusNodeView>() };

        WarSideFocusState focus = model.GetOrCreateSideState(side).Focus;
        WarFocusNodeDef[] defs = GetNodesForSide(side);
        var views = new WarFocusNodeView[defs.Length];
        WarFocusNodeDef active = null;
        for (int i = 0; i < defs.Length; i++)
        {
            WarFocusNodeDef d = defs[i];
            WarFocusStatus status = EvaluateNodeStatus(focus, defs, d);
            if (status == WarFocusStatus.Active) active = d;
            views[i] = new WarFocusNodeView
            {
                Id = d.Id, Lane = d.Lane, Tier = d.Tier, DurationSec = d.DurationSec,
                Title = d.Title, Lore = d.Lore, Effects = d.Effects, Status = status,
            };
        }

        float progress01 = 0f, remaining = 0f;
        if (active != null && active.DurationSec > 0)
        {
            progress01 = Math.Clamp(focus.ActiveElapsedSec / active.DurationSec, 0f, 1f);
            remaining = MathF.Max(0f, active.DurationSec - focus.ActiveElapsedSec);
        }

        return new WarFocusTreeView
        {
            Side = side,
            ActiveFocusId = active != null ? active.Id : 0,
            ActiveProgress01 = progress01,
            RemainingSeconds = remaining,
            Nodes = views,
        };
    }

    internal static string Describe((WarFocusStat Stat, float Amount)[] bonuses)
    {
        var sb = new StringBuilder(96);
        for (int i = 0; i < bonuses.Length; i++) Append(sb, bonuses[i].Stat, bonuses[i].Amount);
        return sb.ToString();
    }

    private static void Append(StringBuilder sb, WarFocusStat stat, float amount)
    {
        if (sb.Length > 0) sb.Append(" · ");
        sb.Append(amount < 0f ? '-' : '+');
        float a = MathF.Abs(amount);
        switch (stat)
        {
            case WarFocusStat.Synthetic: sb.Append(a.ToString("0.#", CultureInfo.InvariantCulture)); break;
            case WarFocusStat.Reserves: sb.Append(a.ToString("#,0", CultureInfo.InvariantCulture)); break;
            case WarFocusStat.Offensives:
            case WarFocusStat.OpsPoints:
            case WarFocusStat.Morale: sb.Append(a.ToString("0", CultureInfo.InvariantCulture)); break;
            default: sb.Append((a * 100f).ToString("0", CultureInfo.InvariantCulture)).Append('%'); break;
        }
        sb.Append(' ').Append(StatNames[(int)stat]);
    }

    public static int PickNextAiFocus(byte side, WarSideFocusState state, WarSideEconomyState econ)
    {
        if (side == 0 || state == null || state.ActiveFocusId != 0) return 0;
        WarFocusNodeDef[] nodes = GetNodesForSide(side);
        int bestId = 0;
        float bestScore = float.NegativeInfinity;

        bool lowResources = false;
        if (econ != null && econ.Resources != null)
        {
            for (int r = 0; r < econ.Resources.Length; r++)
                if (econ.Resources[r].TotalSupply < econ.Resources[r].Demand) { lowResources = true; break; }
        }

        for (int i = 0; i < nodes.Length; i++)
        {
            WarFocusNodeDef n = nodes[i];
            if (EvaluateNodeStatus(state, nodes, n) != WarFocusStatus.Available) continue;

            // Deterministic priority: industry and resources early, then the air and ground tiers, capstones last.
            float score = 100f - n.Tier * 12f;
            if (n.Lane == Industry) score += 16f;
            if (lowResources && n.Amount(Yield) > 0f) score += 20f;
            if (n.Amount(Synthetic) > 0f) score += 12f;
            if (n.Amount(Factory) > 0f) score += 10f;
            score += (FocusCountPerSide - n.Id) * 0.05f;

            if (score > bestScore)
            {
                bestScore = score;
                bestId = n.Id;
            }
        }
        return bestId;
    }

    private static WarFocusNodeDef N(int id, byte lane, byte tier, int durationSec, string title, string lore,
        params (WarFocusStat Stat, float Amount)[] bonuses) =>
        new()
        {
            Id = id, Lane = lane, Tier = tier, DurationSec = durationSec,
            Title = title, Lore = lore, Bonuses = bonuses, Effects = Describe(bonuses),
        };
}
