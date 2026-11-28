using System;
using System.Collections.Generic;
using BoscaliSummer.Modules.Command.Domain;
using BoscaliSummer.Modules.Command.Networking;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Game;
using UnityEngine;
using BoscaliSummer.Core.Territory;

namespace BoscaliSummer.Modules.Command.Runtime
{
    internal sealed class CommandManager : MonoBehaviour, ISceneService, IFactionMoraleView, ITheaterCensusSource
    {
        private const float CensusSeconds = 1f;

        private const float LocalMeasureSeconds = 10f;

        private IOperationOutcomeSource operationOutcomes;
        private IActiveEventsView activeEvents;
        private ITheaterWarHost warHost;
        private FactionMoraleNet moraleNet;
        private TerritoryControlView territory;
        private float nextCensus, nextLocalMeasure;
        private TheaterCensus localCensus = TheaterCensus.Unmeasured;

        private TheaterCensus lastCensus = TheaterCensus.Unmeasured;

        private float lastCensusAt = -1f;

        private void Update()
        {
            ResolveSources();
            TickCensus(Time.unscaledTime);
        }

        private void ResolveSources()
        {
            ModuleServices.TryGet(out IOperationOutcomeSource source);
            if (!ReferenceEquals(source, operationOutcomes))
            {
                if (operationOutcomes != null) operationOutcomes.MoraleAwarded -= OnOperationMorale;
                operationOutcomes = source;
                if (operationOutcomes != null) operationOutcomes.MoraleAwarded += OnOperationMorale;
            }
            ModuleServices.TryGet(out IActiveEventsView events);
            if (!ReferenceEquals(events, activeEvents))
            {
                if (activeEvents != null) activeEvents.MoraleAwarded -= OnOperationMorale;
                activeEvents = events;
                if (activeEvents != null) activeEvents.MoraleAwarded += OnOperationMorale;
            }
            ModuleServices.TryGet(out ITheaterWarHost host);
            if (!ReferenceEquals(host, warHost))
            {
                if (warHost != null) warHost.MoraleAwarded -= OnOperationMorale;
                warHost = host;
                if (warHost != null) warHost.MoraleAwarded += OnOperationMorale;
            }
        }

        private void OnOperationMorale(int faction, float delta)
        {
            if (GameAccess.IsServer() && Morale.TryGet(faction, out float value))
                Morale.TrySet(faction, Mathf.Clamp(value + delta, 0f, 100f));
        }

        public bool TryGetMorale(int factionId, out float morale)
        {
            morale = 0f;
            return GameAccess.IsServer() && Morale.TryGet(factionId, out morale);
        }

        public bool TryGetContractMultiplier(int factionId, out float multiplier)
        {
            multiplier = 1f;
            if (!GameAccess.IsServer() || !Morale.TryGet(factionId, out float morale)) return false;
            multiplier = FactionMoraleState.ContractMultiplier(morale);
            return true;
        }

        internal readonly FactionMoraleState Morale = new FactionMoraleState();

        private readonly Dictionary<int, bool> emitterCache = new Dictionary<int, bool>(64);

        private const int EmitterCacheLimit = 512;

        public bool TryGetShownMorale(int factionId, out float morale, out float contractMultiplier)
        {
            morale = 0f;
            contractMultiplier = 1f;
            bool known = GameAccess.IsServer()
                ? Morale.TryGet(factionId, out morale)
                : moraleNet != null && moraleNet.TryGet(FactionName(factionId), out morale);
            if (known) contractMultiplier = FactionMoraleState.ContractMultiplier(morale);
            return known;
        }

        private static string FactionName(int factionId)
        {
            var hqs = FactionRegistry.GetAllHQs();
            if (hqs == null) return null;
            foreach (FactionHQ hq in hqs)
                if (hq != null && hq.GetInstanceID() == factionId)
                    return hq.faction != null ? hq.faction.factionName : null;
            return null;
        }

        public bool TryGetLatest(out TheaterCensus census, out float appliedAtUnscaled)
        {
            census = lastCensus;
            appliedAtUnscaled = lastCensusAt;
            return census.Known && appliedAtUnscaled >= 0f;
        }

        public void Configure(FactionMoraleNet network, TerritoryControlView control)
        {
            moraleNet = network;
            territory = control;
            Plugin.Logger?.LogInfo("[COM] Faction Morale ready: host-owned, 0–100; new contract rewards scale from 0.8x to 1.1x.");
        }

        public void ResetForScene()
        {
            if (operationOutcomes != null) operationOutcomes.MoraleAwarded -= OnOperationMorale;
            operationOutcomes = null;
            if (activeEvents != null) activeEvents.MoraleAwarded -= OnOperationMorale;
            activeEvents = null;
            if (warHost != null) warHost.MoraleAwarded -= OnOperationMorale;
            warHost = null;
            nextCensus = nextLocalMeasure = 0f;
            localCensus = TheaterCensus.Unmeasured;
            lastCensus = TheaterCensus.Unmeasured;
            lastCensusAt = -1f;
            Morale.Reset();
            moraleNet?.ResetScene();
            emitterCache.Clear();
        }

        private void OnDestroy()
        {
            if (operationOutcomes != null) operationOutcomes.MoraleAwarded -= OnOperationMorale;
            if (activeEvents != null) activeEvents.MoraleAwarded -= OnOperationMorale;
            if (warHost != null) warHost.MoraleAwarded -= OnOperationMorale;
            moraleNet?.ResetScene();
        }

        private void TickCensus(float now)
        {
            if (now < nextCensus) return;
            nextCensus = now + CensusSeconds;

            TheaterWarSnapshot snapshot = ModuleServices.TryGet(out ITheaterWarView warView) ? warView.Snapshot : null;
            if (snapshot != null && snapshot.Census.Known)
            {
                ApplyCensus(snapshot.Census, now);
                return;
            }
            if (GameAccess.IsServer() && GameAccess.TryGetLocalFaction(out FactionHQ hq) && hq != null)
            {
                if (now >= nextLocalMeasure)
                {
                    nextLocalMeasure = TryMeasure(hq, out localCensus) ? now + LocalMeasureSeconds : 0f;
                }
                ApplyCensus(localCensus, now);
                return;
            }
            ApplyCensus(TheaterCensus.Unmeasured, now);
        }

        private void ApplyCensus(in TheaterCensus c, float now)
        {
            lastCensus = c;
            lastCensusAt = c.Known ? now : -1f;
        }

        public bool TryMeasure(FactionHQ hq, out TheaterCensus census)
        {
            census = TheaterCensus.Unmeasured;
            if (hq == null || !GameAccess.IsServer()) return false;

            List<Unit> allUnits = UnitRegistry.allUnits;
            if (allUnits == null || allUnits.Count == 0) return false;

            float now = Time.timeSinceLevelLoad;
            TheaterCensus c = TheaterCensus.Unmeasured;
            bool pilots = GameAccess.AiPilotCombatAvailable;
            SortieTally sorties = default;
            int owned = 0;

            IReadOnlyList<Aircraft> allAircraft = UnitRegistry.allAircraft;
            if (allAircraft != null)
            {
                int airborne = 0, parked = 0, hostile = 0;
                for (int i = 0; i < allAircraft.Count; i++)
                {
                    Aircraft ac = allAircraft[i];
                    if (ac == null || ac.disabled) continue;
                    bool landed = ac.IsLanded();
                    if (ac.NetworkHQ == hq)
                    {
                        if (landed) parked++;
                        else
                        {
                            airborne++;
                            if (pilots) TallySortie(ac, ref sorties);
                        }
                    }
                    else if (!landed && HostileContact.TryRead(hq, ac, now, out _)) hostile++;
                }
                owned += airborne + parked;
                c.AirFriendly = Count(airborne);
                c.AirParked = Count(parked);
                c.AirHostileTracked = Count(hostile);
            }

            int groundOwn = 0, groundHostile = 0, shipsOwn = 0, shipsHostile = 0;
            for (int i = 0; i < allUnits.Count; i++)
            {
                Unit u = allUnits[i];
                if (u == null || u.disabled) continue;
                bool ground = u is GroundVehicle;
                if (!ground && !(u is Ship)) continue;
                if (u.NetworkHQ == hq)
                {
                    if (ground) groundOwn++; else shipsOwn++;
                }
                else if (HostileContact.TryRead(hq, u, now, out _))
                {
                    if (ground) groundHostile++; else shipsHostile++;
                }
            }
            owned += groundOwn + shipsOwn;
            c.GroundFriendly = Count(groundOwn);
            c.GroundHostileTracked = Count(groundHostile);
            c.ShipsFriendly = Count(shipsOwn);
            c.ShipsHostileTracked = Count(shipsHostile);

            if (FactionRegistry.airbaseLookup != null)
            {
                int own = 0, theirs = 0, neutral = 0;
                foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
                {
                    if (airbase == null || airbase.AttachedAirbase || airbase.UnitDestroyed()) continue;
                    if (airbase.CurrentHQ == null) neutral++;
                    else if (airbase.CurrentHQ == hq) own++;
                    else theirs++;
                }
                owned += own;
                c.BasesFriendly = Count(own);
                c.BasesHostile = Count(theirs);
                c.BasesNeutral = Count(neutral);
            }

            if (owned == 0) return false;

            TacticalSectorGrid grid = territory != null ? territory.Read(hq) : null;
            if (grid != null && grid.NeutralSectorCount < grid.TotalSectors)
            {
                IReadOnlyList<TacticalSectorGrid.TacticalNode> nodes = grid.GetNodes();
                int contested = 0;
                for (int i = 0; i < nodes.Count; i++)
                {
                    TacticalSectorGrid.TacticalNode node = nodes[i];
                    if (node.IsAirbase && node.IsContested && node.Faction == SectorControl.Friendly) contested++;
                }
                c.BasesContested = Count(contested);
                c.SectorsFriendly = Count(grid.FriendlySectorCount);
                c.SectorsHostile = Count(grid.HostileSectorCount);
                c.SectorsContested = Count(grid.ContestedSectorCount);
                c.SectorsNeutral = Count(grid.NeutralSectorCount);
                c.FrontMetres = grid.FrontlineLengthMetres;
            }

            if (GameAccess.HqSensorsAvailable)
            {
                List<Radar> radars = GameAccess.GetHqRadars(hq);
                if (radars != null) c.Radars = Count(radars.Count);
            }

            if (pilots)
            {
                c.SortieCap = Count(sorties.Cap); c.SortieSead = Count(sorties.Sead); c.SortieCas = Count(sorties.Cas);
                c.SortieStrike = Count(sorties.Strike); c.SortieTransit = Count(sorties.Transit);
            }

            c.Known = true;
            c.Threat = ThreatLevelRules.Level(c, out TheaterThreatWhy why);
            c.ThreatWhy = why;
            census = c;
            return true;
        }

        private static short Count(int n) => (short)Math.Min(n, short.MaxValue);

        private void TallySortie(Aircraft aircraft, ref SortieTally tally)
        {
            Pilot[] pilots = aircraft != null ? aircraft.pilots : null;
            if (pilots == null || pilots.Length == 0) return;

            Pilot pilot = pilots[0];
            if (pilot == null || pilot.dead || pilot.playerControlled || GameManager.IsLocalAircraft(aircraft)) return;
            if (IsPublishedWingMember(aircraft)) return;

            var combat = pilot.currentState as AIPilotCombatModes;
            SortieTarget target = combat != null
                ? KindOf(GameAccess.GetAiCurrentTarget(combat))
                : SortieTarget.None;

            tally.Add(SortieClassifier.Classify(target));
        }

        private static bool IsPublishedWingMember(Aircraft aircraft)
        {
            return aircraft != null && WingLink.IsWingMember(aircraft.persistentID.GetHashCode());
        }

        private SortieTarget KindOf(Unit target)
        {
            if (target == null || target.disabled) return SortieTarget.None;
            if (target is Aircraft) return SortieTarget.Aircraft;
            if (target is Ship) return SortieTarget.Ship;
            if (target is PilotDismounted) return SortieTarget.Infantry;
            if (!(target is GroundVehicle || target is Building)) return SortieTarget.None;

            int id = target.GetInstanceID();
            if (emitterCache.TryGetValue(id, out bool emits))
                return emits ? SortieTarget.Emitter
                     : target is GroundVehicle ? SortieTarget.Vehicle : SortieTarget.Structure;

            emits = target.GetComponentInChildren<Radar>(true) != null;
            if (emitterCache.Count < EmitterCacheLimit) emitterCache[id] = emits;

            return emits ? SortieTarget.Emitter
                 : target is GroundVehicle ? SortieTarget.Vehicle : SortieTarget.Structure;
        }
    }
}
