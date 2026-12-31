using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>
/// Sector-level perception, utility scoring (Resource + Bonus + Plant + Threat + Odds),
/// hysteresis-gated assignment (120s min hold, 1.25x switch margin), AI economy, and AI generals.
/// </summary>
internal sealed partial class WarGeneralAi
{
    private const float PerceiveIntervalS = 5f;
    private const float SwitchMargin = 1.25f;
    private const float ForgetAfterS = 300f;

    private struct SectorFact
    {
        public int SectorId;
        public byte Owner;
        public bool HasOwnedZone;
        public bool IsFrontline;
        public bool IsContested;
        public bool Frozen;
        public bool HasLandRoute;
        public float Value;
        public float OwnPower;
        public float EnemyPower;
        public float DefenseNeed;
        public float AttackScore;
        public int GarrisonGroups;
        public int AttackGroups;
    }

    private readonly Dictionary<(byte Side, int SectorId), SectorFact> sectorFacts = new Dictionary<(byte Side, int SectorId), SectorFact>(32);
    private readonly Dictionary<(byte Side, int SectorId), float> failedSectorAt = new Dictionary<(byte Side, int SectorId), float>(16);

    private void PerceiveSectors(WarModel model, byte side)
    {
        WarSideEconomyState econ = model.SideStates.TryGetValue(side, out WarSideState sideState) ? sideState.Economy : null;
        for (int i = 0; i < model.Sectors.Count; i++)
        {
            Sector sec = model.Sectors[i];
            bool hasOwned = HasOwnedZone(model, side, sec);
            bool frontline = false;
            for (int n = 0; n < sec.NeighborSectorIds.Length; n++)
            {
                if (model.TryGetSector(sec.NeighborSectorIds[n], out Sector nb) &&
                    ((hasOwned && nb.Owner != side) || (!hasOwned && nb.Owner == side)))
                {
                    frontline = true;
                    break;
                }
            }

            float ownPower = 0f;
            int garrisonGroups = 0, attackGroups = 0;
            for (int gIdx = 0; gIdx < model.Groups.Count; gIdx++)
            {
                BattleGroup g = model.Groups[gIdx];
                if (g.Side != side || g.AliveCount <= 0 || g.AssignedSectorId != sec.Id) continue;
                ownPower += WarAttackRules.Strength(g);
                if (g.SectorOrder == WarSectorOrderKind.Attack) attackGroups++;
                else if (g.SectorOrder == WarSectorOrderKind.Garrison) garrisonGroups++;
            }

            float enemyPower = KnownEnemyNear(side, sec.CenterX, sec.CenterZ, 6000f);
            if (enemyPower <= 0.1f && !hasOwned && model.TryGetZone(sec.AnchorZoneId, out Zone az))
                enemyPower = WarAttackRules.DefendersOf(az);

            float value = ScoreSectorValue(econ, sec);

            float defNeed = hasOwned
                ? value * (sec.IsContested ? 1.6f : frontline ? 1.0f : 0.3f) + enemyPower * 3.0f - ownPower * 0.4f
                : 0f;

            bool hasLand = hasOwned || TryPickAttackLeg(model, side, sec, out _, out _);
            float atkScore = 0f;
            if (!hasOwned && hasLand && sec.Owner != side)
            {
                float effectiveEnemy = sec.AnchorKind == WarSectorAnchorKind.Fortress && sec.FortressIntact
                    ? enemyPower * 1.25f
                    : enemyPower;
                float odds = MathF.Max(0.25f, ownPower) / MathF.Max(0.5f, effectiveEnemy);
                float nearness = WarAttackRules.Nearness(DistanceToNearestOwnZone(model, side, sec));
                float memory = failedSectorAt.TryGetValue((side, sec.Id), out float failAt)
                    ? WarAttackRules.Memory(model.GameTime - failAt)
                    : 1f;
                atkScore = value * WarAttackRules.Chance(odds) * nearness * memory * WarAttackRules.Jitter(side, sec.Id, model.GameTime);
            }

            sectorFacts[(side, sec.Id)] = new SectorFact
            {
                SectorId = sec.Id,
                Owner = sec.Owner,
                HasOwnedZone = hasOwned,
                IsFrontline = frontline,
                IsContested = sec.IsContested,
                Frozen = model.IsSectorFrozen(side, sec.Id),
                HasLandRoute = hasLand,
                Value = value,
                OwnPower = ownPower,
                EnemyPower = enemyPower,
                DefenseNeed = defNeed,
                AttackScore = atkScore,
                GarrisonGroups = garrisonGroups,
                AttackGroups = attackGroups,
            };
        }
    }

    private bool PlanSideSectors(WarModel model, byte side, SidePlannerState st)
    {
        bool changed = false;
        idleGroups.Clear();

        // Collect unassigned or hysteresis-eligible free combat groups.
        int fightingCount = 0;
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != side || !CanFight(g)) continue;
            fightingCount++;
            if (!Free(g) || RecordOf(g).Worn) continue;
            model.TryGetSector(g.AssignedSectorId, out Sector cur);
            if (g.SectorOrder == WarSectorOrderKind.Reserve || g.AssignedSectorId == 0 ||
                (CanReassignWithHysteresis(model, g, cur) && cur != null && !cur.IsContested && g.SectorOrder == WarSectorOrderKind.Garrison &&
                 sectorFacts.TryGetValue((side, cur.Id), out SectorFact cf) && cf.DefenseNeed < 1.5f))
                idleGroups.Add(g);
        }

        // 1. Pick highest-need friendly sector (defense priority).
        Sector urgentDefend = null;
        float urgentNeed = 0f;
        for (int i = 0; i < model.Sectors.Count; i++)
        {
            Sector sec = model.Sectors[i];
            if (!sectorFacts.TryGetValue((side, sec.Id), out SectorFact f) || !f.HasOwnedZone || f.Frozen) continue;
            if (f.IsContested || f.IsFrontline)
            {
                if (f.DefenseNeed > urgentNeed)
                {
                    urgentNeed = f.DefenseNeed;
                    urgentDefend = sec;
                }
            }
        }

        // 2. Pick primary attack sector with 1.25x switch-margin hysteresis.
        Sector bestAttack = null;
        float bestAtk = 0f, curAtk = 0f;
        for (int i = 0; i < model.Sectors.Count; i++)
        {
            Sector sec = model.Sectors[i];
            if (!sectorFacts.TryGetValue((side, sec.Id), out SectorFact f) || f.Frozen || !f.HasLandRoute || f.Owner == side) continue;
            if (sec.Id == st.PrimaryAttackSectorId) curAtk = f.AttackScore;
            if (f.AttackScore > bestAtk)
            {
                bestAtk = f.AttackScore;
                bestAttack = sec;
            }
        }

        if (bestAttack != null && st.PrimaryAttackSectorId != 0 && bestAttack.Id != st.PrimaryAttackSectorId &&
            curAtk > 0f && bestAtk < curAtk * SwitchMargin && model.TryGetSector(st.PrimaryAttackSectorId, out Sector heldTarget))
        {
            bestAttack = heldTarget;
        }

        if (bestAttack != null && st.PrimaryAttackSectorId != bestAttack.Id)
        {
            st.PrimaryAttackSectorId = bestAttack.Id;
            st.AttackWaitingSince = model.GameTime;
        }

        // 3. Assign idle/spare groups: urgent defense first, then reserve quota (1/5), then attack.
        int reserveQuota = WarAttackRules.ReserveOf(fightingCount);
        for (int i = 0; i < idleGroups.Count; i++)
        {
            BattleGroup g = idleGroups[i];
            if (urgentDefend != null && sectorFacts.TryGetValue((side, urgentDefend.Id), out SectorFact df) &&
                (df.IsContested || df.GarrisonGroups == 0) &&
                !(g.AssignedSectorId == urgentDefend.Id && g.SectorOrder == WarSectorOrderKind.Garrison))
            {
                AssignGroupToSector(model, g, urgentDefend.Id, WarSectorOrderKind.Garrison, playerOrdered: false);
                df.GarrisonGroups++;
                sectorFacts[(side, urgentDefend.Id)] = df;
                model.SetSectorOrder(side, urgentDefend.Id, WarSectorOrderKind.Garrison);
                changed = true;
                continue;
            }

            if (i < reserveQuota) continue;

            if (bestAttack != null && !(g.AssignedSectorId == bestAttack.Id && g.SectorOrder == WarSectorOrderKind.Attack))
            {
                AssignGroupToSector(model, g, bestAttack.Id, WarSectorOrderKind.Attack, playerOrdered: false);
                model.SetSectorOrder(side, bestAttack.Id, WarSectorOrderKind.Attack);
                changed = true;
            }
        }

        // 4. Support groups follow the primary attack or most contested garrison.
        Sector supportTarget = bestAttack != null && sectorFacts.TryGetValue((side, bestAttack.Id), out SectorFact af) && af.AttackGroups > 0
            ? bestAttack
            : urgentDefend;
        if (supportTarget != null)
        {
            for (int i = 0; i < model.Groups.Count; i++)
            {
                BattleGroup g = model.Groups[i];
                if (g.Side != side || g.AliveCount <= 0 || WarAttackRules.IsCombat(g.Template) || !Free(g)) continue;
                model.TryGetSector(g.AssignedSectorId, out Sector cur);
                if (!CanReassignWithHysteresis(model, g, cur) || g.AssignedSectorId == supportTarget.Id) continue;
                WarSectorOrderKind kind = g.Template == WarGroupTemplate.AirDefense ? WarSectorOrderKind.Garrison : WarSectorOrderKind.Reserve;
                AssignGroupToSector(model, g, supportTarget.Id, kind, playerOrdered: false);
                changed = true;
            }
        }

        return changed;
    }

    private static bool RunAiEconomy(WarModel model, byte side, SidePlannerState st, Dictionary<string, int> deficits)
    {
        if (model.GameTime < st.NextEconomyPlanAt) return false;
        st.NextEconomyPlanAt = model.GameTime + 30f;

        bool changed = false;
        WarSideState sideState = model.GetOrCreateSideState(side);
        WarSideCategoryState prod = sideState.Production;
        WarSideEconomyState econ = sideState.Economy;

        float minEff = 1f;
        for (int r = 0; r < econ.Resources.Length; r++)
            if (econ.Resources[r].Efficiency < minEff) minEff = econ.Resources[r].Efficiency;

        WarGroupCatalog.ComputeGroupDeficits(model, side, deficits);
        int armorDeficit = 0, samDeficit = 0;
        foreach (KeyValuePair<string, int> kv in deficits)
        {
            WarProductionCategory cat = WarCategoryProduction.ClassifyUnit(isAircraft: false, massOrCost: 0f, keyOrCategory: kv.Key);
            if (cat == WarProductionCategory.SamSupport) samDeficit += kv.Value;
            else armorDeficit += kv.Value;
        }

        WarProductionCategory target;
        if (minEff < 0.85f && prod.Points[(int)WarProductionCategory.Resources] < 6) target = WarProductionCategory.Resources;
        else if (econ.BudgetMarginPerMin < 5f) target = WarProductionCategory.Economy;
        else if (armorDeficit > 0 || samDeficit > 0) target = armorDeficit >= samDeficit ? WarProductionCategory.ArmorMech : WarProductionCategory.SamSupport;
        else if (prod.DamagedFactories > 0) target = WarProductionCategory.Economy;
        else if (st.PrimaryAttackSectorId != 0)
            target = prod.Points[(int)WarProductionCategory.ArmorMech] <= prod.Points[(int)WarProductionCategory.LightAir]
                ? WarProductionCategory.ArmorMech
                : WarProductionCategory.LightAir;
        else target = prod.Points[(int)WarProductionCategory.SamSupport] < 3 ? WarProductionCategory.SamSupport : WarProductionCategory.HeavyRotaryAir;

        if (prod.TotalPoints() >= 16)
        {
            WarProductionCategory trim = target;
            int highest = 1;
            for (int c = 0; c < WarCategoryProduction.CategoryCount; c++)
            {
                if (c != (int)target && prod.Points[c] > highest) { highest = prod.Points[c]; trim = (WarProductionCategory)c; }
            }
            if (trim != target && WarCategoryProduction.AdjustPoints(model, side, trim, -1).Accepted) changed = true;
        }

        if (prod.Points[(int)target] < 6 && WarCategoryProduction.AdjustPoints(model, side, target, 1).Accepted)
            changed = true;

        return changed;
    }

    private static bool RunAiGenerals(WarModel model, byte side, SidePlannerState st)
    {
        if (model.GameTime < st.NextGeneralPlanAt) return false;
        st.NextGeneralPlanAt = model.GameTime + 15f;
        bool changed = false;

        // 1. Theater HQ officer.
        if (!HasGeneralOnPost(model, side, WarGeneralAttachmentKind.TheaterHq, 0))
        {
            WarGeneral hq = FindUnassignedOfficer(model, side, WarGeneralAttachmentKind.TheaterHq);
            if (hq != null && WarTheaterRules.AssignGeneral(model, side, hq.Id, WarGeneralAttachmentKind.TheaterHq, 0).Accepted)
                changed = true;
        }

        // 2. Group-preferred officers (Spearhead/Signal) attach to attacking or frontline combat groups.
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup grp = model.Groups[i];
            if (grp.Side != side || !CanFight(grp) || grp.SectorOrder != WarSectorOrderKind.Attack) continue;
            if (HasGeneralOnPost(model, side, WarGeneralAttachmentKind.Group, grp.Id)) continue;
            WarGeneral officer = FindUnassignedOfficer(model, side, WarGeneralAttachmentKind.Group);
            if (officer == null) break;
            if (WarTheaterRules.AssignGeneral(model, side, officer.Id, WarGeneralAttachmentKind.Group, grp.Id, instant: true).Accepted)
                changed = true;
        }

        // 3. Sector-preferred officers (Engineer/Quartermaster) attach to Industrial/Contested/Garrison sectors.
        for (int i = 0; i < model.Sectors.Count; i++)
        {
            Sector sec = model.Sectors[i];
            if (sec.Owner != side || HasGeneralOnPost(model, side, WarGeneralAttachmentKind.Sector, sec.Id)) continue;
            bool industrial = sec.FactoryCount > 0 || sec.PlantStandingMask != 0;
            if (!sec.IsContested && !industrial && sec.AirbaseCount == 0 && sec.PortCount == 0) continue;
            WarGeneral officer = FindUnassignedOfficer(model, side, WarGeneralAttachmentKind.Sector);
            if (officer == null) break;
            if (WarTheaterRules.AssignGeneral(model, side, officer.Id, WarGeneralAttachmentKind.Sector, sec.Id, instant: !sec.IsContested).Accepted)
                changed = true;
        }

        return changed;
    }

    private static bool HasGeneralOnPost(WarModel model, byte side, WarGeneralAttachmentKind kind, int targetId)
    {
        for (int i = 0; i < model.Generals.Count; i++)
        {
            WarGeneral g = model.Generals[i];
            if (g.Side != side || !g.IsAlive || g.AttachmentKind != kind) continue;
            if (kind == WarGeneralAttachmentKind.TheaterHq || g.AttachmentTargetId == targetId) return true;
        }
        return false;
    }

    private static WarGeneral FindUnassignedOfficer(WarModel model, byte side, WarGeneralAttachmentKind preferredRole)
    {
        for (int i = 0; i < model.Generals.Count; i++)
        {
            WarGeneral g = model.Generals[i];
            if (g.Side == side && g.IsAlive && g.Status == WarGeneralStatus.Ready &&
                g.AttachmentKind == WarGeneralAttachmentKind.Unassigned && g.PreferredRole == preferredRole)
                return g;
        }
        return null;
    }

    /// <summary>
    /// Scores a sector's strategic value for AI defense and attack planning: airfields, intact factories,
    /// ports, cash flow, archetype, standing plants, contest urgency, and a +35% boost for any resource
    /// currently in deficit (&lt;85% efficiency).
    /// </summary>
    internal static float ScoreSectorValue(WarSideEconomyState econ, Sector sec)
    {
        float value = 1.0f
            + sec.AirbaseCount * 1.80f
            + sec.FactoryCount * 1.20f
            + sec.FactoryIntact * 0.20f
            + sec.PortCount * 0.90f
            + Math.Clamp(sec.CashPerMin / 30f, 0f, 2.0f)
            + (sec.Archetype != WarSectorArchetype.None ? 0.80f : 0f)
            + (sec.PlantStandingMask != 0 ? 1.80f : 0f)
            + (sec.AnchorKind == WarSectorAnchorKind.Fortress && sec.FortressIntact ? 1.20f : 0f)
            + (sec.IsContested ? 1.40f : 0f);

        if (econ != null && HasDeficitResource(econ, sec))
            value *= 1.35f;
        return value;
    }

    private static bool HasDeficitResource(WarSideEconomyState econ, Sector sec)
    {
        WarResourceBalanceView[] res = econ.Resources;
        if (res == null) return false;
        if (res.Length > (int)WarResource.Fuel && res[(int)WarResource.Fuel].Efficiency < 0.85f &&
            (sec.Fuel > 0 || (sec.PlantStandingMask & (1 << (int)WarResource.Fuel)) != 0)) return true;
        if (res.Length > (int)WarResource.Munitions && res[(int)WarResource.Munitions].Efficiency < 0.85f &&
            (sec.Munitions > 0 || (sec.PlantStandingMask & (1 << (int)WarResource.Munitions)) != 0)) return true;
        if (res.Length > (int)WarResource.Components && res[(int)WarResource.Components].Efficiency < 0.85f &&
            (sec.Components > 0 || (sec.PlantStandingMask & (1 << (int)WarResource.Components)) != 0)) return true;
        if (res.Length > (int)WarResource.Nuclear && res[(int)WarResource.Nuclear].Efficiency < 0.85f &&
            (sec.Nuclear > 0 || (sec.PlantStandingMask & (1 << (int)WarResource.Nuclear)) != 0)) return true;
        return false;
    }

    private static float DistanceToNearestOwnZone(WarModel model, byte side, Sector target)
    {
        float best = float.PositiveInfinity;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if (z.Owner != side) continue;
            float d = Distance(z.X, z.Z, target.CenterX, target.CenterZ);
            if (d < best) best = d;
        }
        return float.IsFinite(best) ? best : WarAttackRules.ReachM;
    }
}
