using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

internal static class WarTheaterRules
{
    public const float HqFreezeSeconds = 120f;
    public const float TrenchDefenseFactor = 1.35f;
    public const float TrenchThreshold = 0.50f;
    public const float TrenchBuildPerSec = 0.025f;
    public const float TrenchDecayPerSec = 0.020f;
    public const float CardCooldownSeconds = 180f;
    public const float CardAnswerSeconds = 75f;
    public const float WorldEventGapSeconds = 60f;

    private static readonly string[] FirstNames =
        { "Aldo", "Mira", "Voss", "Karo", "Ilse", "Dane", "Rhea", "Petra", "Nadia", "Emil", "Saskia", "Tomas", "Vera", "Janus", "Leona", "Marek" };
    private static readonly string[] LastNames =
        { "Voss", "Keller", "Marek", "Holt", "Brandt", "Sato", "Dorn", "Reyes", "Falk", "Norr", "Crane", "Varga", "Mercer", "Rask", "Straka", "Corvo" };

    public static float MoraleReadinessFactor(float morale) => 0.75f + 0.50f * (Math.Clamp(morale, 0f, 100f) / 100f);

    public static float ContractMultiplier(float morale)
    {
        float m = Math.Clamp(morale, 0f, 100f);
        return m >= 50f ? 1f + (m - 50f) * 0.002f : 0.8f + m * 0.004f;
    }

    public static void AdjustMorale(WarModel model, byte side, float delta)
    {
        if (model == null || side == 0) return;
        float next = Math.Clamp(model.GetMorale(side) + delta, 0f, 100f);
        model.SetMorale(side, next);
        SyncMoraleEffect(model, side, next);
    }

    public static void SyncMoraleEffect(WarModel model, byte side, float morale)
    {
        if (model == null || side == 0) return;
        string src = "morale:side:" + side;
        model.RemoveEffectsBySource(src);
        AddEff(model, src, WarEffectTargetKind.Side, side, "readiness", WarEffectOp.Multiply,
            MoraleReadinessFactor(morale), float.PositiveInfinity, $"Morale {morale:0}%");
    }

    public static float GetOpsCostFactor(WarModel model, byte side)
    {
        if (model == null || side == 0) return 1f;
        float f = model.EvaluateStat(WarEffectTargetKind.Side, side, "ops_cost", 1f, out _);
        return float.IsFinite(f) ? Math.Clamp(f, 0.25f, 3f) : 1f;
    }

    public static WarOrderResult SetDoctrine(WarModel model, byte side, WarDoctrine doctrine)
    {
        if (model == null || side == 0) return new WarOrderResult(false, "No faction selected");
        model.SetDoctrineState(side, doctrine);
        string src = "doc:side:" + side;
        model.RemoveEffectsBySource(src);
        switch (doctrine)
        {
            case WarDoctrine.TotalWar:
                AddEff(model, src, WarEffectTargetKind.Side, side, "max_offensives", WarEffectOp.Add, 1f, float.PositiveInfinity, "Total War: 2 Offensives");
                return new WarOrderResult(true, "Doctrine set: Total War (2 concurrent offensives)");
            case WarDoctrine.Fortress:
                AddEff(model, src, WarEffectTargetKind.Side, side, "trench_speed", WarEffectOp.Multiply, 2f, float.PositiveInfinity, "Fortress: 2x Trench Speed");
                AddEff(model, src, WarEffectTargetKind.Side, side, "defense", WarEffectOp.Multiply, 1.35f, float.PositiveInfinity, "Fortress: +35% Defense");
                return new WarOrderResult(true, "Doctrine set: Fortress (2x trench speed, +35% defense)");
            case WarDoctrine.ShadowWar:
                AddEff(model, src, WarEffectTargetKind.Side, side, "ops_cost", WarEffectOp.Multiply, 0.70f, float.PositiveInfinity, "Shadow War: -30% OPS Cost");
                return new WarOrderResult(true, "Doctrine set: Shadow War (-30% OPS pool cost)");
            default:
                return new WarOrderResult(true, "Doctrine cleared");
        }
    }

    public static void EnsureFrontCommanders(WarModel model)
    {
        if (model == null) return;
        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front f = model.Fronts[i];
            if (f.CommanderId == 0 || string.IsNullOrEmpty(f.CommanderName) || f.CommanderTrait == WarCommanderTrait.None)
            {
                int seed = Math.Abs(f.Id * 73856093 ^ f.Side * 19349663 ^ f.HqZoneId * 83492791);
                f.CommanderId = f.Id * 100 + f.Side;
                f.CommanderName = FirstNames[seed % FirstNames.Length] + " " + LastNames[(seed / 16) % LastNames.Length];
                f.CommanderTrait = (WarCommanderTrait)(1 + (seed % 4));
                model.MarkGeometryDirty();
            }
            if (!f.HqAlive && model.GameTime >= f.FrozenUntilGameTime) { f.HqAlive = true; f.FrozenUntilGameTime = 0f; model.MarkGeometryDirty(); }
            string src = "cmd:front:" + f.Id;
            if (HasEffectSource(model, src)) continue;
            switch (f.CommanderTrait)
            {
                case WarCommanderTrait.Spearhead: AddEff(model, src, WarEffectTargetKind.Front, f.Id, "attack_power", WarEffectOp.Multiply, 1.20f, float.PositiveInfinity, "Spearhead (+20% Attack)"); break;
                case WarCommanderTrait.Engineer: AddEff(model, src, WarEffectTargetKind.Front, f.Id, "trench_speed", WarEffectOp.Multiply, 1.25f, float.PositiveInfinity, "Engineer (+25% Trench)"); AddEff(model, src, WarEffectTargetKind.Front, f.Id, "defense", WarEffectOp.Multiply, 1.15f, float.PositiveInfinity, "Engineer (+15% Defense)"); break;
                case WarCommanderTrait.Signal: AddEff(model, src, WarEffectTargetKind.Front, f.Id, "supply", WarEffectOp.Multiply, 1.15f, float.PositiveInfinity, "Signal (+15% Supply)"); break;
                case WarCommanderTrait.Quartermaster: AddEff(model, src, WarEffectTargetKind.Front, f.Id, "readiness", WarEffectOp.Multiply, 1.15f, float.PositiveInfinity, "Quartermaster (+15% Readiness)"); break;
            }
        }
    }

    public static void FreezeFrontHq(WarModel model, int frontId, byte attackerSide = 0)
    {
        if (model == null) return;
        Front target = null;
        for (int i = 0; i < model.Fronts.Count; i++)
            if (model.Fronts[i].Id == frontId) { target = model.Fronts[i]; break; }
        if (target == null) return;

        float until = model.GameTime + HqFreezeSeconds;
        target.HqAlive = false;
        target.FrozenUntilGameTime = until;
        target.PlanSentence = $"{WarGeneralAi.FormatFrontLabel(model, target, target.Id)} HQ destroyed — plan frozen";
        string src = "hq_freeze:" + target.Id;
        model.RemoveEffectsBySource(src);
        AddEff(model, src, WarEffectTargetKind.Front, target.Id, "plan", WarEffectOp.Freeze, 0f, until, "HQ Destroyed (120s Freeze)");

        for (int i = 0; i < model.Regiments.Count; i++)
            if (model.Regiments[i].FrontId == target.Id && model.Regiments[i].Side == target.Side)
                model.Regiments[i].Readiness = Zone.Clamp01(model.Regiments[i].Readiness - 0.20f);

        AdjustMorale(model, target.Side, -8f);
        if (attackerSide != 0 && attackerSide != target.Side) AdjustMorale(model, attackerSide, 5f);
        string hqName = model.TryGetZone(target.HqZoneId, out Zone z) && !string.IsNullOrEmpty(z.Name) ? z.Name : "Front";
        OpenMilestoneCard(model, target.Side, WarCabinetCardKind.HqLost, hqName);
        model.MarkGeometryDirty();
    }

    public static bool IsFrontPlanFrozen(WarModel model, int frontId)
    {
        if (model == null || frontId <= 0) return false;
        model.EvaluateStat(WarEffectTargetKind.Front, frontId, "plan", 1f, out bool frozen);
        return frozen;
    }

    public static bool OpenMilestoneCard(WarModel model, byte side, WarCabinetCardKind kind, string place = "")
    {
        if (model == null || side == 0) return false;
        WarSideState st = model.GetOrCreateSideState(side);
        if (st.ActiveCard != null && st.ActiveCard.ChosenIndex < 0) return false;
        if (model.GameTime - st.LastCardAt < CardCooldownSeconds && st.LastCardAt > -500f) return false;

        string p = string.IsNullOrWhiteSpace(place) ? "the sector" : place.Trim();
        int serial = model.AllocateCardSerial();
        float until = model.GameTime + 120f, expires = model.GameTime + CardAnswerSeconds;
        string src = $"card:{side}:{serial}";
        Effect Mk(string stat, WarEffectOp op, float f, string lbl, float u = -1f) =>
            new Effect(0, src, WarEffectTargetKind.Side, side, stat, op, f, u > 0f ? u : until, lbl);

        WarCabinetCard card = kind switch
        {
            WarCabinetCardKind.BaseLost => MakeCard(serial, kind, side, $"FALL OF {p.ToUpperInvariant()}",
                $"{p} has fallen. Command awaits your immediate strategic response.", "cabinet_fall_of", expires, 0,
                new("Counter-Order", "+15% readiness 2m, +4 morale", new[] { Mk("readiness", WarEffectOp.Multiply, 1.15f, "Counter-Order"), Mk("morale_delta", WarEffectOp.Add, 4f, "Rally", model.GameTime + 1f) }),
                new("Consolidate", "+25% defense 2m", new[] { Mk("defense", WarEffectOp.Multiply, 1.25f, "Consolidate") }),
                new("Emergency Levy", "+35 Pool, -4 morale", new[] { Mk("pool_grant", WarEffectOp.Add, 35f, "Emergency Levy", model.GameTime + 1f), Mk("morale_delta", WarEffectOp.Add, -4f, "Levy Strain", model.GameTime + 1f) })),
            WarCabinetCardKind.OffensiveWon => MakeCard(serial, kind, side, $"VICTORY AT {p.ToUpperInvariant()}",
                $"Forces secured {p}. Decide how command exploits this breakthrough.", "cabinet_victory_at", expires, 1,
                new("Press Advance", "+20% attack power 2m", new[] { Mk("attack_power", WarEffectOp.Multiply, 1.20f, "Press Advance") }),
                new("War Bonds", "+30% pool income 2m, +5 morale", new[] { Mk("pool_income", WarEffectOp.Multiply, 1.30f, "War Bonds"), Mk("morale_delta", WarEffectOp.Add, 5f, "Victory Rally", model.GameTime + 1f) })),
            WarCabinetCardKind.HeavyCasualties => MakeCard(serial, kind, side, "HEAVY CASUALTIES",
                "Heavy losses sustained across the front. Choose our response.", "cabinet_heavy_losses", expires, 0,
                new("Rotate Crews", "+20% readiness 2m, +5 morale", new[] { Mk("readiness", WarEffectOp.Multiply, 1.20f, "Crew Rotation"), Mk("morale_delta", WarEffectOp.Add, 5f, "Crew Relief", model.GameTime + 1f) }),
                new("Dig In", "+30% defense 2m", new[] { Mk("defense", WarEffectOp.Multiply, 1.30f, "Hold Fast") }),
                new("Total Effort", "+25% pool income 2m, -5 morale", new[] { Mk("pool_income", WarEffectOp.Multiply, 1.25f, "Overtime"), Mk("morale_delta", WarEffectOp.Add, -5f, "War Weariness", model.GameTime + 1f) })),
            _ => MakeCard(serial, kind, side, "FRONT HQ LOST",
                $"Front HQ at {p} was destroyed. Direct emergency recovery.", "cabinet_war_cabinet", expires, 0,
                new("Field Command", "+15% supply 2m", new[] { Mk("supply", WarEffectOp.Multiply, 1.15f, "Field Command") }),
                new("Cover Ops", "-20% OPS cost 2m", new[] { Mk("ops_cost", WarEffectOp.Multiply, 0.80f, "Cover Ops") })),
        };

        st.ActiveCard = card;
        st.LastCardAt = model.GameTime;
        model.MarkDirty();
        return true;
    }

    public static WarOrderResult PickCabinetChoice(WarModel model, byte side, int serial, int choiceIndex, string chosenBy)
    {
        if (model == null || side == 0) return new WarOrderResult(false, "No faction selected");
        WarSideState st = model.GetOrCreateSideState(side);
        WarCabinetCard card = st.ActiveCard;
        if (card == null || card.Serial != serial) return new WarOrderResult(false, "Cabinet card no longer active");
        if (card.ChosenIndex >= 0) return new WarOrderResult(false, $"Already answered by {card.ChosenBy}");
        if (choiceIndex < 0 || choiceIndex >= card.Choices.Length) return new WarOrderResult(false, "Invalid cabinet choice");

        card.ChosenIndex = choiceIndex;
        card.ChosenBy = string.IsNullOrWhiteSpace(chosenBy) ? "Staff" : chosenBy.Trim();
        card.ExpiresAt = MathF.Min(card.ExpiresAt, model.GameTime + 6f);
        WarCabinetChoice chosen = card.Choices[choiceIndex];
        for (int i = 0; i < chosen.Effects.Length; i++)
        {
            Effect e = chosen.Effects[i];
            if (string.Equals(e.Stat, "morale_delta", StringComparison.Ordinal)) AdjustMorale(model, side, e.Factor);
            else if (string.Equals(e.Stat, "pool_grant", StringComparison.Ordinal))
            {
                if (model.TryGetPool(side, out Pool pool)) { pool.Balance += e.Factor; model.SetPool(side, pool); }
            }
            else AddEff(model, e.SourceId, e.TargetKind, e.TargetId, e.Stat, e.Op, e.Factor, e.UntilGameTime, e.Label);
        }
        model.MarkDirty();
        return new WarOrderResult(true, $"Cabinet decided: {chosen.Label} ({chosen.Summary})");
    }

    public static void TickCabinetCards(WarModel model)
    {
        if (model == null) return;
        foreach (WarSideState st in model.SideStates.Values)
        {
            WarCabinetCard card = st.ActiveCard;
            if (card == null) continue;
            if (card.ChosenIndex < 0 && model.GameTime >= card.ExpiresAt)
                PickCabinetChoice(model, st.Side, card.Serial, card.DefaultChoice, "Staff");
            else if (card.ChosenIndex >= 0 && model.GameTime >= card.ExpiresAt)
            {
                st.ActiveCard = null;
                model.MarkDirty();
            }
        }
    }

    public static void TickWorldEvents(WarModel model)
    {
        if (model == null || !model.HasGraph) return;
        WarWorldEvent cur = model.ActiveWorldEvent;
        if (!string.IsNullOrEmpty(cur.Id))
        {
            if (model.GameTime >= cur.EndsAt)
            {
                model.RemoveEffectsBySource("world_event");
                model.SetWorldEvent(new WarWorldEvent());
                model.WorldEventCooldownUntil = model.GameTime + WorldEventGapSeconds;
            }
            return;
        }
        if (model.WorldEventCooldownUntil < 0f) { model.WorldEventCooldownUntil = model.GameTime + 30f; return; }
        if (model.GameTime >= model.WorldEventCooldownUntil) StartMomentumWorldEvent(model);
    }

    public static void StartMomentumWorldEvent(WarModel model, int forcedIndex = -1)
    {
        if (model == null) return;
        ResolveMomentumSides(model, out byte leading, out byte losing);
        int pick = forcedIndex >= 0 ? forcedIndex % 5 : (model.WorldEventSequence++) % 5;
        if (forcedIndex < 0 && leading != losing && losing != 0 && model.WorldEventSequence % 3 == 0) pick = 3;

        float now = model.GameTime, dur = pick == 1 || pick == 3 ? 150f : 120f;
        byte targetSide = pick switch { 0 or 4 => leading != 0 ? leading : (byte)1, 1 or 3 => losing != 0 ? losing : (byte)1, _ => (byte)0 };
        model.RemoveEffectsBySource("world_event");
        (string id, string title, string poster, string summary) = pick switch
        {
            0 => ("fuel_shortage", "Fuel Shortage", "fuel_depot_fire", "Supply -20% (leading side)"),
            1 => ("war_bond_drive", "War Bond Drive", "war_bond_drive", "Pool income +35%"),
            2 => ("monsoon_logistics", "Monsoon Logistics", "monsoon_season", "Supply -15%, OPS cost +15% (theater)"),
            3 => ("arms_airlift", "Arms Airlift", "allied_intervention", "Readiness +20%, pool income +25%"),
            _ => ("partisan_raid", "Partisan Raid", "partisan_supply_raid", "Supply -30% (leading side)"),
        };
        if (pick == 0) EmitWorldEffect(model, targetSide, "supply", 0.80f, now + dur, title);
        else if (pick == 1) EmitWorldEffect(model, targetSide, "pool_income", 1.35f, now + dur, title);
        else if (pick == 2) { EmitWorldEffect(model, 0, "supply", 0.85f, now + dur, title); EmitWorldEffect(model, 0, "ops_cost", 1.15f, now + dur, title); }
        else if (pick == 3) { EmitWorldEffect(model, targetSide, "readiness", 1.20f, now + dur, title); EmitWorldEffect(model, targetSide, "pool_income", 1.25f, now + dur, title); }
        else EmitWorldEffect(model, targetSide, "supply", 0.70f, now + dur, title);

        model.SetWorldEvent(new WarWorldEvent { Id = id, Title = title, Summary = summary, PosterId = poster, TargetSide = targetSide, StartedAt = now, EndsAt = now + dur });
    }

    [ThreadStatic] private static Dictionary<int, string> tTrenchKeys;
    [ThreadStatic] private static List<byte> tContractSides;
    [ThreadStatic] private static List<byte> tEventSides;

    public static void TickTrenches(WarModel model, float dt)
    {
        if (model == null || dt <= 0f) return;
        for (int i = 0; i < model.Links.Count; i++)
        {
            Link l = model.Links[i];
            if (l.IsSeaOrAirFallback || !model.TryGetZone(l.ZoneA, out Zone za) || !model.TryGetZone(l.ZoneB, out Zone zb)) continue;
            float holdSpeed = 0f;
            if (za.Owner != 0 && zb.Owner != 0 && za.Owner != zb.Owner)
            {
                for (int f = 0; f < model.Fronts.Count; f++)
                {
                    Front fr = model.Fronts[f];
                    if (fr.Posture != WarPosture.Hold || IsFrontPlanFrozen(model, fr.Id) || Array.IndexOf(fr.LinkIds, l.Id) < 0) continue;
                    float sm = model.EvaluateStat(WarEffectTargetKind.Side, fr.Side, "trench_speed", 1f, out _);
                    float fm = model.EvaluateStat(WarEffectTargetKind.Front, fr.Id, "trench_speed", 1f, out _);
                    holdSpeed = MathF.Max(holdSpeed, Math.Clamp(sm * fm, 0.5f, 4f));
                }
            }
            float prev = l.EntrenchProgress;
            float next = Zone.Clamp01(prev + (holdSpeed > 0f ? TrenchBuildPerSec * holdSpeed : -TrenchDecayPerSec) * dt);
            model.UpdateLinkEntrench(l.Id, next);
            if (next >= TrenchThreshold)
            {
                string src = GetTrenchSourceKey(l.Id);
                if (!HasEffectSource(model, src))
                    AddEff(model, src, WarEffectTargetKind.Link, l.Id, "defense", WarEffectOp.Multiply, TrenchDefenseFactor, float.PositiveInfinity, "Entrenched Hold");
            }
            else if (prev >= TrenchThreshold)
            {
                model.RemoveEffectsBySource(GetTrenchSourceKey(l.Id));
            }
        }
    }

    private static string GetTrenchSourceKey(int linkId)
    {
        Dictionary<int, string> cache = tTrenchKeys ??= new Dictionary<int, string>(64);
        if (!cache.TryGetValue(linkId, out string key))
        {
            key = "trench:link:" + linkId;
            cache[linkId] = key;
        }
        return key;
    }

    public static void TickContracts(WarModel model)
    {
        if (model == null || !model.HasGraph) return;
        for (int i = model.Contracts.Count - 1; i >= 0; i--)
        {
            WarContract c = model.Contracts[i];
            if ((c.Status == WarContractStatus.Completed || c.Status == WarContractStatus.Offered) && model.GameTime >= c.ExpiresAt)
                model.RemoveContract(c.Id);
        }
        List<byte> sides = tContractSides ??= new List<byte>(4);
        CollectSidesInto(model, sides);
        for (int sIdx = 0; sIdx < sides.Count; sIdx++)
        {
            byte side = sides[sIdx];
            int count = 0;
            for (int i = 0; i < model.Contracts.Count; i++)
                if (model.Contracts[i].Side == side && model.Contracts[i].Status != WarContractStatus.Completed) count++;
            if (count >= 4) continue;

            for (int i = 0; i < model.Offensives.Count && count < 4; i++)
            {
                Offensive o = model.Offensives[i];
                if (o.PathZoneIds.Length == 0 || o.Phase == WarOffensivePhase.Cooldown || o.Phase == WarOffensivePhase.Exhausted) continue;
                int tzId = WarGeneralAi.GetCurrentTargetZoneId(model, o);
                if (o.Side == side && model.TryGetZone(tzId, out Zone tz) && tz.Owner != side && !HasTagId(model, side, "sead:", tzId))
                {
                    AddContract(model, side, WarContractKind.Sead, tzId, o.FrontId, 0, $"sead:{tzId}",
                        $"SEAD {tz.Name}", $"Suppress defenses at {tz.Name}.", tz.Name, tz.X, tz.Z, Math.Max(2500f, tz.RadiusM), 900, 90, model.GameTime + 600f);
                    count++;
                }
                if (count < 4 && TryFindFeedingLink(model, o.Side, tzId, out Link feed, out Zone a, out Zone b))
                {
                    bool mine = o.Side == side;
                    string prefix = mine ? "escort:" : "interdict:";
                    if (!HasTagId(model, side, prefix, feed.Id))
                    {
                        AddContract(model, side, mine ? WarContractKind.ConvoyEscort : WarContractKind.ConvoyInterdict,
                            tzId, o.FrontId, feed.Id, prefix + feed.Id, $"{(mine ? "Escort" : "Interdict")} Convoy ({a.Name})",
                            $"{(mine ? "Protect" : "Cut")} supply convoy {a.Name}-{b.Name}.", a.Name, (a.X + b.X) * 0.5f, (a.Z + b.Z) * 0.5f,
                            3500f, mine ? 750 : 950, mine ? 75 : 95, model.GameTime + 480f);
                        count++;
                    }
                }
            }

            for (int i = 0; i < model.Fronts.Count && count < 4; i++)
            {
                Front ef = model.Fronts[i];
                if (ef.Side == side || !ef.HqAlive || ef.HqZoneId == 0 || !model.TryGetZone(ef.HqZoneId, out Zone hqz) || HasTagId(model, side, "hq:", ef.Id)) continue;
                AddContract(model, side, WarContractKind.StrikeHq, hqz.Id, ef.Id, 0, $"hq:{ef.Id}",
                    $"Strike Gen. {ef.CommanderName} HQ", $"Destroy enemy Front HQ at {hqz.Name}.", hqz.Name, hqz.X, hqz.Z, 2500f, 1500, 150, model.GameTime + 600f);
                count++;
            }

            for (int i = 0; i < model.Effects.Count && count < 4; i++)
            {
                Effect eff = model.Effects[i];
                if (string.IsNullOrEmpty(eff.SourceId) || !eff.SourceId.StartsWith("ops:", StringComparison.Ordinal) ||
                    eff.TargetKind != WarEffectTargetKind.Zone || !model.TryGetZone(eff.TargetId, out Zone ez) || ez.Owner != side) continue;
                if (TryParseOpsEmitterSide(eff.SourceId, out byte emitterSide) && emitterSide == side) continue;
                if (HasTagConcat(model, side, "hunt:", eff.SourceId) || HasOpsContractForZone(model, side, ez.Id)) continue;
                string tag = "hunt:" + eff.SourceId;
                bool space = IsSpaceOrSof(eff.SourceId);
                AddContract(model, side, space ? WarContractKind.InterceptAsatSof : WarContractKind.HuntOps, ez.Id, 0, 0, tag,
                    space ? $"Intercept ASAT/SOF ({ez.Name})" : $"Hunt OPS Site ({ez.Name})",
                    $"Neutralize hostile {eff.Label} near {ez.Name}.", ez.Name, ez.X, ez.Z, 3500f, 1100, 110, MathF.Min(eff.UntilGameTime, model.GameTime + 420f));
                count++;
            }
        }
    }

    public static void EmitOpsContract(WarModel model, byte emitterSide, int zoneId, string sourceLabel)
    {
        if (model == null || !model.HasGraph || !model.TryGetZone(zoneId, out Zone z)) return;
        string lbl = string.IsNullOrWhiteSpace(sourceLabel) ? "EW Site" : sourceLabel;
        bool space = IsSpaceOrSof(lbl);
        List<byte> sides = tEventSides ??= new List<byte>(4);
        CollectSidesInto(model, sides);
        for (int sIdx = 0; sIdx < sides.Count; sIdx++)
        {
            byte s = sides[sIdx];
            if (s == emitterSide) continue;
            string tag = $"ops_alert:{emitterSide}:{zoneId}:{lbl}";
            if (!HasTag(model, s, tag) && !HasOpsContractForZone(model, s, zoneId))
                AddContract(model, s, space ? WarContractKind.InterceptAsatSof : WarContractKind.HuntOps, zoneId, 0, 0, tag,
                    space ? $"Intercept {lbl} ({z.Name})" : $"Hunt {lbl} ({z.Name})", $"Hostile {lbl} active near {z.Name}.",
                    z.Name, z.X, z.Z, 3500f, 1000, 100, model.GameTime + 360f);
        }
    }

    private static void AddEff(WarModel m, string src, WarEffectTargetKind k, int tid, string stat, WarEffectOp op, float f, float until, string lbl) =>
        m.AddOrUpdateEffect(new Effect(m.AllocateEffectId(), src, k, tid, stat, op, f, until, lbl));
    private static bool HasEffectSource(WarModel m, string src) { for (int i = 0; i < m.Effects.Count; i++) if (string.Equals(m.Effects[i].SourceId, src, StringComparison.Ordinal)) return true; return false; }
    private static WarCabinetCard MakeCard(int serial, WarCabinetCardKind kind, byte side, string title, string prompt, string art, float expires, int def, params WarCabinetChoice[] choices) =>
        new() { Serial = serial, Kind = kind, Side = side, Title = title, Prompt = prompt, ArtKey = art, ExpiresAt = expires, DefaultChoice = def, Choices = choices };
    private static void EmitWorldEffect(WarModel model, byte targetSide, string stat, float factor, float until, string label)
    {
        if (targetSide != 0) { AddEff(model, "world_event", WarEffectTargetKind.Side, targetSide, stat, WarEffectOp.Multiply, factor, until, label); return; }
        List<byte> sides = tEventSides ??= new List<byte>(4);
        CollectSidesInto(model, sides);
        for (int sIdx = 0; sIdx < sides.Count; sIdx++) AddEff(model, "world_event", WarEffectTargetKind.Side, sides[sIdx], stat, WarEffectOp.Multiply, factor, until, label);
    }
    private static void ResolveMomentumSides(WarModel model, out byte leading, out byte losing)
    {
        leading = losing = 0; var counts = new Dictionary<byte, int>(4);
        for (int i = 0; i < model.Zones.Count; i++) { byte o = model.Zones[i].Owner; if (o != 0) counts[o] = counts.TryGetValue(o, out int c) ? c + 1 : 1; }
        int best = -1, worst = int.MaxValue;
        foreach (KeyValuePair<byte, int> kv in counts) { if (kv.Value > best) { best = kv.Value; leading = kv.Key; } if (kv.Value < worst) { worst = kv.Value; losing = kv.Key; } }
    }
    private static bool IsSpaceOrSof(string text) =>
        text.IndexOf("sat", StringComparison.OrdinalIgnoreCase) >= 0 ||
        text.IndexOf("sof", StringComparison.OrdinalIgnoreCase) >= 0 ||
        text.IndexOf("pad", StringComparison.OrdinalIgnoreCase) >= 0;

    private static bool TryParseOpsEmitterSide(string sourceId, out byte emitterSide)
    {
        emitterSide = 0;
        if (string.IsNullOrEmpty(sourceId) || !sourceId.StartsWith("ops:", StringComparison.Ordinal)) return false;
        int secondColon = sourceId.IndexOf(':', 4);
        if (secondColon <= 4) return false;
        return byte.TryParse(sourceId.Substring(4, secondColon - 4), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out emitterSide) && emitterSide > 0;
    }

    private static bool HasOpsContractForZone(WarModel m, byte side, int zoneId)
    {
        for (int i = 0; i < m.Contracts.Count; i++)
        {
            WarContract c = m.Contracts[i];
            if (c.Side == side && c.TargetZoneId == zoneId && c.Status != WarContractStatus.Completed &&
                (c.Kind == WarContractKind.HuntOps || c.Kind == WarContractKind.InterceptAsatSof))
                return true;
        }
        return false;
    }
    private static void AddContract(WarModel m, byte side, WarContractKind kind, int zid, int fid, int lid, string tag,
        string title, string detail, string tname, float x, float z, float rad, int money, int xp, float exp) =>
        m.UpsertContract(new WarContract(m.AllocateContractId(), side, kind, zid, fid, lid, tag, title, detail, tname,
            x, z, rad, Math.Max(100, (int)MathF.Round(money * ContractMultiplier(m.GetMorale(side)))), xp, exp));
    private static bool HasTag(WarModel m, byte side, string tag) { for (int i = 0; i < m.Contracts.Count; i++) if (m.Contracts[i].Side == side && string.Equals(m.Contracts[i].SourceTag, tag, StringComparison.Ordinal)) return true; return false; }
    private static bool HasTagId(WarModel m, byte side, string prefix, int id)
    {
        for (int i = 0; i < m.Contracts.Count; i++)
        {
            WarContract c = m.Contracts[i];
            if (c.Side != side || string.IsNullOrEmpty(c.SourceTag) || !c.SourceTag.StartsWith(prefix, StringComparison.Ordinal)) continue;
            if (int.TryParse(c.SourceTag.AsSpan(prefix.Length), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int parsed) && parsed == id)
                return true;
        }
        return false;
    }
    private static bool HasTagConcat(WarModel m, byte side, string prefix, string suffix)
    {
        int expected = prefix.Length + suffix.Length;
        for (int i = 0; i < m.Contracts.Count; i++)
        {
            WarContract c = m.Contracts[i];
            if (c.Side == side && c.SourceTag != null && c.SourceTag.Length == expected &&
                c.SourceTag.StartsWith(prefix, StringComparison.Ordinal) && c.SourceTag.EndsWith(suffix, StringComparison.Ordinal))
                return true;
        }
        return false;
    }
    private static bool TryFindFeedingLink(WarModel m, byte side, int targetZoneId, out Link link, out Zone za, out Zone zb)
    {
        link = null; za = zb = null;
        for (int i = 0; i < m.Links.Count; i++) { Link l = m.Links[i]; if ((l.ZoneA == targetZoneId || l.ZoneB == targetZoneId) && m.TryGetZone(l.ZoneA, out Zone a) && m.TryGetZone(l.ZoneB, out Zone b) && (a.Owner == side || b.Owner == side)) { link = l; za = a; zb = b; return true; } }
        return false;
    }
    private static void CollectSidesInto(WarModel model, List<byte> list) { list.Clear(); for (int i = 0; i < model.Zones.Count; i++) { byte o = model.Zones[i].Owner; if (o != 0 && !list.Contains(o)) list.Add(o); } list.Sort(); }
}
