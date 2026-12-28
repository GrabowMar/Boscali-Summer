using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Visuals;

namespace BoscaliSummer.Features.Support.Runtime;

/// <summary>
/// Fires the FOB artillery missions BARRAGE, PRECISION and SMOKE/EMP from the battery on the host, picks what the shells go
/// for, and on every machine weakens sensors in enemy smoke.
/// </summary>
internal sealed class FiresOpsHandler : IOpsFamilyHandler
{
    internal const string BarragePrefix = "BS_FIRES:BARRAGE:";
    /// <summary>A charge laid by hand: a barrage round that no gun fired.</summary>
    internal const string ChargePrefix = BarragePrefix + "0:";
    internal const string RodPrefix = "BS_FIRES:ROD:";
    internal const string SmokeEmpPrefix = "BS_FIRES:SMOKEEMP:";

    internal const float MuzzleUpM = 25f;
    private const int BarrageRounds = 8, MaxDetectEntries = 128;
    private const float BarrageIntervalS = 1.1f, BarrageSpreadM = 38f, BarrageZoneM = 1200f, SmokeAirburstM = 450f;
    // Arc shape: apex height as a fraction of range.
    private const float ShellApex = 0.25f, RodApex = 0.35f;
    private const float SmokeDetectDelayS = 5.0f, SmokeVisualCapM = 550f;

    private static readonly string[] PreferredWords = { "heavy", "penetrator", "ballistic", "rocket" };

    internal static FiresOpsHandler Active { get; private set; }

    private sealed class ActiveBarrage
    {
        public int SiteId, Rounds, FiredCount;
        public FactionHQ OwnerHq;
        /// <summary>What the rounds go for in turn (see <see cref="BarrageTargets"/>).</summary>
        public Unit[] Targets;
        public float X, Z, SpreadM, NextRoundAt;
    }

    private struct SmokeZoneEntry
    {
        public byte EmitterSide;
        public float X, Z, RadiusSq, FromGameTime, UntilGameTime;
    }

    private readonly List<ActiveBarrage> salvos = new List<ActiveBarrage>(4);
    private readonly List<Unit> targetScratch = new List<Unit>(32);
    private readonly List<Missile> activeMissiles = new List<Missile>(24);
    private readonly List<SmokeZoneEntry> smokeZones = new List<SmokeZoneEntry>(4);
    private readonly Dictionary<long, float> detectDelays = new Dictionary<long, float>(64);
    private readonly List<long> detectPruneKeys = new List<long>(32);

    private OpsService ops;
    private Encyclopedia cachedEncyclopedia;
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
    }

    public void Reset()
    {
        DestroyTrackedMissiles();
        salvos.Clear(); activeMissiles.Clear(); smokeZones.Clear();
        detectDelays.Clear(); detectPruneKeys.Clear();
        cachedEncyclopedia = null; ballisticDef = null;
        nextDetectPruneAt = 0f; BlockedSensorDetections = 0; DispatchedMissiles = 0;
        FiresVisuals.Reset();
    }

    public void Tick(float dt, float now)
    {
        if (ops == null || !GameAccess.IsServer() || !WarState.Available) return;
        EnsureDefs();
        TickSalvos(Time.time); // the game clock: no rounds pile up while a solo game is paused
        float gt = WarState.GameTime;
        for (int i = smokeZones.Count - 1; i >= 0; i--)
            if (gt >= smokeZones[i].UntilGameTime) smokeZones.RemoveAt(i);
        for (int i = activeMissiles.Count - 1; i >= 0; i--)
            if (activeMissiles[i] == null || activeMissiles[i].disabled) activeMissiles.RemoveAt(i);
    }

    public void OnSiteDestroyed(int siteId)
    {
        // No more rounds from these guns; those in the air land, and a smoke screen stands its time.
        for (int i = salvos.Count - 1; i >= 0; i--) if (salvos[i].SiteId == siteId) salvos.RemoveAt(i);
    }

    public bool TryExecute(OpsActionContext ctx, out string causalSentence)
    {
        causalSentence = string.Empty;
        if (ops == null || ctx.Site == null || !ctx.Site.Alive || ctx.SiteUnit == null || ctx.SiteUnit.disabled) return false;
        EnsureDefs();
        bool fired = ctx.Def.ActionId switch
        {
            WarOpsActionId.Barrage => ExecuteBarrage(ctx, out causalSentence),
            WarOpsActionId.PrecisionStrike => ExecutePrecisionStrike(ctx, out causalSentence),
            WarOpsActionId.SmokeEmp => ExecuteSmokeEmp(ctx, out causalSentence),
            _ => false,
        };
        // Counter-battery radar tracks the shells back to the guns.
        if (fired) OpsService.RevealToEnemies(ctx.OwnerHq, ctx.SiteUnit);
        return fired;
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

    // A joined player's own sensors (cockpit scope, turrets) run on their machine, so their game needs the screen too.
    internal void RememberScreen(FactionHQ emitter, GlobalPosition at, float radiusM, float seconds)
    {
        if (ops == null || GameAccess.IsServer()) return;
        float now = WarState.GameTime;
        smokeZones.RemoveAll(z => now >= z.UntilGameTime);
        smokeZones.Add(new SmokeZoneEntry
        {
            EmitterSide = ops.SideOf(emitter), X = at.x, Z = at.z, RadiusSq = radiusM * radiusM,
            FromGameTime = now, UntilGameTime = now + seconds,
        });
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
            if (gt >= z.FromGameTime && gt < z.UntilGameTime && z.EmitterSide != side &&
                (InRadiusSq(detPos.x, detPos.z, z.X, z.Z, z.RadiusSq) || (target != null && InRadiusSq(tgtPos.x, tgtPos.z, z.X, z.Z, z.RadiusSq))))
                return true;
        }
        return false;
    }

    /// <summary>What a smoke shell's name says about its screen: SmokeEmpPrefix, site, seconds, radius.</summary>
    internal static void ParseSmoke(string uniqueName, out float seconds, out float radiusM)
    {
        string[] parts = uniqueName.Split(':');
        seconds = parts.Length == 5 && int.TryParse(parts[3], out int s) ? Mathf.Clamp(s, 10, 300) : 30f;
        radiusM = parts.Length == 5 && int.TryParse(parts[4], out int r) ? Mathf.Clamp(r, 1500, 15000) : 5000f;
    }

    private bool ExecuteBarrage(in OpsActionContext ctx, out string causalSentence)
    {
        float flightS = TimeImpact(ctx);
        OpsService.ApplyDefaultZoneEffect(ctx, flightS);
        ApplyRegimentEffectInZone(ctx, "readiness", WarEffectOp.Multiply, 0.55f, "barrage_suppress", flightS);
        int rounds = ctx.Def.Mode == 1 ? BarrageRounds / 2 : BarrageRounds;
        var salvo = new ActiveBarrage
        {
            SiteId = ctx.Site.Id, OwnerHq = ctx.OwnerHq, Rounds = rounds, Targets = BarrageTargets(ctx, rounds),
            X = ctx.TargetX, Z = ctx.TargetZ, SpreadM = Mathf.Min(280f, ctx.TargetRadiusM * 0.25f),
        };
        salvos.Add(salvo);
        FireBarrageRound(salvo, ctx.SiteUnit);
        salvo.FiredCount = 1;
        salvo.NextRoundAt = Time.time + BarrageIntervalS;
        causalSentence = $"Shot, {rounds} rounds on {ctx.TargetName}. Splash in {(int)MathF.Round(flightS)}s";
        return true;
    }

    private bool ExecutePrecisionStrike(in OpsActionContext ctx, out string causalSentence)
    {
        float flightS = TimeImpact(ctx);
        OpsService.ApplyDefaultZoneEffect(ctx, flightS);
        Unit targetUnit = null;
        GlobalPosition impactGlobal;
        string targetDesc = "sector marker";
        if (ctx.Def.Mode == 1) impactGlobal = SnapTerrainLocal(ctx.TargetX, ctx.TargetZ).ToGlobalPosition();
        else ResolvePrecisionTarget(ctx, out targetUnit, out impactGlobal, out targetDesc);
        FireFromBattery(ctx.OwnerHq, ctx.SiteUnit, targetUnit, impactGlobal, RodPrefix + ctx.Site.Id, WarOpsActionId.PrecisionStrike, false, 0f, RodApex);
        ctx.Site.TargetUnit = targetUnit != null ? targetUnit.persistentID.Id : 0;
        ctx.Site.ActiveTargetX = impactGlobal.x; // the maps and the pilot's distance go by where it lands
        ctx.Site.ActiveTargetZ = impactGlobal.z;
        causalSentence = $"Shot, guided round on {targetDesc} near {ctx.TargetName}. Splash in {(int)MathF.Round(flightS)}s";
        return true;
    }

    private bool ExecuteSmokeEmp(in OpsActionContext ctx, out string causalSentence)
    {
        float flightS = TimeImpact(ctx);
        OpsService.ApplyDefaultZoneEffect(ctx, flightS);
        ApplyRegimentEffectInZone(ctx, "readiness", WarEffectOp.Freeze, 0f, "smoke_emp", flightS);
        float radius = ctx.Def.Mode == 1 ? Mathf.Clamp(ctx.TargetRadiusM, 1750f, 5000f) : Mathf.Clamp(ctx.TargetRadiusM, 3500f, 10000f);
        smokeZones.Add(new SmokeZoneEntry
        {
            EmitterSide = ctx.Side, X = ctx.TargetX, Z = ctx.TargetZ,
            RadiusSq = radius * radius, FromGameTime = ctx.GameTime + flightS, UntilGameTime = ctx.GameTime + flightS + ctx.Def.DurationS,
        });
        Vector3 ground = SnapTerrainLocal(ctx.TargetX, ctx.TargetZ);
        FireFromBattery(ctx.OwnerHq, ctx.SiteUnit, null, ground.ToGlobalPosition(),
            SmokeEmpPrefix + ctx.Site.Id + ":" + Mathf.RoundToInt(ctx.Def.DurationS) + ":" + Mathf.RoundToInt(radius), WarOpsActionId.SmokeEmp, true, ground.y + SmokeAirburstM, ShellApex);
        causalSentence = $"Shot, smoke/EMP on {ctx.TargetName}. Screen up in {(int)MathF.Round(flightS)}s";
        return true;
    }

    /// <summary>Marks when the first round lands: a mission's time on target counts from there, not from the shot.</summary>
    private static float TimeImpact(in OpsActionContext ctx)
    {
        GlobalPosition gun = ctx.SiteUnit.GlobalPosition();
        float dx = ctx.TargetX - gun.x, dz = ctx.TargetZ - gun.z;
        float flightS = OpsOrders.FlightSeconds(ctx.Def.ActionId, MathF.Sqrt(dx * dx + dz * dz));
        ctx.Site.EffectAt = ctx.GameTime + flightS;
        ctx.Site.ActiveUntilGameTime = MathF.Max(ctx.Site.ActiveUntilGameTime, ctx.Site.EffectAt + ctx.Def.DurationS);
        return flightS;
    }

    private void TickSalvos(float now)
    {
        for (int i = salvos.Count - 1; i >= 0; i--)
        {
            ActiveBarrage salvo = salvos[i];
            if (!ops.TryGetSite(salvo.SiteId, out OpsSiteRecord site, out Unit unit) || !site.Alive || unit == null || unit.disabled || salvo.FiredCount >= salvo.Rounds)
            { salvos.RemoveAt(i); continue; }
            if (now < salvo.NextRoundAt) continue;
            FireBarrageRound(salvo, unit);
            salvo.FiredCount++;
            salvo.NextRoundAt += BarrageIntervalS; // from the last due time: the tick is about as long as the interval
            if (salvo.FiredCount >= salvo.Rounds) salvos.RemoveAt(i);
        }
    }

    private void FireBarrageRound(ActiveBarrage salvo, Unit batteryUnit)
    {
        if (batteryUnit == null) return;
        float x = salvo.X, z = salvo.Z, spread = salvo.SpreadM;
        for (int i = 0; i < salvo.Targets.Length; i++)
        {
            Unit target = salvo.Targets[(salvo.FiredCount + i) % salvo.Targets.Length];
            if (target == null || target.disabled) continue;
            // Lead a moving target by the shell's time of flight.
            GlobalPosition at = target.GlobalPosition();
            Vector3 lead = target.rb != null ? target.rb.linearVelocity * OpsOrders.FlightSeconds(WarOpsActionId.Barrage, FastMath.Distance(batteryUnit.GlobalPosition(), at)) : Vector3.zero;
            x = at.x + lead.x;
            z = at.z + lead.z;
            spread = BarrageSpreadM;
            break;
        }
        Vector2 off = UnityEngine.Random.insideUnitCircle * spread;
        FireFromBattery(salvo.OwnerHq, batteryUnit, null, SnapTerrainLocal(x + off.x, z + off.y).ToGlobalPosition(),
            BarragePrefix + salvo.SiteId + ":" + salvo.FiredCount, WarOpsActionId.Barrage, false, 0f, ShellApex);
    }

    /// <summary>A demolition charge: one shell's blast on the spot, seen by everyone and credited to whoever laid it.</summary>
    internal void DetonateCharge(Unit layer, FactionHQ hq, GlobalPosition at)
    {
        EnsureDefs();
        if (Spawner.i == null || ballisticDef == null || ballisticDef.unitPrefab == null) return;
        Missile m = Spawner.i.SpawnSavedMissile(ballisticDef.unitPrefab, at + Vector3.up * 2f, Quaternion.LookRotation(Vector3.down), hq,
            string.Empty, string.Empty, 1f, ChargePrefix + "0");
        if (m == null) return;
        SetOwner(m, layer);
        m.Arm();
        m.Detonate(Vector3.down, false, false);
    }

    /// <summary>Whoever fired it gets the credit for what a round hits; the spawner leaves it unowned.</summary>
    private static void SetOwner(Missile m, Unit owner)
    {
        if (owner == null) return;
        m.NetworkownerID = owner.persistentID;
        m.NetworkstartOffsetFromOwner = m.transform.position - owner.transform.position;
    }

    /// <summary>A real round leaves the battery muzzle and flies a ballistic arc to the impact point.</summary>
    private void FireFromBattery(
        FactionHQ ownerHq, Unit battery, Unit targetUnit, GlobalPosition impactGlobal,
        string uniqueName, WarOpsActionId action, bool isAirburst, float burstYLocal, float apexFraction)
    {
        if (battery == null || battery.disabled || Spawner.i == null || ballisticDef == null || ballisticDef.unitPrefab == null) return;
        Vector3 muzzle = battery.transform.position + Vector3.up * MuzzleUpM;
        Vector3 impact = impactGlobal.ToLocalPosition();
        float range = Vector3.Distance(muzzle, impact);
        float flightS = OpsOrders.FlightSeconds(action, range);
        float apexM = Mathf.Clamp(range * apexFraction, 1500f, 9000f);
        Vector3 velocity = FiresGuidedRound.ArcVelocity(muzzle, impact, 0f, flightS, apexM);

        Missile m = Spawner.i.SpawnSavedMissile(
            ballisticDef.unitPrefab, muzzle.ToGlobalPosition(), Quaternion.LookRotation(velocity.normalized), ownerHq,
            string.Empty, string.Empty, velocity.magnitude, uniqueName);
        if (m == null) return;
        SetOwner(m, battery);
        if (targetUnit != null && !targetUnit.disabled) m.SetTarget(targetUnit);
        if (m.seeker is InertialSeekerShell iss) { iss.useDatalink = false; iss.useLaser = false; iss.knownPos = impactGlobal; if (targetUnit != null) iss.targetUnit = targetUnit; }
        else if (m.seeker is BallisticMissileGuidance bmg) { bmg.knownPos = impactGlobal; if (targetUnit != null) bmg.targetUnit = targetUnit; }
        m.SetAimpoint(impactGlobal, Vector3.zero); m.Arm();
        if (!isAirburst) ops.WarnFobUnder(impactGlobal, ops.SideOf(ownerHq), flightS);
        m.gameObject.AddComponent<FiresGuidedRound>().Configure(targetUnit, muzzle.ToGlobalPosition(), impactGlobal, isAirburst, burstYLocal, flightS, apexM);
        activeMissiles.Add(m);
        DispatchedMissiles++;
    }

    /// <summary>
    /// The enemies on the ground round the marked unit, or round the aim point, dearest first and one round each. With nothing
    /// there the guns take the dearest one the mission reaches and what stands round it.
    /// </summary>
    private Unit[] BarrageTargets(in OpsActionContext ctx, int rounds)
    {
        var aim = new GlobalPosition(ctx.TargetX, 0f, ctx.TargetZ);
        if (ops.TryGetMarked(ctx.UnitId, ctx.Side, ctx.OwnerHq, aim.x, aim.z, ctx.TargetRadiusM, out Unit marked)) aim = marked.GlobalPosition();
        EnemiesRound(aim, BarrageZoneM, ctx.Side);
        if (targetScratch.Count == 0)
        {
            EnemiesRound(aim, ctx.TargetRadiusM, ctx.Side);
            if (targetScratch.Count > 0)
            {
                aim = targetScratch[0].GlobalPosition();
                EnemiesRound(aim, BarrageZoneM, ctx.Side);
            }
        }
        if (marked != null)
        {
            targetScratch.Remove(marked);
            OpsCall.FavourMark(targetScratch, marked, rounds);
        }
        if (targetScratch.Count > rounds) targetScratch.RemoveRange(rounds, targetScratch.Count - rounds);
        Unit[] targets = targetScratch.ToArray();
        targetScratch.Clear();
        ctx.Site.ActiveTargetX = aim.x; // as for a guided round: the maps and the pilot's distance go by where it lands
        ctx.Site.ActiveTargetZ = aim.z;
        return targets;
    }

    /// <summary>Fills <see cref="targetScratch"/>, dearest first.</summary>
    private void EnemiesRound(GlobalPosition centre, float radiusM, byte side)
    {
        targetScratch.Clear();
        List<Unit> all = UnitRegistry.allUnits;
        for (int i = 0; all != null && i < all.Count; i++)
        {
            Unit u = all[i];
            if (u == null || u.disabled || u is Aircraft || u is Missile || u.definition == null || u.NetworkHQ == null || ops.SideOf(u.NetworkHQ) == side) continue;
            GlobalPosition at = u.GlobalPosition();
            if (InRadiusSq(at.x, at.z, centre.x, centre.z, radiusM * radiusM)) targetScratch.Add(u);
        }
        targetScratch.Sort((a, b) => b.definition.value.CompareTo(a.definition.value));
    }

    private void ResolvePrecisionTarget(in OpsActionContext ctx, out Unit targetUnit, out GlobalPosition impactGlobal, out string targetDesc)
    {
        targetUnit = null; targetDesc = "the aim point";
        if (ops.TryGetMarked(ctx.UnitId, ctx.Side, ctx.OwnerHq, ctx.TargetX, ctx.TargetZ, ctx.TargetRadiusM, out Unit marked))
        {
            targetUnit = marked; impactGlobal = marked.GlobalPosition();
            targetDesc = string.IsNullOrEmpty(marked.unitName) ? "marked target" : marked.unitName;
            return;
        }

        List<Unit> all = UnitRegistry.allUnits;
        float bestScore = float.NegativeInfinity, rSq = ctx.TargetRadiusM * ctx.TargetRadiusM;
        if (all != null)
            for (int i = 0; i < all.Count; i++)
            {
                Unit u = all[i];
                if (u == null || u.disabled || u is Aircraft || u is Missile || u.NetworkHQ == null || ops.SideOf(u.NetworkHQ) == ctx.Side) continue;
                GlobalPosition gp = u.GlobalPosition();
                if (!InRadiusSq(gp.x, gp.z, ctx.TargetX, ctx.TargetZ, rSq)) continue;
                // The most valuable thing near the aim point: 100 points are worth 5 km, the least radius of a call.
                float dx = gp.x - ctx.TargetX, dz = gp.z - ctx.TargetZ;
                float score = 100f - MathF.Sqrt(dx * dx + dz * dz) / 50f + (u.radar != null ? 40f : 0f) + (SupportFrontState.IsOpsUnit(u) ? 45f : 0f);
                if (u is Building b && b.definition is BuildingDefinition bd && (bd.buildingType == BuildingType.DEF || bd.buildingType == BuildingType.FAC)) score += 35f;
                else if (u is GroundVehicle gv && gv.definition is VehicleDefinition vd &&
                    (vd.vehicleType == VehicleType.R_SAM || vd.vehicleType == VehicleType.IR_SAM || vd.vehicleType == VehicleType.RDR || vd.vehicleType == VehicleType.ART)) score += 30f;
                if (score > bestScore) { bestScore = score; targetUnit = u; targetDesc = string.IsNullOrEmpty(u.unitName) ? "enemy asset" : u.unitName; }
            }
        impactGlobal = targetUnit != null ? targetUnit.GlobalPosition() : SnapTerrainLocal(ctx.TargetX, ctx.TargetZ).ToGlobalPosition();
    }

    private static void ApplyRegimentEffectInZone(in OpsActionContext ctx, string stat, WarEffectOp op, float factor, string label, float delayS = 0f)
    {
        WarSnapshotView snap = WarState.Snapshot;
        WarGroupView[] groups = snap.Groups;
        if (groups == null || groups.Length == 0) return;

        float until = ctx.GameTime + delayS + ctx.Def.DurationS;
        bool hasZone = WarState.TryGetZone(ctx.ZoneId, out WarZoneView zone);
        float r = hasZone ? MathF.Max(zone.RadiusM, 5000f) : 5000f;
        float rSq = r * r;
        float cx = hasZone ? zone.X : ctx.TargetX;
        float cz = hasZone ? zone.Z : ctx.TargetZ;
        for (int i = 0; i < groups.Length; i++)
        {
            WarGroupView g = groups[i];
            if (g.Side == 0 || g.Side == ctx.Side) continue;
            float dx = g.X - cx;
            float dz = g.Z - cz;
            if (g.TargetZoneId != ctx.ZoneId && dx * dx + dz * dz > rSq) continue;
            WarState.AddOrUpdateEffect(new WarEffectSpec
            {
                SourceId = ctx.SourceId,
                TargetKind = WarEffectTargetKind.Group,
                TargetId = g.Id,
                Stat = stat,
                Op = op,
                Factor = factor,
                UntilGameTime = until,
                Label = label,
            });
        }
    }

    private void EnsureDefs()
    {
        Encyclopedia enc = Encyclopedia.i; if (enc == null || ReferenceEquals(enc, cachedEncyclopedia)) return;
        cachedEncyclopedia = enc;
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

    private void DestroyTrackedMissiles()
    {
        Spawner spawner = Spawner.i;
        for (int i = activeMissiles.Count - 1; i >= 0; i--)
        {
            Missile m = activeMissiles[i]; activeMissiles.RemoveAt(i);
            if (m == null || m.disabled) continue;
            try { m.Networkdisabled = true; m.gameObject.SetActive(false); if (spawner != null && spawner.IsServer && spawner.ServerObjectManager != null) spawner.ServerObjectManager.Destroy(m.gameObject); }
            catch (Exception ex) { ModLog.WarnOnce("Support.Fires.CancelMissile", ex); }
        }
    }

    private void PruneDetectDelays(float now) { detectPruneKeys.Clear(); foreach (KeyValuePair<long, float> kvp in detectDelays) if (now >= kvp.Value) detectPruneKeys.Add(kvp.Key); for (int i = 0; i < detectPruneKeys.Count; i++) detectDelays.Remove(detectPruneKeys[i]); }
    private static Vector3 SnapTerrainLocal(float x, float z) => PathfindingAgent.RaycastTerrain(new GlobalPosition(x, 0f, z), out RaycastHit hit) ? hit.point : new GlobalPosition(x, Datum.LocalSeaY, z).ToLocalPosition();
    private static bool InRadiusSq(float x, float z, float cx, float cz, float rSq) { float dx = x - cx, dz = z - cz; return dx * dx + dz * dz <= rSq; }
}

/// <summary>Flies an OPS round along a parabola from the muzzle to its (possibly moving) target.</summary>
[DefaultExecutionOrder(250)]
internal sealed class FiresGuidedRound : MonoBehaviour
{
    private Missile missile;
    private Unit targetUnit;
    private GlobalPosition start, fallbackTarget;
    private float launchedAt, flightS, apexM, burstYLocal;
    private bool isAirburst;

    public void Configure(Unit target, GlobalPosition muzzle, GlobalPosition impact, bool isAirburst, float burstYLocal, float flightS, float apexM)
    {
        missile = GetComponent<Missile>(); targetUnit = target; start = muzzle; fallbackTarget = impact;
        this.isAirburst = isAirburst; this.burstYLocal = burstYLocal;
        this.flightS = Mathf.Max(1f, flightS); this.apexM = apexM; launchedAt = Time.time;
    }

    /// <summary>Position on the arc at fraction t of the flight: chord lerp plus a 4·apex·t(1-t) lift.</summary>
    internal static Vector3 ArcPoint(Vector3 from, Vector3 to, float t, float apexM) =>
        Vector3.LerpUnclamped(from, to, t) + Vector3.up * (4f * apexM * t * (1f - t));

    internal static Vector3 ArcVelocity(Vector3 from, Vector3 to, float t, float flightS, float apexM) =>
        (to - from + Vector3.up * (4f * apexM * (1f - 2f * t))) / flightS;

    private void FixedUpdate()
    {
        if (missile == null || missile.disabled || !GameAccess.IsServer()) return;
        Rigidbody body = missile.rb;
        if (body == null) return;
        if (!missile.IsTangible() && missile.timeSinceSpawn > 0.25f) missile.SetTangible(true);
        GlobalPosition goal = targetUnit != null && !targetUnit.disabled ? targetUnit.GlobalPosition() : fallbackTarget;
        missile.SetAimpoint(goal, Vector3.zero);

        float t = (Time.time - launchedAt) / flightS;
        if (t >= 1f) { missile.Detonate(Vector3.down, false, false); return; }
        Vector3 from = start.ToLocalPosition(), to = goal.ToLocalPosition();
        Vector3 pos = ArcPoint(from, to, t, apexM);
        if (isAirburst && t > 0.5f && pos.y <= burstYLocal) { missile.Detonate(Vector3.down, false, false); return; }
        Vector3 vel = ArcVelocity(from, to, t, flightS, apexM);
        body.position = pos;
        body.linearVelocity = vel;
        if (vel.sqrMagnitude > 1f) body.MoveRotation(Quaternion.LookRotation(vel));
    }
}
