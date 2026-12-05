using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.UrbanCombat.Configuration;
using BoscaliSummer.Features.UrbanCombat.Domain;
using BoscaliSummer.Features.UrbanCombat.Runtime;

namespace BoscaliSummer.Features.UrbanCombat.Visuals.Warzone
{
    internal sealed partial class UrbanBattleDirector : MonoBehaviour, ISceneService, IClientEffect
    {
        public static UrbanBattleDirector Live { get; private set; }

        public string EffectId => "urban-warzone";

        internal float ForcedHeat = -1f;

        private UrbanCombatSettings urban;
        private readonly SoldierCrowd crowd = new SoldierCrowd();
        private readonly CrowdRenderer crowdRenderer = new CrowdRenderer();
        private readonly BattleFx battleFx = new BattleFx();

        private readonly Dictionary<int, ZoneState> zones = new Dictionary<int, ZoneState>(16);
        private readonly List<ZoneState> activeZones = new List<ZoneState>(CrowdBudget.MaxActiveZones);
        private readonly List<ZoneState> zoneScratch = new List<ZoneState>(16);
        private readonly List<Building> nestScratch = new List<Building>(96);
        private readonly List<Unit> unitScratch = new List<Unit>(64);
        private readonly List<int> removeZoneKeys = new List<int>(8);
        private readonly List<int> suppressionKeyScratch = new List<int>(16);
        private readonly int[] budgetWants = new int[CrowdBudget.MaxActiveZones];
        private readonly int[] budgetGrants = new int[CrowdBudget.MaxActiveZones];

        private float nextScanAt;
        private float nextTacticsAt;
        private float msEma;
        private int lastBudget;
        private bool wasActive;

        private sealed class ZoneState
        {
            public int Key;
            public Airbase Airbase;
            public string Name;
            public Vector3 CenterGlobal;
            public FactionHQ Owner;
            public FactionHQ AttackerHq;
            public int Tier;
            public bool Active;
            public bool Contested;
            public float ControlBalance;
            public int EnemyArmorCount;
            public Vector3 NearestArmorGlobal;
            public bool HasNearestArmor;
            public Vector3 AttackDir;
            public float Heat;
            public BattleStage Stage;
            public float LastLossAt = -100f;
            public float LastBlastAt = -100f;
            public float HoldFireUntil;
            public float NextAttritionAt;
            public float NextHudNoticeAt = -200f;
            public float NextRpgAt;
            public float NextMortarAt;
            public float NextTacticalSmokeAt;
            public float NextBattleSmokeAt;
            public float NextFlareAt;
            public bool WasFirefight;
            public readonly List<Building> Nests = new List<Building>(8);
            public readonly Dictionary<int, float> LocalSuppression = new Dictionary<int, float>(8);
            public readonly Dictionary<int, float> LocalSupHitAt = new Dictionary<int, float>(8);
            public readonly HashSet<int> KnownNests = new HashSet<int>();
            public readonly Dictionary<int, float> RoofReadyAt = new Dictionary<int, float>(8);
        }

        internal void Configure(UrbanCombatSettings settings) => urban = settings;

        private void Awake() => Live = this;

        private void OnDestroy()
        {
            ReleaseFx();
            if (Live == this) Live = null;
        }

        public void ResetForScene()
        {
            ReleaseSceneState();
            nextScanAt = 0f;
            nextTacticsAt = 0f;
            ForcedHeat = -1f;
        }

        public void ReleaseFx()
        {
            ReleaseSceneState();
            battleFx.Release();
            SoldierMeshes.Release();
            ReleaseStage6();
        }

        private void ReleaseSceneState()
        {
            crowd.Clear();
            battleFx.Clear();
            zones.Clear();
            activeZones.Clear();
            zoneScratch.Clear();
            nestScratch.Clear();
            unitScratch.Clear();
            ClearSamplerState();
            ClearAudioAndSmoke();
            wasActive = false;
        }

        public void DescribeFx(IDictionary<string, object> state) => Describe(state);

        public void Describe(IDictionary<string, object> state)
        {
            if (state == null) return;
            ZoneState nearest = activeZones.Count > 0 ? activeZones[0] : null;
            state["zones"] = zones.Count;
            state["active"] = activeZones.Count;
            state["soldiers"] = crowd.LiveCount;
            state["visible"] = crowdRenderer.Visible;
            state["draws"] = crowdRenderer.DrawCalls;
            state["tracers"] = battleFx.ActiveTracers;
            state["quads"] = battleFx.ActiveQuads;
            state["ms"] = msEma;
            state["nearestStage"] = nearest != null ? nearest.Stage.ToString() : "None";
            state["nearestHeat"] = nearest != null ? nearest.Heat : 0f;
            state["downed"] = crowd.DownCount;
        }

        internal void GetZoneList(List<ZoneSnapshot> dest)
        {
            if (dest == null) return;
            dest.Clear();
            RebuildZoneListOnly();
            foreach (KeyValuePair<int, ZoneState> pair in zones)
            {
                ZoneState z = pair.Value;
                dest.Add(new ZoneSnapshot(
                    z.Name,
                    z.CenterGlobal.x,
                    z.CenterGlobal.z,
                    z.Nests.Count,
                    z.Tier,
                    z.Owner != null && z.Owner.faction != null ? z.Owner.faction.factionName : "Neutral",
                    z.Active,
                    z.Heat,
                    z.Stage.ToString()));
            }
        }

        internal readonly struct ZoneSnapshot
        {
            public readonly string Name;
            public readonly float X;
            public readonly float Z;
            public readonly int Nests;
            public readonly int Tier;
            public readonly string Owner;
            public readonly bool Active;
            public readonly float Heat;
            public readonly string Stage;

            public ZoneSnapshot(string name, float x, float z, int nests, int tier, string owner, bool active, float heat, string stage)
            {
                Name = name; X = x; Z = z; Nests = nests; Tier = tier; Owner = owner; Active = active; Heat = heat; Stage = stage;
            }
        }

        private void Update()
        {
            if (Application.isBatchMode || GameManager.IsHeadless || Datum.origin == null)
                return;

            Camera cam = WorldEffectCamera.Main;
            if (cam == null) return;

            bool allowed = BoscaliMission.FortificationsAllowed && urban != null && urban.GarrisonsEnabled.Value;
            UrbanWarzoneLevel level = allowed
                ? CrowdBudget.Effective(urban.WarzoneVisuals.Value, (int)FxBus.EffectiveQuality)
                : UrbanWarzoneLevel.Off;

            if (level == UrbanWarzoneLevel.Off)
            {
                if (wasActive) ReleaseSceneState();
                return;
            }
            wasActive = true;

            long tStart = System.Diagnostics.Stopwatch.GetTimestamp();
            using (FxBus.Time(EffectId))
            {
                float now = Time.unscaledTime;
                float dt = Mathf.Min(Time.deltaTime, 0.1f);
                Vector3 originShift = new GlobalPosition(0f, 0f, 0f).ToLocalPosition();
                Vector3 camGlobal = cam.transform.position - originShift;
                float zoom = CrowdBudget.ZoomFactor(cam.fieldOfView);
                int soldierBudget = CrowdBudget.Soldiers(level);
                int quadBudget = CrowdBudget.FxQuads(level);
                float fxRange = CrowdBudget.FxRange * zoom;
                float fxRangeSq = fxRange * fxRange;

                if (now >= nextScanAt)
                {
                    nextScanAt = now + 1f;
                    ScanZones(now, camGlobal, zoom, soldierBudget);
                }

                TickSamplers(now);

                if (now >= nextTacticsAt)
                {
                    nextTacticsAt = now + 0.5f;
                    UpdateTactics(now, soldierBudget);
                }

                crowd.Tick(dt, now, battleFx, fxRangeSq, camGlobal);
                battleFx.TickAndDraw(dt, now, cam, originShift, quadBudget, fxRangeSq);
                TickAudioAndSmoke(now, camGlobal);
            }
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - tStart) * 1000.0 /
                System.Diagnostics.Stopwatch.Frequency;
            msEma = msEma <= 0f ? (float)ms : Mathf.Lerp(msEma, (float)ms, 0.1f);
        }

        private void LateUpdate()
        {
            if (!wasActive || Application.isBatchMode || GameManager.IsHeadless || Datum.origin == null)
                return;
            Camera cam = WorldEffectCamera.Main;
            if (cam == null) return;
            Vector3 originShift = new GlobalPosition(0f, 0f, 0f).ToLocalPosition();
            float zoom = CrowdBudget.ZoomFactor(cam.fieldOfView);
            crowdRenderer.Render(crowd, cam, originShift, zoom, lastBudget);
        }

        private void RebuildZoneListOnly()
        {
            foreach (KeyValuePair<int, ZoneState> pair in zones)
                pair.Value.Nests.Clear();

            nestScratch.Clear();
            NestRegistry.Prune();
            NestRegistry.CopyLiveNests(nestScratch, 96);

            for (int i = 0; i < nestScratch.Count; i++)
            {
                Building nest = nestScratch[i];
                if (nest == null || nest.disabled) continue;

                Airbase ab = nest.Networkairbase;
                int key;
                if (ab != null && !ab.AttachedAirbase)
                {
                    key = ab.GetInstanceID();
                }
                else
                {
                    GlobalPosition gp = nest.GlobalPosition();
                    int cx = Mathf.FloorToInt(gp.x / 500f);
                    int cz = Mathf.FloorToInt(gp.z / 500f);
                    key = -(int)(Deterministic.Hash(cx, cz, 71) & 0x3FFFFFFFu) - 1;
                }

                if (!zones.TryGetValue(key, out ZoneState z))
                {
                    z = new ZoneState
                    {
                        Key = key,
                        Airbase = ab,
                        Name = ResolveZoneName(ab, nest),
                        AttackDir = Vector3.forward
                    };
                    zones[key] = z;
                }
                z.Airbase = ab;
                z.Nests.Add(nest);
            }
            nestScratch.Clear();

            removeZoneKeys.Clear();
            foreach (KeyValuePair<int, ZoneState> pair in zones)
            {
                ZoneState z = pair.Value;
                if (z.Nests.Count == 0 && (z.Airbase == null || z.Airbase.CurrentHQ == null))
                {
                    removeZoneKeys.Add(pair.Key);
                    continue;
                }
                if (z.Airbase != null)
                {
                    Vector3 cLocal = z.Airbase.center != null ? z.Airbase.center.position : z.Airbase.transform.position;
                    z.CenterGlobal = cLocal.ToGlobalPosition().AsVector3();
                    z.Owner = z.Airbase.CurrentHQ;
                    z.Tier = ZoneGarrisonManager.TierFor(z.Airbase);
                }
                else if (z.Nests.Count > 0)
                {
                    Vector3 sum = Vector3.zero;
                    for (int i = 0; i < z.Nests.Count; i++)
                        sum += z.Nests[i].GlobalPosition().AsVector3();
                    z.CenterGlobal = sum / z.Nests.Count;
                    z.Owner = MajorityHq(z.Nests);
                    z.Tier = 0;
                }
            }
            for (int i = 0; i < removeZoneKeys.Count; i++)
            {
                int k = removeZoneKeys[i];
                if (zones.TryGetValue(k, out ZoneState removed))
                {
                    if (removed.Active) DeactivateZone(removed);
                    zones.Remove(k);
                }
            }
            removeZoneKeys.Clear();
        }

        private void ScanZones(float now, Vector3 camGlobal, float zoom, int totalBudget)
        {
            lastBudget = totalBudget;
            RebuildZoneListOnly();

            float activateSq = CrowdBudget.ZoneActivateRange * zoom;
            activateSq *= activateSq;
            float releaseSq = CrowdBudget.ZoneReleaseRange * zoom;
            releaseSq *= releaseSq;

            zoneScratch.Clear();
            foreach (KeyValuePair<int, ZoneState> pair in zones)
            {
                ZoneState z = pair.Value;
                float distSq = HorizontalDistSq(z.CenterGlobal, camGlobal);
                if (z.Active && distSq > releaseSq)
                    DeactivateZone(z);
                if (distSq <= activateSq || (z.Active && distSq <= releaseSq))
                    zoneScratch.Add(z);
            }

            // Sort candidates nearest-first (small N <= 16).
            for (int i = 1; i < zoneScratch.Count; i++)
            {
                ZoneState cur = zoneScratch[i];
                float curD = HorizontalDistSq(cur.CenterGlobal, camGlobal);
                int j = i - 1;
                while (j >= 0 && HorizontalDistSq(zoneScratch[j].CenterGlobal, camGlobal) > curD)
                {
                    zoneScratch[j + 1] = zoneScratch[j];
                    j--;
                }
                zoneScratch[j + 1] = cur;
            }

            activeZones.Clear();
            int keep = Mathf.Min(CrowdBudget.MaxActiveZones, zoneScratch.Count);
            for (int i = 0; i < keep; i++)
            {
                ZoneState z = zoneScratch[i];
                if (!z.Active) ActivateZone(z, now);
                activeZones.Add(z);
            }
            for (int i = keep; i < zoneScratch.Count; i++)
            {
                if (zoneScratch[i].Active) DeactivateZone(zoneScratch[i]);
            }
            zoneScratch.Clear();

            for (int i = 0; i < activeZones.Count; i++)
                UpdateZoneHeat(activeZones[i], now);

            for (int i = 0; i < activeZones.Count; i++)
            {
                ZoneState z = activeZones[i];
                BattleHeat.SquadMix(z.Stage, z.Tier, z.AttackerHq != null, out int defSq, out int attSq);
                int visualBuildings = Mathf.Min(10, 3 + 2 * Mathf.Clamp(z.Tier, 0, 3));
                int visualRoofCrew = visualBuildings * (z.Stage >= BattleStage.Firefight ? 2 : 1);
                int want = z.Nests.Count * (z.Tier >= 2 ? 3 : 2)
                    + visualRoofCrew
                    + defSq * SquadTactics.SquadSize(z.Stage, false)
                    + attSq * SquadTactics.SquadSize(z.Stage, true);
                budgetWants[i] = want;
            }
            CrowdBudget.Allocate(totalBudget, budgetWants, activeZones.Count, budgetGrants);
            TrimExcessSoldiers(totalBudget);
        }

        private void UpdateZoneHeat(ZoneState z, float now)
        {
            // Decay local suppression for visual estimation (clients) or sync from StrikeSuppression (server).
            suppressionKeyScratch.Clear();
            foreach (KeyValuePair<int, float> pair in z.LocalSuppression)
                suppressionKeyScratch.Add(pair.Key);
            for (int i = 0; i < suppressionKeyScratch.Count; i++)
            {
                int nestId = suppressionKeyScratch[i];
                float s = z.LocalSuppression[nestId];
                float hitAt = z.LocalSupHitAt.TryGetValue(nestId, out float t) ? t : -100f;
                s = SuppressionMath.Decay(s, now - hitAt, 1f);
                if (s <= 0f) { z.LocalSuppression.Remove(nestId); z.LocalSupHitAt.Remove(nestId); }
                else z.LocalSuppression[nestId] = s;
            }
            suppressionKeyScratch.Clear();

            // Detect nest additions/removals and owner changes.
            HandleNestLifecycleEvents(z, now);

            float scanRange = z.Airbase != null ? Mathf.Max(((ICapturable)z.Airbase).CaptureRange, 600f) : 900f;
            unitScratch.Clear();
            BattlefieldGrid.GetUnitsInRangeNonAlloc(
                new GlobalPosition(z.CenterGlobal.x, z.CenterGlobal.y, z.CenterGlobal.z),
                scanRange, unitScratch);
            int enemyArmor = 0;
            float bestArmorSq = float.MaxValue;
            Vector3 nearestArmor = default;
            FactionHQ armorHq = null;

            for (int i = 0; i < unitScratch.Count; i++)
            {
                Unit u = unitScratch[i];
                if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == z.Owner) continue;
                if (!(u is GroundVehicle)) continue;
                enemyArmor++;
                Vector3 g = u.GlobalPosition().AsVector3();
                float dSq = HorizontalDistSq(g, z.CenterGlobal);
                if (dSq < bestArmorSq)
                {
                    bestArmorSq = dSq;
                    nearestArmor = g;
                    armorHq = u.NetworkHQ;
                }
            }
            unitScratch.Clear();

            z.EnemyArmorCount = enemyArmor;
            z.HasNearestArmor = enemyArmor > 0;
            z.NearestArmorGlobal = nearestArmor;

            if (armorHq != null)
            {
                z.AttackerHq = armorHq;
            }
            else
            {
                z.AttackerHq = FindNearestEnemyAirbaseHq(z.CenterGlobal, z.Owner);
            }

            if (z.HasNearestArmor)
            {
                Vector3 dir = z.NearestArmorGlobal - z.CenterGlobal;
                dir.y = 0f;
                if (dir.sqrMagnitude > 1f) z.AttackDir = dir.normalized;
            }
            else
            {
                z.AttackDir = ComputeFallbackAttackDir(z.CenterGlobal, z.Owner);
            }

            int damaged = 0;
            int intact = 0;
            for (int i = 0; i < z.Nests.Count; i++)
            {
                Building n = z.Nests[i];
                if (n == null || n.disabled) continue;
                if (n.NetworkHQ == z.Owner || z.Owner == null) intact++;
                if (n.TryGetComponent(out OccupiedBuildingMarking mark) && mark.Stage >= 1) damaged++;
            }

            z.Contested = z.Airbase != null && z.Airbase.capture != null && z.Airbase.capture.controlBalance < 0.99f;
            z.ControlBalance = z.Airbase != null && z.Airbase.capture != null ? z.Airbase.capture.controlBalance : 1f;
            bool recentLoss = (now - z.LastLossAt) <= 30f;
            bool recentBlast = (now - z.LastBlastAt) <= 20f;

            var inputs = new HeatInputs(z.Contested, z.ControlBalance, enemyArmor, damaged, intact, recentLoss, recentBlast);
            z.Heat = ForcedHeat >= 0f
                ? Mathf.Clamp01(ForcedHeat)
                : BattleHeat.Step(z.Heat, BattleHeat.Target(in inputs), 1f);
            z.Stage = BattleHeat.StageFor(z.Heat);

            if (z.Stage >= BattleStage.Firefight && !z.WasFirefight)
            {
                z.WasFirefight = true;
                MaybeNotifyFirefight(z, now);
            }
            else if (z.Stage < BattleStage.Firefight)
            {
                z.WasFirefight = false;
            }
        }

        private void TrimExcessSoldiers(int totalBudget)
        {
            if (crowd.LiveCount <= totalBudget) return;
            // First pass: trim non-rooftop soldiers.
            for (int i = SoldierCrowd.Capacity - 1; i >= 0 && crowd.LiveCount > totalBudget; i--)
            {
                if (crowd.State[i] == SoldierState.Gone) continue;
                if ((crowd.Flags[i] & SoldierCrowd.FlagRooftop) != 0) continue;
                crowd.Free(i);
            }
            // Second pass: trim rooftop crews if still over budget.
            for (int i = SoldierCrowd.Capacity - 1; i >= 0 && crowd.LiveCount > totalBudget; i--)
            {
                if (crowd.State[i] == SoldierState.Gone) continue;
                crowd.Free(i);
            }
        }

        private void ActivateZone(ZoneState z, float now)
        {
            z.Active = true;
            z.KnownNests.Clear();
            for (int i = 0; i < z.Nests.Count; i++)
                if (z.Nests[i] != null) z.KnownNests.Add(z.Nests[i].GetInstanceID());
            OnZoneActivated(z, now);
        }

        private void DeactivateZone(ZoneState z)
        {
            z.Active = false;
            for (int i = 0; i < SoldierCrowd.Capacity; i++)
            {
                if (crowd.State[i] != SoldierState.Gone && crowd.ZoneKey[i] == z.Key)
                    crowd.Free(i);
            }
            OnZoneDeactivated(z);
        }

        private static string ResolveZoneName(Airbase ab, Building nest)
        {
            if (ab != null)
            {
                string raw = !string.IsNullOrEmpty(ab.NetworknetworkUniqueName) ? ab.NetworknetworkUniqueName : ab.name;
                return string.IsNullOrEmpty(raw) ? "AIRFIELD" : raw.Replace("(Clone)", "").Trim().ToUpperInvariant();
            }
            return nest != null ? "OUTPOST" : "ZONE";
        }

        private static FactionHQ MajorityHq(List<Building> nests)
        {
            FactionHQ first = null;
            int firstCount = 0;
            FactionHQ second = null;
            int secondCount = 0;
            for (int i = 0; i < nests.Count; i++)
            {
                FactionHQ hq = nests[i].NetworkHQ;
                if (hq == null) continue;
                if (first == null || first == hq) { first = hq; firstCount++; }
                else if (second == null || second == hq) { second = hq; secondCount++; }
            }
            return secondCount > firstCount ? second : first;
        }

        private static FactionHQ FindNearestEnemyAirbaseHq(Vector3 centerGlobal, FactionHQ owner)
        {
            if (FactionRegistry.airbaseLookup == null) return null;
            FactionHQ best = null;
            float bestSq = float.MaxValue;
            foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
            {
                if (ab == null || ab.AttachedAirbase || ab.CurrentHQ == null || ab.CurrentHQ == owner) continue;
                Vector3 c = (ab.center != null ? ab.center.position : ab.transform.position).ToGlobalPosition().AsVector3();
                float dSq = HorizontalDistSq(c, centerGlobal);
                if (dSq < bestSq)
                {
                    bestSq = dSq;
                    best = ab.CurrentHQ;
                }
            }
            return best;
        }

        private static Vector3 ComputeFallbackAttackDir(Vector3 centerGlobal, FactionHQ owner)
        {
            if (FactionRegistry.airbaseLookup != null)
            {
                Vector3 bestPos = Vector3.zero;
                float bestSq = float.MaxValue;
                foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
                {
                    if (ab == null || ab.AttachedAirbase || ab.CurrentHQ == null || ab.CurrentHQ == owner) continue;
                    Vector3 c = (ab.center != null ? ab.center.position : ab.transform.position).ToGlobalPosition().AsVector3();
                    float dSq = HorizontalDistSq(c, centerGlobal);
                    if (dSq < bestSq)
                    {
                        bestSq = dSq;
                        bestPos = c;
                    }
                }
                if (bestSq < float.MaxValue)
                {
                    Vector3 d = bestPos - centerGlobal;
                    d.y = 0f;
                    if (d.sqrMagnitude > 1f) return d.normalized;
                }
            }
            return Vector3.forward;
        }

        private static float HorizontalDistSq(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return dx * dx + dz * dz;
        }

        private float GetNestSuppression(ZoneState z, Building nest)
        {
            if (nest == null) return 0f;
            if (GameAccess.IsServer() && ZoneGarrisonManager.SuppressionActive)
                return StrikeSuppression.Get(nest);
            return z.LocalSuppression.TryGetValue(nest.GetInstanceID(), out float v) ? v : 0f;
        }

        // Partial hooks implemented in Step 5 (Tactics & Sampler) and Step 6 (Audio & Smoke).
        partial void OnZoneActivated(ZoneState z, float now);
        partial void OnZoneDeactivated(ZoneState z);
        partial void ClearSamplerState();
        partial void ClearAudioAndSmoke();
        partial void ReleaseStage6();
        partial void TickSamplers(float now);
        partial void UpdateTactics(float now, int soldierBudget);
        partial void HandleNestLifecycleEvents(ZoneState z, float now);
        partial void MaybeNotifyFirefight(ZoneState z, float now);
        partial void TickAudioAndSmoke(float now, Vector3 camGlobal);
    }
}
