using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.UrbanCombat.Configuration;
using BoscaliSummer.Features.UrbanCombat.Domain;
using BoscaliSummer.Features.UrbanCombat.Visuals;

namespace BoscaliSummer.Features.UrbanCombat.Runtime
{
    internal sealed class ZoneGarrisonManager : MonoBehaviour, ISceneService, IBuildingOccupancy,
        IZoneFortificationService
    {
        internal const string NamePrefix = "BoscaliSummer:Garrison:";

        private sealed class PendingCapture
        {
            public Airbase Airbase;
            public FactionHQ Owner;
            public float ExecuteAt;
            public int Attempts;
        }

        private sealed class CaptureJob
        {
            public Airbase Airbase;
            public FactionHQ Owner;
            public int Key;
            public int Tier;
            public int Count;
            public int Generation;
            public string ZoneName;
            public string OwnerName;
            public int Seed;
            public List<GameObject> Candidates;
            public int Next;
            public int Tries;
            public int OccupiedSkips;
            public int RoofSkips;
            public int SpawnSkips;
            public GarrisonRecord Record;
        }

        private sealed class GarrisonRecord
        {
            public FactionHQ Owner;
            public int InitialNests;
            public float SurrenderSeconds;
            public readonly List<Building> Defenses = new List<Building>();
            public readonly List<GameObject> Shells = new List<GameObject>();
        }

        public static ZoneGarrisonManager Instance { get; private set; }
        internal static event Action<UrbanSiegeEventKind, string, int> SiegeEvent;

        internal static void NotifyFloorHeld(string zoneName, int intactNests) =>
            SiegeEvent?.Invoke(UrbanSiegeEventKind.FloorHeld, zoneName, intactNests);

        private UrbanCombatSettings urban;
        private DiagnosticSettings diagnostics;
        private static UrbanCombatSettings Urban => Instance != null ? Instance.urban : null;
        private static DiagnosticSettings Diagnostics => Instance != null ? Instance.diagnostics : null;

        internal void Configure(UrbanCombatSettings urbanSettings, DiagnosticSettings diagnosticSettings)
        {
            urban = urbanSettings;
            diagnostics = diagnosticSettings;
        }

        bool IBuildingOccupancy.IsOccupied(GameObject shell) =>
            GarrisonOccupancy.IsOccupied(shell);

        internal static bool SiegeActive =>
            BoscaliMission.FortificationsAllowed && Urban != null && Urban.GarrisonsEnabled.Value && Urban.SiegeEnabled.Value;

        internal static bool SuppressionActive =>
            BoscaliMission.FortificationsAllowed && Urban != null && Urban.GarrisonsEnabled.Value && Urban.StrikeSuppression.Value;

        internal static bool ArmorActive => SiegeActive && Urban.SiegeArmorBonus.Value;

        internal static float SiegeScale => Urban != null ? Urban.SiegeDefenseScale.Value : 1f;

        internal static int TierFor(Airbase airbase)
        {
            if (airbase == null || Instance == null || !SiegeActive) return 0;
            if (!GameAccess.IsServer())
                return NestRegistry.TierForZone(GarrisonMarkerInfo.SanitizeZone(GetAirbaseName(airbase)));
            return Instance.urbanTiers.TryGetValue(airbase.GetInstanceID(), out int tier) ? tier : 0;
        }

        internal static int IntactNestsFor(Airbase airbase)
        {
            if (airbase == null || Instance == null || !SiegeActive) return 0;
            if (!GameAccess.IsServer())
            {
                if (airbase.CurrentHQ == null) return 0;
                return NestRegistry.IntactCount(
                    GarrisonMarkerInfo.SanitizeZone(GetAirbaseName(airbase)), airbase.CurrentHQ);
            }
            if (!Instance.records.TryGetValue(airbase.GetInstanceID(), out GarrisonRecord record)) return 0;
            if (record.Owner == null || record.Owner != airbase.CurrentHQ) return 0;
            int intact = 0;
            for (int i = 0; i < record.Defenses.Count; i++)
            {
                Building defense = record.Defenses[i];
                if (defense == null || defense.disabled || defense.NetworkHQ != record.Owner) continue;
                intact++;
            }
            return intact;
        }

        internal static int InitialNestsFor(Airbase airbase)
        {
            if (airbase == null || Instance == null || !SiegeActive) return 0;
            if (!GameAccess.IsServer())
            {
                if (airbase.CurrentHQ == null) return 0;
                string zone = GarrisonMarkerInfo.SanitizeZone(GetAirbaseName(airbase));
                return Mathf.Max(NestRegistry.IntactCount(zone, airbase.CurrentHQ),
                    NestRegistry.KnownCount(zone, airbase.CurrentHQ));
            }
            if (!Instance.records.TryGetValue(airbase.GetInstanceID(), out GarrisonRecord record)) return 0;
            return Mathf.Max(record.InitialNests, record.Defenses.Count);
        }

        internal static int ActiveBreachesFor(Airbase airbase)
        {
            if (airbase == null || Instance == null) return 0;
            int key = airbase.GetInstanceID();
            int count = 0;
            for (int i = 0; i < Instance.activeBreaches.Count; i++)
            {
                GameObject shell = Instance.activeBreaches[i].Shell;
                if (shell != null && Instance.shellStates.TryGetValue(shell, out ShellState st) && st.Key == key)
                    count++;
            }
            return count;
        }

        internal static void CopyStrongpointPips(FactionHQ viewer, List<StrongpointPip> buffer)
        {
            if (buffer == null) return;
            buffer.Clear();
            if (Instance == null) return;

            if (GameAccess.IsServer())
            {
                foreach (KeyValuePair<GameObject, ShellState> pair in Instance.shellStates)
                {
                    GameObject shell = pair.Key;
                    ShellState st = pair.Value;
                    if (shell == null || st.Defense == null || st.Defense.disabled) continue;
                    bool friendly = viewer != null && st.Defense.NetworkHQ == viewer;
                    bool breaching = Instance.IsBreaching(shell);
                    bool spotted = friendly || breaching || (viewer != null && viewer.IsTargetBeingTracked(st.Defense));
                    if (!spotted) continue;
                    int stage = st.LastStage >= 0 ? st.LastStage : 0;
                    buffer.Add(new StrongpointPip(st.Defense.GlobalPosition(), friendly, stage, breaching, true));
                }
                return;
            }

            Instance.clientNestScratch.Clear();
            NestRegistry.CopyLiveNests(Instance.clientNestScratch, RooftopPlacement.MaxBuildings);
            for (int i = 0; i < Instance.clientNestScratch.Count; i++)
            {
                Building nest = Instance.clientNestScratch[i];
                if (nest == null || nest.disabled) continue;
                bool friendly = viewer != null && nest.NetworkHQ == viewer;
                bool spotted = friendly || (viewer != null && viewer.IsTargetBeingTracked(nest));
                if (!spotted) continue;
                int stage = 0;
                if (nest.TryGetComponent<OccupiedBuildingMarking>(out var marking))
                    stage = marking.Stage;
                buffer.Add(new StrongpointPip(nest.GlobalPosition(), friendly, stage, marking != null && marking.IsBreaching, true));
            }
            Instance.clientNestScratch.Clear();
        }

        internal static void NoteShellDamage(MapBuilding shell)
        {
            if (shell == null || Instance == null || !Urban.GarrisonsEnabled.Value) return;
            GameObject go = shell.gameObject;
            if (go == null || !Instance.shellStates.TryGetValue(go, out ShellState state)) return;
            float frac = StrongpointHitPolicy.DamageFraction(GameAccess.GetMapBuildingHitPoints(shell), state.MaxHp);
            int stage = UrbanRuinMath.DamageStage(frac);
            int carrierStep = Mathf.RoundToInt(frac * 10f);
            if (carrierStep > state.LastCarrierStep)
            {
                state.LastCarrierStep = carrierStep;
                TickCarrier(state, frac);
            }
            if (GameAccess.IsServer() && stage >= UrbanRuinMath.StageRavaged && !state.Ignited)
            {
                state.Ignited = ModuleServices.TryGet(out IFireStarter fire) &&
                    fire.Ignite(go.transform.position.ToGlobalPosition());
            }
            if (stage == state.LastStage) return;
            state.LastStage = stage;
            if (state.Defense == null) return;
            if (state.Defense.TryGetComponent<OccupiedBuildingMarking>(out var marking)) marking.SetShellDamage(frac);
        }

        private static void TickCarrier(ShellState state, float fraction)
        {
            if (state == null) return;
            Building defense = state.Defense;
            if (defense == null || defense.disabled) return;
            UnitPart dugout = state.DugoutPart != null ? state.DugoutPart : FindDugoutPart(defense);
            if (dugout == null) return;
            state.DugoutPart = dugout;
            float tick = dugout.hitPoints - StrongpointHitPolicy.CarrierHitPoints(fraction);
            if (tick <= 0f) return;
            dugout.TakeDamage(0f, 0f, 1f, 0f, tick, PersistentID.None);
        }

        private static UnitPart FindDugoutPart(Building defense)
        {
            if (defense == null) return null;
            Transform child = defense.transform.Find("dugout");
            if (child != null && child.TryGetComponent(out UnitPart part)) return part;
            UnitPart[] parts = defense.GetComponentsInChildren<UnitPart>(true);
            for (int i = 0; i < parts.Length; i++)
                if (parts[i] != null && parts[i].name.Contains("dugout", StringComparison.OrdinalIgnoreCase))
                    return parts[i];
            return null;
        }

        internal static void NoteShellDestroyed(MapBuilding shell)
        {
            if (shell == null || Instance == null || !GameAccess.IsServer()) return;
            GameObject go = shell.gameObject;
            if (go == null || !Instance.shellStates.TryGetValue(go, out ShellState state)) return;
            Instance.CancelBreachForShell(go);
            Instance.shellStates.Remove(go);
            Instance.shellBounds.Remove(state.ShellId);
            if (!Instance.records.TryGetValue(state.Key, out GarrisonRecord record)) return;
            int index = record.Shells.IndexOf(go);
            if (index < 0) return;
            Building defense = index < record.Defenses.Count ? record.Defenses[index] : null;
            DestroyNetworked(defense);
            GarrisonOccupancy.Clear(go, record.Owner);
            if (index < record.Defenses.Count) record.Defenses.RemoveAt(index);
            record.Shells.RemoveAt(index);
            string zoneName = state.Airbase != null ? GetAirbaseName(state.Airbase) : go.name;
            int remaining = state.Airbase != null ? IntactNestsFor(state.Airbase) : 0;
            SiegeEvent?.Invoke(remaining == 0 && state.Airbase != null ? UrbanSiegeEventKind.CityCleared : UrbanSiegeEventKind.StrongpointCollapsed,
                zoneName, remaining);
            if (Diagnostics != null && Diagnostics.VerboseLogging.Value)
                Plugin.Logger.LogInfo("[GARRISON] Nest lost with destroyed shell " + go.name + ".");
        }

        private void SeedShellState(GameObject shell, Building defense, int key,
            BuildingDefinition definition, Airbase airbase, string nameHead, string nameTail, bool isAssault)
        {
            if (shell == null) return;
            if (!shell.TryGetComponent<MapBuilding>(out var map)) return;
            float baseHp = Mathf.Max(1f, GameAccess.GetMapBuildingHitPoints(map));
            float maxHp = baseHp;
            if (SiegeActive)
            {
                Bounds bounds = GetShellBounds(shell);
                maxHp = StrongpointHitPolicy.StrongpointHitPoints(baseHp, bounds.size.x * bounds.size.z);
                GameAccess.SetMapBuildingHitPoints(map, maxHp);
            }
            shellStates[shell] = new ShellState
            {
                BaseHp = baseHp,
                MaxHp = maxHp,
                ShellId = shell.GetInstanceID(),
                Defense = defense,
                Map = map,
                ShellBuilding = shell.GetComponentInParent<Building>(),
                DugoutPart = FindDugoutPart(defense),
                Key = key,
                LastStage = UrbanRuinMath.StageIntact,
                Definition = definition,
                Airbase = airbase,
                NameHead = nameHead,
                NameTail = nameTail,
                IsAssault = isAssault
            };
        }

        private static void RestoreShellHitPoints(ShellState state)
        {
            if (state == null || state.Map == null) return;
            float cur = GameAccess.GetMapBuildingHitPoints(state.Map);
            if (cur <= 0f) return;
            GameAccess.SetMapBuildingHitPoints(state.Map,
                StrongpointHitPolicy.RestoreHitPoints(cur, state.MaxHp, state.BaseHp));
        }

        private const int MaxNestSpawns = 2;

        private bool HoldForRespawn(GarrisonRecord record, int index, GameObject shell)
        {
            if (!BoscaliMission.FortificationsAllowed || !Urban.GarrisonsEnabled.Value ||
                !shellStates.TryGetValue(shell, out ShellState state) || state.Definition == null ||
                state.Spawns >= MaxNestSpawns || (state.Airbase != null && state.Airbase.CurrentHQ != record.Owner))
                return false;
            if (IsBreaching(shell) || HasEnemyGroundNear(shell.transform.position, 250f, record.Owner) ||
                IsZonePinnedAtFloor(state.Airbase, record.Owner))
                return false;
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            if (spawner == null) return false;
            if (state.RespawnAt <= 0f)
            {
                DestroyNetworked(record.Defenses[index]);
                record.Defenses[index] = null;
                state.Defense = null;
                state.DugoutPart = null;
                state.RespawnAt = Time.unscaledTime + UnityEngine.Random.Range(35f, 55f);
                return true;
            }
            if (Time.unscaledTime < state.RespawnAt) return true;
            state.RespawnAt = 0f;
            if (!RooftopPlacement.TryPlace(shell, GetShellBounds(shell), state.Definition,
                out Vector3 position, out Quaternion rotation, out Vector4 roofExtents)) return false;
            state.Spawns++;
            Building spawned = spawner.SpawnBuilding(state.Definition.unitPrefab, position.ToGlobalPosition(), rotation,
                record.Owner, state.Airbase,
                RooftopPlacement.BuildMarkerName(state.NameHead + "r" + state.Spawns + state.NameTail, roofExtents),
                false, null);
            if (spawned == null) return false;
            NestRegistry.Add(spawned);
            GarrisonVisual.Apply(spawned);
            record.Defenses[index] = spawned;
            state.Defense = spawned;
            state.DugoutPart = FindDugoutPart(spawned);
            state.LastCarrierStep = -1;
            state.LastStage = int.MinValue;
            NoteShellDamage(state.Map);
            if (Diagnostics != null && Diagnostics.VerboseLogging.Value)
                Plugin.Logger.LogInfo($"[GARRISON] Nest {state.Spawns}/{MaxNestSpawns} respawned on {shell.name}.");
            return true;
        }

        private bool HasEnemyGroundNear(Vector3 pos, float radius, FactionHQ owner)
        {
            if (owner == null) return false;
            scratchUnits.Clear();
            BattlefieldGrid.GetUnitsInRangeNonAlloc(pos.ToGlobalPosition(), radius, scratchUnits);
            float rSq = radius * radius;
            bool enemyNear = false;
            for (int i = 0; i < scratchUnits.Count; i++)
            {
                Unit u = scratchUnits[i];
                if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == owner) continue;
                if (!(u is GroundVehicle)) continue;
                Vector3 d = u.transform.position - pos;
                d.y = 0f;
                if (d.sqrMagnitude <= rSq) { enemyNear = true; break; }
            }
            scratchUnits.Clear();
            return enemyNear;
        }

        private static bool IsZonePinnedAtFloor(Airbase airbase, FactionHQ owner)
        {
            if (airbase == null || airbase.CurrentHQ != owner || airbase.capture == null) return false;
            int tier = TierFor(airbase);
            int intact = IntactNestsFor(airbase);
            int initial = InitialNestsFor(airbase);
            float floor = SiegeMath.SiegeFloor(tier, intact, initial, SiegeScale);
            if (SuppressionActive)
                floor *= SuppressionMath.FloorRelief(StrikeSuppression.AverageFor(airbase));
            return floor > 0f && airbase.capture.controlBalance <= floor + 0.02f;
        }

        internal static int TierAt(Vector3 position)
        {
            if (Instance == null || !ArmorActive) return 0;
            Instance.RefreshUrbanIndex();
            int best = 0;
            List<UrbanZone> index = Instance.urbanIndex;
            for (int i = 0; i < index.Count; i++)
            {
                if (index[i].Tier <= best) continue;
                Vector3 delta = index[i].Center - position;
                delta.y = 0f;
                if (delta.sqrMagnitude <= index[i].RadiusSq) best = index[i].Tier;
            }
            return best;
        }

        private void RefreshUrbanIndex()
        {
            if (Time.unscaledTime < urbanIndexAt) return;
            urbanIndexAt = Time.unscaledTime + 30f;
            urbanIndex.Clear();
            IEnumerable<Airbase> airbases = (FactionRegistry.airbaseLookup != null && FactionRegistry.airbaseLookup.Count > 0)
                ? (IEnumerable<Airbase>)FactionRegistry.airbaseLookup.Values
                : Resources.FindObjectsOfTypeAll<Airbase>();
            if (airbases == null) return;
            foreach (Airbase airbase in airbases)
            {
                if (airbase == null || !airbase.gameObject.scene.IsValid() || airbase.AttachedAirbase) continue;
                if (!urbanTiers.TryGetValue(airbase.GetInstanceID(), out int tier) || tier < 1) continue;
                float range = ((ICapturable)airbase).CaptureRange;
                if (range < 1f || urbanIndex.Count >= 64) continue;
                Vector3 center = airbase.center != null ? airbase.center.position : airbase.transform.position;
                urbanIndex.Add(new UrbanZone { Center = center, RadiusSq = range * range, Tier = tier });
            }
        }

        bool IZoneFortificationService.TryFortify(
            Airbase airbase, FactionHQ owner, NuclearOption.Networking.Player requester, int shells) =>
            requester != null && requester.HQ == owner && Fortify(airbase, owner, shells);

        bool IZoneFortificationService.TryFortifyFor(Airbase airbase, FactionHQ owner, int shells) => Fortify(airbase, owner, shells);

        private bool Fortify(Airbase airbase, FactionHQ owner, int shells)
        {
            if (!BoscaliMission.FortificationsAllowed || !GameAccess.IsServer() || airbase == null || owner == null ||
                airbase.AttachedAirbase || airbase.CurrentHQ != owner)
                return false;

            if (!Urban.GarrisonsEnabled.Value || NetworkSceneSingleton<Spawner>.i == null)
                return false;
            BuildingDefinition defense = RooftopPlacement.ResolveDefinition(0, 0, 0);
            if (defense == null || defense.unitPrefab == null) return false;
            List<GameObject> candidates = FindCandidates(airbase, out _);
            if (candidates.Count == 0 && RefreshCatalogue()) candidates = FindCandidates(airbase, out _);
            if (candidates.Count == 0) return false;

            int wanted = Mathf.Clamp(shells, 1, RooftopPlacement.MaxPerZone);
            int placed = 0;
            // Place at most 2 synchronously so Fortify() never freezes a frame; queue remaining if wanted > 2.
            int syncMax = Mathf.Min(wanted, 2);
            int nextIdx = 0;
            for (int tries = 0; nextIdx < Mathf.Min(candidates.Count, 128) && placed < syncMax && tries < 8; nextIdx++)
            {
                if (!FitsNest(candidates[nextIdx])) continue;
                tries++;
                if (Occupy(candidates[nextIdx], owner, airbase, airbase.GetInstanceID(), "Assault:", isAssault: true)) placed++;
            }
            if (placed < wanted && nextIdx < candidates.Count && captureJobs.Count < MaxCaptureJobs)
            {
                int key = airbase.GetInstanceID();
                if (!records.TryGetValue(key, out GarrisonRecord record))
                {
                    record = new GarrisonRecord { Owner = owner };
                    records[key] = record;
                }
                urbanTiers.TryGetValue(key, out int tier);
                string zoneName = GetAirbaseName(airbase);
                captureJobs.Enqueue(new CaptureJob
                {
                    Airbase = airbase,
                    Owner = owner,
                    Key = key,
                    Tier = tier,
                    Count = Mathf.Min(RooftopPlacement.MaxPerZone, record.Defenses.Count + (wanted - placed)),
                    Generation = generations.TryGetValue(key, out int g) ? g : 1,
                    ZoneName = zoneName,
                    Seed = GarrisonComposition.ZoneSeed(zoneName),
                    OwnerName = owner.ToString(),
                    Candidates = candidates,
                    Next = nextIdx,
                    Record = record
                });
                return true;
            }
            return placed > 0;
        }

        public bool TryOccupyBuilding(GameObject shell, FactionHQ owner)
        {
            if (!BoscaliMission.FortificationsAllowed || shell == null || !Urban.GarrisonsEnabled.Value || IsCriticalName(shell.name)) return false;
            Building building = shell.GetComponentInParent<Building>();
            if (building != null && (building.disabled || (building.NetworkHQ != null && building.NetworkHQ != owner)))
                return false;
            Airbase nearest = FindNearestOwnedAirbase(shell.transform.position, owner);
            int key = nearest != null ? nearest.GetInstanceID() : shell.GetInstanceID();
            return Occupy(shell, owner, nearest, key, "Assault:", isAssault: true);
        }

        internal bool TryOccupyNearbyBuilding(Vector3 pos, float radius, FactionHQ owner)
        {
            if (!BoscaliMission.FortificationsAllowed || !GameAccess.IsServer() || owner == null ||
                !Urban.GarrisonsEnabled.Value) return false;
            float rSq = radius * radius;
            int minCx = Mathf.FloorToInt((pos.x - radius) / ShellGridCellSize);
            int maxCx = Mathf.FloorToInt((pos.x + radius) / ShellGridCellSize);
            int minCz = Mathf.FloorToInt((pos.z - radius) / ShellGridCellSize);
            int maxCz = Mathf.FloorToInt((pos.z + radius) / ShellGridCellSize);
            for (int cx = minCx; cx <= maxCx; cx++)
            for (int cz = minCz; cz <= maxCz; cz++)
            {
                long cellKey = ((long)cx << 32) ^ (uint)cz;
                if (!shellGrid.TryGetValue(cellKey, out List<GameObject> cell)) continue;
                for (int i = 0; i < cell.Count; i++)
                {
                    GameObject shell = cell[i];
                    if (shell == null || !shell.activeInHierarchy || GarrisonOccupancy.IsOccupied(shell) || IsCriticalName(shell.name)) continue;
                    Vector3 d = shell.transform.position - pos;
                    d.y = 0f;
                    if (d.sqrMagnitude > rSq || !FitsNest(shell)) continue;
                    if (TryOccupyBuilding(shell, owner)) return true;
                }
            }
            return false;
        }

        internal bool PeekAssaultSite(Vector3 near, float radius, FactionHQ owner, out Vector3 centre)
        {
            centre = default;
            float bestSq = radius * radius;
            bool found = false;
            foreach (KeyValuePair<GameObject, ShellState> pair in shellStates)
            {
                GameObject shell = pair.Key;
                ShellState st = pair.Value;
                if (!st.IsAssault || shell == null || st.Defense == null || st.Defense.disabled || st.Defense.NetworkHQ != owner) continue;
                Vector3 d = shell.transform.position - near;
                d.y = 0f;
                if (d.sqrMagnitude <= bestSq)
                {
                    bestSq = d.sqrMagnitude;
                    centre = GetShellBounds(shell).center;
                    found = true;
                }
            }
            return found;
        }

        internal bool TryFindEnemyStrongpointNear(Vector3 pos, float radius, FactionHQ attackerHq, out GameObject shell)
        {
            shell = null;
            if (attackerHq == null) return false;
            float bestSq = radius * radius;
            foreach (KeyValuePair<GameObject, ShellState> pair in shellStates)
            {
                GameObject candidate = pair.Key;
                ShellState st = pair.Value;
                if (candidate == null || st.Defense == null || st.Defense.disabled) continue;
                if (st.Defense.NetworkHQ == null || st.Defense.NetworkHQ == attackerHq) continue;
                if (IsBreaching(candidate)) continue;
                Vector3 d = candidate.transform.position - pos;
                d.y = 0f;
                if (d.sqrMagnitude <= bestSq)
                {
                    bestSq = d.sqrMagnitude;
                    shell = candidate;
                }
            }
            return shell != null;
        }

        internal bool TryStartBreach(GameObject shell, FactionHQ attackerHq, Airbase airbase, int troops)
        {
            if (!GameAccess.IsServer() || shell == null || attackerHq == null) return false;
            if (!shellStates.TryGetValue(shell, out ShellState state) || state.Defense == null || state.Defense.disabled)
                return false;
            if (state.Defense.NetworkHQ == attackerHq || IsBreaching(shell)) return false;

            Airbase zone = state.Airbase != null ? state.Airbase : airbase;
            activeBreaches.Add(new BreachState
            {
                Shell = shell,
                Attacker = attackerHq,
                Airbase = zone,
                Troops = Mathf.Max(1, troops),
                CompleteAt = Time.timeSinceLevelLoad + BreachDurationSeconds
            });
            if (state.Defense.TryGetComponent<OccupiedBuildingMarking>(out var marking))
                marking.SetBreaching(true);
            string zoneName = zone != null ? GetAirbaseName(zone) : shell.name;
            SiegeEvent?.Invoke(UrbanSiegeEventKind.BreachStarted, zoneName, IntactNestsFor(zone));
            Plugin.Logger.LogInfo($"[AIR ASSAULT] Breach team ({troops} troops) assaulting strongpoint {shell.name}.");
            return true;
        }

        private bool IsBreaching(GameObject shell)
        {
            for (int i = 0; i < activeBreaches.Count; i++)
                if (activeBreaches[i].Shell == shell) return true;
            return false;
        }

        private void CancelBreachForShell(GameObject shell)
        {
            for (int i = activeBreaches.Count - 1; i >= 0; i--)
                if (activeBreaches[i].Shell == shell) activeBreaches.RemoveAt(i);
        }

        private void UpdateBreaches()
        {
            if (activeBreaches.Count == 0) return;
            float now = Time.timeSinceLevelLoad;
            for (int i = activeBreaches.Count - 1; i >= 0; i--)
            {
                BreachState b = activeBreaches[i];
                if (b.Shell == null || !b.Shell.activeInHierarchy || !shellStates.TryGetValue(b.Shell, out ShellState state))
                {
                    activeBreaches.RemoveAt(i);
                    continue;
                }
                if (state.Defense == null || state.Defense.disabled)
                {
                    activeBreaches.RemoveAt(i);
                    FinishBreachCapture(b, state);
                    continue;
                }
                float s = SuppressionActive ? StrikeSuppression.Get(state.Defense) : 0f;
                if (s > 0f)
                {
                    b.CompleteAt -= Time.deltaTime * (SuppressionMath.BreachRate(s) - 1f);
                    activeBreaches[i] = b;
                }
                if (now < b.CompleteAt) continue;
                activeBreaches.RemoveAt(i);
                FinishBreachCapture(b, state);
            }
        }

        private void FinishBreachCapture(BreachState breach, ShellState state)
        {
            GameObject shell = breach.Shell;
            if (shell == null || !shell.activeInHierarchy) return;
            Airbase zone = state.Airbase != null ? state.Airbase : breach.Airbase;
            if (records.TryGetValue(state.Key, out GarrisonRecord oldRecord))
            {
                int idx = oldRecord.Shells.IndexOf(shell);
                if (idx >= 0)
                {
                    Building oldDef = idx < oldRecord.Defenses.Count ? oldRecord.Defenses[idx] : null;
                    DestroyNetworked(oldDef);
                    GarrisonOccupancy.Clear(shell, oldRecord.Owner);
                    if (idx < oldRecord.Defenses.Count) oldRecord.Defenses.RemoveAt(idx);
                    oldRecord.Shells.RemoveAt(idx);
                }
            }
            RestoreShellHitPoints(state);
            shellStates.Remove(shell);

            string zoneName = zone != null ? GetAirbaseName(zone) : shell.name;
            int remainingEnemy = zone != null ? IntactNestsFor(zone) : 0;
            SiegeEvent?.Invoke(UrbanSiegeEventKind.BreachCleared, zoneName, remainingEnemy);
            if (zone != null && remainingEnemy == 0)
                SiegeEvent?.Invoke(UrbanSiegeEventKind.CityCleared, zoneName, 0);

            // Only re-occupy intact building for attacker if it's an assault outpost (not under an enemy airbase).
            if (zone == null || zone.CurrentHQ == breach.Attacker || zone.CurrentHQ == null)
            {
                int key = zone != null ? zone.GetInstanceID() : shell.GetInstanceID();
                Occupy(shell, breach.Attacker, zone, key, "Assault:", isAssault: true);
            }
            Plugin.Logger.LogInfo($"[AIR ASSAULT] Strongpoint {shell.name} cleared by breach team.");
        }

        private static Airbase FindNearestOwnedAirbase(Vector3 pos, FactionHQ owner)
        {
            if (owner == null || FactionRegistry.airbaseLookup == null) return null;
            Airbase best = null;
            float bestSq = float.MaxValue;
            foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
            {
                if (ab == null || ab.AttachedAirbase || ab.CurrentHQ != owner) continue;
                float r = Mathf.Max(ab.GetRadius() * 1.15f, 450f);
                Vector3 c = ab.center != null ? ab.center.position : ab.transform.position;
                Vector3 d = c - pos;
                d.y = 0f;
                if (d.sqrMagnitude <= r * r && d.sqrMagnitude < bestSq)
                {
                    bestSq = d.sqrMagnitude;
                    best = ab;
                }
            }
            return best;
        }

        public bool TryReleaseOccupation(Vector3 near, float radius, FactionHQ owner, out Vector3 centre)
        {
            centre = default;
            int bestKey = 0;
            GameObject bestShell = null;
            float bestSq = radius * radius;
            foreach (KeyValuePair<GameObject, ShellState> pair in shellStates)
            {
                GameObject shell = pair.Key;
                ShellState st = pair.Value;
                if (!st.IsAssault || shell == null || st.Defense == null || st.Defense.disabled || st.Defense.NetworkHQ != owner) continue;
                Vector3 d = shell.transform.position - near;
                d.y = 0f;
                if (d.sqrMagnitude <= bestSq)
                {
                    bestSq = d.sqrMagnitude;
                    bestKey = st.Key;
                    bestShell = shell;
                    centre = GetShellBounds(shell).center;
                }
            }
            if (bestShell == null || !GameAccess.IsServer()) return false;
            if (bestKey == bestShell.GetInstanceID())
            {
                ClearRecord(bestKey);
                return true;
            }
            if (records.TryGetValue(bestKey, out GarrisonRecord record))
            {
                int idx = record.Shells.IndexOf(bestShell);
                if (idx >= 0)
                {
                    Building def = idx < record.Defenses.Count ? record.Defenses[idx] : null;
                    DestroyNetworked(def);
                    GarrisonOccupancy.Clear(bestShell, record.Owner);
                    RestoreShellHitPoints(shellStates.TryGetValue(bestShell, out ShellState st) ? st : null);
                    shellStates.Remove(bestShell);
                    if (idx < record.Defenses.Count) record.Defenses.RemoveAt(idx);
                    record.Shells.RemoveAt(idx);
                    return true;
                }
            }
            return false;
        }

        private bool Occupy(GameObject shell, FactionHQ owner, Airbase airbase, int key, string tag, bool isAssault = false)
        {
            if (!BoscaliMission.FortificationsAllowed || !GameAccess.IsServer() || shell == null || owner == null ||
                NetworkSceneSingleton<Spawner>.i == null || GarrisonOccupancy.IsOccupied(shell))
                return false;

            if (records.TryGetValue(key, out GarrisonRecord previous) && previous.Owner != owner)
                return false;
            int slot = previous?.Defenses.Count ?? 0;
            if (slot >= RooftopPlacement.MaxPerZone || CountDefenses() >= RooftopPlacement.MaxBuildings)
                return false;
            Bounds bounds = GetShellBounds(shell);
            int seed = shell.GetInstanceID() % 3;
            int tier = 0;
            if (airbase != null)
            {
                seed = GarrisonComposition.ZoneSeed(GetAirbaseName(airbase));
                urbanTiers.TryGetValue(airbase.GetInstanceID(), out tier);
            }
            BuildingDefinition defense = RooftopPlacement.ResolveDefinition(slot, seed, tier);
            if (defense == null || !RooftopPlacement.TryPlace(shell, bounds, defense,
                out Vector3 position, out Quaternion rotation, out Vector4 roofExtents)) return false;
            int generation = generations.TryGetValue(key, out int current) ? current + 1 : 1;
            generations[key] = generation;
            string zoneSeg = airbase != null ? GarrisonMarkerInfo.SanitizeZone(GetAirbaseName(airbase)) + ":" : tag;
            string nameHead = $"{RooftopPlacement.NamePrefix}{zoneSeg}{shell.GetInstanceID()}:{generation}:{slot}";
            string nameTail = airbase != null ? $":t{tier}" : string.Empty;
            Building core = NetworkSceneSingleton<Spawner>.i.SpawnBuilding(
                defense.unitPrefab, position.ToGlobalPosition(), rotation, owner, airbase,
                RooftopPlacement.BuildMarkerName(nameHead + nameTail, roofExtents), false, null);
            if (core == null) return false;

            if (airbase == null)
                core.ModifyCaptureStrength(TroopDeploymentMath.DefaultSquadSize);
            NestRegistry.Add(core);
            if (previous == null)
            {
                previous = new GarrisonRecord { Owner = owner };
                records[key] = previous;
            }
            GarrisonVisual.Apply(core);
            previous.Defenses.Add(core);
            previous.Shells.Add(shell);
            previous.InitialNests = Mathf.Max(previous.InitialNests, previous.Defenses.Count);
            SeedShellState(shell, core, key, defense, airbase, nameHead, nameTail, isAssault);

            GarrisonOccupancy.Set(shell, owner);
            Plugin.Logger.LogInfo($"[Air Assault] Occupied {shell.name} with visible rooftop {defense.jsonKey}.");
            return true;
        }

        public bool TryDeployEncampment(Vector3 position, FactionHQ owner, Airbase airbase, int troopCount, int minTier = 0)
        {
            return GameAccess.IsServer() && owner != null &&
                InfantryEncampmentBuilder.DeployParadropEncampment(position, owner, airbase, troopCount, minTier);
        }

        private readonly List<PendingCapture> pending = new List<PendingCapture>();

        private readonly Queue<Airbase> airDefenseQueue = new Queue<Airbase>();
        private readonly Queue<CaptureJob> captureJobs = new Queue<CaptureJob>();
        private const int MaxCaptureJobs = 64;
        private const int RoofTriesPerFrame = 2;
        private const int JobStepsPerFrame = 24;
        private const float ShellGridCellSize = 250f;
        private const float BreachDurationSeconds = 16f;
        private const float SurrenderSecondsThreshold = 25f;
        private readonly Dictionary<int, float> barrenZonesUntil = new Dictionary<int, float>();
        private readonly Dictionary<int, GarrisonRecord> records = new Dictionary<int, GarrisonRecord>();
        private readonly Dictionary<int, int> generations = new Dictionary<int, int>();
        private readonly List<GameObject> shellCatalogue = new List<GameObject>(512);
        private readonly Dictionary<long, List<GameObject>> shellGrid = new Dictionary<long, List<GameObject>>(256);
        private readonly Dictionary<int, Bounds> shellBounds = new Dictionary<int, Bounds>(512);
        private readonly Dictionary<int, int> urbanTiers = new Dictionary<int, int>();
        private readonly List<UrbanZone> urbanIndex = new List<UrbanZone>(32);
        private readonly List<Unit> scratchUnits = new List<Unit>(64);
        private readonly List<Building> clientNestScratch = new List<Building>(RooftopPlacement.MaxBuildings);
        private float urbanIndexAt;

        private struct UrbanZone
        {
            public Vector3 Center;
            public float RadiusSq;
            public int Tier;
        }

        private struct BreachState
        {
            public GameObject Shell;
            public FactionHQ Attacker;
            public Airbase Airbase;
            public int Troops;
            public float CompleteAt;
        }

        private sealed class ShellState
        {
            public float BaseHp;
            public float MaxHp;
            public int ShellId;
            public Building Defense;
            public MapBuilding Map;
            public Building ShellBuilding;
            public UnitPart DugoutPart;
            public int Key;
            public int LastStage;
            public int LastCarrierStep = -1;

            public BuildingDefinition Definition;
            public Airbase Airbase;
            public string NameHead;
            public string NameTail;
            public int Spawns = 1;
            public float RespawnAt;
            public bool IsAssault;
            public bool Ignited;
        }

        private readonly Dictionary<GameObject, ShellState> shellStates = new Dictionary<GameObject, ShellState>();
        private readonly List<BreachState> activeBreaches = new List<BreachState>(8);
        private float nextLifecycleCheck;
        private bool missingDefinitionReported;
        private bool initialScanComplete;
        private float initialScanAt;
        private int initialScanTries;
        private float nextCatalogueAt;
        private readonly List<int> emptyKeys = new List<int>();

        private const int MaxRoofTries = 48;
        private const int MaxCatalogue = 4096;

        private void Awake() => Instance = this;
        private void OnDestroy() { ResetForScene(); if (Instance == this) Instance = null; }

        public void ResetForScene()
        {
            pending.Clear();
            airDefenseQueue.Clear();
            captureJobs.Clear();
            barrenZonesUntil.Clear();
            shellStates.Clear();
            activeBreaches.Clear();
            scratchUnits.Clear();
            clientNestScratch.Clear();
            NestRegistry.Reset();
            StrikeSuppression.Reset();
            try
            {
                foreach (int key in new List<int>(records.Keys)) ClearRecord(key);
            }
            finally
            {
                records.Clear();
                generations.Clear();
                shellCatalogue.Clear();
                shellGrid.Clear();
                shellBounds.Clear();
                urbanTiers.Clear();
                urbanIndex.Clear();
                urbanIndexAt = 0f;
                missingDefinitionReported = false;
                initialScanComplete = false;
                initialScanAt = Time.unscaledTime + 3f;
                initialScanTries = 0;
                nextCatalogueAt = 0f;

                InfantryEncampmentBuilder.ResetForScene();
                GarrisonOccupancy.Reset();
            }
        }

        public void ScheduleCapture(Airbase airbase, FactionHQ owner)
        {
            if (!BoscaliMission.FortificationsAllowed || !GameAccess.IsServer() || airbase == null) return;
            int key = airbase.GetInstanceID();
            if (records.TryGetValue(key, out GarrisonRecord current) && current.Owner == owner) return;

            for (int i = pending.Count - 1; i >= 0; i--)
                if (pending[i].Airbase == airbase) pending.RemoveAt(i);
            if (pending.Count >= 128) return;
            pending.Add(new PendingCapture
            {
                Airbase = airbase,
                Owner = owner,
                ExecuteAt = Time.unscaledTime + 0.25f + pending.Count * 0.08f,
                Attempts = 0
            });
        }

        private void Update()
        {
            if (!GameAccess.IsServer() || !BoscaliMission.FortificationsAllowed) return;
            if (!initialScanComplete && Time.unscaledTime >= initialScanAt)
            {
                RebuildShellCatalogue();

                if (shellCatalogue.Count == 0 && ++initialScanTries < 10)
                {
                    initialScanAt = Time.unscaledTime + 3f;
                    return;
                }
                initialScanComplete = true;
                IEnumerable<Airbase> airbases = (FactionRegistry.airbaseLookup != null && FactionRegistry.airbaseLookup.Count > 0)
                    ? (IEnumerable<Airbase>)FactionRegistry.airbaseLookup.Values
                    : Resources.FindObjectsOfTypeAll<Airbase>();
                if (airbases != null)
                {
                    foreach (Airbase airbase in airbases)
                    {
                        if (airbase == null || !airbase.gameObject.scene.IsValid() || airbase.AttachedAirbase) continue;
                        List<GameObject> initCands = FindCandidates(airbase, out bool initFallback);
                        urbanTiers[airbase.GetInstanceID()] = SiegeActive && !initFallback ? SiegeMath.ComputeTier(initCands.Count) : 0;
                        ScheduleCapture(airbase, airbase.CurrentHQ);
                        if (airbase.CurrentHQ != null && Urban.AirDefenseCampsPerZone.Value > 0)
                            InfantryEncampmentBuilder.QueueAirDefense(airbase, airbase.CurrentHQ, Urban.AirDefenseCampsPerZone.Value);
                    }
                    urbanIndexAt = 0f;
                }
            }
            InfantryEncampmentBuilder.TickSeededSpawns();
            if (airDefenseQueue.Count > 0)
            {
                Airbase zone = airDefenseQueue.Dequeue();
                if (zone != null && zone.CurrentHQ != null)
                    InfantryEncampmentBuilder.QueueAirDefense(zone, zone.CurrentHQ, Urban.AirDefenseCampsPerZone.Value);
            }
            for (int i = 0; i < pending.Count; i++)
            {
                if (Time.unscaledTime < pending[i].ExecuteAt) continue;
                PendingCapture item = pending[i];
                pending.RemoveAt(i);
                ApplyCapture(item);
                break;
            }

            if (captureJobs.Count > 0)
            {
                int triesBudget = RoofTriesPerFrame;
                int stepsBudget = JobStepsPerFrame;
                while (triesBudget > 0 && stepsBudget > 0 && captureJobs.Count > 0)
                {
                    CaptureJob job = captureJobs.Peek();
                    int triesBefore = job.Tries;
                    if (!StepCaptureJob(job))
                    {
                        captureJobs.Dequeue();
                        FinalizeCaptureJob(job);
                        continue;
                    }
                    stepsBudget--;
                    triesBudget -= job.Tries - triesBefore;
                }
            }

            UpdateBreaches();
            StrikeSuppression.Tick(Time.deltaTime);
            if (Time.unscaledTime >= nextLifecycleCheck)
            {
                nextLifecycleCheck = Time.unscaledTime + 2f;
                CheckShellLifecycle();
            }
        }

        private void ApplyCapture(PendingCapture capture)
        {
            Airbase airbase = capture.Airbase;
            FactionHQ owner = capture.Owner;
            if (airbase == null) return;
            int key = airbase.GetInstanceID();
            ClearRecord(key);
            if (barrenZonesUntil.TryGetValue(key, out float retryAfter) && Time.unscaledTime < retryAfter) return;
            if (airbase.AttachedAirbase) return;

            List<GameObject> candidates = FindCandidates(airbase, out bool fallback);
            if (candidates.Count == 0 && capture.Attempts == 0 && RefreshCatalogue())
                candidates = FindCandidates(airbase, out fallback);
            if (candidates.Count == 0)
            {
                if (capture.Attempts < 3) { Retry(capture); return; }
                if (Diagnostics != null && Diagnostics.VerboseLogging.Value)
                    Plugin.Logger.LogInfo("No eligible civilian building shells around airbase " + GetAirbaseName(airbase));
                barrenZonesUntil[key] = Time.unscaledTime + 30f;
                return;
            }
            barrenZonesUntil.Remove(key);

            int tier = SiegeActive && !fallback ? SiegeMath.ComputeTier(candidates.Count) : 0;
            urbanTiers[key] = tier;
            urbanIndexAt = 0f;
            if (owner == null || !Urban.GarrisonsEnabled.Value) return;

            BuildingDefinition defense = RooftopPlacement.ResolveDefinition(0, 0, 0);
            if (defense == null || defense.unitPrefab == null || NetworkSceneSingleton<Spawner>.i == null)
            {
                if (capture.Attempts < 4) { Retry(capture); return; }
                if (!missingDefinitionReported)
                {
                    missingDefinitionReported = true;
                    Plugin.Logger.LogWarning("Garrisons disabled for this scene: no usable vanilla MG rooftop emplacement definition was loaded.");
                }
                return;
            }

            int generation = generations.TryGetValue(key, out int old) ? old + 1 : 1;
            generations[key] = generation;

            uint seed = Deterministic.Hash(
                (int)Deterministic.HashString(GetAirbaseName(airbase)),
                owner.GetInstanceID(), generation);
            Shuffle(candidates, seed);
            int count = Mathf.Clamp(
                SiegeMath.EffectiveGarrisons(Urban.GarrisonsPerZone.Value, tier, RooftopPlacement.MaxPerZone),
                0, Mathf.Min(RooftopPlacement.MaxPerZone, RooftopPlacement.MaxBuildings - CountDefenses()));
            var record = new GarrisonRecord { Owner = owner };
            records[key] = record;
            string zoneName = GetAirbaseName(airbase);
            var job = new CaptureJob
            {
                Airbase = airbase,
                Owner = owner,
                Key = key,
                Tier = tier,
                Count = count,
                Generation = generation,
                ZoneName = zoneName,
                Seed = GarrisonComposition.ZoneSeed(zoneName),
                OwnerName = owner.ToString(),
                Candidates = candidates,
                Record = record
            };
            if (captureJobs.Count >= MaxCaptureJobs) return;
            captureJobs.Enqueue(job);
        }

        private bool StepCaptureJob(CaptureJob job)
        {
            if (job.Next >= Mathf.Min(job.Candidates.Count, 128) ||
                job.Record.Defenses.Count >= job.Count || job.Tries >= MaxRoofTries ||
                CountDefenses() >= RooftopPlacement.MaxBuildings)
                return false;

            GameObject shell = job.Candidates[job.Next++];
            if (shell == null || GarrisonOccupancy.IsOccupied(shell)) { job.OccupiedSkips++; return true; }
            if (!FitsNest(shell)) { job.RoofSkips++; return true; }
            job.Tries++;
            int slot = job.Record.Defenses.Count;
            BuildingDefinition roofDefense = RooftopPlacement.ResolveDefinition(slot, job.Seed, job.Tier);
            Bounds bounds = GetShellBounds(shell);
            if (roofDefense == null || !RooftopPlacement.TryPlace(shell, bounds, roofDefense,
                out Vector3 position, out Quaternion rotation, out Vector4 roofExtents)) { job.RoofSkips++; return true; }
            string nameHead = RooftopPlacement.NamePrefix + GarrisonMarkerInfo.SanitizeZone(job.ZoneName) + ":" + job.Generation + ":" + slot;
            string nameTail = ":t" + job.Tier;
            Building spawned = NetworkSceneSingleton<Spawner>.i.SpawnBuilding(
                roofDefense.unitPrefab, position.ToGlobalPosition(), rotation, job.Owner, job.Airbase,
                RooftopPlacement.BuildMarkerName(nameHead + nameTail, roofExtents),
                false, null);
            if (spawned == null) { job.SpawnSkips++; return true; }
            NestRegistry.Add(spawned);
            GarrisonOccupancy.Set(shell, job.Owner);
            GarrisonVisual.Apply(spawned);
            job.Record.Defenses.Add(spawned);
            job.Record.Shells.Add(shell);
            SeedShellState(shell, spawned, job.Key, roofDefense, job.Airbase, nameHead, nameTail, isAssault: false);
            return true;
        }

        private void FinalizeCaptureJob(CaptureJob job)
        {
            job.Record.InitialNests = Mathf.Max(job.Record.InitialNests, job.Record.Defenses.Count);
            int rejected = job.OccupiedSkips + job.RoofSkips + job.SpawnSkips;
            string rejectionSuffix = string.Empty;
            if (rejected > 0)
            {
                string details = string.Empty;
                if (job.RoofSkips > 0) details += job.RoofSkips + " no roof fit";
                if (job.OccupiedSkips > 0) details += (details.Length > 0 ? ", " : string.Empty) + job.OccupiedSkips + " occupied";
                if (job.SpawnSkips > 0) details += (details.Length > 0 ? ", " : string.Empty) + job.SpawnSkips + " spawn null";
                rejectionSuffix = ", " + rejected + " rejected (" + details + ")";
            }
            Plugin.Logger.LogInfo($"Occupied {job.Record.Defenses.Count} building(s) around {job.ZoneName} for {job.OwnerName} with visible MG/AT/AA rooftop nests (requested {job.Count}, urban tier {job.Tier}){rejectionSuffix}.");
        }

        private int CountDefenses()
        {
            int count = 0;
            foreach (GarrisonRecord record in records.Values) count += record.Defenses.Count;
            return count;
        }

        private void Retry(PendingCapture capture)
        {
            capture.Attempts++;
            capture.ExecuteAt = Time.unscaledTime + 1.5f + capture.Attempts * 1.25f;
            pending.Add(capture);
        }

        private void CheckShellLifecycle()
        {
            foreach (KeyValuePair<int, GarrisonRecord> entry in records)
            {
                GarrisonRecord record = entry.Value;
                Airbase zoneAirbase = null;
                for (int i = record.Defenses.Count - 1; i >= 0; i--)
                {
                    GameObject shell = record.Shells[i];
                    bool shellAlive = !ReferenceEquals(shell, null) && shell != null && shell.activeInHierarchy;
                    ShellState state = shellAlive && shellStates.TryGetValue(shell, out ShellState st) ? st : null;
                    if (state != null && state.Airbase != null) zoneAirbase = state.Airbase;
                    Building shellBuilding = state != null ? state.ShellBuilding : null;
                    Building defense = record.Defenses[i];
                    if (shellAlive && (shellBuilding == null || !shellBuilding.disabled) &&
                        defense != null && !defense.disabled && defense.NetworkHQ == record.Owner)
                        continue;

                    if (shellAlive && (shellBuilding == null || !shellBuilding.disabled) &&
                        (defense == null || defense.disabled) && HoldForRespawn(record, i, shell))
                        continue;
                    DestroyNetworked(defense);
                    if (shellAlive)
                    {
                        GarrisonOccupancy.Clear(shell, record.Owner);
                        RestoreShellHitPoints(state);
                    }
                    record.Defenses.RemoveAt(i);
                    record.Shells.RemoveAt(i);
                    if (!ReferenceEquals(shell, null))
                    {
                        shellStates.Remove(shell);
                        CancelBreachForShell(shell);
                    }
                    if (state != null) shellBounds.Remove(state.ShellId);
                    else if (shellAlive) shellBounds.Remove(shell.GetInstanceID());
                }

                // Pocket surrender: last isolated strongpoint surrounded >=25s by overwhelming enemy armor surrenders.
                if (record.Defenses.Count == 1 && zoneAirbase != null && zoneAirbase.CurrentHQ == record.Owner &&
                    !HasCaptureJob(entry.Key) && IsPocketOverwhelmed(zoneAirbase, record.Owner))
                {
                    record.SurrenderSeconds += 2f;
                    if (record.SurrenderSeconds >= SurrenderSecondsThreshold)
                    {
                        GameObject lastShell = record.Shells[0];
                        Building lastDefense = record.Defenses[0];
                        ShellState lastState = lastShell != null && shellStates.TryGetValue(lastShell, out ShellState lst) ? lst : null;
                        DestroyNetworked(lastDefense);
                        if (lastShell != null)
                        {
                            GarrisonOccupancy.Clear(lastShell, record.Owner);
                            RestoreShellHitPoints(lastState);
                            shellStates.Remove(lastShell);
                            CancelBreachForShell(lastShell);
                        }
                        if (lastState != null) shellBounds.Remove(lastState.ShellId);
                        record.Defenses.Clear();
                        record.Shells.Clear();
                        string zName = GetAirbaseName(zoneAirbase);
                        SiegeEvent?.Invoke(UrbanSiegeEventKind.StrongpointSurrendered, zName, 0);
                        SiegeEvent?.Invoke(UrbanSiegeEventKind.CityCleared, zName, 0);
                        Plugin.Logger.LogInfo($"[SIEGE] Isolated strongpoint at {zName} surrendered under armor encirclement.");
                    }
                }
                else
                {
                    record.SurrenderSeconds = 0f;
                }

                if (record.Defenses.Count == 0 && !HasCaptureJob(entry.Key)) emptyKeys.Add(entry.Key);
            }

            for (int i = 0; i < emptyKeys.Count; i++)
                records.Remove(emptyKeys[i]);
            emptyKeys.Clear();
        }

        private bool IsPocketOverwhelmed(Airbase airbase, FactionHQ owner)
        {
            if (airbase == null || owner == null) return false;
            float range = ((ICapturable)airbase).CaptureRange;
            if (range < 10f) return false;
            Vector3 center = airbase.center != null ? airbase.center.position : airbase.transform.position;
            scratchUnits.Clear();
            BattlefieldGrid.GetUnitsInRangeNonAlloc(center.ToGlobalPosition(), range, scratchUnits);
            float friendly = 0f, enemy = 0f;
            float rSq = range * range;
            for (int i = 0; i < scratchUnits.Count; i++)
            {
                Unit u = scratchUnits[i];
                if (u == null || u.disabled || u.NetworkHQ == null || !(u is GroundVehicle)) continue;
                Vector3 d = u.transform.position - center;
                d.y = 0f;
                if (d.sqrMagnitude > rSq) continue;
                float strength = Mathf.Max(0.5f, u.CaptureStrength);
                if (u.NetworkHQ == owner) friendly += strength;
                else enemy += strength;
            }
            scratchUnits.Clear();
            return enemy >= 2f && enemy >= friendly * 2f;
        }

        private void ClearRecord(int key)
        {
            if (!records.TryGetValue(key, out GarrisonRecord record)) return;

            records.Remove(key);
            CancelCaptureJob(key);
            for (int i = 0; i < record.Defenses.Count; i++) DestroyNetworked(record.Defenses[i]);
            for (int i = 0; i < record.Shells.Count; i++)
            {
                GameObject shell = record.Shells[i];
                ShellState st = !ReferenceEquals(shell, null) && shellStates.TryGetValue(shell, out ShellState found) ? found : null;
                if (!ReferenceEquals(shell, null))
                {
                    shellStates.Remove(shell);
                    CancelBreachForShell(shell);
                }
                if (st != null) shellBounds.Remove(st.ShellId);
                if (shell == null) continue;
                RestoreShellHitPoints(st);
                GarrisonOccupancy.Clear(shell, record.Owner);
            }
        }

        private bool HasCaptureJob(int key)
        {
            foreach (CaptureJob job in captureJobs)
                if (job.Key == key) return true;
            return false;
        }

        private void CancelCaptureJob(int key)
        {
            if (captureJobs.Count == 0) return;
            int count = captureJobs.Count;
            for (int i = 0; i < count; i++)
            {
                CaptureJob job = captureJobs.Dequeue();
                if (job == null || job.Key == key) continue;
                captureJobs.Enqueue(job);
            }
        }

        private static void DestroyNetworked(Building building)
        {
            if (building == null || !GameAccess.IsServer() ||
                NetworkManagerNuclearOption.i == null || NetworkManagerNuclearOption.i.ServerObjectManager == null) return;
            NetworkManagerNuclearOption.i.ServerObjectManager.Destroy(building.Identity, true);
        }

        private List<GameObject> FindCandidates(Airbase airbase, out bool fallback)
        {
            var result = new List<GameObject>();
            var seen = new HashSet<int>();
            float radius = Mathf.Max(airbase.GetRadius() * 1.15f, 420f);
            Vector3 center = airbase.center != null ? airbase.center.position : airbase.transform.position;
            GatherCandidates(airbase, center, radius, seen, result);

            float usedRadius = radius;
            if (result.Count == 0 && radius < 2500f)
            {
                usedRadius = 2500f;
                GatherCandidates(airbase, center, usedRadius, seen, result);
            }
            fallback = usedRadius > radius;

            if (Diagnostics.VerboseLogging.Value)
                Plugin.Logger.LogInfo($"Garrison search around {GetAirbaseName(airbase)}: {result.Count} shell(s), radius {usedRadius:0} m, center {center}.");
            return result;
        }

        internal static void CopyNearbyShells(Vector3 localPos, float radius, List<GameObject> dest, int cap)
        {
            if (dest == null || cap <= 0 || Instance == null || Instance.shellGrid.Count == 0) return;
            float rSq = radius * radius;
            float reach = radius + 64f;
            int minCx = Mathf.FloorToInt((localPos.x - reach) / ShellGridCellSize);
            int maxCx = Mathf.FloorToInt((localPos.x + reach) / ShellGridCellSize);
            int minCz = Mathf.FloorToInt((localPos.z - reach) / ShellGridCellSize);
            int maxCz = Mathf.FloorToInt((localPos.z + reach) / ShellGridCellSize);
            for (int cx = minCx; cx <= maxCx && dest.Count < cap; cx++)
            for (int cz = minCz; cz <= maxCz && dest.Count < cap; cz++)
            {
                long cellKey = ((long)cx << 32) ^ (uint)cz;
                if (!Instance.shellGrid.TryGetValue(cellKey, out List<GameObject> cell)) continue;
                for (int i = 0; i < cell.Count && dest.Count < cap; i++)
                {
                    GameObject go = cell[i];
                    if (go == null || !go.activeInHierarchy) continue;
                    Vector3 d = go.transform.position - localPos;
                    d.y = 0f;
                    if (d.sqrMagnitude <= rSq) dest.Add(go);
                }
            }
        }

        private void GatherCandidates(
            Airbase airbase, Vector3 center, float radius, HashSet<int> seen, List<GameObject> result)
        {
            float reach = radius + 128f;
            int minCx = Mathf.FloorToInt((center.x - reach) / ShellGridCellSize);
            int maxCx = Mathf.FloorToInt((center.x + reach) / ShellGridCellSize);
            int minCz = Mathf.FloorToInt((center.z - reach) / ShellGridCellSize);
            int maxCz = Mathf.FloorToInt((center.z + reach) / ShellGridCellSize);
            for (int cx = minCx; cx <= maxCx; cx++)
            for (int cz = minCz; cz <= maxCz; cz++)
            {
                long cellKey = ((long)cx << 32) ^ (uint)cz;
                if (!shellGrid.TryGetValue(cellKey, out List<GameObject> cell)) continue;
                for (int i = 0; i < cell.Count; i++)
                    TryAddCandidate(cell[i], airbase, center, radius, seen, result);
            }
        }

        internal bool IsMissionRooftopAvailable(int id)
        {
            if (!BoscaliMission.FortificationsAllowed) return false;
            for (int i = 0; i < shellCatalogue.Count; i++)
            {
                GameObject shell = shellCatalogue[i];
                if (shell == null || shell.GetInstanceID() != id) continue;
                Building building = shell.GetComponentInParent<Building>();
                return shell.activeInHierarchy && !GarrisonOccupancy.IsOccupied(shell) &&
                    (building == null || !building.disabled);
            }
            return false;
        }

        internal bool TryMissionRooftop(float x, float z, out int id, out float roofX, out float roofZ)
        {
            id = 0; roofX = roofZ = 0f;
            if (!BoscaliMission.FortificationsAllowed) return false;
            if (!GameAccess.IsServer()) return false;
            float best = 2500f * 2500f;
            for (int i = 0; i < shellCatalogue.Count; i++)
            {
                GameObject shell = shellCatalogue[i];
                if (shell == null || !shell.activeInHierarchy || GarrisonOccupancy.IsOccupied(shell) || IsCriticalName(shell.name)) continue;
                Building building = shell.GetComponentInParent<Building>();
                if (building != null && (building.disabled || building.NetworkHQ != null)) continue;
                Bounds bounds = GetShellBounds(shell);
                if (bounds.size.x < RooftopPlacement.MinRoofSpan || bounds.size.z < RooftopPlacement.MinRoofSpan ||
                    bounds.size.y < 3f) continue;
                Vector3 global = bounds.center.ToGlobalPosition().AsVector3();
                float distance = (global.x - x) * (global.x - x) + (global.z - z) * (global.z - z);
                if (distance >= best || !Physics.Raycast(bounds.center + Vector3.up * (bounds.extents.y + 20f), Vector3.down,
                    out RaycastHit hit, 60f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) ||
                    hit.normal.y < 0.95f || hit.point.y <= Datum.LocalSeaY + 1f ||
                    !(hit.collider.transform == shell.transform || hit.collider.transform.IsChildOf(shell.transform))) continue;
                best = distance; id = shell.GetInstanceID(); roofX = global.x; roofZ = global.z;
            }
            return id != 0;
        }

        private void TryAddCandidate(
            GameObject shell, Airbase airbase, Vector3 center, float radius,
            HashSet<int> seen, List<GameObject> result)
        {
            if (shell == null) return;

            Vector3 origin = shell.transform.position - center;
            origin.y = 0f;
            float reach = radius + 500f;
            if (origin.sqrMagnitude > reach * reach) return;
            if (!shell.activeInHierarchy || GarrisonOccupancy.IsOccupied(shell) ||
                !shell.scene.IsValid() || shell.scene != airbase.gameObject.scene) return;
            Building networkBuilding = shell.GetComponentInParent<Building>();
            if (networkBuilding != null && (networkBuilding.disabled || networkBuilding.NetworkHQ != null)) return;
            int id = shell.GetInstanceID();
            if (seen.Contains(id) || IsCriticalName(shell.name)) return;
            Bounds bounds = GetShellBounds(shell);
            Vector3 delta = bounds.center - center;
            delta.y = 0f;
            if (delta.sqrMagnitude > radius * radius) return;
            if (bounds.size.x < 6f || bounds.size.z < 6f || bounds.size.y < 3f) return;
            seen.Add(id);
            result.Add(shell);
        }

        private bool RefreshCatalogue()
        {
            if (Time.unscaledTime < nextCatalogueAt) return false;
            nextCatalogueAt = Time.unscaledTime + 30f;
            RebuildShellCatalogue();
            return true;
        }

        private bool FitsNest(GameObject shell)
        {
            Bounds bounds = GetShellBounds(shell);
            return bounds.size.x >= RooftopPlacement.MinRoofSpan && bounds.size.z >= RooftopPlacement.MinRoofSpan;
        }

        private void RebuildShellCatalogue()
        {
            shellCatalogue.Clear();
            shellGrid.Clear();
            shellBounds.Clear();
            var seen = new HashSet<int>();
            MapBuilding[] mapBuildings = UnityEngine.Object.FindObjectsByType<MapBuilding>(FindObjectsSortMode.None);
            for (int i = 0; i < mapBuildings.Length && shellCatalogue.Count < MaxCatalogue; i++)
            {
                MapBuilding building = mapBuildings[i];
                if (building == null || !building.gameObject.scene.IsValid()) continue;
                GameObject go = building.gameObject;
                if (!seen.Add(go.GetInstanceID())) continue;
                shellCatalogue.Add(go);
                Vector3 pos = go.transform.position;
                int cx = Mathf.FloorToInt(pos.x / ShellGridCellSize);
                int cz = Mathf.FloorToInt(pos.z / ShellGridCellSize);
                long cellKey = ((long)cx << 32) ^ (uint)cz;
                if (!shellGrid.TryGetValue(cellKey, out List<GameObject> cell))
                {
                    cell = new List<GameObject>(16);
                    shellGrid[cellKey] = cell;
                }
                cell.Add(go);
            }
            if (Diagnostics != null && Diagnostics.VerboseLogging.Value)
                Plugin.Logger.LogInfo($"Cached {shellCatalogue.Count} civilian shells in {shellGrid.Count} spatial cells for garrison searches.");
        }

        private Bounds GetShellBounds(GameObject shell)
        {
            int id = shell.GetInstanceID();
            Bounds bounds;
            if (!shellBounds.TryGetValue(id, out bounds))
            {
                bounds = CalculateBounds(shell);

                bounds.center -= shell.transform.position;
                shellBounds[id] = bounds;
            }
            bounds.center += shell.transform.position;
            return bounds;
        }

        internal static bool IsCriticalName(string name)
        {
            string value = name ?? string.Empty;
            for (int i = 0; i < CriticalNameFragments.Length; i++)
                if (value.Contains(CriticalNameFragments[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private static readonly string[] CriticalNameFragments =
            { "hangar", "radar", "factory", "depot", "ammo", "tower", "runway", "fuel" };

        private static readonly List<Renderer> boundsRenderers = new List<Renderer>(16);

        private static Bounds CalculateBounds(GameObject root)
        {
            boundsRenderers.Clear();
            root.GetComponentsInChildren(true, boundsRenderers);
            Bounds bounds = new Bounds(root.transform.position, Vector3.one * 4f);
            bool found = false;
            for (int i = 0; i < boundsRenderers.Count; i++)
            {
                Renderer renderer = boundsRenderers[i];
                if (renderer == null || renderer is ParticleSystemRenderer || !renderer.gameObject.activeInHierarchy) continue;
                if (!found) { bounds = renderer.bounds; found = true; }
                else bounds.Encapsulate(renderer.bounds);
            }
            boundsRenderers.Clear();
            return bounds;
        }

        private static void Shuffle(List<GameObject> list, uint seed)
        {
            uint state = seed == 0 ? 0x9e3779b9u : seed;
            for (int i = list.Count - 1; i > 0; i--)
            {
                state ^= state << 13; state ^= state >> 17; state ^= state << 5;
                int j = (int)(state % (uint)(i + 1));
                GameObject temp = list[i]; list[i] = list[j]; list[j] = temp;
            }
        }

        private static string GetAirbaseName(Airbase airbase) =>
            !string.IsNullOrEmpty(airbase.NetworknetworkUniqueName)
                ? airbase.NetworknetworkUniqueName
                : airbase.name;
    }
}
