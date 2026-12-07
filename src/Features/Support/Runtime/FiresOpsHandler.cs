using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Presentation.Visuals;

namespace BoscaliSummer.Features.Support.Runtime;

internal sealed class FiresOpsHandler : IOpsFamilyHandler
{
    internal const string BarragePrefix = "BS_FIRES:BARRAGE:";
    internal const string RodPrefix = "BS_FIRES:ROD:";
    internal const string SmokeEmpPrefix = "BS_FIRES:SMOKEEMP:";

    private const int BarrageRounds = 8, MaxDetectEntries = 128;
    private const float BarrageIntervalS = 1.1f, BarrageAltM = 2800f, BarrageSpeed = 680f;
    private const float RodAltM = 8500f, RodSpeed = 1700f;
    private const float SmokeAltM = 3200f, SmokeSpeed = 1100f, SmokeAirburstM = 450f;
    private const float SmokeDetectDelayS = 5.0f, SmokeVisualCapM = 550f;

    private static readonly string[] ArtilleryKeys =
        { "HLT Mobile Artillery", "MSV MLRS", "FRCV-SPG", "MSV Ballistic Missile Launcher", "CRV-L Serval Mortar" };
    private static readonly string[] PreferredWords = { "heavy", "penetrator", "ballistic", "rocket" };

    internal static FiresOpsHandler Active { get; private set; }

    private sealed class ActiveBarrage
    {
        public int SiteId;
        public FactionHQ OwnerHq;
        public readonly GlobalPosition[] Targets = new GlobalPosition[BarrageRounds];
        public int FiredCount;
        public float NextRoundAt;
    }

    private struct SmokeZoneEntry
    {
        public int SiteId;
        public byte EmitterSide;
        public float X, Z, RadiusSq, UntilGameTime;
    }

    private readonly List<ActiveBarrage> salvos = new List<ActiveBarrage>(4);
    private readonly List<(int SiteId, Missile Missile)> activeMissiles = new List<(int, Missile)>(24);
    private readonly List<SmokeZoneEntry> smokeZones = new List<SmokeZoneEntry>(4);
    private readonly Dictionary<long, float> detectDelays = new Dictionary<long, float>(64);
    private readonly List<long> detectPruneKeys = new List<long>(32);

    private OpsService ops;
    private Encyclopedia cachedEncyclopedia;
    private VehicleDefinition artilleryDef;
    private MissileDefinition ballisticDef;
    private float nextDetectPruneAt;

    public WarOpsFamily Family => WarOpsFamily.Fires;
    internal int BlockedSensorDetections { get; private set; }
    internal int DispatchedMissiles { get; private set; }
    internal int ActiveSalvoCount => salvos.Count;
    internal int ActiveSmokeCount => smokeZones.Count;

    public void Initialize(OpsService opsService)
    {
        ops = opsService;
        Active = this;
        if (ops != null) ops.RegisterSiteFactory(WarOpsSiteKind.Artillery, SpawnArtillerySite);
    }

    public void Reset()
    {
        DestroyTrackedMissiles(0);
        salvos.Clear(); activeMissiles.Clear(); smokeZones.Clear();
        detectDelays.Clear(); detectPruneKeys.Clear();
        cachedEncyclopedia = null; artilleryDef = null; ballisticDef = null;
        nextDetectPruneAt = 0f; BlockedSensorDetections = 0; DispatchedMissiles = 0;
        FiresVisuals.Reset();
    }

    public void Tick(float dt, float now)
    {
        if (ops == null || !GameAccess.IsServer() || !WarState.Available) return;
        EnsureDefs();
        EnsureAllFactionsHaveBattery();
        TickSalvos(now);
        float gt = WarState.GameTime;
        for (int i = smokeZones.Count - 1; i >= 0; i--)
            if (gt >= smokeZones[i].UntilGameTime) smokeZones.RemoveAt(i);
        for (int i = activeMissiles.Count - 1; i >= 0; i--)
            if (activeMissiles[i].Missile == null || activeMissiles[i].Missile.disabled) activeMissiles.RemoveAt(i);
    }

    public void OnSiteDestroyed(int siteId)
    {
        for (int i = salvos.Count - 1; i >= 0; i--) if (salvos[i].SiteId == siteId) salvos.RemoveAt(i);
        for (int i = smokeZones.Count - 1; i >= 0; i--) if (smokeZones[i].SiteId == siteId) smokeZones.RemoveAt(i);
        DestroyTrackedMissiles(siteId);
    }

    public bool TryExecute(OpsActionContext ctx, out string causalSentence)
    {
        causalSentence = string.Empty;
        if (ops == null || ctx.Site == null || !ctx.Site.Alive) return false;
        EnsureDefs();
        return ctx.Def.ActionId switch
        {
            WarOpsActionId.Barrage => ExecuteBarrage(ctx, out causalSentence),
            WarOpsActionId.PrecisionStrike => ExecutePrecisionStrike(ctx, out causalSentence),
            WarOpsActionId.SmokeEmp => ExecuteSmokeEmp(ctx, out causalSentence),
            _ => false,
        };
    }

    internal bool EvaluateSensorDegradation(TargetDetector detector, Unit target)
    {
        if (target == null || !IsInEnemySmoke(detector, target, out Unit attached)) return true;
        GlobalPosition detPos = attached.GlobalPosition(), tgtPos = target.GlobalPosition();
        if (!(detector is Radar))
        {
            float dx = detPos.x - tgtPos.x, dy = detPos.y - tgtPos.y, dz = detPos.z - tgtPos.z;
            if (dx * dx + dy * dy + dz * dz > SmokeVisualCapM * SmokeVisualCapM) { BlockedSensorDetections++; return false; }
        }
        float now = Time.unscaledTime;
        if (now >= nextDetectPruneAt) { nextDetectPruneAt = now + 10f; PruneDetectDelays(now); }
        long pairKey = ((long)(uint)detector.GetInstanceID() << 32) | (uint)target.GetInstanceID();
        if (detectDelays.TryGetValue(pairKey, out float allowedAt) && now < allowedAt) { BlockedSensorDetections++; return false; }
        if (detectDelays.Count >= MaxDetectEntries && !detectDelays.ContainsKey(pairKey)) PruneDetectDelays(now);
        if (detectDelays.Count < MaxDetectEntries || detectDelays.ContainsKey(pairKey)) detectDelays[pairKey] = now + SmokeDetectDelayS;
        return true;
    }

    internal float GetEffectiveRadarRange(Radar radar, float baseRange) =>
        baseRange > 0f && IsInEnemySmoke(radar, null, out _) ? baseRange * 0.45f : baseRange;

    private bool IsInEnemySmoke(TargetDetector detector, Unit target, out Unit attached)
    {
        attached = null;
        if (smokeZones.Count == 0 || detector == null || ops == null || !ops.IsEnabled) return false;
        attached = detector.GetAttachedUnit();
        if (attached == null || attached.NetworkHQ == null) return false;
        byte side = ops.SideOf(attached.NetworkHQ);
        if (side == 0) return false;
        GlobalPosition detPos = attached.GlobalPosition(), tgtPos = target != null ? target.GlobalPosition() : detPos;
        float gt = WarState.GameTime;
        for (int i = 0; i < smokeZones.Count; i++)
        {
            SmokeZoneEntry z = smokeZones[i];
            if (gt < z.UntilGameTime && z.EmitterSide != side &&
                (InRadiusSq(detPos.x, detPos.z, z.X, z.Z, z.RadiusSq) || (target != null && InRadiusSq(tgtPos.x, tgtPos.z, z.X, z.Z, z.RadiusSq))))
                return true;
        }
        return false;
    }

    internal static float ParseSmokeRadius(string uniqueName)
    {
        if (string.IsNullOrEmpty(uniqueName)) return 6000f;
        int colon = uniqueName.LastIndexOf(':');
        return colon >= 0 && colon + 1 < uniqueName.Length && float.TryParse(uniqueName.AsSpan(colon + 1), out float r)
            ? Mathf.Clamp(r, 2000f, 15000f) : 6000f;
    }

    private bool ExecuteBarrage(in OpsActionContext ctx, out string causalSentence)
    {
        OpsService.ApplyDefaultZoneEffect(ctx);
        ApplyRegimentEffectInZone(ctx, "readiness", WarEffectOp.Multiply, 0.55f, "barrage_suppress");
        var salvo = new ActiveBarrage { SiteId = ctx.Site.Id, OwnerHq = ctx.OwnerHq, NextRoundAt = ctx.Now };
        PopulateBarrageTargets(ctx, salvo.Targets);
        salvos.Add(salvo);
        FireBarrageRound(salvo, ctx.SiteUnit);
        salvo.FiredCount = 1;
        salvo.NextRoundAt = ctx.Now + BarrageIntervalS;
        causalSentence = $"Artillery barrage hitting {ctx.TargetName} ({BarrageRounds} rounds, {(int)MathF.Round(ctx.Def.DurationS)}s)";
        return true;
    }

    private bool ExecutePrecisionStrike(in OpsActionContext ctx, out string causalSentence)
    {
        OpsService.ApplyDefaultZoneEffect(ctx);
        ResolvePrecisionTarget(ctx, out Unit targetUnit, out GlobalPosition impactGlobal, out string targetDesc);
        Vector3 impactLocal = impactGlobal.ToLocalPosition();
        if (ctx.SiteUnit != null && !ctx.SiteUnit.disabled)
            FiresVisuals.TriggerBatteryFire(ctx.SiteUnit.transform.position, impactLocal);
        SpawnGuidedMissile(ctx.Site.Id, ctx.OwnerHq, impactLocal + Vector3.up * RodAltM, Vector3.down * RodSpeed,
            targetUnit, impactGlobal, RodPrefix + ctx.Site.Id, false, 0f, 20f);
        causalSentence = $"Kinetic precision strike inbound on {targetDesc} in {ctx.TargetName}";
        return true;
    }

    private bool ExecuteSmokeEmp(in OpsActionContext ctx, out string causalSentence)
    {
        OpsService.ApplyDefaultZoneEffect(ctx);
        ApplyRegimentEffectInZone(ctx, "readiness", WarEffectOp.Freeze, 0f, "smoke_emp");
        float radius = Mathf.Clamp(ctx.TargetRadiusM, 3500f, 10000f);
        smokeZones.Add(new SmokeZoneEntry
        {
            SiteId = ctx.Site.Id, EmitterSide = ctx.Side, X = ctx.TargetX, Z = ctx.TargetZ,
            RadiusSq = radius * radius, UntilGameTime = ctx.GameTime + ctx.Def.DurationS,
        });
        Vector3 ground = SnapTerrainLocal(ctx.TargetX, ctx.TargetZ);
        if (ctx.SiteUnit != null && !ctx.SiteUnit.disabled)
            FiresVisuals.TriggerBatteryFire(ctx.SiteUnit.transform.position, ground);
        SpawnGuidedMissile(ctx.Site.Id, ctx.OwnerHq, ground + Vector3.up * SmokeAltM, Vector3.down * SmokeSpeed,
            null, ground.ToGlobalPosition(), SmokeEmpPrefix + ctx.Site.Id + ":" + Mathf.RoundToInt(radius), true, ground.y + SmokeAirburstM, 12f);
        causalSentence = $"Smoke/EMP screen deployed over {ctx.TargetName} ({(int)MathF.Round(ctx.Def.DurationS)}s)";
        return true;
    }

    private void TickSalvos(float now)
    {
        for (int i = salvos.Count - 1; i >= 0; i--)
        {
            ActiveBarrage salvo = salvos[i];
            if (!ops.TryGetSite(salvo.SiteId, out OpsSiteRecord site, out Unit unit) || !site.Alive || unit == null || unit.disabled || salvo.FiredCount >= BarrageRounds)
            { salvos.RemoveAt(i); continue; }
            if (now < salvo.NextRoundAt) continue;
            FireBarrageRound(salvo, unit);
            salvo.FiredCount++;
            salvo.NextRoundAt = now + BarrageIntervalS;
            if (salvo.FiredCount >= BarrageRounds) salvos.RemoveAt(i);
        }
    }

    private void FireBarrageRound(ActiveBarrage salvo, Unit batteryUnit)
    {
        int idx = salvo.FiredCount;
        if ((uint)idx >= (uint)salvo.Targets.Length) return;
        GlobalPosition targetGlobal = salvo.Targets[idx];
        Vector3 targetLocal = targetGlobal.ToLocalPosition();
        Vector3 batteryLocal = batteryUnit != null && !batteryUnit.disabled ? batteryUnit.transform.position : targetLocal - Vector3.forward * 1000f;
        if (batteryUnit != null && !batteryUnit.disabled) FiresVisuals.TriggerBatteryFire(batteryLocal, targetLocal);
        Vector3 az = targetLocal - batteryLocal; az.y = 0f;
        az = az.sqrMagnitude > 1f ? az.normalized : Vector3.forward;
        Vector3 releaseLocal = targetLocal - az * 900f + Vector3.up * BarrageAltM;
        Vector3 diveDir = (targetLocal - releaseLocal).normalized;
        SpawnGuidedMissile(salvo.SiteId, salvo.OwnerHq, releaseLocal, diveDir * BarrageSpeed,
            null, targetGlobal, BarragePrefix + salvo.SiteId + ":" + idx, false, 0f, 16f);
    }

    private void SpawnGuidedMissile(
        int siteId, FactionHQ ownerHq, Vector3 releaseLocal, Vector3 velocity,
        Unit targetUnit, GlobalPosition impactGlobal, string uniqueName, bool isAirburst, float burstYLocal, float maxLifeS)
    {
        if (Spawner.i == null || ballisticDef == null || ballisticDef.unitPrefab == null) return;
        Quaternion rot = velocity.sqrMagnitude > 0.1f ? Quaternion.LookRotation(velocity.normalized) : Quaternion.LookRotation(Vector3.down);
        Missile m = Spawner.i.SpawnSavedMissile(
            ballisticDef.unitPrefab, releaseLocal.ToGlobalPosition(), rot, ownerHq, string.Empty, string.Empty, velocity, uniqueName);
        if (m == null) return;
        if (targetUnit != null && !targetUnit.disabled) m.SetTarget(targetUnit);
        if (m.seeker is InertialSeekerShell iss) { iss.useDatalink = false; iss.useLaser = false; iss.knownPos = impactGlobal; if (targetUnit != null) iss.targetUnit = targetUnit; }
        else if (m.seeker is BallisticMissileGuidance bmg) { bmg.knownPos = impactGlobal; if (targetUnit != null) bmg.targetUnit = targetUnit; }
        m.SetAimpoint(impactGlobal, Vector3.zero); m.Arm();
        m.gameObject.AddComponent<FiresGuidedRound>().Configure(targetUnit, impactGlobal, isAirburst, burstYLocal, maxLifeS);
        activeMissiles.Add((siteId, m));
        DispatchedMissiles++;
    }

    private void PopulateBarrageTargets(in OpsActionContext ctx, GlobalPosition[] results)
    {
        int found = 0;
        List<Unit> all = UnitRegistry.allUnits;
        float rSq = ctx.TargetRadiusM * ctx.TargetRadiusM;
        if (all != null)
            for (int i = 0; i < all.Count && found < results.Length; i++)
            {
                Unit u = all[i];
                if (u == null || u.disabled || u is Aircraft || u is Missile || u.NetworkHQ == null || ops.SideOf(u.NetworkHQ) == ctx.Side) continue;
                GlobalPosition gp = u.GlobalPosition();
                if (!InRadiusSq(gp.x, gp.z, ctx.TargetX, ctx.TargetZ, rSq)) continue;
                Vector2 jitter = UnityEngine.Random.insideUnitCircle * 38f;
                results[found++] = SnapTerrainLocal(gp.x + jitter.x, gp.z + jitter.y).ToGlobalPosition();
            }
        float spread = Mathf.Min(280f, ctx.TargetRadiusM * 0.25f);
        while (found < results.Length) { Vector2 off = UnityEngine.Random.insideUnitCircle * spread; results[found++] = SnapTerrainLocal(ctx.TargetX + off.x, ctx.TargetZ + off.y).ToGlobalPosition(); }
    }

    private void ResolvePrecisionTarget(in OpsActionContext ctx, out Unit targetUnit, out GlobalPosition impactGlobal, out string targetDesc)
    {
        targetUnit = null; targetDesc = "fortified position";
        if (ctx.UnitId > 0 && UnitRegistry.TryGetUnit(new PersistentID { Id = (uint)ctx.UnitId }, out Unit marked) &&
            marked != null && !marked.disabled && (marked.NetworkHQ == null || ops.SideOf(marked.NetworkHQ) != ctx.Side))
        {
            targetUnit = marked; impactGlobal = marked.GlobalPosition();
            targetDesc = string.IsNullOrEmpty(marked.unitName) ? "marked target" : marked.unitName;
            return;
        }

        IReadOnlyList<OpsSiteRecord> sites = ops.DomainSites;
        float bestDistSq = float.MaxValue;
        OpsSiteRecord bestSite = null;
        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord s = sites[i];
            if (s == null || !s.Alive || s.Side == ctx.Side || s.Side == 0) continue;
            float dx = s.X - ctx.TargetX, dz = s.Z - ctx.TargetZ, d2 = dx * dx + dz * dz;
            if ((s.ZoneId == ctx.ZoneId || d2 <= 36000000f) && d2 < bestDistSq) { bestDistSq = d2; bestSite = s; }
        }
        if (bestSite != null && ops.TryGetSiteUnit(bestSite.Id, out Unit siteUnit) && !siteUnit.disabled)
        {
            targetUnit = siteUnit; impactGlobal = siteUnit.GlobalPosition();
            targetDesc = OpsDefinitions.SiteLabel(bestSite.Kind);
            return;
        }

        List<Unit> all = UnitRegistry.allUnits;
        float bestScore = -1f, rSq = ctx.TargetRadiusM * ctx.TargetRadiusM;
        if (all != null)
            for (int i = 0; i < all.Count; i++)
            {
                Unit u = all[i];
                if (u == null || u.disabled || u is Aircraft || u is Missile || u.NetworkHQ == null || ops.SideOf(u.NetworkHQ) == ctx.Side) continue;
                GlobalPosition gp = u.GlobalPosition();
                if (!InRadiusSq(gp.x, gp.z, ctx.TargetX, ctx.TargetZ, rSq)) continue;
                float score = 10f + (u.radar != null ? 40f : 0f);
                if (u is Building b && b.definition is BuildingDefinition bd && (bd.buildingType == BuildingType.DEF || bd.buildingType == BuildingType.FAC)) score += 35f;
                else if (u is GroundVehicle gv && gv.definition is VehicleDefinition vd &&
                    (vd.vehicleType == VehicleType.R_SAM || vd.vehicleType == VehicleType.IR_SAM || vd.vehicleType == VehicleType.RDR || vd.vehicleType == VehicleType.ART)) score += 30f;
                if (score > bestScore) { bestScore = score; targetUnit = u; targetDesc = string.IsNullOrEmpty(u.unitName) ? "enemy asset" : u.unitName; }
            }
        impactGlobal = targetUnit != null ? targetUnit.GlobalPosition() : SnapTerrainLocal(ctx.TargetX, ctx.TargetZ).ToGlobalPosition();
    }

    private static void ApplyRegimentEffectInZone(in OpsActionContext ctx, string stat, WarEffectOp op, float factor, string label)
    {
        IReadOnlyList<WarRegimentView> regs = WarState.Snapshot.Regiments;
        float until = ctx.GameTime + ctx.Def.DurationS;
        for (int i = 0; i < regs.Count; i++)
        {
            WarRegimentView r = regs[i];
            if (r.Side != ctx.Side && r.Side != 0 && r.ZoneId == ctx.ZoneId)
                WarState.AddOrUpdateEffect(new WarEffectSpec { SourceId = ctx.SourceId, TargetKind = WarEffectTargetKind.Regiment, TargetId = r.Id, Stat = stat, Op = op, Factor = factor, UntilGameTime = until, Label = label });
        }
    }

    private void EnsureAllFactionsHaveBattery()
    {
        if (artilleryDef == null || Spawner.i == null) return;
        var hqs = FactionRegistry.GetAllHQs(); if (hqs == null) return;
        foreach (FactionHQ hq in hqs)
        {
            if (hq == null) continue;
            byte side = ops.SideOf(hq);
            if (side != 0 && !ops.HasSiteOfKind(side, WarOpsSiteKind.Artillery) && !ops.IsReplenishPending(side, WarOpsSiteKind.Artillery)) SpawnArtillerySite(side, 0);
        }
    }

    private bool SpawnArtillerySite(byte side, int preferredZoneId)
    {
        EnsureDefs();
        if (ops == null || artilleryDef == null || artilleryDef.unitPrefab == null || Spawner.i == null) return false;
        FactionHQ hq = ops.FindHqForSide(side); if (hq == null) return false;
        WarZoneView zone = default;
        bool haveZone = preferredZoneId > 0 && WarState.TryGetZone(preferredZoneId, out zone) && zone.Owner == side;
        if (!haveZone) haveZone = OpsService.TryPickFrontSpawnZone(WarState.Snapshot, side, out zone);
        if (!haveZone || !OpsService.TryFindSpawnSpot(zone.X, zone.Z, out GlobalPosition pos, 160f, 140f)) return false;

        GroundVehicle unit = Spawner.i.SpawnVehicle(artilleryDef.unitPrefab, pos, Quaternion.identity, Vector3.zero, hq, "BS_OPS_ARTY_" + side + "_" + zone.Id, 1f, true, null);
        if (unit == null) return false;
        unit.SetHoldPosition(true);
        OpsSiteRecord rec = ops.RegisterSite(side, WarOpsSiteKind.Artillery, zone.Id, unit, pos.x, pos.z, tracksUnit: true);
        ops.Logger?.LogInfo($"[Support.Fires] Spawned side-{side} artillery battery #{rec.Id} near {zone.Name}");
        return true;
    }

    private void EnsureDefs()
    {
        Encyclopedia enc = Encyclopedia.i; if (enc == null || ReferenceEquals(enc, cachedEncyclopedia)) return;
        cachedEncyclopedia = enc;
        artilleryDef = OpsService.FindVehicleDef(ArtilleryKeys, VehicleType.ART, VehicleType.MBT);
        ballisticDef = ResolveBallisticDef(enc);
    }

    private static MissileDefinition ResolveBallisticDef(Encyclopedia enc)
    {
        if (enc == null || enc.missiles == null) return null;
        MissileDefinition preferred = null, fallback = null, anyNonNuke = null;
        for (int i = 0; i < enc.missiles.Count; i++)
        {
            MissileDefinition def = enc.missiles[i];
            if (def == null || def.unitPrefab == null) continue;
            string key = def.jsonKey ?? string.Empty;
            if (key.StartsWith("VG_", StringComparison.Ordinal)) continue;
            Missile m = def.unitPrefab.GetComponent<Missile>();
            if (m == null || m.GetYield() > 200f) continue;
            if (anyNonNuke == null) anyNonNuke = def;
            if (!BallisticShell.Is(def)) continue;
            if (fallback == null) fallback = def;
            if (def.unitPrefab.GetComponentInChildren<BallisticMissileGuidance>(true) != null) preferred = def;
            for (int w = 0; w < PreferredWords.Length; w++) if (key.Contains(PreferredWords[w], StringComparison.OrdinalIgnoreCase)) preferred = def;
        }
        return preferred != null ? preferred : (fallback != null ? fallback : anyNonNuke);
    }

    private void DestroyTrackedMissiles(int siteIdFilter)
    {
        Spawner spawner = Spawner.i;
        for (int i = activeMissiles.Count - 1; i >= 0; i--)
        {
            if (siteIdFilter != 0 && activeMissiles[i].SiteId != siteIdFilter) continue;
            Missile m = activeMissiles[i].Missile; activeMissiles.RemoveAt(i);
            if (m == null || m.disabled) continue;
            try { m.Networkdisabled = true; m.gameObject.SetActive(false); if (spawner != null && spawner.IsServer && spawner.ServerObjectManager != null) spawner.ServerObjectManager.Destroy(m.gameObject); }
            catch (Exception ex) { ModLog.WarnOnce("Support.Fires.CancelMissile", ex); }
        }
    }

    private void PruneDetectDelays(float now) { detectPruneKeys.Clear(); foreach (KeyValuePair<long, float> kvp in detectDelays) if (now >= kvp.Value) detectPruneKeys.Add(kvp.Key); for (int i = 0; i < detectPruneKeys.Count; i++) detectDelays.Remove(detectPruneKeys[i]); }
    private static Vector3 SnapTerrainLocal(float x, float z) => PathfindingAgent.RaycastTerrain(new GlobalPosition(x, 0f, z), out RaycastHit hit) ? hit.point : new GlobalPosition(x, Datum.LocalSeaY, z).ToLocalPosition();
    private static bool InRadiusSq(float x, float z, float cx, float cz, float rSq) { float dx = x - cx, dz = z - cz; return dx * dx + dz * dz <= rSq; }
}

[DefaultExecutionOrder(250)]
internal sealed class FiresGuidedRound : MonoBehaviour
{
    private Missile missile;
    private Unit targetUnit;
    private GlobalPosition fallbackTarget;
    private float expireAt, burstYLocal;
    private bool isAirburst;

    public void Configure(Unit target, GlobalPosition impact, bool isAirburst, float burstYLocal, float maxLifeS)
    {
        missile = GetComponent<Missile>(); targetUnit = target; fallbackTarget = impact;
        this.isAirburst = isAirburst; this.burstYLocal = burstYLocal; expireAt = Time.time + maxLifeS;
    }

    private void FixedUpdate()
    {
        if (missile == null || missile.disabled || !GameAccess.IsServer()) return;
        if (Time.time >= expireAt) { missile.Detonate(Vector3.down, false, false); return; }
        if (!missile.IsTangible() && missile.timeSinceSpawn > 0.25f) missile.SetTangible(true);
        GlobalPosition goal = targetUnit != null && !targetUnit.disabled ? targetUnit.GlobalPosition() : fallbackTarget;
        missile.SetAimpoint(goal, Vector3.zero);
        Rigidbody body = missile.rb;
        if (body == null) return;
        if (isAirburst && body.position.y <= burstYLocal) { missile.Detonate(Vector3.down, false, false); return; }
        Vector3 delta = goal.ToLocalPosition() - body.position;
        float spd = body.velocity.magnitude;
        if (delta.sqrMagnitude > 4f && spd > 10f)
        {
            Vector3 dir = delta.normalized;
            body.velocity = dir * spd;
            body.MoveRotation(Quaternion.LookRotation(dir));
        }
    }
}
