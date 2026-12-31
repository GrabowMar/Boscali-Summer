using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Buildings;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Effects.PostFx;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects;

/// <summary>
/// Shows damage on buildings on each player's machine: counts hits, then adds breaches, smoke, fire, collapse, blast sound
/// and smoking ruins; also announces explosive impacts.
/// </summary>
internal sealed class BuildingDamageService : ITickRunner, ILateTickRunner, ISceneService, IClientEffect, System.IDisposable
{
    internal struct DestructState
    {
        internal bool Valid, Live, TreeRow, Collapsing, HasDestroyedPrefab;
        internal GlobalPosition Ruin, Scar;
        internal Vector2 Half;
        internal float Height;
        internal int Stage, Record, OwnerId;
        internal float LastHit;
    }

    private struct Record
    {
        internal GameObject Owner;
        internal int OwnerId;
        internal Collider Collider;
        internal float Wear, GunWear, LastHit, LastWear, NextDrizzle, Height;
        internal int Hits, Stage, BreachCount, BreachNext;
        internal bool LightsBlackedOut;
        internal GlobalPosition Breach0, Breach1, Breach2;
        internal Vector3 Normal0, Normal1, Normal2, Away;
    }

    private struct Ruin
    {
        internal GlobalPosition At;
        internal Vector2 Half;
        internal float Height, Born, Accum;
        internal int OwnerId;
        internal uint Seed;
        internal bool Replay, Remote;
    }

    private struct Cluster { internal GlobalPosition Center; internal GameObject Owner; internal float Last; internal int Rounds, Record; internal bool Open; }
    private enum Kind : byte { Drizzle, Boom, Shake, SecondaryBlast, NeighborDust }
    private struct Delayed { internal float Due; internal Kind Kind; internal GlobalPosition At; internal float Size; }

    private const int MaxRecords = 96, MaxRuins = 256, MaxClusters = 16, MaxDelayed = 48, BlastVisuals = 10, MaxSkyline = 16;
    private const int MaxHitsPerFrame = 8, MaxRaycastHitsPerFrame = 4, MaxDetailedDestructsPerFrame = 16, MaxPopDustPerFrame = 3, MaxRubbleSpawnsPerFrame = 12, MaxBreachFxPerFrame = 4, MaxBlastTargets = 20;
    private const float SmokeTick = 0.34f, ClusterIdle = 0.2f, GunRange = 1800f, MinSmokeRadius = 1200f;
    private const float NeighborDustCooldown = 0.50f, SecondaryBlastCooldown = 0.35f, AudioQueueCooldown = 0.14f;
    private static readonly Color32 Concrete = new Color32(204, 190, 166, 225);
    private static readonly Color32 Ember = new Color32(255, 156, 62, 255);
    private static readonly Color32 Flame = new Color32(255, 136, 40, 220);
    private static readonly Color32 Spark = new Color32(255, 214, 142, 255);
    private static readonly Color32 FlashCol = new Color32(255, 212, 138, 255);
    private static readonly Color32 DustPall = new Color32(168, 158, 144, 165);
    private static readonly Color32 SmokeOilyBlack = new Color32(42, 39, 37, 236);
    private static readonly Color32 SmokeCharredGrey = new Color32(106, 100, 94, 210);
    private static readonly Color32 SmokeSmolderAsh = new Color32(174, 168, 160, 165);

    internal static BuildingDamageService Active { get; private set; }
    public string EffectId => "building-damage";

    private readonly Record[] records = new Record[MaxRecords];
    private readonly Dictionary<int, int> recordByOwnerId = new Dictionary<int, int>(MaxRecords * 2);
    private readonly Ruin[] ruins = new Ruin[MaxRuins];
    private readonly Cluster[] clusters = new Cluster[MaxClusters];
    private readonly Delayed[] delayed = new Delayed[MaxDelayed];
    private readonly Collider[] overlap = new Collider[16];
    private readonly Collider[] neighborOverlap = new Collider[32];
    private readonly Collider[] blast = new Collider[256];
    private readonly GameObject[] blastSeen = new GameObject[64];
    private readonly MapBuilding[] blastMaps = new MapBuilding[64];
    private readonly Building[] blastUnits = new Building[64];
    private readonly float[] blastDistances = new float[64];
    private readonly bool[] blastFlags = new bool[64];
    private readonly MapBuilding[] neighborSeen = new MapBuilding[4];
    private readonly List<Collider> colliderScratch = new List<Collider>(16);
    private readonly List<Light> lightScratch = new List<Light>(8);
    private readonly Vector3[] skylinePositions = new Vector3[MaxSkyline];
    private readonly float[] skylineWidths = new float[MaxSkyline];
    private readonly float[] skylineScores = new float[MaxSkyline];
    private readonly RuinSmokeKind[] skylineKinds = new RuinSmokeKind[MaxSkyline];
    private readonly int[] skylineRuinIndex = new int[MaxSkyline];
    private readonly bool[] skylineHot = new bool[MaxSkyline];
    private readonly bool[] ruinHasSkyline = new bool[MaxRuins];
    private readonly BuildingFxRig rig = new BuildingFxRig();
    private readonly BuildingDebrisRenderer debris = new BuildingDebrisRenderer();
    private readonly DamageDecals decals = new DamageDecals();
    private readonly AudioSource[] voices = new AudioSource[3];
    private BuildingCollapse collapse;
    private int ruinCount, delayedCount, voice, smokeTickCounter, woundedCount, burningCount;
    private int salvoFrame = -1, hitsThisFrame, destructsThisFrame, popDustThisFrame, rubbleSpawnsThisFrame, breachFxCount;
    private float nextSmoke, nextNeighborDustAt, nextSecondaryBlastAt, nextAudioQueueAt, smokeRadius = HitEscalation.FarMetres;
    private float lastUpdateMs, lastRenderMs;

    private void BeginFrameCounters()
    {
        int frame = Time.frameCount;
        if (frame == salvoFrame) return;
        salvoFrame = frame;
        hitsThisFrame = destructsThisFrame = popDustThisFrame = rubbleSpawnsThisFrame = breachFxCount = 0;
    }

    public BuildingDamageService()
    {
        Active = this;
        collapse = new BuildingCollapse(rig, debris, OnLanded);
    }

    internal void Configure(EffectsSettings fx)
    {
        Active = this;
        _ = fx;
    }

    private AudioSource Voice()
    {
        int index = voice;
        voice = (voice + 1) % voices.Length;
        if (voices[index] != null) return voices[index];
        var go = new GameObject("BoscaliSummer.BuildingDamageVoice");
        go.transform.SetParent(Datum.origin, false);
        AudioSource source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.dopplerLevel = 0f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = 150f;
        source.maxDistance = 6000f;
        AudioKit.Route(source, AudioMixerKind.Effects);
        voices[index] = source;
        return source;
    }

    public void Dispose()
    {
        if (collapse != null) collapse.Clear();
        rig.Reset();
        debris.DestroyAll();
        decals.DestroyAll();
        for (int i = 0; i < voices.Length; i++)
        {
            if (voices[i] != null) UnityEngine.Object.Destroy(voices[i].gameObject);
            voices[i] = null;
        }
        if (ReferenceEquals(Active, this)) Active = null;
    }

    public void ResetForScene()
    {
        System.Array.Clear(records, 0, records.Length);
        recordByOwnerId.Clear();
        System.Array.Clear(clusters, 0, clusters.Length);
        ruinCount = delayedCount = smokeTickCounter = woundedCount = burningCount = 0;
        salvoFrame = -1;
        hitsThisFrame = destructsThisFrame = popDustThisFrame = rubbleSpawnsThisFrame = breachFxCount = 0;
        collapse.Clear();
        debris.Clear();
        decals.Clear();
        ScorchDecalMaterialResolver.ResetForScene();
        rig.Reset();
        smokeRadius = HitEscalation.FarMetres;
        nextSmoke = nextNeighborDustAt = nextSecondaryBlastAt = nextAudioQueueAt = 0f;
        lastUpdateMs = lastRenderMs = 0f;
    }

    public void ReleaseFx()
    {
        System.Array.Clear(records, 0, records.Length);
        recordByOwnerId.Clear();
        System.Array.Clear(clusters, 0, clusters.Length);
        ruinCount = delayedCount = smokeTickCounter = woundedCount = burningCount = 0;
        salvoFrame = -1;
        hitsThisFrame = destructsThisFrame = popDustThisFrame = rubbleSpawnsThisFrame = breachFxCount = 0;
        collapse.Clear();
        debris.DestroyAll();
        decals.DestroyAll();
        rig.Reset();
        smokeRadius = HitEscalation.FarMetres;
        nextSmoke = nextNeighborDustAt = nextSecondaryBlastAt = nextAudioQueueAt = 0f;
        lastUpdateMs = lastRenderMs = 0f;
    }

    public void DescribeFx(IDictionary<string, object> state)
    {
        int tracked = 0;
        foreach (Record record in records) if (record.Owner != null) tracked++;
        state["records"] = tracked;
        state["ruins"] = ruinCount;
        state["collapses"] = collapse.Active;
        state["decals"] = decals.Active;
        state["rubble"] = debris.ActiveRubble;
        state["debris3d"] = debris.ActiveDebris;
        state["glows"] = debris.ActiveGlows;
        state["lights"] = debris.ActiveLights;
        state["debrisDraws"] = debris.LastDrawCalls;
        state["particles"] = rig.Live;
        state["smokeRadius"] = Mathf.RoundToInt(smokeRadius);
        state["updateMs"] = lastUpdateMs;
        state["renderMs"] = lastRenderMs;
    }

    private bool Cosmetic => !GameManager.IsHeadless && FxBus.Profile.ImpactScorchEnabled;
    private bool ParticlesReady => !GameManager.IsHeadless && rig.Ensure(FxBus.Scales.Particles);
    private static BuildingFxBudget Budget => BuildingFxBudget.For(FxBus.Scales.Particles);
    private static float Now => Time.timeSinceLevelLoad;
    private static float Distance(GlobalPosition at) => WorldEffectCamera.DistanceTo(at.ToLocalPosition());

    internal void Shockwave(MapBuilding building, Vector3 origin, float blastEffectScale, float blastPower)
    {
        if (!Cosmetic || building == null || blastPower < HitEscalation.MinBlastPower) return;
        Hit(building.gameObject, building, null, origin, HitEscalation.ShockDamage(blastEffectScale, blastPower), blastPower, true);
    }

    /// <summary>Where, how strong, and the unit that fired it.</summary>
    internal static event System.Action<GlobalPosition, float, PersistentID> ExplosiveImpact;

    internal static void NotifyExplosiveImpact(GlobalPosition at, float yield, PersistentID dealer)
    {
        if (yield >= 10f) ExplosiveImpact?.Invoke(at, yield, dealer);
    }

    internal void Blast(GlobalPosition at, float yield, PersistentID dealer = default)
    {
        NotifyExplosiveImpact(at, yield, dealer);
        if (!Cosmetic) return;
        Vector3 local = at.ToLocalPosition();
        int count = Physics.OverlapSphereNonAlloc(local, HitEscalation.BlastRadius(yield), blast,
            PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
        int seen = 0;
        for (int i = 0; i < count; i++)
        {
            Collider collider = blast[i];
            if (collider == null) continue;
            MapBuilding map = collider.GetComponentInParent<MapBuilding>();
            Building unit = map == null ? collider.GetComponentInParent<Building>() : null;
            if (unit != null && unit.disabled) unit = null;
            GameObject owner = map != null ? map.gameObject : unit != null ? unit.gameObject : null;
            if (owner == null || System.Array.IndexOf(blastSeen, owner, 0, seen) >= 0) continue;
            if (seen >= blastSeen.Length) break;
            blastSeen[seen] = owner;
            blastMaps[seen] = map;
            blastUnits[seen] = unit;
            blastDistances[seen] = Vector3.Distance(collider.bounds.ClosestPoint(local), local);
            blastFlags[seen] = false;
            seen++;
        }
        System.Array.Clear(blast, 0, count);

        int visualBudget = Mathf.Min(BlastVisuals, seen);
        for (int v = 0; v < visualBudget; v++)
        {
            int best = -1;
            float bestDist = float.MaxValue;
            for (int i = 0; i < seen; i++)
            {
                if (!blastFlags[i] && blastDistances[i] < bestDist) { bestDist = blastDistances[i]; best = i; }
            }
            if (best >= 0) blastFlags[best] = true;
        }

        float power = (float)System.Math.Cbrt(Mathf.Max(0f, yield));
        int processed = 0;
        for (int i = 0; i < seen && processed < MaxBlastTargets; i++)
        {
            if (seen > MaxBlastTargets && !blastFlags[i] && blastDistances[i] > 180f) continue;
            Hit(blastSeen[i], blastMaps[i], blastUnits[i], local, HitEscalation.BlastDamage(yield, blastDistances[i]), power, blastFlags[i]);
            processed++;
        }

        System.Array.Clear(blastSeen, 0, seen);
        System.Array.Clear(blastMaps, 0, seen);
        System.Array.Clear(blastUnits, 0, seen);
    }

    internal void ShellImpact(GlobalPosition at, float blastDamage, float pierceDamage, PersistentID dealer)
    {
        if (blastDamage >= 18f) NotifyExplosiveImpact(at, blastDamage * 0.65f, dealer);
        if (!Cosmetic) return;
        Vector3 local = at.ToLocalPosition();
        int count = Physics.OverlapSphereNonAlloc(local, 3.5f, overlap, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider collider = overlap[i];
            if (collider == null) continue;
            MapBuilding map = collider.GetComponentInParent<MapBuilding>();
            Building unit = map == null ? collider.GetComponentInParent<Building>() : null;
            if (unit != null && unit.disabled) unit = null;
            GameObject owner = map != null ? map.gameObject : unit != null ? unit.gameObject : null;
            if (owner == null) continue;
            float power = Mathf.Clamp((float)System.Math.Cbrt(Mathf.Max(blastDamage, pierceDamage * 0.25f)), 0.8f, 4.5f);
            float damage = Mathf.Clamp(power * 0.35f, 0.25f, 2f);
            Hit(owner, map, unit, local - Vector3.up * 0.05f, damage, power, true);
            break;
        }
        System.Array.Clear(overlap, 0, count);
    }

    internal void BuildingUnitHit(Building building, Vector3 localHitPoint, float damage)
    {
        if (!Cosmetic || building == null || building.disabled || damage <= 0.1f) return;
        float power = Mathf.Clamp((float)System.Math.Cbrt(damage * 2f), 0.7f, 4.5f);
        float wear = Mathf.Clamp(damage * 0.025f, 0.15f, 2.5f);
        Hit(building.gameObject, null, building, localHitPoint, wear, power, true);
    }

    internal void BuildingUnitDestroyed(Building building)
    {
        if (building == null) return;
        int ownerId = building.gameObject.GetInstanceID();
        decals.ReleaseOwner(ownerId);
        int stage = 0;
        int idx = Find(building.gameObject);
        if (idx >= 0)
        {
            stage = records[idx].Stage;
            ClearRecord(idx);
        }
        if (!Cosmetic || GameManager.IsHeadless) return;
        if (!BuildingFootprint.TryVisibleBounds(building.gameObject, out Bounds bounds)) return;
        Vector2 half = new Vector2(Mathf.Max(3f, bounds.extents.x), Mathf.Max(3f, bounds.extents.z));
        float width = 2f * Mathf.Max(half.x, half.y);
        float height = Mathf.Clamp(bounds.size.y, 4f, 60f);
        Vector3 ground = new Vector3(bounds.center.x, bounds.min.y + 0.2f, bounds.center.z);
        float scar = HitEscalation.GroundScarDiameter(half.x * 2f, half.y * 2f);
        decals.Place(false, ground, Vector3.up, scar, scar, 1f, Random.Range(0f, 360f), 2f, ownerId, true);

        GlobalPosition center = new Vector3(bounds.center.x, bounds.min.y + 0.5f, bounds.center.z).ToGlobalPosition();
        uint seed = Deterministic.Hash(Mathf.RoundToInt(center.x), Mathf.RoundToInt(center.y), Mathf.RoundToInt(center.z), ownerId);
        BuildingFxBudget budget = Budget;
        debris.AddRuinRubble(center, half, height, seed, ownerId, budget);

        bool replay = Time.timeSinceLevelLoad <= 10f;
        float dist = Distance(center);
        if (!replay && dist < HitEscalation.FarMetres)
        {
            PopDust(center, half, width, height);
            if (HitEscalation.Tier(dist) <= 1)
            {
                debris.SpawnDebrisBurst(center.AsVector3() + Vector3.up * Mathf.Min(4f, height * 0.4f), Vector3.up,
                    center.y - 0.3f, 10, 10f, 26f, Mathf.Clamp(width / 24f, 0.7f, 1.4f), height >= 10f, budget);
                debris.AddTransientGlow(center.AsVector3() + Vector3.up * 3f, 8f, Mathf.Clamp(width * 0.9f, 12f, 28f),
                    1.8f, new Color(1f, 0.48f, 0.14f, 0.75f));
            }
            float soundDelay = HitEscalation.SoundDelay(dist);
            Push(Kind.Boom, Now + soundDelay, center, width);
            Push(Kind.Shake, Now + soundDelay, center, width);
            if (SecondaryBlastPolicy.ShouldTrigger(height, width, stage + 1, seed, out float blastDelay, out float blastScale))
                Push(Kind.SecondaryBlast, Now + blastDelay, center, width * blastScale);
        }
        AddRuin(center, half, height, replay ? HitEscalation.ReplayRuinAge : 0f, ownerId, false, replay);
    }

    internal void BuildingUnitRepaired(Building building)
    {
        if (building == null) return;
        int ownerId = building.gameObject.GetInstanceID();
        decals.ReleaseOwner(ownerId);
        debris.ReleaseOwnerRubble(ownerId);
        for (int i = ruinCount - 1; i >= 0; i--)
        {
            if (ruins[i].OwnerId == ownerId)
                ruins[i] = ruins[--ruinCount];
        }
        int idx = Find(building.gameObject);
        if (idx >= 0) ClearRecord(idx);
    }

    private void Hit(GameObject owner, MapBuilding map, Building unit, Vector3 origin, float damage, float power, bool visuals)
    {
        if (owner == null) return;
        BeginFrameCounters();
        if (hitsThisFrame >= MaxHitsPerFrame) return;
        int existing = Find(owner);
        if (existing >= 0 && records[existing].Hits > 0 && !HitEscalation.ShouldCount(records[existing].LastHit, Now)) return;
        if (WorldEffectCamera.DistanceTo(owner.transform.position) > HitEscalation.FarMetres) return;
        int hitIdx = hitsThisFrame++;

        int index = existing >= 0 ? existing : FindOrCreate(owner, map, unit);
        ref Record record = ref records[index];
        bool useRaycast = hitIdx < MaxRaycastHitsPerFrame;
        if (!TryComputeBoundsAndSurface(owner, origin, useRaycast, ref record.Collider, out Bounds bounds, out Vector3 point, out Vector3 normal)) return;

        GlobalPosition breachPos = point.ToGlobalPosition();
        AddOrUpdateBreach(ref record, breachPos, normal);

        record.Height = Mathf.Max(record.Height, bounds.size.y);
        record.Away = Flat(point - origin, Vector3.zero);
        record.Hits++;
        record.LastHit = record.LastWear = Now;
        record.Wear += damage;
        UpdateStage(ref record);
        if (visuals) BreachFx(record.OwnerId, breachPos, normal, HitEscalation.BreachSize(power), power, record.Hits, bounds);
    }

    private static void AddOrUpdateBreach(ref Record record, GlobalPosition pos, Vector3 normal)
    {
        if (record.BreachCount == 0)
        {
            record.Breach0 = pos;
            record.Normal0 = normal;
            record.BreachCount = 1;
            record.BreachNext = 1;
            return;
        }
        if ((pos - record.Breach0).sqrMagnitude < 20f) { record.Breach0 = pos; record.Normal0 = normal; return; }
        if (record.BreachCount >= 2 && (pos - record.Breach1).sqrMagnitude < 20f) { record.Breach1 = pos; record.Normal1 = normal; return; }
        if (record.BreachCount >= 3 && (pos - record.Breach2).sqrMagnitude < 20f) { record.Breach2 = pos; record.Normal2 = normal; return; }

        int slot = record.BreachCount < 3 ? record.BreachCount++ : record.BreachNext;
        record.BreachNext = (slot + 1) % 3;
        if (slot == 0) { record.Breach0 = pos; record.Normal0 = normal; }
        else if (slot == 1) { record.Breach1 = pos; record.Normal1 = normal; }
        else { record.Breach2 = pos; record.Normal2 = normal; }
    }

    private static void GetBreach(in Record record, int slot, out GlobalPosition pos, out Vector3 normal)
    {
        if (slot == 1) { pos = record.Breach1; normal = record.Normal1; }
        else if (slot == 2) { pos = record.Breach2; normal = record.Normal2; }
        else { pos = record.Breach0; normal = record.Normal0; }
    }

    private bool TryComputeBoundsAndSurface(
        GameObject owner, Vector3 origin, bool useRaycast, ref Collider primary,
        out Bounds bounds, out Vector3 point, out Vector3 normal)
    {
        bounds = default;
        point = Vector3.zero;
        normal = Vector3.up;
        colliderScratch.Clear();
        try
        {
            owner.GetComponentsInChildren(false, colliderScratch);
            bool any = ComputeBoundsFromScratch(ref primary, out bounds);
            if (any)
            {
                if (useRaycast) FindSurfaceFromScratch(origin, bounds, out point, out normal);
                else
                {
                    point = bounds.ClosestPoint(origin);
                    Vector3 toOrigin = origin - point;
                    normal = toOrigin.sqrMagnitude > 0.001f ? toOrigin.normalized : Flat(origin - bounds.center, Vector3.up);
                }
            }
            return any;
        }
        finally
        {
            colliderScratch.Clear();
        }
    }

    private bool ComputeBoundsFromScratch(ref Collider primary, out Bounds bounds)
    {
        bounds = default;
        bool any = false;
        for (int i = 0; i < colliderScratch.Count; i++)
        {
            Collider c = colliderScratch[i];
            if (c == null || !c.enabled || c.isTrigger) continue;
            if (primary == null) primary = c;
            if (!any) { bounds = c.bounds; any = true; }
            else bounds.Encapsulate(c.bounds);
        }
        return any;
    }

    private void FindSurfaceFromScratch(Vector3 origin, Bounds bounds, out Vector3 point, out Vector3 normal)
    {
        Vector3 toward = bounds.center - origin;
        float reach = toward.magnitude + bounds.extents.magnitude + 8f;
        Vector3 dir = toward.sqrMagnitude > 0.01f ? toward.normalized : Vector3.down;
        Ray forwardRay = new Ray(origin, dir);
        Ray backedRay = new Ray(origin - dir * 30f, dir);

        float bestDist = float.MaxValue;
        point = Vector3.zero;
        normal = Vector3.up;
        bool found = false;

        for (int pass = 0; pass < 2 && !found; pass++)
        {
            Ray ray = pass == 0 ? forwardRay : backedRay;
            float len = pass == 0 ? reach : reach + 30f;
            for (int i = 0; i < colliderScratch.Count; i++)
            {
                Collider c = colliderScratch[i];
                if (c == null || !c.enabled || c.isTrigger) continue;
                if (c.Raycast(ray, out RaycastHit hit, len) && hit.distance < bestDist)
                {
                    bestDist = hit.distance;
                    point = hit.point;
                    normal = hit.normal;
                    found = true;
                }
            }
        }

        if (!found && origin.y >= bounds.max.y - 1.5f)
        {
            Ray downRay = new Ray(new Vector3(origin.x, bounds.max.y + 4f, origin.z), Vector3.down);
            float downLen = bounds.size.y + 8f;
            for (int i = 0; i < colliderScratch.Count; i++)
            {
                Collider c = colliderScratch[i];
                if (c == null || !c.enabled || c.isTrigger) continue;
                if (c.Raycast(downRay, out RaycastHit hit, downLen) && hit.distance < bestDist)
                {
                    bestDist = hit.distance;
                    point = hit.point;
                    normal = hit.normal;
                    found = true;
                }
            }
        }

        if (!found)
        {
            point = bounds.ClosestPoint(origin);
            Vector3 toOrigin = origin - point;
            normal = toOrigin.sqrMagnitude > 0.001f ? toOrigin.normalized : Flat(origin - bounds.center, Vector3.up);
        }
    }

    private void BreachFx(int ownerId, GlobalPosition at, Vector3 normal, float breach, float power, int hits, Bounds bounds)
    {
        float distance = Distance(at);
        int tier = HitEscalation.Tier(distance);
        if (tier > 2) return;
        float size = HitEscalation.TierSize(tier), count = HitEscalation.TierCount(tier);
        Vector3 local = at.ToLocalPosition(), g = at.AsVector3();
        Vector3 tangent = Vector3.Cross(Vector3.up, normal);
        if (tangent.sqrMagnitude < 0.01f) tangent = Vector3.right;
        tangent.Normalize();
        Vector3 bitangent = Vector3.Cross(normal, tangent).normalized;
        BuildingFxBudget budget = Budget;

        if (tier <= 1)
        {
            uint seed = Deterministic.Hash(Mathf.RoundToInt(at.x), Mathf.RoundToInt(at.y), Mathf.RoundToInt(at.z), hits);
            float big = breach * 1.75f;
            int blotches = ImpactScorchPolicy.DecalCount(power * power * power);
            for (int i = 0; i < blotches; i++)
            {
                uint s = seed + (uint)i * 0x9e3779b9u;
                float w = i == 0 ? big : big * 0.65f;
                Vector3 offset = i == 0 ? Vector3.zero :
                    tangent * ImpactScorchPolicy.JitterOffset(big, ImpactScorchPolicy.TangentJitter(s)) +
                    bitangent * ImpactScorchPolicy.JitterOffset(big, ImpactScorchPolicy.BitangentJitter(s));
                decals.Place(false, local + offset, normal, w, w, 1f, ImpactScorchPolicy.RollDegrees(s), 0.15f, ownerId);
            }
            if (Mathf.Abs(normal.y) < 0.6f)
                decals.Place(false, local + Vector3.up * (1.35f * breach), normal, 0.95f * breach, 2.8f * breach, 0.85f, 0f, 1.5f, ownerId);
        }

        if (!ParticlesReady) return;
        BeginFrameCounters();
        if (breachFxCount >= MaxBreachFxPerFrame) return;
        breachFxCount++;

        float load = Mathf.Max(0.35f, BuildingFxBudget.ParticleLoadScale(rig.Live, budget.MaxLiveParticles));
        Vector3 up = Vector3.up;
        if (tier <= 1)
        {
            float groundGlobalY = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z).ToGlobalPosition().y;
            int slabBurst = tier == 0 ? Mathf.Clamp(Mathf.RoundToInt(4 + power * 1.4f), 4, 9) : 3;
            debris.SpawnDebrisBurst(g + normal * 0.8f, normal, groundGlobalY, slabBurst, 10f, 26f,
                Mathf.Clamp(breach / 8f, 0.55f, 1.25f), power >= 2.6f, budget);
            debris.AddTransientGlow(g + normal * 0.6f, breach * 0.65f, breach * 1.5f,
                power >= 2.2f ? 1.15f : 0.45f, new Color(1f, 0.58f, 0.18f, 0.9f));
        }

        if (tier == 0)
        {
            int chunks = Mathf.Max(4, Mathf.RoundToInt(Mathf.Lerp(10f, 22f, Mathf.Clamp01(power / 6f)) * load));
            for (int i = 0; i < chunks; i++)
            {
                Vector3 v = (normal + Random.insideUnitSphere * 0.45f + up * 0.35f).normalized * Random.Range(15f, 38f);
                rig.Emit(BuildingFxRig.Fx.Chunks, g, v, Random.Range(0.55f, 1.8f), Random.Range(1.6f, 2.8f), BuildingFxRig.Debris());
            }
            rig.Emit(BuildingFxRig.Fx.Flash, g + normal * 0.6f, Vector3.zero, breach * 1.4f, 0.20f, FlashCol);
            rig.Emit(BuildingFxRig.Fx.Glow, g + normal * 0.5f, Vector3.zero, 0.85f * breach, 2.2f, new Color32(255, 145, 52, 255));
            int embers = Mathf.Max(3, Mathf.RoundToInt(7 * load));
            for (int i = 0; i < embers; i++)
                rig.Emit(BuildingFxRig.Fx.Embers, g, (normal + Random.insideUnitSphere * 0.6f + up).normalized * Random.Range(6f, 16f),
                    Random.Range(0.32f, 0.78f), Random.Range(2.2f, 4.4f), Ember);
            if (power >= 2.1f)
            {
                for (int f = 0; f < 2; f++)
                    rig.Emit(BuildingFxRig.Fx.Fireball, g + normal * 1.2f, normal * Random.Range(5f, 12f) + up * Random.Range(3f, 8f),
                        Mathf.Clamp(breach * 0.9f, 5f, 14f), Random.Range(0.9f, 1.6f), Flame);
                for (int d = 0; d < 5; d++)
                    rig.Emit(BuildingFxRig.Fx.Droplets, g + normal * 0.5f,
                        (normal + Random.insideUnitSphere * 0.55f + up * 0.5f).normalized * Random.Range(16f, 34f),
                        Random.Range(1.0f, 2.0f), Random.Range(1.1f, 2.1f), Spark);
            }
            Push(Kind.Drizzle, Now + 0.55f, at, breach);
            Push(Kind.Drizzle, Now + 1.45f, at, breach);
        }
        else if (tier == 1)
        {
            int chunks = Mathf.Max(3, Mathf.RoundToInt(6 * load));
            for (int i = 0; i < chunks; i++)
            {
                Vector3 v = (normal + Random.insideUnitSphere * 0.45f + up * 0.35f).normalized * Random.Range(15f, 32f);
                rig.Emit(BuildingFxRig.Fx.Chunks, g, v, Random.Range(1f, 2.2f), Random.Range(1.6f, 2.6f), BuildingFxRig.Debris());
            }
            if (power >= 2.2f)
                rig.Emit(BuildingFxRig.Fx.Fireball, g + normal * 1.2f, normal * 7f + up * 5f,
                    Mathf.Clamp(breach * 0.95f, 6f, 15f), 1.3f, Flame);
        }

        int dust = Mathf.Max(2, Mathf.RoundToInt(8 * count * load));
        for (int i = 0; i < dust; i++)
            rig.Emit(BuildingFxRig.Fx.Plume, g + normal * 2f, (normal * Random.Range(7f, 17f)) + Random.insideUnitSphere * 3.5f,
                Random.Range(6.2f, 10.5f) * size, Random.Range(6f, 10f), new Color32(174, 162, 144, 224));
        int curtain = Mathf.Max(2, Mathf.RoundToInt(4 * load));
        for (int i = 0; i < curtain; i++)
        {
            Vector3 edge = new Vector3(Random.Range(bounds.min.x, bounds.max.x), bounds.max.y, Random.Range(bounds.min.z, bounds.max.z));
            rig.Emit(BuildingFxRig.Fx.Curtain, edge.ToGlobalPosition().AsVector3(), up * Random.Range(2f, 5.5f),
                Random.Range(4.5f, 7.8f) * size, Random.Range(3.2f, 5.2f), new Color32(162, 152, 138, 195));
        }
    }

    internal void Gun(GlobalPosition at)
    {
        if (!Cosmetic) return;
        float distance = Distance(at);
        if (distance > GunRange) return;
        float now = Now;
        int open = -1, oldest = 0;
        for (int i = 0; i < MaxClusters; i++)
        {
            if (clusters[i].Open && now - clusters[i].Last < ClusterIdle && (at - clusters[i].Center).sqrMagnitude < 36f) { open = i; break; }
            if (!clusters[i].Open) oldest = i;
            else if (clusters[oldest].Open && clusters[i].Last < clusters[oldest].Last) oldest = i;
        }
        if (open < 0)
        {
            if (clusters[oldest].Open) Close(ref clusters[oldest]);
            open = oldest;
            clusters[open] = new Cluster { Center = at, Open = true, Record = -1 };
            int count = Physics.OverlapSphereNonAlloc(at.ToLocalPosition(), 1.8f, overlap, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                if (overlap[i] == null) continue;
                MapBuilding map = overlap[i].GetComponentInParent<MapBuilding>();
                Building unit = map == null ? overlap[i].GetComponentInParent<Building>() : null;
                if (unit != null && unit.disabled) unit = null;
                GameObject owner = map != null ? map.gameObject : unit != null ? unit.gameObject : null;
                if (owner == null) continue;
                clusters[open].Record = FindOrCreate(owner, map, unit);
                clusters[open].Owner = owner;
                ref Record record = ref records[clusters[open].Record];
                if (record.Collider == null) record.Collider = overlap[i];
                break;
            }
            System.Array.Clear(overlap, 0, count);
        }
        ref Cluster cluster = ref clusters[open];
        cluster.Last = now;
        cluster.Rounds++;
        if (cluster.Record >= 0 && records[cluster.Record].Owner != cluster.Owner) cluster.Record = -1;
        if (cluster.Record < 0 || !ParticlesReady) return;
        Collider collider = records[cluster.Record].Collider;
        Vector3 normal = collider != null ? Flat(at.ToLocalPosition() - collider.bounds.center, Vector3.up) : Vector3.up;
        Vector3 g = at.AsVector3();
        int tier = HitEscalation.Tier(distance);
        float size = HitEscalation.TierSize(tier);
        rig.Emit(BuildingFxRig.Fx.Puff, g, normal * 3.5f + Random.insideUnitSphere, Random.Range(2.2f, 4.4f) * size, 1.6f, Concrete);
        for (int i = 0; i < 2; i++)
            rig.Emit(BuildingFxRig.Fx.Sparks, g, (normal + Random.insideUnitSphere).normalized * Random.Range(10f, 26f), 0.16f, 0.34f, Spark);
        if (tier == 0 && cluster.Rounds % 3 == 0)
            rig.Emit(BuildingFxRig.Fx.Chunks, g, (normal + Vector3.up * 0.5f + Random.insideUnitSphere * 0.4f) * Random.Range(6f, 13f),
                Random.Range(0.28f, 0.55f), 1.6f, BuildingFxRig.Debris());
    }

    private void Close(ref Cluster cluster)
    {
        cluster.Open = false;
        if (cluster.Record < 0) return;
        ref Record record = ref records[cluster.Record];
        if (record.Owner == null || record.Owner != cluster.Owner) return;
        colliderScratch.Clear();
        Vector3 centre;
        Vector3 normal;
        try
        {
            record.Owner.GetComponentsInChildren(false, colliderScratch);
            if (!ComputeBoundsFromScratch(ref record.Collider, out Bounds bounds)) return;
            centre = cluster.Center.ToLocalPosition();
            if (centre.y >= bounds.max.y - 0.6f)
            {
                normal = Vector3.up;
                TryDownwardHitFromScratch(centre, bounds, ref centre, ref normal);
            }
            else
            {
                normal = Flat(centre - bounds.center, Vector3.up);
                FindSurfaceFromScratch(centre + normal * 2.5f, bounds, out Vector3 hitPt, out Vector3 hitN);
                if ((hitPt - centre).sqrMagnitude < 16f)
                {
                    centre = hitPt;
                    normal = hitN;
                }
            }
        }
        finally
        {
            colliderScratch.Clear();
        }
        float pock = Mathf.Clamp(1.1f + 0.18f * cluster.Rounds, 1.1f, 3f);
        decals.Place(true, centre, normal, pock, pock, 0.9f, Random.Range(0f, 360f), 0.1f, record.OwnerId);
        float wear = HitEscalation.GunWear(cluster.Rounds, record.GunWear);
        record.GunWear += wear;
        record.Wear += wear;
        record.LastWear = Now;
        if (record.BreachCount == 0) AddOrUpdateBreach(ref record, centre.ToGlobalPosition(), normal);
        UpdateStage(ref record);
    }

    private void TryDownwardHitFromScratch(Vector3 around, Bounds bounds, ref Vector3 point, ref Vector3 normal)
    {
        Ray downRay = new Ray(new Vector3(around.x, Mathf.Max(around.y, bounds.max.y) + 2f, around.z), Vector3.down);
        float best = float.MaxValue;
        for (int i = 0; i < colliderScratch.Count; i++)
        {
            Collider c = colliderScratch[i];
            if (c == null || !c.enabled || c.isTrigger) continue;
            if (c.Raycast(downRay, out RaycastHit hit, 8f) && hit.distance < best)
            {
                best = hit.distance;
                point = hit.point;
                normal = hit.normal;
            }
        }
    }

    private void UpdateStage(ref Record record)
    {
        int stage = HitEscalation.Stage(record.Wear);
        if (stage > record.Stage)
        {
            if (record.Stage < 2 && stage >= 2) woundedCount++;
            if (record.Stage < 3 && stage >= 3) burningCount++;
            record.Stage = stage;
            if (stage >= 2 && !record.LightsBlackedOut && record.Owner != null)
            {
                record.LightsBlackedOut = true;
                BlackoutBuildingLights(record.Owner);
            }
        }
    }

    private void ReleaseRecordCounters(int index)
    {
        int stage = records[index].Stage;
        if (stage >= 2 && woundedCount > 0) woundedCount--;
        if (stage >= 3 && burningCount > 0) burningCount--;
    }

    private void BlackoutBuildingLights(GameObject owner)
    {
        if (owner == null) return;
        lightScratch.Clear();
        try
        {
            owner.GetComponentsInChildren(false, lightScratch);
            for (int i = 0; i < lightScratch.Count; i++)
            {
                if (lightScratch[i] != null) lightScratch[i].enabled = false;
            }
        }
        finally
        {
            lightScratch.Clear();
        }
    }

    private int FindOrCreate(GameObject owner, MapBuilding map, Building unit)
    {
        int ownerId = owner.GetInstanceID();
        if (recordByOwnerId.TryGetValue(ownerId, out int existing) && records[existing].Owner == owner)
            return existing;

        int free = -1, evict = 0;
        for (int i = 0; i < MaxRecords; i++)
        {
            if (records[i].Owner == null) { if (free < 0) free = i; continue; }
            ref Record r = ref records[i];
            ref Record e = ref records[evict];
            if (e.Owner != null && (r.Stage < e.Stage || (r.Stage == e.Stage && r.LastWear < e.LastWear))) evict = i;
        }
        int slot = free >= 0 ? free : evict;
        if (records[slot].OwnerId != 0) recordByOwnerId.Remove(records[slot].OwnerId);
        ReleaseRecordCounters(slot);
        records[slot] = new Record
        {
            Owner = owner,
            OwnerId = ownerId,
            LastHit = Now,
            LastWear = Now
        };
        recordByOwnerId[ownerId] = slot;
        return slot;
    }

    private int Find(GameObject owner)
    {
        if (owner == null) return -1;
        int ownerId = owner.GetInstanceID();
        return recordByOwnerId.TryGetValue(ownerId, out int idx) && records[idx].Owner == owner ? idx : -1;
    }

    private void ClearRecord(int index)
    {
        if (index < 0 || index >= MaxRecords) return;
        int oldId = records[index].OwnerId;
        if (oldId != 0) recordByOwnerId.Remove(oldId);
        ReleaseRecordCounters(index);
        records[index] = default;
    }

    internal DestructState BeforeDestruct(MapBuilding building, bool live)
    {
        BeginFrameCounters();
        int destructIdx = destructsThisFrame++;
        var state = new DestructState
        {
            Valid = true,
            Live = live,
            Record = -1,
            OwnerId = building.gameObject.GetInstanceID(),
            HasDestroyedPrefab = building.destroyedPrefab != null,
            LastHit = -999f
        };
        state.TreeRow = building.name.IndexOf("TreeRow", System.StringComparison.OrdinalIgnoreCase) >= 0;
        int index = Find(building.gameObject);
        state.Record = index;
        Vector3 away = Vector3.zero;
        if (index >= 0)
        {
            state.Stage = records[index].Stage;
            state.LastHit = records[index].LastHit;
            away = records[index].Away;
            state.Height = records[index].Height > 0f ? Mathf.Clamp(records[index].Height, 4f, 90f) : 0f;
        }

        // Mass-destruction fast path: beyond per-frame detailed cap, skip expensive GetComponentsInChildren<Renderer> scans.
        if (!Cosmetic || GameManager.IsHeadless || destructIdx >= MaxDetailedDestructsPerFrame)
        {
            Vector3 pos = building.transform.position;
            state.Ruin = (pos + Vector3.up * 0.5f).ToGlobalPosition();
            state.Scar = (pos + Vector3.up * 0.2f).ToGlobalPosition();
            state.Half = new Vector2(9f, 9f);
            if (state.Height <= 0f) state.Height = 14f;
            return state;
        }

        BuildingFootprint.Measure(building, null, out state.Ruin, out state.Half, out Vector3 scar, out float measuredHeight);
        state.Scar = scar.ToGlobalPosition();
        if (state.Height <= 0f) state.Height = measuredHeight;

        if (live && !state.TreeRow)
        {
            BuildingFxBudget budget = Budget;
            if (collapse.HasFreeSlot(budget) && Distance(state.Ruin) < HitEscalation.FarMetres && ParticlesReady)
                state.Collapsing = collapse.TryBegin(building, state.Ruin, state.Half, away, state.Stage, state.LastHit, state.OwnerId, budget);
        }
        return state;
    }

    internal void AfterDestruct(in DestructState state)
    {
        if (GameManager.IsHeadless) return;
        decals.ReleaseOwner(state.OwnerId);
        if (state.Record >= 0 && state.Record < MaxRecords && records[state.Record].OwnerId == state.OwnerId)
            ClearRecord(state.Record);
        if (!Cosmetic) return;
        float footprintX = state.Half.x * 2f, footprintZ = state.Half.y * 2f;
        float scar = state.TreeRow ? HitEscalation.TreeRowAshDiameter(footprintX, footprintZ)
            : HitEscalation.GroundScarDiameter(footprintX, footprintZ);
        decals.Place(false, state.Scar.ToLocalPosition(), Vector3.up, scar, scar, 1f, Random.Range(0f, 360f), state.Live ? 2f : 0f, 0, true);
        if (state.TreeRow) return;
        uint seed = Deterministic.Hash(Mathf.RoundToInt(state.Ruin.x), Mathf.RoundToInt(state.Ruin.y),
            Mathf.RoundToInt(state.Ruin.z), state.OwnerId);
        if (!state.Live)
        {
            BeginFrameCounters();
            if (rubbleSpawnsThisFrame < MaxRubbleSpawnsPerFrame)
            {
                rubbleSpawnsThisFrame++;
                debris.AddRuinRubble(state.Ruin, state.Half, state.Height, seed, 0, Budget);
            }
            AddRuin(state.Ruin, state.Half, state.Height, HitEscalation.ReplayRuinAge, 0, false, true);
            return;
        }
        if (state.Collapsing)
        {
            if (state.HasDestroyedPrefab) HideFreshVanillaRuin(state.OwnerId, state.Ruin, state.Scar.ToLocalPosition());
            return;
        }
        float width = 2f * Mathf.Max(state.Half.x, state.Half.y);
        PopDust(state.Ruin, state.Half, width, state.Height);
        Land(state.Ruin, state.Half, width, state.Height, state.Stage, state.LastHit, 0, seed);
    }

    private void HideFreshVanillaRuin(int ownerId, GlobalPosition ruin, Vector3 scarLocal)
    {
        if (!BattlefieldGrid.TryGetGridSquare(ruin, out GridSquare square) || square == null || square.obstacles == null) return;
        Transform best = null;
        float bestSq = 9f;
        for (int i = square.obstacles.Count - 1; i >= 0; i--)
        {
            Transform t = square.obstacles[i].Transform;
            if (t == null || t.parent != null) continue;
            if (t.GetComponent<MapBuilding>() != null || t.GetComponent<Unit>() != null) continue;
            Vector3 d = t.position - scarLocal;
            float sq = d.x * d.x + d.z * d.z;
            if (sq < bestSq)
            {
                bestSq = sq;
                best = t;
            }
        }
        if (best != null) collapse.DeferRuinVisual(ownerId, best);
    }

    private void PopDust(GlobalPosition at, Vector2 half, float width, float height)
    {
        BeginFrameCounters();
        if (popDustThisFrame >= MaxPopDustPerFrame) return;
        float distance = Distance(at);
        int tier = HitEscalation.Tier(distance);
        if (tier > 2 || !ParticlesReady) return;
        BuildingFxBudget budget = Budget;
        float load = BuildingFxBudget.ParticleLoadScale(rig.Live, budget.MaxLiveParticles);
        if (load <= 0.15f) return;
        popDustThisFrame++;

        float size = HitEscalation.TierSize(tier), count = HitEscalation.TierCount(tier) * 0.50f * load;
        float spread = Mathf.Clamp(width / 28f, 0.7f, 2.0f);
        Vector3 g = at.AsVector3();
        float maxHalf = Mathf.Max(half.x, half.y);
        collapse.BaseSurge(g, maxHalf * 1.05f, 18f, 36f, 8.5f * spread * size, Mathf.Max(3, Mathf.RoundToInt(14 * count)));
        collapse.Roll(g, maxHalf * 1.1f, 8f, 16f, 8.0f * spread * size, Mathf.Max(3, Mathf.RoundToInt(14 * count)));
        collapse.Haze(g, half, width, height, size, count);
    }

    private void OnLanded(BuildingCollapse.Landing landing) =>
        Land(landing.Center, landing.Half, landing.Width, landing.Height, landing.Stage, landing.LastHit, 0, landing.Seed);

    private void Land(GlobalPosition center, Vector2 half, float width, float height, int stage, float lastHit, int ownerId, uint seed)
    {
        BeginFrameCounters();
        BuildingFxBudget budget = Budget;
        // The host's ruin message can beat a joined player's own collapse, and that already laid the rubble.
        if (rubbleSpawnsThisFrame < MaxRubbleSpawnsPerFrame && !RubbleFromHost(center))
        {
            rubbleSpawnsThisFrame++;
            debris.AddRuinRubble(center, half, height, seed, ownerId, budget);
        }
        AddRuin(center, half, height, 0f, ownerId, false, false);
        float now = Now;
        float dist = Distance(center);
        if (now >= nextAudioQueueAt)
        {
            nextAudioQueueAt = now + AudioQueueCooldown;
            float delay = HitEscalation.SoundDelay(dist);
            Push(Kind.Boom, now + delay, center, width);
            Push(Kind.Shake, now + delay, center, width);
        }
        if (height >= 12f && dist < HitEscalation.MidMetres && now >= nextNeighborDustAt)
            Push(Kind.NeighborDust, now + 0.12f, center, Mathf.Clamp(width * 2.2f, 35f, 85f));
        if (dist < HitEscalation.MidMetres && SecondaryBlastPolicy.ShouldTrigger(height, width, stage, seed, out float blastDelay, out float blastScale))
            Push(Kind.SecondaryBlast, now + blastDelay, center, width * blastScale);
    }

    internal void AddRuin(GlobalPosition at, Vector2 half, float age, bool network) =>
        AddRuin(at, half, 14f, age, 0, network, false);

    private void AddRuin(GlobalPosition at, Vector2 half, float height, float age, int ownerId, bool network, bool replay)
    {
        if (GameManager.IsHeadless || !Cosmetic) return;
        float dedupeSq = BuildingFxBudget.RuinDedupeSq(ruinCount);
        for (int i = 0; i < ruinCount; i++)
        {
            if ((ruins[i].At - at).sqrMagnitude >= dedupeSq) continue;
            if (ruins[i].Replay && network) { ruins[i].Born = Now - age; ruins[i].Replay = false; }
            return;
        }
        int slot = ruinCount < MaxRuins ? ruinCount++ : Oldest();
        Vector2 clampedHalf = new Vector2(Mathf.Clamp(half.x, 3f, 32f), Mathf.Clamp(half.y, 3f, 32f));
        uint seed = Deterministic.Hash(Mathf.RoundToInt(at.x), Mathf.RoundToInt(at.y), Mathf.RoundToInt(at.z), ownerId ^ 0x3b71);
        ruins[slot] = new Ruin
        {
            At = at,
            Half = clampedHalf,
            Height = Mathf.Clamp(height, 4f, 90f),
            Born = Now - age,
            OwnerId = ownerId,
            Seed = seed,
            Replay = replay,
            Remote = network,
        };
        if (network)
            debris.AddRuinRubble(at, clampedHalf, ruins[slot].Height, seed, ownerId, Budget);
    }

    // Only the same building (both machines anchor on its footprint): a wider radius eats a neighbour's rubble.
    private bool RubbleFromHost(GlobalPosition at)
    {
        for (int i = 0; i < ruinCount; i++)
            if (ruins[i].Remote && Now - ruins[i].Born < 30f && (ruins[i].At - at).sqrMagnitude < 9f) return true;
        return false;
    }

    private int Oldest()
    {
        int oldest = 0;
        for (int i = 1; i < ruinCount; i++) if (ruins[i].Born < ruins[oldest].Born) oldest = i;
        return oldest;
    }

    private void Push(Kind kind, float due, GlobalPosition at, float size)
    {
        if (delayedCount >= MaxDelayed) return;
        delayed[delayedCount++] = new Delayed { Kind = kind, Due = due, At = at, Size = size };
    }

    public void Tick(float dt)
    {
        if (GameManager.IsHeadless || Datum.origin == null) return;
        long startStamp = System.Diagnostics.Stopwatch.GetTimestamp();
        float now = Now;
        BuildingFxBudget budget = Budget;
        if (Cosmetic) WarmSceneResources();
        decals.Tick();
        collapse.Tick(budget);
        debris.Tick(dt);
        for (int i = 0; i < MaxClusters; i++)
            if (clusters[i].Open && now - clusters[i].Last >= ClusterIdle) Close(ref clusters[i]);
        for (int i = delayedCount - 1; i >= 0; i--)
        {
            if (delayed[i].Due > now) continue;
            Delayed due = delayed[i];
            delayed[i] = delayed[--delayedCount];
            Fire(due, budget);
        }
        if (now >= nextSmoke)
        {
            nextSmoke = now + SmokeTick;
            Smoke(now, budget);
        }
        lastUpdateMs = (float)((System.Diagnostics.Stopwatch.GetTimestamp() - startStamp) * 1000.0 /
            System.Diagnostics.Stopwatch.Frequency);
    }

    // Stagger one-time prefab/mesh/decal initialization over idle startup frames so the first massive nuclear salvo never hitches.
    private void WarmSceneResources()
    {
        if (!rig.IsWarmed)
        {
            rig.WarmStep(FxBus.Scales.Particles, 2);
            return;
        }
        if (!debris.IsWarmed)
        {
            debris.WarmAssets();
            return;
        }
        decals.WarmPoolStep(2);
    }

    public void LateTick(float dt)
    {
        if (GameManager.IsHeadless || Datum.origin == null) return;
        if (ruinCount == 0 && collapse.Active == 0 && !debris.HasAnyActive && (recordByOwnerId.Count == 0 || !AnyBurning()))
        {
            lastRenderMs = 0f;
            return;
        }
        using (FxBus.Time(EffectId))
        {
            long startStamp = System.Diagnostics.Stopwatch.GetTimestamp();
            Camera cam = WorldEffectCamera.Main;
            BuildingFxBudget budget = Budget;
            debris.BeginFrameOverlays(cam, budget);
            collapse.Draw();
            if (Cosmetic && cam != null) EmitFrameOverlays(cam, budget);
            debris.DrawAndApplyLights(cam, budget);
            lastRenderMs = (float)((System.Diagnostics.Stopwatch.GetTimestamp() - startStamp) * 1000.0 /
                System.Diagnostics.Stopwatch.Frequency);
        }
    }

    private void EmitFrameOverlays(Camera cam, BuildingFxBudget budget)
    {
        if (ruinCount == 0 && !AnyBurning()) return;
        float now = Now;
        float night = LightPoints.NightLevel();
        bool wantLight = night > 0.08f && budget.PointLights > 0;
        float nightBoost = 1f + night * 0.9f;
        Vector3 originShift = Datum.origin.position;
        Vector3 camPos = cam.transform.position;
        Vector3 camForward = cam.transform.forward;
        float cullSq = budget.GlowCullMetres * budget.GlowCullMetres;

        // Glowing ember beds nestled in hot/warm ruins.
        for (int i = 0; i < ruinCount; i++)
        {
            bool wantGlow = debris.HasGlowCapacity;
            if (!wantGlow && !wantLight) break;
            ref Ruin ruin = ref ruins[i];
            float age = now - ruin.Born;
            float ember = HitEscalation.RuinEmberIntensity(age, night);
            if (ember <= 0.03f) continue;

            Vector3 localCenter = ruin.At.AsVector3() + originShift + Vector3.up * 1.4f;
            Vector3 toRuin = localCenter - camPos;
            if (toRuin.sqrMagnitude > cullSq) continue;
            bool inFront = Vector3.Dot(camForward, toRuin) > -18f;
            if (!inFront && !wantLight) continue;

            float pulse = 0.78f + 0.22f * Mathf.PerlinNoise((ruin.Seed & 0x3FFu) * 0.03f, now * 2.4f);
            float width = 2f * Mathf.Max(ruin.Half.x, ruin.Half.y);
            if (wantGlow && inFront)
            {
                float glowSize = Mathf.Clamp(width * 0.28f, 3.8f, 10.5f) * Mathf.Clamp01(ember * 0.6f + 0.45f);
                float alpha = Mathf.Clamp(ember * 0.22f * pulse, 0f, 0.34f);
                debris.PushGlow(localCenter, glowSize, new Color(1f, 0.40f, 0.08f, alpha));
                if (age < HitEscalation.HotRuinSeconds && debris.HasGlowCapacity)
                {
                    float offAngle = Deterministic.UnitFloat(ruin.Seed) * Mathf.PI * 2f;
                    Vector3 sub = localCenter + new Vector3(Mathf.Cos(offAngle) * ruin.Half.x * 0.28f, 0.5f, Mathf.Sin(offAngle) * ruin.Half.y * 0.28f);
                    debris.PushGlow(sub, glowSize * 0.58f, new Color(1f, 0.64f, 0.18f, alpha * 0.78f));
                }
            }
            if (wantLight && age < HitEscalation.HotRuinSeconds)
            {
                // Gate URP additional point lights to twilight/night so daylight frames pay zero extra forward-light passes on lit smoke.
                debris.OfferLight(localCenter + Vector3.up * 6.0f, Mathf.Clamp(width * 2.8f, 55f, 92f),
                    (10f + night * 48f) * ember * pulse, new Color(1f, 0.42f, 0.08f), 1.0f);
            }
        }

        // Flickering orange interior-fire glows on damaged burning facades (Stages 3-4).
        for (int i = 0; i < MaxRecords; i++)
        {
            bool wantGlow = debris.HasGlowCapacity;
            if (!wantGlow && !wantLight) break;
            ref Record record = ref records[i];
            if (record.Owner == null || record.Stage < 3 || record.BreachCount <= 0) continue;
            float intensity = record.Stage >= 4 ? 1.0f : 0.72f;
            for (int b = 0; b < record.BreachCount; b++)
            {
                GetBreach(record, b, out GlobalPosition bp, out Vector3 bn);
                Vector3 localPos = bp.AsVector3() + originShift + bn * 0.9f;
                Vector3 toPos = localPos - camPos;
                if (toPos.sqrMagnitude > cullSq) continue;
                bool inFront = Vector3.Dot(camForward, toPos) > -18f;
                if (!inFront && (!wantLight || b > 0)) continue;
                float flicker = 0.72f + 0.28f * Mathf.PerlinNoise((record.OwnerId & 0x3FF) * 0.05f + b * 7.1f, now * 4.5f);
                if (wantGlow && inFront)
                {
                    float size = (record.Stage >= 4 ? 6.0f : 4.4f) * (0.9f + 0.2f * flicker);
                    float alpha = Mathf.Clamp(0.22f * intensity * flicker * nightBoost, 0f, 0.36f);
                    debris.PushGlow(localPos, size, new Color(1f, 0.46f, 0.11f, alpha));
                }
                if (b == 0 && wantLight)
                    debris.OfferLight(localPos + bn * 3.5f + Vector3.up * 2.0f, record.Stage >= 4 ? 80f : 60f,
                        (12f + night * 52f) * intensity * flicker, new Color(1f, 0.44f, 0.09f), 1.35f);
            }
        }
    }

    private void Fire(in Delayed due, BuildingFxBudget budget)
    {
        Vector3 local = due.At.ToLocalPosition();
        switch (due.Kind)
        {
            case Kind.Drizzle:
                if (!ParticlesReady) return;
                for (int i = 0; i < 2; i++)
                    rig.Emit(BuildingFxRig.Fx.Curtain, due.At.AsVector3() + Random.insideUnitSphere * due.Size * 0.3f,
                        Vector3.down * 2f, Random.Range(3.5f, 6.5f), Random.Range(3.5f, 5.5f), new Color32(162, 152, 138, 200));
                break;
            case Kind.Boom:
                if (WorldEffectCamera.DistanceTo(local) > 6000f) return;
                AudioClip clip = SfxClips.Get("building-collapse");
                if (clip == null || !FxVoiceBus.TryOneShot(clip.length)) return;
                if (Datum.origin == null) return;
                AudioSource source = Voice();
                source.transform.position = local;
                source.pitch = Random.Range(0.86f, 1.08f);
                source.PlayOneShot(clip, Mathf.Clamp(due.Size / 28f, 0.5f, 1f));
                break;
            case Kind.Shake:
                WorldEffectCamera.Shake(local, 1750f, Mathf.Clamp(due.Size / 32f, 0.45f, 0.9f));
                break;
            case Kind.SecondaryBlast:
                TriggerSecondaryBlast(due.At, due.Size, budget);
                break;
            case Kind.NeighborDust:
                ShakeNeighborBuildings(due.At, due.Size);
                break;
        }
    }

    private void TriggerSecondaryBlast(GlobalPosition at, float size, BuildingFxBudget budget)
    {
        float now = Now;
        if (now < nextSecondaryBlastAt) return;
        nextSecondaryBlastAt = now + SecondaryBlastCooldown;
        float dist = Distance(at);
        int tier = HitEscalation.Tier(dist);
        if (tier > 2 || !ParticlesReady) return;
        float load = Mathf.Max(0.35f, BuildingFxBudget.ParticleLoadScale(rig.Live, budget.MaxLiveParticles));
        Vector3 g = at.AsVector3() + Vector3.up * 2.2f;
        float scale = Mathf.Clamp(size / 26f, 0.7f, 1.85f);

        rig.Emit(BuildingFxRig.Fx.Flash, g, Vector3.zero, 28f * scale, 0.28f, FlashCol);
        for (int f = 0; f < 3; f++)
            rig.Emit(BuildingFxRig.Fx.Fireball, g + Random.insideUnitSphere * (3f * scale),
                Vector3.up * Random.Range(7f, 15f) + Random.insideUnitSphere * 5f,
                Random.Range(9f, 15f) * scale, Random.Range(1.4f, 2.3f), Flame);
        int smokeCount = Mathf.Max(2, Mathf.RoundToInt(4 * load));
        for (int s = 0; s < smokeCount; s++)
            rig.Emit(BuildingFxRig.Fx.Dark, g + Vector3.up * 3f,
                Vector3.up * Random.Range(9f, 15f) + Random.insideUnitSphere * 3f,
                Random.Range(10f, 16f) * scale, Random.Range(11f, 16f), SmokeOilyBlack);
        if (tier <= 1)
        {
            int droplets = Mathf.Max(4, Mathf.RoundToInt((tier == 0 ? 10 : 5) * load));
            for (int d = 0; d < droplets; d++)
                rig.Emit(BuildingFxRig.Fx.Droplets, g,
                    (Random.insideUnitSphere + Vector3.up * 1.1f).normalized * Random.Range(16f, 38f),
                    Random.Range(1.2f, 2.4f), Random.Range(1.4f, 2.6f), Spark);
            int embers = Mathf.Max(4, Mathf.RoundToInt(10 * load));
            for (int e = 0; e < embers; e++)
                rig.Emit(BuildingFxRig.Fx.Embers, g, Vector3.up * Random.Range(6f, 14f) + Random.insideUnitSphere * 6f,
                    Random.Range(0.4f, 0.85f), Random.Range(2.5f, 4.8f), Ember);
            debris.SpawnDebrisBurst(g, Vector3.up, at.y - 0.3f, tier == 0 ? 7 : 4, 12f, 28f, scale * 0.85f, true, budget);
            debris.AddTransientGlow(g, 10f * scale, 28f * scale, 1.35f, new Color(1f, 0.56f, 0.14f, 0.95f));
        }

        float soundDelay = HitEscalation.SoundDelay(dist);
        Push(Kind.Boom, now + soundDelay, at, size * 0.85f);
        Push(Kind.Shake, now + soundDelay, at, size * 0.7f);
    }

    private void ShakeNeighborBuildings(GlobalPosition at, float radius)
    {
        float now = Now;
        if (now < nextNeighborDustAt || !ParticlesReady) return;
        nextNeighborDustAt = now + NeighborDustCooldown;
        Vector3 local = at.ToLocalPosition();
        int count = Physics.OverlapSphereNonAlloc(local, radius, neighborOverlap, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
        int shaken = 0;
        for (int i = 0; i < count && shaken < neighborSeen.Length; i++)
        {
            Collider c = neighborOverlap[i];
            if (c == null) continue;
            MapBuilding map = c.GetComponentInParent<MapBuilding>();
            if (map == null || System.Array.IndexOf(neighborSeen, map, 0, shaken) >= 0) continue;
            neighborSeen[shaken++] = map;
            Bounds b = c.bounds;
            for (int p = 0; p < 2; p++)
            {
                Vector3 edge = new Vector3(Random.Range(b.min.x, b.max.x), b.max.y, Random.Range(b.min.z, b.max.z));
                rig.Emit(BuildingFxRig.Fx.Curtain, edge.ToGlobalPosition().AsVector3(), Vector3.down * 1.6f + Random.insideUnitSphere,
                    Random.Range(5f, 8.5f), Random.Range(3.0f, 5.0f), DustPall);
            }
        }
        System.Array.Clear(neighborOverlap, 0, count);
        System.Array.Clear(neighborSeen, 0, shaken);
    }

    private static Color32 SmokeColor(RuinSmokeKind kind)
    {
        switch (kind)
        {
            case RuinSmokeKind.OilyBlack: return SmokeOilyBlack;
            case RuinSmokeKind.CharredGrey: return SmokeCharredGrey;
            default: return SmokeSmolderAsh;
        }
    }

    private void Smoke(float now, BuildingFxBudget fxBudget)
    {
        if (!Cosmetic || (ruinCount == 0 && !AnyWounded()) || !ParticlesReady) return;
        Camera cam = WorldEffectCamera.Main;
        Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
        Vector3 camForward = cam != null ? cam.transform.forward : Vector3.forward;
        bool hasCam = cam != null;
        Vector3 originShift = Datum.origin != null ? Datum.origin.position : Vector3.zero;
        Vector3 wind = NetworkSceneSingleton<LevelInfo>.i != null ? NetworkSceneSingleton<LevelInfo>.i.GetWind() : Vector3.zero;
        rig.SyncWind(wind);

        float night = LightPoints.NightLevel();
        int live = rig.Live;
        float loadScale = BuildingFxBudget.ParticleLoadScale(live, fxBudget.MaxLiveParticles);
        int tick = smokeTickCounter++;
        int parity = tick & 1;

        int budget = fxBudget.SmokeBudget;
        int flameBudget = fxBudget.FlameEmittersPerTick;
        int maxSkyline = Mathf.Min(MaxSkyline, fxBudget.SkylineColumns);
        float skySpacing = BuildingFxBudget.SkylineSpacingMetres(ruinCount);
        float skySpacingSq = skySpacing * skySpacing;
        float smokeRadiusSq = smokeRadius * smokeRadius;
        int skylineCount = 0;

        // Pass 1: prune expired ruins and elect top spatially-separated skyline smoke pillars across the warzone.
        for (int i = 0; i < ruinCount; i++)
        {
            ref Ruin ruin = ref ruins[i];
            float age = now - ruin.Born;
            if (HitEscalation.RuinPuffsPerTick(age) <= 0f)
            {
                ruins[i--] = ruins[--ruinCount];
                continue;
            }
            ruinHasSkyline[i] = false;
            Vector3 localPos = ruin.At.AsVector3() + originShift;
            float distSq = hasCam ? (localPos - camPos).sqrMagnitude : 4000000f;
            if (distSq > smokeRadiusSq) continue;
            float distance = hasCam ? Mathf.Sqrt(distSq) : 2000f;

            float width = 2f * Mathf.Max(ruin.Half.x, ruin.Half.y);
            float skyScore = HitEscalation.SkylineSmokeScore(age, width, distance, smokeRadius);
            if (skyScore > 0.05f && maxSkyline > 0)
            {
                RuinSmokeKind kind = BuildingFxBudget.SmokeKindFor(age, ruin.Height, ruin.Seed);
                OfferSkylineCandidate(ruin.At.AsVector3(), width, skyScore, kind, i, age < HitEscalation.HotRuinSeconds,
                    skySpacingSq, maxSkyline, ref skylineCount);
            }
        }

        for (int i = 0; i < MaxRecords && maxSkyline > 0; i++)
        {
            ref Record record = ref records[i];
            if (record.Owner == null || record.Stage < 3 || record.BreachCount <= 0) continue;
            GetBreach(record, 0, out GlobalPosition primaryPos, out _);
            Vector3 localPos = primaryPos.AsVector3() + originShift;
            float distSq = hasCam ? (localPos - camPos).sqrMagnitude : 4000000f;
            if (distSq > smokeRadiusSq) continue;
            float distance = hasCam ? Mathf.Sqrt(distSq) : 2000f;
            float width = Mathf.Max(14f, record.Height * 0.7f);
            float skyScore = HitEscalation.SkylineSmokeScore(10f, width, distance, smokeRadius) *
                (record.Stage >= 4 ? 1.25f : 0.9f);
            if (skyScore > 0.05f)
            {
                RuinSmokeKind kind = record.Stage >= 4 ? RuinSmokeKind.OilyBlack : RuinSmokeKind.CharredGrey;
                OfferSkylineCandidate(primaryPos.AsVector3(), width, skyScore, kind, -1, true,
                    skySpacingSq, maxSkyline, ref skylineCount);
            }
        }

        // Emit cohesive wind-sheared warzone skyline columns first (alternating parity keeps dense overlap at half particle cost).
        for (int s = 0; s < skylineCount; s++)
        {
            int rIdx = skylineRuinIndex[s];
            if (rIdx >= 0 && rIdx < ruinCount) ruinHasSkyline[rIdx] = true;

            bool due = loadScale > 0f ? ((s & 1) == parity) : ((s & 3) == (tick & 3));
            Vector3 anchor = skylinePositions[s] + Vector3.up * 2.6f;
            float width = skylineWidths[s];
            if (due)
            {
                Vector3 drift = Vector3.up * Random.Range(5.8f, 8.2f) + wind * 0.42f + Random.insideUnitSphere * 0.7f;
                float pillarSize = Mathf.Clamp(width * 0.58f, 12f, 22f);
                rig.Emit(BuildingFxRig.Fx.SkylineColumn, anchor, drift, pillarSize, Random.Range(16f, 22f), SmokeColor(skylineKinds[s]));
            }

            // Guarantee visible foreground skyline ruins always get fire & ember cores first even with 250+ ruins active.
            if (skylineHot[s] && flameBudget > 0 && rIdx >= 0)
            {
                Vector3 toAnchor = (anchor + originShift) - camPos;
                float distSq = hasCam ? toAnchor.sqrMagnitude : 1000000f;
                if (distSq < HitEscalation.MidMetres * HitEscalation.MidMetres &&
                    (!hasCam || distSq < 65f * 65f || Vector3.Dot(camForward, toAnchor) > -15f))
                {
                    flameBudget--;
                    float flameSz = Mathf.Clamp(width * 0.14f, 2.6f, 5.4f);
                    Vector3 fireAt = skylinePositions[s] + Vector3.up * 2.2f;
                    rig.Emit(BuildingFxRig.Fx.Flame, fireAt, Vector3.up * Random.Range(3.2f, 6.0f),
                        flameSz, Random.Range(0.65f, 1.1f), Flame);
                    rig.Emit(BuildingFxRig.Fx.Flame, fireAt + Random.insideUnitSphere * 1.4f,
                        Vector3.up * Random.Range(3.8f, 6.6f), flameSz * 0.78f, Random.Range(0.55f, 0.95f), Flame);
                    int embers = night > 0.35f ? 2 : 1;
                    for (int e = 0; e < embers; e++)
                        rig.Emit(BuildingFxRig.Fx.Embers, fireAt, Vector3.up * Random.Range(4.0f, 9.5f) + Random.insideUnitSphere * 2.2f,
                            Random.Range(0.28f, 0.65f), Random.Range(2.2f, 4.0f), Ember);
                }
            }
        }

        // Pass 2: local ruin flames, embers, and secondary smoke for non-pillar ruins (view-culled and bounded by live load).
        for (int i = 0; i < ruinCount && budget > 0; i++)
        {
            ref Ruin ruin = ref ruins[i];
            float age = now - ruin.Born;
            float rate = HitEscalation.RuinPuffsPerTick(age);
            if (rate <= 0f) continue;

            Vector3 localPos = ruin.At.AsVector3() + originShift;
            Vector3 toRuin = localPos - camPos;
            float distSq = hasCam ? toRuin.sqrMagnitude : 4000000f;
            if (distSq > smokeRadiusSq) continue;
            float distance = hasCam ? Mathf.Sqrt(distSq) : 2000f;
            if (hasCam && distSq > 65f * 65f && Vector3.Dot(camForward, toRuin) < -0.2f * distance) continue;

            int tier = HitEscalation.Tier(distance);
            float width = 2f * Mathf.Max(ruin.Half.x, ruin.Half.y);
            bool hot = age < HitEscalation.HotRuinSeconds;
            bool warm = age < HitEscalation.WarmRuinSeconds;
            bool crowned = ruinHasSkyline[i];

            ruin.Accum += rate * HitEscalation.TierCount(tier);
            if (ruin.Accum < 1f) continue;

            float size = HitEscalation.TierSize(tier);
            RuinSmokeKind kind = BuildingFxBudget.SmokeKindFor(age, ruin.Height, ruin.Seed);
            Color32 colour = SmokeColor(kind);
            float scale = hot ? 0.95f : warm ? 0.78f : 0.60f;
            float puffSize = Mathf.Min(24f, Mathf.Clamp(0.46f * width, 10f, 30f) * 0.5f * scale * size);

            for (; ruin.Accum >= 1f && budget > 0; ruin.Accum -= 1f, budget--)
            {
                Vector3 at = ruin.At.AsVector3() + new Vector3(Random.Range(-ruin.Half.x, ruin.Half.x) * 0.45f, 2.0f,
                    Random.Range(-ruin.Half.y, ruin.Half.y) * 0.45f);

                // Skip redundant dark smoke on ruins already crowned with a towering SkylineColumn.
                // In mass-destroyed cities (40+ ruins), thin out secondary ruin smoke so skyline plumes carry the warzone look cheaply.
                float secondaryChance = ruinCount >= 40 ? loadScale * 0.45f : loadScale;
                if (!crowned && secondaryChance > 0.05f && (secondaryChance >= 0.99f || Random.value <= secondaryChance))
                {
                    BuildingFxRig.Fx fx = kind == RuinSmokeKind.OilyBlack ? BuildingFxRig.Fx.RuinDark : BuildingFxRig.Fx.RuinPlume;
                    rig.Emit(fx, at, Vector3.up * Random.Range(4.4f, 6.8f) + wind * 0.38f, puffSize,
                        hot ? Random.Range(10f, 15f) : Random.Range(8f, 13f), colour);
                }

                if (!crowned && hot && tier <= 1 && flameBudget > 0)
                {
                    flameBudget--;
                    float flameSz = Mathf.Clamp(width * 0.14f, 2.6f, 5.4f);
                    rig.Emit(BuildingFxRig.Fx.Flame, at + Vector3.up * 0.4f, Vector3.up * Random.Range(3.2f, 6.0f),
                        flameSz, Random.Range(0.65f, 1.1f), Flame);
                    int embers = night > 0.35f ? 2 : 1;
                    for (int e = 0; e < embers; e++)
                        rig.Emit(BuildingFxRig.Fx.Embers, at, Vector3.up * Random.Range(4.0f, 9.5f) + Random.insideUnitSphere * 2.2f,
                            Random.Range(0.28f, 0.65f), Random.Range(2.2f, 4.0f), Ember);
                }

                // Short-lived post-collapse settling dust (6 s max so charred skeletons & fires stay sharp).
                if (age < 6f && tier <= 1 && loadScale > 0.35f)
                {
                    Vector3 pallAt = ruin.At.AsVector3() + new Vector3(Random.Range(-ruin.Half.x, ruin.Half.x) * 1.2f, 2.4f,
                        Random.Range(-ruin.Half.y, ruin.Half.y) * 1.2f);
                    rig.Emit(BuildingFxRig.Fx.Curtain, pallAt, wind * 0.3f + Vector3.up * Random.Range(0.5f, 1.3f),
                        Mathf.Clamp(width * 0.50f, 8f, 15f) * size, Random.Range(3.2f, 5.0f), DustPall);
                }
            }
        }

        // Pass 3: Wounded & burning standing buildings across up to 3 breach points each.
        for (int i = 0; i < MaxRecords && budget > 0; i++)
        {
            ref Record record = ref records[i];
            if (record.Owner == null || record.Stage < 2 || record.BreachCount <= 0) continue;
            if (record.Stage == 2 && now - record.LastWear > 120f) continue;

            GetBreach(record, 0, out GlobalPosition primaryPos, out _);
            Vector3 localPos = primaryPos.AsVector3() + originShift;
            Vector3 toRec = localPos - camPos;
            float distSq = hasCam ? toRec.sqrMagnitude : 4000000f;
            if (distSq > smokeRadiusSq) continue;
            float distance = hasCam ? Mathf.Sqrt(distSq) : 2000f;
            if (hasCam && distSq > 65f * 65f && Vector3.Dot(camForward, toRec) < -0.2f * distance) continue;

            int tier = HitEscalation.Tier(distance);
            float size = HitEscalation.TierSize(tier);
            int breaches = tier <= 1 ? record.BreachCount : 1;

            for (int b = 0; b < breaches && budget > 0; b++)
            {
                GetBreach(record, b, out GlobalPosition bp, out Vector3 bn);
                Vector3 at = bp.AsVector3() + bn * 1.6f;
                Vector3 rise = Vector3.up * Random.Range(3.8f, 6.8f) + wind * 0.42f;
                if (record.Stage == 2)
                {
                    if (loadScale > 0.1f && (loadScale >= 0.99f || Random.value <= loadScale))
                        rig.Emit(BuildingFxRig.Fx.Plume, at, rise, Mathf.Min(20f, Random.Range(6f, 10f) * 0.5f * size), 9.5f, SmokeSmolderAsh);
                    budget--;
                    continue;
                }
                float grow = record.Stage >= 4 ? 1.28f : 1f;
                float darkSize = Mathf.Min(24f, Random.Range(9f, 15f) * 0.5f * grow * size);
                if (loadScale > 0.05f && (loadScale >= 0.99f || Random.value <= loadScale))
                    rig.Emit(BuildingFxRig.Fx.Dark, at, rise, darkSize, 11.5f, record.Stage >= 4 ? SmokeOilyBlack : SmokeCharredGrey);
                budget--;
                if ((tier == 0 || distance < 2400f) && flameBudget > 0)
                {
                    flameBudget--;
                    rig.Emit(BuildingFxRig.Fx.Flame, at, rise * 0.55f + Vector3.up * 2.0f, Mathf.Clamp(3.6f * grow, 2.6f, 5.4f), Random.Range(0.60f, 1.05f), Flame);
                    int embers = night > 0.35f ? 2 : 1;
                    for (int e = 0; e < embers && budget > 0; e++)
                        rig.Emit(BuildingFxRig.Fx.Embers, at, rise + Random.insideUnitSphere * 2.4f, Random.Range(0.32f, 0.68f), Random.Range(2.2f, 4.2f), Ember);
                }
            }

            if (record.Stage >= 4 && now >= record.NextDrizzle && tier <= 1 && record.Collider != null && budget > 0 && loadScale > 0.25f)
            {
                record.NextDrizzle = now + 1.6f;
                Bounds bnd = record.Collider.bounds;
                for (int d = 0; d < 4; d++)
                {
                    Vector3 edge = new Vector3(Random.Range(bnd.min.x, bnd.max.x), bnd.max.y, Random.Range(bnd.min.z, bnd.max.z));
                    bool chunk = d >= 2;
                    rig.Emit(chunk ? BuildingFxRig.Fx.Chunks : BuildingFxRig.Fx.Curtain, edge.ToGlobalPosition().AsVector3(),
                        chunk ? Random.insideUnitSphere * 3.5f : Vector3.down * 2f,
                        chunk ? Random.Range(0.45f, 1.1f) : Random.Range(4.2f, 7.0f), chunk ? 2.4f : 3.8f,
                        chunk ? BuildingFxRig.Debris() : DustPall);
                }
            }
        }

        smokeRadius = (budget <= 0 || loadScale <= 0.1f)
            ? Mathf.Max(MinSmokeRadius, smokeRadius * 0.92f)
            : Mathf.Min(HitEscalation.FarMetres, smokeRadius * 1.05f);
    }

    private void OfferSkylineCandidate(
        Vector3 globalPos, float width, float score, RuinSmokeKind kind, int ruinIndex, bool hot,
        float minSpacingSq, int cap, ref int count)
    {
        for (int i = 0; i < count; i++)
        {
            float dx = skylinePositions[i].x - globalPos.x;
            float dz = skylinePositions[i].z - globalPos.z;
            if (dx * dx + dz * dz < minSpacingSq)
            {
                if (score > skylineScores[i])
                {
                    skylinePositions[i] = globalPos;
                    skylineWidths[i] = width;
                    skylineScores[i] = score;
                    skylineKinds[i] = kind;
                    skylineRuinIndex[i] = ruinIndex;
                    skylineHot[i] = hot;
                }
                return;
            }
        }

        if (count < cap)
        {
            skylinePositions[count] = globalPos;
            skylineWidths[count] = width;
            skylineScores[count] = score;
            skylineKinds[count] = kind;
            skylineRuinIndex[count] = ruinIndex;
            skylineHot[count] = hot;
            count++;
            return;
        }

        int worst = 0;
        for (int i = 1; i < count; i++)
            if (skylineScores[i] < skylineScores[worst]) worst = i;
        if (score > skylineScores[worst])
        {
            skylinePositions[worst] = globalPos;
            skylineWidths[worst] = width;
            skylineScores[worst] = score;
            skylineKinds[worst] = kind;
            skylineRuinIndex[worst] = ruinIndex;
            skylineHot[worst] = hot;
        }
    }

    private bool AnyWounded() => woundedCount > 0;

    private bool AnyBurning() => burningCount > 0;

    private static Vector3 Flat(Vector3 v, Vector3 fallback)
    {
        v.y = 0f;
        return v.sqrMagnitude > 0.0001f ? v.normalized : fallback;
    }
}
