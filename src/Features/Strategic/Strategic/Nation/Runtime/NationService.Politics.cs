using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Strategic.Nation.Domain;

namespace BoscaliSummer.Features.Strategic.Nation.Runtime
{
    internal sealed partial class NationService
    {
        private const int FortifyShells = 4;
        private readonly Dictionary<Airbase, FactionHQ> owners = new Dictionary<Airbase, FactionHQ>(64);
        private readonly Dictionary<FactionHQ, int> policyKeys = new Dictionary<FactionHQ, int>(NationRules.MaxFactions);
        private readonly CabinetCard card = new CabinetCard();
        private Action<int> pick;
        private int presented, postedOurs, postedTheirs, postedAnswer;
        private Doctrine postedDoctrine, postedEnemyDoctrine;
        private bool newsReady;
        private float nextPresent;

        private void PollAirbases(float now)
        {
            Dictionary<string, Airbase> lookup = FactionRegistry.airbaseLookup;
            if (lookup == null) return;
            foreach (Airbase airbase in lookup.Values)
            {
                if (airbase == null || airbase.AttachedAirbase) continue;
                FactionHQ hq = airbase.CurrentHQ;
                if (!owners.TryGetValue(airbase, out FactionHQ was)) { owners[airbase] = hq; continue; }
                if (was == hq) continue;
                owners[airbase] = hq;
                string name = MfdAirbaseFormatter.Format(airbase).ToUpperInvariant();
                if (was != null && sides.TryGetValue(was, out Side loser))
                {
                    loser.Politics.Earn(-PoliticsRules.BaseTaken, name + " LOST", now);
                    loser.LastLost = airbase;
                    loser.Politics.Open((int)CardId.FallOf, name, CabinetCards.StaffChoice((int)CardId.FallOf), now);
                }
                if (hq != null && sides.TryGetValue(hq, out Side winner))
                {
                    winner.Politics.Earn(PoliticsRules.BaseTaken, name + " TAKEN", now);
                    if (winner.OffensiveAt == airbase && winner.Politics.InForce(DecisionId.GeneralOffensive, now))
                    {
                        winner.Politics.Earn(PoliticsRules.OffensiveTaken, "GENERAL OFFENSIVE TAKES " + name, now);
                        winner.OffensiveAt = null;
                    }
                    winner.Politics.Open((int)CardId.VictoryAt, name, CabinetCards.StaffChoice((int)CardId.VictoryAt), now);
                }
            }
        }

        internal static void NoteKill(PersistentID killerId, PersistentID killedId)
        {
            if (live == null || !live.layerOn || !GameAccess.IsServer()) return;
            try { live.Kill(killerId, killedId); }
            catch (Exception e) { Plugin.Logger?.LogWarning("[Nation] kill not counted: " + e.Message); }
        }

        private void Kill(PersistentID killerId, PersistentID killedId)
        {
            MissionManager mission = NetworkSceneSingleton<MissionManager>.i;
            if (mission == null || !UnitRegistry.TryGetPersistentUnit(killedId, out PersistentUnit victim) || victim.unit is Missile) return;
            float now = mission.MissionTime;
            FactionHQ lost = victim.GetHQ();
            FactionHQ by = UnitRegistry.TryGetPersistentUnit(killerId, out PersistentUnit killer) ? killer.GetHQ() : null;
            Side ours = lost != null && sides.TryGetValue(lost, out Side owner) ? owner : null;
            Side theirs = by != null && by != lost && sides.TryGetValue(by, out Side hitter) ? hitter : null;
            UnitDefinition definition = victim.definition;
            if (definition is AircraftDefinition)
            {
                if (ours != null)
                {
                    ours.Politics.Lost(now);
                    if (victim.player != null) ours.Politics.Earn(PoliticsRules.PilotDown, "OUR PILOT SHOT DOWN", now);
                }
                theirs?.Politics.Earn(PoliticsRules.AircraftDown, "ENEMY AIRCRAFT DOWN", now);
                return;
            }
            if (definition == null) return;
            bool plant = definition.unitPrefab != null && definition.unitPrefab.TryGetComponent(out Factory _);
            bool defence = !plant && definition.roleIdentity.antiAir >= 0.5f;
            bool depot = !plant && !defence && (definition.unitName ?? "").IndexOf("DEPOT", StringComparison.OrdinalIgnoreCase) >= 0;
            if (plant) ours?.Politics.Earn(PoliticsRules.FactoryLost, "PLANT DESTROYED", now);
            if (theirs == null || !(plant || defence || depot)) return;
            theirs.Politics.Earn(PoliticsRules.SiteDestroyed, plant ? "ENEMY PLANT DESTROYED" : defence ? "ENEMY AIR DEFENCE DESTROYED" : "ENEMY DEPOT DESTROYED", now);
            if (plant && victim.unit != null && theirs.SabotagedPlant == victim.unit.GetInstanceID() && now < theirs.SabotagedUntil)
            {
                theirs.Politics.Earn(PoliticsRules.SabotageDestroyed, "SABOTAGED PLANT FINISHED", now);
                theirs.SabotagedPlant = 0;
            }
        }

        private void Politics(Side side, in NationWorld w, float now, bool staff)
        {
            PoliticsBook p = side.Politics;
            Side enemy = EnemyOf(side);
            p.Tick(now);
            if (p.StaffDue(now)) AnswerCard(side, p.Serial, p.Staff, PoliticsRules.Staff, now);
            int due = p.DueCard(now, w.Funds, enemy != null ? enemy.Politics.WarSupport : PoliticsRules.Max);
            if (due >= 0)
                p.Open(due, due == (int)CardId.PeaceFeeler ? NameOf(enemy) : "",
                    due == (int)CardId.WarCabinet ? PoliticsRules.WarCabinetPick(w.HeldAirbases, enemy != null ? Held(enemy.Owner) : 0) : CabinetCards.StaffChoice(due), now);
            if (staff)
            {
                int id = p.StaffPick(now, stage);
                if (id >= 0) Decide(side, id, PoliticsRules.Staff, now);
            }
            if (side.SabotagedPlant != 0 && now >= side.SabotagedUntil) side.SabotagedPlant = 0;
            if (!ModuleServices.TryGet(out ITheaterWarPolicy policy)) return;
            p.Band(now, out byte floor, out byte ceiling);
            float skill = 1f;
            foreach (Side other in sides.Values) if (other != side) skill *= other.Politics.EnemySkill(now);
            policy.Apply(side.Owner, new WarPolicy
            {
                Floor = (TheaterWarPosture)floor, Ceiling = (TheaterWarPosture)ceiling, Defence = p.Defence(now), Jets = p.Jets(now), Skill = skill,
            });
        }

        private NationOutcome Decide(Side side, int id, string by, float now)
        {
            NationOutcome outcome = side.Politics.Decide(id, by, now, stage, out PoliticsEffect effect);
            if (outcome != NationOutcome.Ok) return outcome;
            Plugin.Logger?.LogInfo("[Nation] " + side.Owner.name + " decides " + Decisions.Name(id) + " (" + by + "), war support " + Mathf.RoundToInt(side.Politics.WarSupport) + ".");
            Act(side, effect, now);
            return outcome;
        }

        private NationOutcome AnswerCard(Side side, int serial, int option, string by, float now)
        {
            PoliticsBook p = side.Politics;
            NationOutcome outcome = p.Answer(serial, option, by, now, out PoliticsEffect effect);
            if (outcome != NationOutcome.Ok) return outcome;
            Plugin.Logger?.LogInfo("[Nation] " + side.Owner.name + " cabinet: " + CabinetCards.Title(p.Card, p.Place) + " -> " + CabinetCards.OptionLabel(p.Card, option) + " (" + by + ").");
            Act(side, effect, now);
            return outcome;
        }

        private void Act(Side side, in PoliticsEffect e, float now)
        {
            FactionHQ hq = side.Owner;
            Side enemy = EnemyOf(side);
            if (e.Funds != 0f) hq.AddFunds(e.Funds);
            if (e.Warheads > 0) hq.AddWarheadStockpile(e.Warheads);
            if (e.EnemySupport != 0f && enemy != null) enemy.Politics.Earn(e.EnemySupport, e.EnemySupport <= -20f ? NameOf(side) + " PROPAGANDA" : "PEACE TALKS", now);
            ModuleServices.TryGet(out ITheaterWarPolicy policy);
            if (e.Offensive && Closest(side, out _, out Airbase target))
            {
                side.OffensiveAt = target;
                Launch(policy, hq, target, "GENERAL OFFENSIVE");
            }
            if (e.Counterattack && side.LastLost != null && side.LastLost.CurrentHQ != hq) Launch(policy, hq, side.LastLost, "COUNTERATTACK");
            if (e.Wave) FreeWave(hq);
            if (e.Fortify && Closest(side, out Airbase threatened, out _) && ModuleServices.TryGet(out IZoneFortificationService fortify) &&
                !fortify.TryFortifyFor(threatened, hq, FortifyShells))
                Plugin.Logger?.LogInfo("[Nation] " + hq.name + " HOLD THE LINE: no shell to fortify at " + MfdAirbaseFormatter.Format(threatened) + ".");
            if (e.Sabotage && enemy != null) Sabotage(side, enemy, now);
        }

        private static void Launch(ITheaterWarPolicy policy, FactionHQ hq, Airbase at, string by)
        {
            if (policy == null || at == null || at.center == null) return;
            GlobalPosition g = at.center.position.ToGlobalPosition();
            if (!policy.LaunchOffensive(hq, (float)g.x, (float)g.z, by))
                Plugin.Logger?.LogInfo("[Nation] " + hq.name + " " + by + ": no front to launch from toward " + MfdAirbaseFormatter.Format(at) + ".");
        }

        private static void FreeWave(FactionHQ hq)
        {
            List<Faction.ConvoyGroup> groups = hq.faction != null ? hq.faction.GetConvoyGroups() : null;
            Faction.ConvoyGroup best = null;
            int most = 0;
            if (groups != null)
                foreach (Faction.ConvoyGroup group in groups)
                {
                    int n = 0;
                    if (group?.Constituents != null) foreach (Faction.ConvoyUnit unit in group.Constituents) n += unit != null ? unit.Count : 0;
                    if (n > most) { most = n; best = group; }
                }
            if (best == null) return;
            try { hq.AddConvoy(best); }
            catch (Exception e) { Plugin.Logger?.LogWarning("[Nation] free wave not sent: " + e.Message); }
        }

        private void Sabotage(Side side, Side enemy, float now)
        {
            Plant target = null;
            foreach (Plant plant in enemy.Book.Plants)
                if (target == null || (plant.Kind == LineKind.Aircraft || plant.Kind == LineKind.Vehicle) && target.Kind != LineKind.Aircraft && target.Kind != LineKind.Vehicle)
                    target = plant;
            if (target == null) return;
            target.RaidedUntil = now + Decisions.Lasts((int)DecisionId.Sabotage);
            enemy.Book.Dirty = true;
            side.SabotagedPlant = target.Id;
            side.SabotagedUntil = target.RaidedUntil;
        }

        private bool Closest(Side side, out Airbase ours, out Airbase theirs)
        {
            ours = theirs = null;
            float best = float.MaxValue;
            foreach (Airbase own in side.Owner.GetAirbases())
            {
                if (own == null || own.disabled || own.AttachedAirbase || own.center == null) continue;
                foreach (KeyValuePair<Airbase, FactionHQ> pair in owners)
                {
                    Airbase other = pair.Key;
                    if (other == null || other.AttachedAirbase || other.center == null || other.CurrentHQ == null || other.CurrentHQ == side.Owner) continue;
                    float d = (other.center.position - own.center.position).sqrMagnitude;
                    if (d < best) { best = d; ours = own; theirs = other; }
                }
            }
            return ours != null;
        }

        private Side EnemyOf(Side side)
        {
            foreach (Side other in sides.Values) if (other != side && other.Owner != null && other.Rows.Count > 0) return other;
            return null;
        }

        private static int Held(FactionHQ hq)
        {
            int n = 0;
            foreach (Airbase airbase in hq.GetAirbases()) if (airbase != null && !airbase.disabled && !airbase.AttachedAirbase) n++;
            return n;
        }

        private static string NameOf(Side side)
        {
            FactionHQ owner = side?.Owner;
            return owner != null && owner.faction != null ? owner.faction.factionName?.ToUpperInvariant() ?? "THE ENEMY" : "THE ENEMY";
        }

        private void FillPolitics(Side side, float now)
        {
            NationView v = side.View;
            side.Politics.Fill(v, now, stage);
            Side enemy = EnemyOf(side);
            v.EnemyName = enemy != null ? NameOf(enemy) : "";
            if (enemy != null) enemy.Politics.FillEnemy(v, now, stage);
            string intel = "";
            if (enemy != null && side.Politics.InForce(DecisionId.Defector, now) && ModuleServices.TryGet(out ITheaterWarPolicy policy) &&
                policy.TryMainEffort(enemy.Owner, out string effort)) intel = (effort ?? "").ToUpperInvariant();
            v.EnemyIntel = intel;

            int key;
            unchecked
            {
                key = v.PostureFloor + v.PostureCeiling * 3 + (v.JetsDelta + 16) * 9 + v.Rank * 997 + (int)v.EnemyDoctrine * 7919 + v.EnemyRank * 104729 +
                      Mathf.RoundToInt(v.EnemyWarSupport) * 31337 + v.EnemyDecidedSerial * 65521 + intel.GetHashCode();
            }
            if (!policyKeys.TryGetValue(side.Owner, out int was) || was != key) { policyKeys[side.Owner] = key; side.Politics.Dirty = true; }
        }

        private void ReleasePolicy()
        {
            if (!GameAccess.IsServer() || !ModuleServices.TryGet(out ITheaterWarPolicy policy)) return;
            foreach (Side side in sides.Values)
                if (side.Owner != null)
                    try { policy.Apply(side.Owner, WarPolicy.Vanilla); }
                    catch (Exception e) { Plugin.Logger?.LogWarning("[Nation] war policy not released: " + e.Message); }
            policyKeys.Clear();
        }

        private void Present()
        {
            if (Time.unscaledTime < nextPresent) return;
            nextPresent = Time.unscaledTime + 0.5f;
            NationView v = Local;
            if (v == null) { ClosePresented(); newsReady = false; return; }
            News(v);
            if (!ModuleServices.TryGet(out IPoliticalDispatch dispatch)) return;
            if (!CabinetCards.Fill(v, card)) { ClosePresented(); return; }
            if (presented != 0 && presented != card.Serial) dispatch.Close(presented);
            presented = card.Serial;
            dispatch.Show(card, pick ??= option => Request(NationVerb.Answer, presented, option));
        }

        private void ClosePresented()
        {
            if (presented != 0 && ModuleServices.TryGet(out IPoliticalDispatch dispatch)) dispatch.Close(presented);
            presented = 0;
        }

        private void News(NationView v)
        {
            string us = GameAccess.TryGetLocalFaction(out FactionHQ hq) && hq.faction != null ? hq.faction.factionName.ToUpperInvariant() : "WE";
            if (newsReady)
            {
                if (v.DecidedSerial != postedOurs && v.Decided >= 0) PoliticsWire.Post(us + " DECIDES " + Decisions.Name(v.Decided) + " · " + v.DecidedBy);
                if (v.EnemyDecidedSerial != postedTheirs && v.EnemyDecided >= 0) PoliticsWire.Post(v.EnemyName + " DECIDES " + Decisions.Name(v.EnemyDecided));
                if (v.Doctrine != postedDoctrine && v.Doctrine != Doctrine.None) PoliticsWire.Post(us + " CHOOSES " + Doctrines.Name(v.Doctrine) + " · " + v.DoctrineBy);
                if (v.EnemyDoctrine != postedEnemyDoctrine && v.EnemyDoctrine != Doctrine.None) PoliticsWire.Post(v.EnemyName + " CHOOSES " + Doctrines.Name(v.EnemyDoctrine));
                if (v.CabinetSerial > 0 && v.CabinetChosen >= 0 && v.CabinetSerial != postedAnswer && v.CabinetId != (int)CardId.WarCabinet)
                    PoliticsWire.Post("CABINET · " + CabinetCards.Title(v.CabinetId, v.CabinetPlace) + ": " + CabinetCards.OptionLabel(v.CabinetId, v.CabinetChosen) + " · " + v.CabinetChosenBy);
            }
            newsReady = true;
            postedOurs = v.DecidedSerial;
            postedTheirs = v.EnemyDecidedSerial;
            postedDoctrine = v.Doctrine;
            postedEnemyDoctrine = v.EnemyDoctrine;
            if (v.CabinetSerial > 0 && v.CabinetChosen >= 0) postedAnswer = v.CabinetSerial;
        }
    }
}
