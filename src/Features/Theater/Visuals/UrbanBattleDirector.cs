using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Theater.Domain;
using BoscaliSummer.Features.Theater.Runtime;

namespace BoscaliSummer.Features.Theater.Visuals;

/// <summary>
/// Decides how fierce the street fighting looks and sounds at the garrisoned airbases nearest the camera, drives tracers,
/// smoke and gunfire, and posts STREET FIGHTING and NEST PINNED notices.
/// </summary>
internal sealed class UrbanBattleDirector : MonoBehaviour, ISceneService, IClientEffect
{
    private const float ZoneScanInterval = 2f, HeatTickInterval = 0.5f, SmokeSyncInterval = 1.5f, NearestEnemyRange = 900f;

    private sealed class ZoneState
    {
        public int Key;
        public string Name;
        public Airbase Airbase;
        public FactionHQ Owner, AttackerHq;
        public Vector3 CenterGlobal, AttackDir = Vector3.forward, NearestArmorGlobal;
        public int Tier, EnemyArmorCount;
        public bool Contested, HasNearestArmor;
        public float ControlBalance = 1f, Heat, LastLossAt = -60f, LastBlastAt = -60f;
        public float NextRpgAt, NextMortarAt, NextTacticalSmokeAt, NextFlareAt, NextHudNoticeAt;
        public float CamDistSq;
        public BattleStage Stage;
        public readonly List<Building> Nests = new List<Building>(8);
        public readonly HashSet<int> KnownNests = new HashSet<int>();
        public readonly Dictionary<int, (float Val, float HitAt)> LocalSup = new Dictionary<int, (float, float)>(8);
    }

    public static UrbanBattleDirector Live { get; private set; }

    private UrbanCombatSettings urban;
    private readonly BattleFx battleFx = new BattleFx();
    private readonly SmokeColumns smokeColumns = new SmokeColumns();
    private readonly FirefightAudio firefightAudio = new FirefightAudio();
    private readonly List<ZoneState> zones = new List<ZoneState>(16);
    private readonly List<ZoneState> activeZones = new List<ZoneState>(UrbanFxPlan.MaxActiveZones);
    private readonly List<Building> nestScratch = new List<Building>(96);
    private readonly List<Unit> unitScratch = new List<Unit>(64);
    private readonly List<int> keyScratch = new List<int>(16);
    private readonly List<Vector3> smokeAnchors = new List<Vector3>(SmokeColumns.MaxColumns);
    private readonly List<int> smokeStages = new List<int>(SmokeColumns.MaxColumns);
    private readonly List<int> smokeKeys = new List<int>(SmokeColumns.MaxColumns);

    private float nextScanAt, nextHeatAt, nextSmokeSyncAt, nextPinnedNoticeAt = -60f;
    private bool wasActive;
    private uint fxRng = 0x91E10DA5u;

    public string EffectId => "urban-warzone";
    internal void Configure(UrbanCombatSettings settings) => urban = settings;

    public void ResetForScene()
    {
        zones.Clear(); activeZones.Clear(); nestScratch.Clear(); unitScratch.Clear(); keyScratch.Clear();
        smokeAnchors.Clear(); smokeStages.Clear(); smokeKeys.Clear();
        battleFx.Clear(); smokeColumns.StopAll(); firefightAudio.StopAll();
        nextScanAt = nextHeatAt = nextSmokeSyncAt = 0f;
        nextPinnedNoticeAt = -60f;
        wasActive = false;
    }

    public void ReleaseFx() { ResetForScene(); battleFx.Release(); smokeColumns.Release(); firefightAudio.Release(); }

    public void DescribeFx(IDictionary<string, object> state)
    {
        if (state == null) return;
        state["urbanZones"] = zones.Count;
        state["urbanActiveZones"] = activeZones.Count;
        state["urbanTracers"] = battleFx.ActiveTracers;
        state["urbanQuads"] = battleFx.ActiveQuads;
        state["urbanAudioActive"] = urban != null && urban.WarzoneAudio.Value && activeZones.Count > 0;
    }

    private void Awake() => Live = this;
    private void OnDestroy() { ReleaseFx(); if (Live == this) Live = null; }

    private void LateUpdate()
    {
        if (Application.isBatchMode || GameManager.IsHeadless || urban == null || Datum.origin == null)
        {
            if (wasActive) ResetForScene();
            return;
        }
        bool allowed = BoscaliMission.FortificationsAllowed && MissionProfile.AllowsModule("urban-combat") && urban.GarrisonsEnabled.Value;
        UrbanWarzoneLevel level = allowed ? UrbanFxPlan.Effective(urban.WarzoneVisuals.Value, (int)FxBus.EffectiveQuality) : UrbanWarzoneLevel.Off;
        if (level == UrbanWarzoneLevel.Off)
        {
            if (wasActive) ResetForScene();
            firefightAudio.StopAll();
            return;
        }
        wasActive = true;
        Camera cam = WorldEffectCamera.Main;
        if (cam == null) return;

        float now = Time.unscaledTime;
        Vector3 originShift = Datum.originPosition, camLocal = cam.transform.position, camGlobal = camLocal - originShift;
        float zoom = UrbanFxPlan.ZoomFactor(cam.fieldOfView);

        if (now >= nextScanAt) { nextScanAt = now + ZoneScanInterval; ScanZones(now); SelectActiveZones(camGlobal, zoom); }
        if (now >= nextHeatAt) { nextHeatAt = now + HeatTickInterval; StepHeatAndFx(now, camGlobal, zoom, originShift); }
        if (now >= nextSmokeSyncAt) { nextSmokeSyncAt = now + SmokeSyncInterval; SyncSmokeColumns(camGlobal, zoom, originShift); SyncAudio(camGlobal, originShift); }

        float fxRangeSq = UrbanFxPlan.FxRange * zoom;
        fxRangeSq *= fxRangeSq;
        battleFx.TickAndDraw(Time.unscaledDeltaTime, now, cam, originShift, UrbanFxPlan.FxQuads(level), fxRangeSq);
    }

    private void ScanZones(float now)
    {
        for (int i = 0; i < zones.Count; i++) zones[i].Nests.Clear();
        nestScratch.Clear();
        NestRegistry.CopyLiveNests(nestScratch, RooftopPlacement.MaxBuildings);
        for (int i = 0; i < nestScratch.Count; i++)
        {
            Building nest = nestScratch[i];
            if (nest == null || nest.disabled || nest.Networkairbase == null) continue;
            Airbase ab = nest.Networkairbase;
            int key = ab.GetInstanceID();
            ZoneState z = null;
            for (int j = 0; j < zones.Count; j++) if (zones[j].Key == key) { z = zones[j]; break; }
            if (z == null)
            {
                string raw = !string.IsNullOrEmpty(ab.NetworknetworkUniqueName) ? ab.NetworknetworkUniqueName : ab.name;
                z = new ZoneState
                {
                    Key = key, Airbase = ab,
                    Name = string.IsNullOrEmpty(raw) ? "SECTOR" : raw.Replace("(Clone)", "").Trim().ToUpperInvariant(),
                    CenterGlobal = (ab.center != null ? ab.center.position : ab.transform.position).ToGlobalPosition().AsVector3()
                };
                zones.Add(z);
            }
            z.Nests.Add(nest);
        }
        nestScratch.Clear();

        for (int i = zones.Count - 1; i >= 0; i--)
        {
            ZoneState z = zones[i];
            if (z.Nests.Count == 0 || z.Airbase == null || z.Airbase.AttachedAirbase) { activeZones.Remove(z); zones.RemoveAt(i); continue; }
            UpdateZoneMetadata(z, now);
        }
    }

    private void UpdateZoneMetadata(ZoneState z, float now)
    {
        Airbase ab = z.Airbase;
        z.Owner = ab.CurrentHQ;
        z.Tier = ZoneGarrisonManager.TierFor(ab);
        z.ControlBalance = ab.capture != null ? ab.capture.controlBalance : 1f;
        z.Contested = ab.capture != null && z.ControlBalance < 0.99f;
        Vector3 sum = Vector3.zero;
        for (int i = 0; i < z.Nests.Count; i++) sum += z.Nests[i].GlobalPosition().AsVector3();
        z.CenterGlobal = sum / z.Nests.Count;

        keyScratch.Clear();
        foreach (int known in z.KnownNests)
        {
            bool live = false;
            for (int n = 0; n < z.Nests.Count; n++) if (z.Nests[n].GetInstanceID() == known) { live = true; break; }
            if (!live) keyScratch.Add(known);
        }
        for (int i = 0; i < keyScratch.Count; i++) { z.KnownNests.Remove(keyScratch[i]); z.LastLossAt = now; }
        keyScratch.Clear();
        for (int n = 0; n < z.Nests.Count; n++) z.KnownNests.Add(z.Nests[n].GetInstanceID());

        z.EnemyArmorCount = 0; z.HasNearestArmor = false; z.AttackerHq = null;
        float nearestArmorSq = float.MaxValue;
        unitScratch.Clear();
        BattlefieldGrid.GetUnitsInRangeNonAlloc(new GlobalPosition(z.CenterGlobal.x, z.CenterGlobal.y, z.CenterGlobal.z), NearestEnemyRange, unitScratch);
        for (int i = 0; i < unitScratch.Count; i++)
        {
            Unit u = unitScratch[i];
            if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == z.Owner || !(u is GroundVehicle)) continue;
            z.EnemyArmorCount++;
            z.AttackerHq = u.NetworkHQ;
            Vector3 up = u.GlobalPosition().AsVector3();
            float dSq = HorizontalDistSq(up, z.CenterGlobal);
            if (dSq < nearestArmorSq) { nearestArmorSq = dSq; z.HasNearestArmor = true; z.NearestArmorGlobal = up; }
        }
        unitScratch.Clear();

        if (z.HasNearestArmor)
        {
            Vector3 dir = z.NearestArmorGlobal - z.CenterGlobal; dir.y = 0f;
            if (dir.sqrMagnitude > 1f) z.AttackDir = dir.normalized;
        }
        else if (FactionRegistry.airbaseLookup != null)
        {
            float bestBaseSq = float.MaxValue;
            foreach (Airbase other in FactionRegistry.airbaseLookup.Values)
            {
                if (other == null || other == ab || other.AttachedAirbase || other.CurrentHQ == null || other.CurrentHQ == z.Owner) continue;
                Vector3 op = (other.center != null ? other.center.position : other.transform.position).ToGlobalPosition().AsVector3();
                float dSq = HorizontalDistSq(op, z.CenterGlobal);
                if (dSq < bestBaseSq)
                {
                    bestBaseSq = dSq;
                    z.AttackerHq = other.CurrentHQ;
                    Vector3 dir = op - z.CenterGlobal; dir.y = 0f;
                    if (dir.sqrMagnitude > 1f) z.AttackDir = dir.normalized;
                }
            }
        }
    }

    private static readonly System.Comparison<ZoneState> CompareZonesByCamDist =
        (a, b) => a.CamDistSq.CompareTo(b.CamDistSq);

    private void SelectActiveZones(Vector3 camGlobal, float zoom)
    {
        float actSq = UrbanFxPlan.ZoneActivateRange * zoom; actSq *= actSq;
        float relSq = UrbanFxPlan.ZoneReleaseRange * zoom; relSq *= relSq;
        for (int i = activeZones.Count - 1; i >= 0; i--)
            if (HorizontalDistSq(activeZones[i].CenterGlobal, camGlobal) > relSq) activeZones.RemoveAt(i);
        for (int i = 0; i < zones.Count; i++)
            zones[i].CamDistSq = HorizontalDistSq(zones[i].CenterGlobal, camGlobal);
        zones.Sort(CompareZonesByCamDist);
        for (int i = 0; i < zones.Count && activeZones.Count < UrbanFxPlan.MaxActiveZones; i++)
            if (!activeZones.Contains(zones[i]) && zones[i].CamDistSq <= actSq) activeZones.Add(zones[i]);
    }

    private void StepHeatAndFx(float now, Vector3 camGlobal, float zoom, Vector3 originShift)
    {
        float fxRangeSq = UrbanFxPlan.FxRange * zoom; fxRangeSq *= fxRangeSq;
        for (int i = 0; i < activeZones.Count; i++)
        {
            ZoneState z = activeZones[i];
            DecaySuppression(z, now);
            int damaged = 0;
            for (int n = 0; n < z.Nests.Count; n++)
                if (z.Nests[n] != null && z.Nests[n].TryGetComponent(out OccupiedBuildingMarking mark) && mark.Stage >= 1) damaged++;
            var inputs = new HeatInputs(z.Contested, z.ControlBalance, z.EnemyArmorCount, damaged, z.Nests.Count, now - z.LastLossAt < 25f, now - z.LastBlastAt < 15f);
            z.Heat = BattleHeat.Step(z.Heat, BattleHeat.Target(in inputs), HeatTickInterval);
            BattleStage prev = z.Stage;
            z.Stage = BattleHeat.StageFor(z.Heat);
            if (z.Stage >= BattleStage.Firefight && prev < BattleStage.Firefight) MaybeNotifyFirefight(z, now);
            if (HorizontalDistSq(z.CenterGlobal, camGlobal) <= fxRangeSq) EmitZoneFx(z, now, originShift);
        }
    }

    private void EmitZoneFx(ZoneState z, float now, Vector3 originShift)
    {
        float shotsRate = BattleHeat.ShotsPerSecond(z.Stage);
        if (shotsRate <= 0f || z.Nests.Count == 0) return;
        Color defColor = z.Owner != null && z.Owner.faction != null ? z.Owner.faction.color : new Color(0.55f, 0.85f, 0.55f, 1f);
        Color attColor = z.AttackerHq != null && z.AttackerHq.faction != null ? z.AttackerHq.faction.color : new Color(0.95f, 0.55f, 0.30f, 1f);
        Vector3 side = Vector3.Cross(Vector3.up, z.AttackDir).normalized;

        float defProb = Mathf.Clamp01(shotsRate * 0.9f);
        for (int n = 0; n < z.Nests.Count; n++)
        {
            Building nest = z.Nests[n];
            if (nest == null || nest.disabled || GetNestSuppression(z, nest) > 0.5f || NextFx01() >= defProb) continue;
            Vector3 nestPos = nest.GlobalPosition().AsVector3() + Vector3.up * 1.4f;
            Vector3 target = z.HasNearestArmor
                ? z.NearestArmorGlobal + new Vector3((NextFx01() - 0.5f) * 24f, 1.2f, (NextFx01() - 0.5f) * 24f)
                : nestPos + z.AttackDir * (75f + NextFx01() * 85f) + side * ((NextFx01() - 0.5f) * 70f);
            battleFx.EmitFlash(nestPos, 1.8f, new Color(1f, 0.84f, 0.42f, 1f), 0.12f);
            battleFx.EmitTracer(nestPos, target, defColor, defender: true, heavy: NextFx01() < UrbanFxPlan.HeavyBurstChance(z.Stage));
        }

        if (z.Stage < BattleStage.Firefight) return;

        int bursts = z.Stage >= BattleStage.Assault ? 3 : 2;
        float attProb = Mathf.Clamp01(shotsRate * 0.8f);
        for (int b = 0; b < bursts; b++)
        {
            if (NextFx01() >= attProb) continue;
            Building targetNest = z.Nests[(int)(NextFx01() * z.Nests.Count) % z.Nests.Count];
            if (targetNest == null) continue;
            Vector3 dst = targetNest.GlobalPosition().AsVector3() + Vector3.up * (1f + NextFx01() * 2f);
            Vector3 src = PickApproachGlobal(z, dst, side, 65f, 145f, originShift);
            battleFx.EmitFlash(src, 1.9f, new Color(1f, 0.78f, 0.34f, 1f), 0.13f);
            battleFx.EmitTracer(src, dst, attColor, defender: false, heavy: NextFx01() < UrbanFxPlan.HeavyBurstChance(z.Stage));
        }

        float rpgInt = UrbanFxPlan.RpgInterval(z.Stage);
        if (rpgInt > 0f && now >= z.NextRpgAt)
        {
            z.NextRpgAt = now + rpgInt * (0.7f + NextFx01() * 0.6f);
            Building target = z.Nests[(int)(NextFx01() * z.Nests.Count) % z.Nests.Count];
            if (target != null)
            {
                Vector3 dst = target.GlobalPosition().AsVector3() + Vector3.up * 1.2f;
                battleFx.EmitRpg(PickApproachGlobal(z, dst, side, 75f, 145f, originShift), dst);
            }
        }

        float mortarInt = UrbanFxPlan.MortarInterval(z.Stage);
        if (mortarInt > 0f && now >= z.NextMortarAt)
        {
            z.NextMortarAt = now + mortarInt * (0.65f + NextFx01() * 0.7f);
            Building anchor = z.Nests[(int)(NextFx01() * z.Nests.Count) % z.Nests.Count];
            Vector3 refPos = anchor != null ? anchor.GlobalPosition().AsVector3() : z.CenterGlobal;
            float scale = z.Stage >= BattleStage.Assault ? 0.95f + NextFx01() * 0.4f : 0.75f + NextFx01() * 0.3f;
            battleFx.EmitExplosion(PickApproachGlobal(z, refPos, side, 18f, 75f, originShift), scale);
        }

        if (now >= z.NextTacticalSmokeAt)
        {
            z.NextTacticalSmokeAt = now + 1.5f;
            GameManager.GetLocalAircraft(out Aircraft localAc);
            bool friendlyDef = localAc == null || z.Owner == localAc.NetworkHQ;
            Color defSmoke = friendlyDef ? new Color(0.16f, 0.90f, 0.42f, 1f) : new Color(0.96f, 0.24f, 0.14f, 1f);
            Color attSmoke = friendlyDef ? new Color(0.96f, 0.24f, 0.14f, 1f) : new Color(0.16f, 0.90f, 0.42f, 1f);
            if (z.Nests[0] != null)
            {
                Vector3 defPos = z.Nests[0].GlobalPosition().AsVector3();
                battleFx.EmitTacticalSmoke(defPos, defSmoke);
                battleFx.EmitTacticalSmoke(PickApproachGlobal(z, defPos, side, 50f, 115f, originShift), attSmoke);
            }
        }

        Light sun = RenderSettings.sun;
        if (sun != null && sun.transform.forward.y > 0f && now >= z.NextFlareAt)
        {
            z.NextFlareAt = now + 16f + NextFx01() * 10f;
            battleFx.EmitParaFlare(z.CenterGlobal + Vector3.up * 195f + z.AttackDir * 55f + side * ((NextFx01() - 0.5f) * 180f));
        }
    }

    private void SyncSmokeColumns(Vector3 camGlobal, float zoom, Vector3 originShift)
    {
        smokeAnchors.Clear(); smokeStages.Clear(); smokeKeys.Clear();
        float maxRangeSq = UrbanFxPlan.FxRange * zoom; maxRangeSq *= maxRangeSq;
        for (int zi = 0; zi < activeZones.Count && smokeAnchors.Count < SmokeColumns.MaxColumns; zi++)
        {
            ZoneState z = activeZones[zi];
            if (HorizontalDistSq(z.CenterGlobal, camGlobal) > maxRangeSq) continue;
            int plumes = UrbanFxPlan.BattleSmokePlumes(z.Stage, z.Tier), added = 0;
            for (int n = 0; n < z.Nests.Count && smokeAnchors.Count < SmokeColumns.MaxColumns; n++)
            {
                Building nest = z.Nests[n];
                if (nest == null || nest.disabled) continue;
                int stage = nest.TryGetComponent(out OccupiedBuildingMarking mark) ? mark.Stage : 0;
                if (stage >= 1 || added < plumes)
                {
                    smokeAnchors.Add(nest.GlobalPosition().AsVector3());
                    smokeStages.Add(Mathf.Max(stage, z.Stage >= BattleStage.Assault ? 2 : 1));
                    smokeKeys.Add(nest.GetInstanceID());
                    added++;
                }
            }
        }
        smokeColumns.SyncPositions(smokeAnchors, smokeStages, smokeKeys, originShift);
    }

    private void SyncAudio(Vector3 camGlobal, Vector3 originShift)
    {
        bool audioOn = urban != null && urban.WarzoneAudio.Value;
        ZoneState z0 = activeZones.Count > 0 ? activeZones[0] : null;
        ZoneState z1 = activeZones.Count > 1 ? activeZones[1] : null;
        firefightAudio.Sync(audioOn, camGlobal, originShift,
            z0 != null ? z0.CenterGlobal : Vector3.zero, z0 != null ? z0.Heat : 0f, z0 != null ? z0.Stage : BattleStage.Quiet, z0 != null,
            z1 != null ? z1.CenterGlobal : Vector3.zero, z1 != null ? z1.Heat : 0f, z1 != null ? z1.Stage : BattleStage.Quiet, z1 != null);
    }

    public void OnBlast(GlobalPosition position, float radius)
    {
        if (!wasActive || urban == null) return;
        Vector3 g = position.AsVector3();
        float now = Time.unscaledTime, reach = SuppressionMath.ReachFromVisualRadius(radius), strength = SuppressionMath.StrengthFromVisualRadius(radius), reachSq = reach * reach;
        GameManager.GetLocalAircraft(out Aircraft localAc);
        FactionHQ viewerHq = localAc != null ? localAc.NetworkHQ : null;
        Vector3 localPos = localAc != null ? localAc.GlobalPosition().AsVector3() : Vector3.zero;
        bool nearNest = false;

        for (int i = 0; i < activeZones.Count; i++)
        {
            ZoneState z = activeZones[i];
            if (HorizontalDistSq(z.CenterGlobal, g) <= 1500f * 1500f) z.LastBlastAt = now;
            for (int n = 0; n < z.Nests.Count; n++)
            {
                Building nest = z.Nests[n];
                if (nest == null || nest.disabled) continue;
                Vector3 ng = nest.GlobalPosition().AsVector3();
                float dSq = (ng - g).sqrMagnitude;
                if (dSq <= 250f * 250f) nearNest = true;
                if (dSq >= reachSq) continue;
                float impulse = SuppressionMath.Impulse(Mathf.Sqrt(dSq), reach, strength);
                if (impulse <= 0f) continue;

                int id = nest.GetInstanceID();
                float prev = z.LocalSup.TryGetValue(id, out var cur) ? cur.Val : 0f;
                float next = SuppressionMath.Add(prev, impulse);
                z.LocalSup[id] = (next, now);
                if (!SuppressionMath.IsPinned(prev) && SuppressionMath.IsPinned(next) && viewerHq != null && nest.NetworkHQ != null &&
                    nest.NetworkHQ != viewerHq && localAc != null && HorizontalDistSq(ng, localPos) <= 4000f * 4000f && now >= nextPinnedNoticeAt)
                {
                    nextPinnedNoticeAt = now + 15f;
                    if (HudBus.Bound) HudBus.Notice("urban.pinned", HudTone.Info, z.Name + " NEST PINNED", "ASSAULT WINDOW");
                }
            }
        }
        if (nearNest) battleFx.EmitDustBurst(g, 4);
    }

    private void MaybeNotifyFirefight(ZoneState z, float now)
    {
        if (now < z.NextHudNoticeAt || !GameManager.GetLocalAircraft(out Aircraft localAc) || localAc == null || localAc.NetworkHQ == null) return;
        if (HorizontalDistSq(z.CenterGlobal, localAc.GlobalPosition().AsVector3()) > 6000f * 6000f) return;
        z.NextHudNoticeAt = now + 120f;
        if (HudBus.Bound) HudBus.Notice("urban.battle", HudTone.Info, z.Name + " STREET FIGHTING",
            z.Owner == localAc.NetworkHQ ? "FRIENDLY TROOPS ENGAGED" : "ENEMY GARRISON ENGAGED");
    }

    private Vector3 PickApproachGlobal(ZoneState z, Vector3 refGlobal, Vector3 side, float minDist, float maxDist, Vector3 originShift)
    {
        if (z.HasNearestArmor && NextFx01() < 0.55f)
            return z.NearestArmorGlobal + side * ((NextFx01() - 0.5f) * 28f) + Vector3.up * 1.4f;
        float dist = minDist + NextFx01() * (maxDist - minDist);
        Vector3 candidate = refGlobal + z.AttackDir * dist + side * ((NextFx01() - 0.5f) * dist * 0.9f);
        if (Physics.Raycast(candidate + originShift + Vector3.up * 80f, Vector3.down, out RaycastHit hit, 180f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            candidate.y = Mathf.Max(hit.point.y - originShift.y, refGlobal.y - 20f) + 1.2f;
        else
            candidate.y = refGlobal.y + 1.2f;
        return candidate;
    }

    private void DecaySuppression(ZoneState z, float now)
    {
        if (z.LocalSup.Count == 0) return;
        keyScratch.Clear();
        foreach (int k in z.LocalSup.Keys) keyScratch.Add(k);
        for (int i = 0; i < keyScratch.Count; i++)
        {
            int id = keyScratch[i];
            var cur = z.LocalSup[id];
            float next = SuppressionMath.Decay(cur.Val, now - cur.HitAt, HeatTickInterval);
            if (next <= 0f) z.LocalSup.Remove(id);
            else z.LocalSup[id] = (next, cur.HitAt);
        }
        keyScratch.Clear();
    }

    private static float GetNestSuppression(ZoneState z, Building nest)
    {
        if (nest == null) return 0f;
        if (GameAccess.IsServer() && ZoneGarrisonManager.SuppressionActive) return StrikeSuppression.Get(nest);
        return z.LocalSup.TryGetValue(nest.GetInstanceID(), out var v) ? v.Val : 0f;
    }

    private static float HorizontalDistSq(Vector3 a, Vector3 b) { float dx = a.x - b.x, dz = a.z - b.z; return dx * dx + dz * dz; }

    private float NextFx01() { fxRng ^= fxRng << 13; fxRng ^= fxRng >> 17; fxRng ^= fxRng << 5; return (fxRng & 0x00FFFFFFu) / 16777216f; }
}
