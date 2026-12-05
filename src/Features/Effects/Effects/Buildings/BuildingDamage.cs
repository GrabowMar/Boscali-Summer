using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Effects.Configuration;
using BoscaliSummer.Features.Effects.Fire;

namespace BoscaliSummer.Features.Effects.Buildings
{
    // Client-side building damage: breach decals and debris on hits, wear that escalates to smoke and fire,
    // a proxy collapse on death, and long-lived ruin smoke. Everything is pooled; nothing touches meshes.
    // Runs after CameraStateManager (order 2) so the collapse proxy is drawn with the post-origin-shift matrix.
    [DefaultExecutionOrder(10)]
    internal sealed class BuildingDamage : MonoBehaviour, ISceneService, IClientEffect
    {
        internal struct DestructState
        {
            internal bool Valid, Live, TreeRow, Collapsing;
            internal GlobalPosition Ruin, Scar;
            internal Vector2 Half;
            internal int Stage, Record, OwnerId;
            internal float LastHit;
        }

        private struct Record
        {
            internal GameObject Owner;
            internal int OwnerId;
            internal MapBuilding MapBuilding;
            internal Building UnitBuilding;
            internal Collider Collider;
            internal float Wear, GunWear, LastHit, LastWear, NextDrizzle;
            internal int Hits, Stage;
            internal GlobalPosition Breach;
            internal Vector3 Normal, Away;
        }

        private struct Ruin { internal GlobalPosition At; internal Vector2 Half; internal float Born, Accum; internal bool Replay; }
        private struct Cluster { internal GlobalPosition Center; internal GameObject Owner; internal float Last; internal int Rounds, Record; internal bool Open; }
        private enum Kind : byte { Drizzle, Boom, Shake }
        private struct Delayed { internal float Due; internal Kind Kind; internal GlobalPosition At; internal float Size; }

        private const int MaxRecords = 96, MaxRuins = 256, MaxClusters = 16, MaxDelayed = 32, SmokeBudget = 60, BlastVisuals = 8;
        private const float SmokeTick = 0.5f, ClusterIdle = 0.2f, GunRange = 1800f, RuinDedupe = 64f, MinSmokeRadius = 1200f;
        private static readonly Color32 Concrete = new Color32(200, 185, 160, 220);
        private static readonly Color32 Ember = new Color32(255, 150, 60, 255);
        private static readonly Color32 Flame = new Color32(255, 130, 35, 175);
        private static readonly Color32 Spark = new Color32(255, 210, 140, 255);

        internal static BuildingDamage Active { get; private set; }
        public string EffectId => "building-damage";

        private readonly Record[] records = new Record[MaxRecords];
        private readonly Ruin[] ruins = new Ruin[MaxRuins];
        private readonly Cluster[] clusters = new Cluster[MaxClusters];
        private readonly Delayed[] delayed = new Delayed[MaxDelayed];
        private readonly Collider[] overlap = new Collider[16];
        private readonly Collider[] blast = new Collider[256];
        private readonly GameObject[] blastSeen = new GameObject[64];
        private readonly MapBuilding[] blastMaps = new MapBuilding[64];
        private readonly Building[] blastUnits = new Building[64];
        private readonly float[] blastDistances = new float[64];
        private readonly bool[] blastFlags = new bool[64];
        private readonly List<Collider> colliderScratch = new List<Collider>(16);
        private readonly BuildingFxRig rig = new BuildingFxRig();
        private readonly DamageDecals decals = new DamageDecals();
        private readonly AudioSource[] voices = new AudioSource[2];
        private BuildingCollapse collapse;
        private EffectsSettings settings;
        private int ruinCount, delayedCount, voice;
        private float nextSmoke, smokeRadius = HitEscalation.FarMetres;

        internal void Configure(EffectsSettings fx, FireVisualsManager _)
        {
            settings = fx;
        }

        private void Awake()
        {
            Active = this;
            collapse = new BuildingCollapse(rig, OnLanded);
        }

        // Voices live under Datum.origin so origin shifts carry them; they die with the scene and are rebuilt lazily.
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
            if (SoundManager.i != null) source.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
            voices[index] = source;
            return source;
        }

        private void OnDestroy()
        {
            rig.Reset();
            decals.DestroyAll();
            foreach (AudioSource source in voices) if (source != null) Destroy(source.gameObject);
            if (Active == this) Active = null;
        }

        public void ResetForScene()
        {
            System.Array.Clear(records, 0, records.Length);
            System.Array.Clear(clusters, 0, clusters.Length);
            ruinCount = delayedCount = 0;
            collapse.Clear();
            decals.Clear();
            ScorchDecalMaterialResolver.ResetForScene();
            rig.Reset();
            smokeRadius = HitEscalation.FarMetres;
            nextSmoke = 0f;
        }

        public void ReleaseFx()
        {
            System.Array.Clear(records, 0, records.Length);
            System.Array.Clear(clusters, 0, clusters.Length);
            ruinCount = delayedCount = 0;
            collapse.Clear();
            decals.DestroyAll();
            rig.Reset();
            smokeRadius = HitEscalation.FarMetres;
            nextSmoke = 0f;
        }

        public void DescribeFx(IDictionary<string, object> state)
        {
            int tracked = 0;
            foreach (Record record in records) if (record.Owner != null) tracked++;
            state["records"] = tracked;
            state["ruins"] = ruinCount;
            state["collapses"] = collapse.Active;
            state["decals"] = decals.Active;
            state["particles"] = rig.Live;
            state["smokeRadius"] = Mathf.RoundToInt(smokeRadius);
        }

        private bool Cosmetic => !GameManager.IsHeadless && settings != null && settings.ImpactScorchEnabled.Value;
        private bool ParticlesReady => !GameManager.IsHeadless && rig.Ensure(FxBus.Scales.Particles);
        private static float Now => Time.timeSinceLevelLoad;
        private static float Distance(GlobalPosition at) => WorldEffectCamera.DistanceTo(at.ToLocalPosition());

        // ---------------------------------------------------------------- hits

        internal void Shockwave(MapBuilding building, Vector3 origin, float blastEffectScale, float blastPower)
        {
            if (!Cosmetic || building == null || blastPower < HitEscalation.MinBlastPower) return;
            Hit(building.gameObject, building, null, origin, HitEscalation.ShockDamage(blastEffectScale, blastPower), blastPower, true);
        }

        // Yields above 200 never reach TakeShockwave on clients; find the buildings in reach ourselves.
        internal void Blast(GlobalPosition at, float yield)
        {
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

            // Award breach visuals to the closest BlastVisuals buildings rather than arbitrary PhysX BVH order.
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
            for (int i = 0; i < seen; i++)
                Hit(blastSeen[i], blastMaps[i], blastUnits[i], local, HitEscalation.BlastDamage(yield, blastDistances[i]), power, blastFlags[i]);

            System.Array.Clear(blastSeen, 0, seen);
            System.Array.Clear(blastMaps, 0, seen);
            System.Array.Clear(blastUnits, 0, seen);
        }

        // Autocannon / tank / artillery HE shell direct hit.
        internal void ShellImpact(GlobalPosition at, float blastDamage, float pierceDamage)
        {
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
            int ownerId = building.GetInstanceID();
            decals.ReleaseOwner(ownerId);
            int idx = Find(building.gameObject);
            int stage = 0;
            float lastHit = -999f;
            if (idx >= 0)
            {
                stage = records[idx].Stage;
                lastHit = records[idx].LastHit;
                records[idx] = default;
            }
            if (!Cosmetic || GameManager.IsHeadless) return;
            if (!BuildingFootprint.TryVisibleBounds(building.gameObject, out Bounds bounds)) return;
            Vector2 half = new Vector2(Mathf.Max(3f, bounds.extents.x), Mathf.Max(3f, bounds.extents.z));
            float width = 2f * Mathf.Max(half.x, half.y);
            Vector3 ground = new Vector3(bounds.center.x, bounds.min.y + 0.2f, bounds.center.z);
            float scar = HitEscalation.GroundScarDiameter(half.x * 2f, half.y * 2f);
            decals.Place(false, ground, Vector3.up, scar, scar, 1f, Random.Range(0f, 360f), 2f, 0, true);
            GlobalPosition center = new Vector3(bounds.center.x, bounds.min.y + 0.5f, bounds.center.z).ToGlobalPosition();
            if (Distance(center) < HitEscalation.FarMetres)
                PopDust(center, half, width);
            AddRuin(center, half, Time.timeSinceLevelLoad <= 10f ? HitEscalation.ReplayRuinAge : 0f, false, false);
        }

        internal void BuildingUnitRepaired(Building building)
        {
            if (building == null) return;
            decals.ReleaseOwner(building.GetInstanceID());
            int idx = Find(building.gameObject);
            if (idx >= 0) records[idx] = default;
        }

        private void Hit(GameObject owner, MapBuilding map, Building unit, Vector3 origin, float damage, float power, bool visuals)
        {
            if (owner == null) return;
            int index = FindOrCreate(owner, map, unit);
            ref Record record = ref records[index];
            if (record.Hits > 0 && !HitEscalation.ShouldCount(record.LastHit, Now)) return;
            if (!TryComputeBounds(owner, ref record.Collider, out Bounds bounds)) return;

            TryFindSurfacePoint(owner, origin, bounds, out Vector3 point, out Vector3 normal);

            record.Breach = point.ToGlobalPosition();
            record.Normal = normal;
            record.Away = Flat(point - origin, Vector3.zero);
            record.Hits++;
            record.LastHit = record.LastWear = Now;
            record.Wear += damage;
            UpdateStage(ref record);
            if (visuals) BreachFx(record.OwnerId, record.Breach, normal, HitEscalation.BreachSize(power), power, record.Hits, bounds);
        }

        private bool TryComputeBounds(GameObject owner, ref Collider primary, out Bounds bounds)
        {
            bounds = default;
            colliderScratch.Clear();
            owner.GetComponentsInChildren(false, colliderScratch);
            bool any = false;
            for (int i = 0; i < colliderScratch.Count; i++)
            {
                Collider c = colliderScratch[i];
                if (c == null || !c.enabled || c.isTrigger) continue;
                if (primary == null) primary = c;
                if (!any) { bounds = c.bounds; any = true; }
                else bounds.Encapsulate(c.bounds);
            }
            colliderScratch.Clear();
            return any;
        }

        private void TryFindSurfacePoint(GameObject owner, Vector3 origin, Bounds bounds, out Vector3 point, out Vector3 normal)
        {
            colliderScratch.Clear();
            owner.GetComponentsInChildren(false, colliderScratch);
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

            if (!found)
            {
                // Roof-near fallback: cast downward onto multi-house mesh blocks instead of picking midair AABB edges.
                if (origin.y >= bounds.max.y - 1.5f)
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
            }

            if (!found)
            {
                point = bounds.ClosestPoint(origin);
                Vector3 toOrigin = origin - point;
                normal = toOrigin.sqrMagnitude > 0.001f ? toOrigin.normalized : Flat(origin - bounds.center, Vector3.up);
            }
            colliderScratch.Clear();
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

            if (tier <= 1)
            {
                uint seed = Deterministic.Hash(Mathf.RoundToInt(at.x), Mathf.RoundToInt(at.y), Mathf.RoundToInt(at.z), hits);
                float big = breach * 1.6f;
                int blotches = ImpactScorchPolicy.DecalCount(power * power * power);
                for (int i = 0; i < blotches; i++)
                {
                    uint s = seed + (uint)i * 0x9e3779b9u;
                    float w = i == 0 ? big : big * 0.6f;
                    Vector3 offset = i == 0 ? Vector3.zero :
                        tangent * ImpactScorchPolicy.JitterOffset(big, ImpactScorchPolicy.TangentJitter(s)) +
                        bitangent * ImpactScorchPolicy.JitterOffset(big, ImpactScorchPolicy.BitangentJitter(s));
                    decals.Place(false, local + offset, normal, w, w, 1f, ImpactScorchPolicy.RollDegrees(s), 0.15f, ownerId);
                }
                // Soot streak climbing the wall above the breach (only on walls, never smeared across flat roofs).
                if (Mathf.Abs(normal.y) < 0.6f)
                    decals.Place(false, local + Vector3.up * (1.1f * breach), normal, 0.8f * breach, 2.2f * breach, 0.8f, 0f, 1.5f, ownerId);
            }

            if (!ParticlesReady) return;
            Vector3 up = Vector3.up;
            if (tier == 0)
            {
                int chunks = Mathf.RoundToInt(Mathf.Lerp(10f, 22f, Mathf.Clamp01(power / 6f)));
                for (int i = 0; i < chunks; i++)
                {
                    Vector3 v = (normal + Random.insideUnitSphere * 0.45f + up * 0.35f).normalized * Random.Range(15f, 35f);
                    rig.Emit(BuildingFxRig.Fx.Chunks, g, v, Random.Range(0.5f, 1.6f), Random.Range(1.6f, 2.6f), BuildingFxRig.Debris());
                }
                rig.Emit(BuildingFxRig.Fx.Glow, g + normal * 0.5f, Vector3.zero, 0.7f * breach, 2.5f, new Color32(255, 140, 50, 255));
                for (int i = 0; i < 6; i++)
                    rig.Emit(BuildingFxRig.Fx.Embers, g, (normal + Random.insideUnitSphere * 0.6f + up).normalized * Random.Range(6f, 14f),
                        Random.Range(0.3f, 0.7f), Random.Range(2f, 4f), Ember);
                Push(Kind.Drizzle, Now + 0.6f, at, breach);
                Push(Kind.Drizzle, Now + 1.5f, at, breach);
            }
            else if (tier == 1)
            {
                for (int i = 0; i < 6; i++)
                {
                    Vector3 v = (normal + Random.insideUnitSphere * 0.45f + up * 0.35f).normalized * Random.Range(15f, 30f);
                    rig.Emit(BuildingFxRig.Fx.Chunks, g, v, Random.Range(1f, 2f), Random.Range(1.6f, 2.6f), BuildingFxRig.Debris());
                }
            }
            int dust = Mathf.Max(2, Mathf.RoundToInt(8 * count));
            for (int i = 0; i < dust; i++)
                rig.Emit(BuildingFxRig.Fx.Plume, g + normal * 2f, (normal * Random.Range(6f, 14f)) + Random.insideUnitSphere * 3f,
                    Random.Range(6f, 10f) * size, Random.Range(6f, 10f), new Color32(170, 158, 140, 230));
            // The roofline exhales a puff as the shock passes through the structure.
            for (int i = 0; i < 4; i++)
            {
                Vector3 edge = new Vector3(Random.Range(bounds.min.x, bounds.max.x), bounds.max.y, Random.Range(bounds.min.z, bounds.max.z));
                rig.Emit(BuildingFxRig.Fx.Curtain, edge.ToGlobalPosition().AsVector3(), up * Random.Range(2f, 5f),
                    Random.Range(4f, 7f) * size, Random.Range(3f, 5f), new Color32(160, 150, 136, 200));
            }
        }

        // Gun rounds: bursts join a cluster so strafing costs one physics query and places one pock mark on close.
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
            // The record slot may have been freed or handed to another building since the cluster opened.
            if (cluster.Record >= 0 && records[cluster.Record].Owner != cluster.Owner) cluster.Record = -1;
            if (cluster.Record < 0 || !ParticlesReady) return;
            Collider collider = records[cluster.Record].Collider;
            Vector3 normal = collider != null ? Flat(at.ToLocalPosition() - collider.bounds.center, Vector3.up) : Vector3.up;
            Vector3 g = at.AsVector3();
            int tier = HitEscalation.Tier(distance);
            float size = HitEscalation.TierSize(tier);
            rig.Emit(BuildingFxRig.Fx.Puff, g, normal * 3f + Random.insideUnitSphere, Random.Range(2f, 4f) * size, 1.5f, Concrete);
            for (int i = 0; i < 2; i++)
                rig.Emit(BuildingFxRig.Fx.Sparks, g, (normal + Random.insideUnitSphere).normalized * Random.Range(10f, 25f), 0.15f, 0.3f, Spark);
            if (tier == 0 && cluster.Rounds % 3 == 0)
                rig.Emit(BuildingFxRig.Fx.Chunks, g, (normal + Vector3.up * 0.5f + Random.insideUnitSphere * 0.4f) * Random.Range(6f, 12f),
                    Random.Range(0.25f, 0.5f), 1.5f, BuildingFxRig.Debris());
        }

        private void Close(ref Cluster cluster)
        {
            cluster.Open = false;
            if (cluster.Record < 0) return;
            ref Record record = ref records[cluster.Record];
            if (record.Owner == null || record.Owner != cluster.Owner) return;
            if (!TryComputeBounds(record.Owner, ref record.Collider, out Bounds bounds)) return;
            Vector3 centre = cluster.Center.ToLocalPosition();
            Vector3 normal;
            if (centre.y >= bounds.max.y - 0.6f)
            {
                // Roof hits sit slightly above bounds.max.y; probe straight down first so normal is Vector3.up instead of a horizontal miss.
                normal = Vector3.up;
                TryDownwardHit(record.Owner, centre, bounds, ref centre, ref normal);
            }
            else
            {
                normal = Flat(centre - bounds.center, Vector3.up);
                TryFindSurfacePoint(record.Owner, centre + normal * 2.5f, bounds, out Vector3 hitPt, out Vector3 hitN);
                if ((hitPt - centre).sqrMagnitude < 16f)
                {
                    centre = hitPt;
                    normal = hitN;
                }
            }
            float pock = Mathf.Clamp(1.1f + 0.18f * cluster.Rounds, 1.1f, 3f);
            decals.Place(true, centre, normal, pock, pock, 0.9f, Random.Range(0f, 360f), 0.1f, record.OwnerId);
            float wear = HitEscalation.GunWear(cluster.Rounds, record.GunWear);
            record.GunWear += wear;
            record.Wear += wear;
            record.LastWear = Now;
            if (record.Hits == 0) { record.Breach = centre.ToGlobalPosition(); record.Normal = normal; }
            UpdateStage(ref record);
        }

        private void TryDownwardHit(GameObject owner, Vector3 around, Bounds bounds, ref Vector3 point, ref Vector3 normal)
        {
            colliderScratch.Clear();
            owner.GetComponentsInChildren(false, colliderScratch);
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
            colliderScratch.Clear();
        }

        private void UpdateStage(ref Record record)
        {
            int stage = HitEscalation.Stage(record.Wear);
            if (stage > record.Stage) record.Stage = stage;
        }

        private int FindOrCreate(GameObject owner, MapBuilding map, Building unit)
        {
            int free = -1, evict = 0;
            for (int i = 0; i < MaxRecords; i++)
            {
                if (records[i].Owner == owner) return i;
                if (records[i].Owner == null) { if (free < 0) free = i; continue; }
                ref Record r = ref records[i];
                ref Record e = ref records[evict];
                if (e.Owner != null && (r.Stage < e.Stage || (r.Stage == e.Stage && r.LastWear < e.LastWear))) evict = i;
            }
            int slot = free >= 0 ? free : evict;
            records[slot] = new Record
            {
                Owner = owner,
                OwnerId = owner.GetInstanceID(),
                MapBuilding = map,
                UnitBuilding = unit,
                LastHit = Now,
                LastWear = Now
            };
            return slot;
        }

        private int Find(GameObject owner)
        {
            for (int i = 0; i < MaxRecords; i++) if (records[i].Owner == owner) return i;
            return -1;
        }

        // ---------------------------------------------------------------- death

        internal DestructState BeforeDestruct(MapBuilding building, bool live)
        {
            var state = new DestructState { Valid = true, Live = live, Record = -1, OwnerId = building.GetInstanceID() };
            state.TreeRow = building.name.IndexOf("TreeRow", System.StringComparison.OrdinalIgnoreCase) >= 0;
            BuildingFootprint.Measure(building, null, out state.Ruin, out state.Half, out Vector3 scar);
            state.Scar = scar.ToGlobalPosition();
            int index = Find(building.gameObject);
            state.Record = index;
            state.LastHit = -999f;
            Vector3 away = Vector3.zero;
            if (index >= 0)
            {
                state.Stage = records[index].Stage;
                state.LastHit = records[index].LastHit;
                away = records[index].Away;
            }
            if (live && Cosmetic && !state.TreeRow && !GameManager.IsHeadless && Distance(state.Ruin) < HitEscalation.FarMetres)
                state.Collapsing = collapse.TryBegin(building, state.Ruin, state.Half, away, state.Stage, state.LastHit);
            return state;
        }

        internal void AfterDestruct(in DestructState state)
        {
            if (GameManager.IsHeadless) return;
            decals.ReleaseOwner(state.OwnerId);
            if (state.Record >= 0) records[state.Record] = default;
            if (!Cosmetic) return;
            float footprintX = state.Half.x * 2f, footprintZ = state.Half.y * 2f;
            float scar = state.TreeRow ? HitEscalation.TreeRowAshDiameter(footprintX, footprintZ)
                : HitEscalation.GroundScarDiameter(footprintX, footprintZ);
            decals.Place(false, state.Scar.ToLocalPosition(), Vector3.up, scar, scar, 1f, Random.Range(0f, 360f), state.Live ? 2f : 0f, 0, true);
            if (state.TreeRow) return;
            if (!state.Live) { AddRuin(state.Ruin, state.Half, HitEscalation.ReplayRuinAge, false, true); return; }
            if (state.Collapsing) return;
            float width = 2f * Mathf.Max(state.Half.x, state.Half.y);
            PopDust(state.Ruin, state.Half, width);
            Land(state.Ruin, state.Half, width, state.Stage, state.LastHit);
        }

        private void PopDust(GlobalPosition at, Vector2 half, float width)
        {
            float distance = Distance(at);
            int tier = HitEscalation.Tier(distance);
            if (tier > 2 || !ParticlesReady) return;
            float size = HitEscalation.TierSize(tier), count = HitEscalation.TierCount(tier) * 0.5f;
            float spread = Mathf.Clamp(width / 30f, 0.6f, 2f);
            Vector3 g = at.AsVector3();
            float maxHalf = Mathf.Max(half.x, half.y);
            collapse.Roll(g, maxHalf * 1.1f, 18f, 35f, 7f * spread * size, Mathf.RoundToInt(24 * count));
            collapse.Roll(g, maxHalf * 1.1f, 8f, 14f, 8.5f * spread * size, Mathf.RoundToInt(24 * count));
            collapse.Haze(g, half, width, size, count);
        }

        private void OnLanded(BuildingCollapse.Landing landing) =>
            Land(landing.Center, landing.Half, landing.Width, landing.Stage, landing.LastHit);

        private void Land(GlobalPosition center, Vector2 half, float width, int stage, float lastHit)
        {
            AddRuin(center, half, 0f, false, false);
            float delay = HitEscalation.SoundDelay(Distance(center));
            Push(Kind.Boom, Now + delay, center, width);
            Push(Kind.Shake, Now + delay, center, width);
        }

        // ---------------------------------------------------------------- ruins

        internal void AddRuin(GlobalPosition at, Vector2 half, float age, bool network) => AddRuin(at, half, age, network, false);

        private void AddRuin(GlobalPosition at, Vector2 half, float age, bool network, bool replay)
        {
            if (GameManager.IsHeadless || !Cosmetic) return;
            for (int i = 0; i < ruinCount; i++)
            {
                if ((ruins[i].At - at).sqrMagnitude >= RuinDedupe) continue;
                if (ruins[i].Replay && network) { ruins[i].Born = Now - age; ruins[i].Replay = false; }
                return;
            }
            int slot = ruinCount < MaxRuins ? ruinCount++ : Oldest();
            ruins[slot] = new Ruin
            {
                At = at,
                Half = new Vector2(Mathf.Clamp(half.x, 3f, 32f), Mathf.Clamp(half.y, 3f, 32f)),
                Born = Now - age,
                Replay = replay,
            };
            // No dust for network ruins: every live kill also reaches this peer as a Destruct, which owns the dust.
        }

        private int Oldest()
        {
            int oldest = 0;
            for (int i = 1; i < ruinCount; i++) if (ruins[i].Born < ruins[oldest].Born) oldest = i;
            return oldest;
        }

        // ---------------------------------------------------------------- frame

        private void Push(Kind kind, float due, GlobalPosition at, float size)
        {
            if (delayedCount >= MaxDelayed) return;
            delayed[delayedCount++] = new Delayed { Kind = kind, Due = due, At = at, Size = size };
        }

        private void Update()
        {
            if (GameManager.IsHeadless || Datum.origin == null) return;
            float now = Now;
            decals.Tick();
            collapse.Tick();
            for (int i = 0; i < MaxClusters; i++)
                if (clusters[i].Open && now - clusters[i].Last >= ClusterIdle) Close(ref clusters[i]);
            for (int i = delayedCount - 1; i >= 0; i--)
            {
                if (delayed[i].Due > now) continue;
                Delayed due = delayed[i];
                delayed[i] = delayed[--delayedCount];
                Fire(due);
            }
            if (now >= nextSmoke)
            {
                nextSmoke = now + SmokeTick;
                Smoke(now);
            }
        }

        private void LateUpdate()
        {
            if (!GameManager.IsHeadless && Datum.origin != null) collapse.Draw();
        }

        private void Fire(in Delayed due)
        {
            Vector3 local = due.At.ToLocalPosition();
            switch (due.Kind)
            {
                case Kind.Drizzle:
                    if (!ParticlesReady) return;
                    for (int i = 0; i < 2; i++)
                        rig.Emit(BuildingFxRig.Fx.Curtain, due.At.AsVector3() + Random.insideUnitSphere * due.Size * 0.3f,
                            Vector3.down * 2f, Random.Range(3f, 6f), Random.Range(3f, 5f), new Color32(160, 150, 136, 200));
                    break;
                case Kind.Boom:
                    if (WorldEffectCamera.DistanceTo(local) > 6000f) return;
                    AudioClip clip = SfxClips.Get("building-collapse");
                    if (clip == null || !FxVoiceBus.TryOneShot(clip.length)) return;
                    if (Datum.origin == null) return;
                    AudioSource source = Voice();
                    source.transform.position = local;
                    source.PlayOneShot(clip, Mathf.Clamp(due.Size / 30f, 0.5f, 1f));
                    break;
                case Kind.Shake:
                    WorldEffectCamera.Shake(local, 1500f, 0.6f);
                    break;
            }
        }

        // Ruin and wound smoke on a fixed tick with a global emit budget; the radius adapts when it saturates.
        private void Smoke(float now)
        {
            if (!Cosmetic || (ruinCount == 0 && !AnyWounded()) || !ParticlesReady) return;
            Camera cam = WorldEffectCamera.Main;
            Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
            bool hasCam = cam != null;
            Vector3 wind = NetworkSceneSingleton<LevelInfo>.i != null ? NetworkSceneSingleton<LevelInfo>.i.GetWind() : Vector3.zero;
            int budget = SmokeBudget;
            for (int i = 0; i < ruinCount && budget > 0; i++)
            {
                ref Ruin ruin = ref ruins[i];
                float age = now - ruin.Born;
                float rate = HitEscalation.RuinPuffsPerTick(age);
                if (rate <= 0f)
                {
                    // Cold ruins stop smoking for good; compact them out of the table.
                    ruins[i--] = ruins[--ruinCount];
                    continue;
                }
                float distance = hasCam ? Vector3.Distance(camPos, ruin.At.ToLocalPosition()) : 2000f;
                if (distance > smokeRadius) continue;
                int tier = HitEscalation.Tier(distance);
                ruin.Accum += rate * HitEscalation.TierCount(tier);
                float size = HitEscalation.TierSize(tier);
                float width = 2f * Mathf.Max(ruin.Half.x, ruin.Half.y);
                bool hot = age < HitEscalation.HotRuinSeconds, warm = age < HitEscalation.WarmRuinSeconds;
                float scale = hot ? 1f : warm ? 0.8f : 0.6f;
                Color32 colour = hot ? new Color32(42, 40, 38, 200) : warm ? new Color32(120, 115, 110, 170) : new Color32(170, 165, 160, 110);
                float puffSize = Mathf.Min(28f, Mathf.Clamp(0.5f * width, 12f, 36f) * 0.5f * scale * size);
                for (; ruin.Accum >= 1f && budget > 0; ruin.Accum -= 1f, budget--)
                {
                    Vector3 at = ruin.At.AsVector3() + new Vector3(Random.Range(-ruin.Half.x, ruin.Half.x) * 0.5f, 2f,
                        Random.Range(-ruin.Half.y, ruin.Half.y) * 0.5f);
                    rig.Emit(hot ? BuildingFxRig.Fx.RuinDark : BuildingFxRig.Fx.RuinPlume, at,
                        Vector3.up * Random.Range(6f, 10f) + wind * 0.8f, puffSize,
                        hot ? Random.Range(14f, 20f) : Random.Range(10f, 18f), colour);
                    if (hot && tier <= 1)
                    {
                        rig.Emit(BuildingFxRig.Fx.Flame, at + Vector3.up * 0.5f, Vector3.up * Random.Range(1.5f, 3.5f),
                            Mathf.Clamp(width * 0.14f, 2.5f, 6f), Random.Range(0.7f, 1.3f), Flame);
                        rig.Emit(BuildingFxRig.Fx.Embers, at, Vector3.up * Random.Range(3f, 7f) + Random.insideUnitSphere * 1.5f,
                            Random.Range(0.25f, 0.55f), Random.Range(1.8f, 3.2f), Ember);
                    }
                }
            }
            for (int i = 0; i < MaxRecords && budget > 0; i++)
            {
                ref Record record = ref records[i];
                if (record.Owner == null || record.Stage < 2) continue;
                if (record.Stage == 2 && now - record.LastWear > 120f) continue;
                float distance = hasCam ? Vector3.Distance(camPos, record.Breach.ToLocalPosition()) : 2000f;
                if (distance > smokeRadius) continue;
                int tier = HitEscalation.Tier(distance);
                float size = HitEscalation.TierSize(tier);
                Vector3 at = record.Breach.AsVector3() + record.Normal * 2f;
                Vector3 rise = Vector3.up * Random.Range(3f, 6f) + wind * 0.8f;
                if (record.Stage == 2)
                {
                    rig.Emit(BuildingFxRig.Fx.Plume, at, rise, Mathf.Min(22f, Random.Range(6f, 10f) * 0.5f * size), 10f, new Color32(150, 145, 140, 170));
                    budget--;
                    continue;
                }
                int puffs = record.Stage >= 4 ? 2 : 1;
                float grow = record.Stage >= 4 ? 1.35f : 1f;
                float darkSize = Mathf.Min(26f, Random.Range(9f, 16f) * 0.5f * grow * size);
                for (int p = 0; p < puffs && budget > 0; p++, budget--)
                    rig.Emit(BuildingFxRig.Fx.Dark, at, rise, darkSize, 12f, new Color32(42, 40, 38, 210));
                if (tier == 0 || distance < 2200f)
                {
                    rig.Emit(BuildingFxRig.Fx.Flame, at, rise * 0.4f, Mathf.Clamp(2.8f * grow, 2.5f, 5.5f), Random.Range(0.6f, 1.2f), Flame);
                    for (int e = 0; e < 2 && budget > 0; e++)
                        rig.Emit(BuildingFxRig.Fx.Embers, at, rise + Random.insideUnitSphere * 2f, Random.Range(0.3f, 0.6f), Random.Range(2f, 4f), Ember);
                }
                if (record.Stage >= 4 && now >= record.NextDrizzle && tier <= 1 && record.Collider != null && budget > 0)
                {
                    record.NextDrizzle = now + 1.5f;
                    Bounds b = record.Collider.bounds;
                    for (int d = 0; d < 5; d++)
                    {
                        Vector3 edge = new Vector3(Random.Range(b.min.x, b.max.x), b.max.y, Random.Range(b.min.z, b.max.z));
                        bool chunk = d >= 3;
                        rig.Emit(chunk ? BuildingFxRig.Fx.Chunks : BuildingFxRig.Fx.Curtain, edge.ToGlobalPosition().AsVector3(),
                            chunk ? Random.insideUnitSphere * 3f : Vector3.down * 2f,
                            chunk ? Random.Range(0.4f, 1f) : Random.Range(4f, 7f), chunk ? 2.5f : 4f,
                            chunk ? BuildingFxRig.Debris() : new Color32(160, 150, 136, 200));
                    }
                }
            }
            smokeRadius = budget <= 0 ? Mathf.Max(MinSmokeRadius, smokeRadius * 0.9f) : Mathf.Min(HitEscalation.FarMetres, smokeRadius * 1.05f);
        }

        private bool AnyWounded()
        {
            foreach (Record record in records) if (record.Owner != null && record.Stage >= 2) return true;
            return false;
        }

        private static Vector3 Flat(Vector3 v, Vector3 fallback)
        {
            v.y = 0f;
            return v.sqrMagnitude > 0.0001f ? v.normalized : fallback;
        }
    }
}
