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
            internal int Stage, Record;
            internal float LastHit;
        }

        private struct Record
        {
            internal MapBuilding Building;
            internal Collider Collider;
            internal float Wear, GunWear, LastHit, LastWear, NextDrizzle;
            internal int Hits, Stage;
            internal GlobalPosition Breach;
            internal Vector3 Normal, Away;
            internal bool FireShown;
        }

        private struct Ruin { internal GlobalPosition At; internal Vector2 Half; internal float Born, Accum; internal bool Replay; }
        private struct Cluster { internal GlobalPosition Center; internal MapBuilding Building; internal float Last; internal int Rounds, Record; internal bool Open; }
        private enum Kind : byte { Drizzle, Boom, Shake }
        private struct Delayed { internal float Due; internal Kind Kind; internal GlobalPosition At; internal float Size; }

        private const int MaxRecords = 64, MaxRuins = 256, MaxClusters = 16, MaxDelayed = 32, SmokeBudget = 60, BlastVisuals = 8;
        private const float SmokeTick = 0.5f, ClusterIdle = 0.2f, GunRange = 1500f, RuinDedupe = 64f;
        private static readonly Color32 Concrete = new Color32(200, 185, 160, 220);
        private static readonly Color32 Ember = new Color32(255, 150, 60, 255);
        private static readonly Color32 Spark = new Color32(255, 210, 140, 255);

        internal static BuildingDamage Active { get; private set; }
        public string EffectId => "building-damage";

        private readonly Record[] records = new Record[MaxRecords];
        private readonly Ruin[] ruins = new Ruin[MaxRuins];
        private readonly Cluster[] clusters = new Cluster[MaxClusters];
        private readonly Delayed[] delayed = new Delayed[MaxDelayed];
        private readonly Collider[] overlap = new Collider[8];
        private readonly Collider[] blast = new Collider[32];
        private readonly MapBuilding[] blastSeen = new MapBuilding[32];
        private readonly BuildingFxRig rig = new BuildingFxRig();
        private readonly DamageDecals decals = new DamageDecals();
        private readonly AudioSource[] voices = new AudioSource[2];
        private BuildingCollapse collapse;
        private EffectsSettings settings;
        private FireVisualsManager fires;
        private int ruinCount, delayedCount, voice;
        private float nextSmoke, smokeRadius = HitEscalation.FarMetres;

        internal void Configure(EffectsSettings fx, FireVisualsManager fireVisuals)
        {
            settings = fx;
            fires = fireVisuals;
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
            rig.Reset();
            smokeRadius = HitEscalation.FarMetres;
            nextSmoke = 0f;
        }

        public void ReleaseFx() => ResetForScene();

        public void DescribeFx(IDictionary<string, object> state)
        {
            int tracked = 0;
            foreach (Record record in records) if (record.Building != null) tracked++;
            state["records"] = tracked;
            state["ruins"] = ruinCount;
            state["collapses"] = collapse.Active;
            state["decals"] = decals.Active;
            state["particles"] = rig.Live;
            state["smokeRadius"] = Mathf.RoundToInt(smokeRadius);
        }

        private bool Cosmetic => !GameManager.IsHeadless && settings != null && settings.ImpactScorchEnabled.Value;
        private bool Ready => !GameManager.IsHeadless && rig.Ensure(FxBus.Scales.Particles);
        private static float Now => Time.timeSinceLevelLoad;
        private static float Distance(GlobalPosition at) => WorldEffectCamera.DistanceTo(at.ToLocalPosition());

        // ---------------------------------------------------------------- hits

        internal void Shockwave(MapBuilding building, Vector3 origin, float blastEffectScale, float blastPower)
        {
            if (!Cosmetic || building == null || blastPower < HitEscalation.MinBlastPower) return;
            Hit(building, origin, HitEscalation.ShockDamage(blastEffectScale, blastPower), blastPower);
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
                if (!collider.TryGetComponent(out MapBuilding building)) building = collider.GetComponentInParent<MapBuilding>();
                if (building == null || System.Array.IndexOf(blastSeen, building, 0, seen) >= 0) continue;
                blastSeen[seen++] = building;
                float distance = Vector3.Distance(collider.bounds.ClosestPoint(local), local);
                // Every building takes wear; only the first few get breach visuals so one blast can't churn the decal ring.
                Hit(building, local, HitEscalation.BlastDamage(yield, distance), (float)System.Math.Cbrt(yield), seen <= BlastVisuals);
            }
            System.Array.Clear(blastSeen, 0, seen);
            System.Array.Clear(blast, 0, count);
        }

        private void Hit(MapBuilding building, Vector3 origin, float damage, float power, bool visuals = true)
        {
            int index = FindOrCreate(building);
            ref Record record = ref records[index];
            if (record.Hits > 0 && !HitEscalation.ShouldCount(record.LastHit, Now)) return;
            if (record.Collider == null) record.Collider = building.GetComponent<Collider>();
            if (record.Collider == null) record.Collider = building.GetComponentInChildren<Collider>();
            if (record.Collider == null) return;

            Bounds bounds = record.Collider.bounds;
            Vector3 toward = bounds.center - origin;
            float reach = toward.magnitude + bounds.extents.magnitude;
            Vector3 dir = toward.sqrMagnitude > 0.01f ? toward.normalized : Vector3.down;
            Vector3 point, normal;
            if (record.Collider.Raycast(new Ray(origin, dir), out RaycastHit hit, reach) ||
                record.Collider.Raycast(new Ray(origin - dir * 30f, dir), out hit, reach + 30f))
            { point = hit.point; normal = hit.normal; }
            else
            {
                point = bounds.ClosestPoint(origin);
                normal = Flat(origin - point, Vector3.up);
            }

            record.Breach = point.ToGlobalPosition();
            record.Normal = normal;
            record.Away = Flat(point - origin, Vector3.zero);
            record.Hits++;
            record.LastHit = record.LastWear = Now;
            record.Wear += damage;
            UpdateStage(ref record);
            if (visuals) BreachFx(record.Breach, normal, HitEscalation.BreachSize(power), power, record.Hits, bounds);
        }

        private void BreachFx(GlobalPosition at, Vector3 normal, float breach, float power, int hits, Bounds bounds)
        {
            float distance = Distance(at);
            int tier = HitEscalation.Tier(distance);
            if (tier > 2 || !Ready) return;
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
                int blotches = ImpactScorchPolicy.DecalCount(power);
                for (int i = 0; i < blotches; i++)
                {
                    uint s = seed + (uint)i * 0x9e3779b9u;
                    float w = i == 0 ? big : big * 0.6f;
                    Vector3 offset = i == 0 ? Vector3.zero :
                        tangent * ImpactScorchPolicy.JitterOffset(big, ImpactScorchPolicy.TangentJitter(s)) +
                        bitangent * ImpactScorchPolicy.JitterOffset(big, ImpactScorchPolicy.BitangentJitter(s));
                    decals.Place(false, local + offset, normal, w, w, 1f, ImpactScorchPolicy.RollDegrees(s), 0.15f);
                }
                // Soot streak climbing the wall above the breach.
                decals.Place(false, local + bitangent * (1.4f * breach), normal, 0.8f * breach, 2.5f * breach, 0.8f, 0f, 6f);
            }

            Vector3 up = Vector3.up;
            if (tier == 0)
            {
                int chunks = Mathf.RoundToInt(Mathf.Lerp(10f, 24f, Mathf.Clamp01(power / 6f)));
                for (int i = 0; i < chunks; i++)
                {
                    Vector3 v = (normal + Random.insideUnitSphere * 0.45f + up * 0.35f).normalized * Random.Range(15f, 35f);
                    rig.Emit(BuildingFxRig.Fx.Chunks, g, v, Random.Range(0.5f, 1.6f), Random.Range(1.6f, 2.6f), BuildingFxRig.Debris());
                }
                for (int i = 0; i < 3; i++)
                    rig.Emit(BuildingFxRig.Fx.Glow, g + normal * 0.5f, Vector3.zero, 0.6f * breach, 3f, new Color32(255, 140, 50, 255));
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

        // Gun rounds: cosmetic only (bullets don't damage map buildings). Nearby rounds join a cluster so a
        // burst costs one physics query, and leaves one pock mark when it ends.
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
                int count = Physics.OverlapSphereNonAlloc(at.ToLocalPosition(), 1.5f, overlap, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                {
                    if (overlap[i] == null) continue;
                    if (!overlap[i].TryGetComponent(out MapBuilding building)) building = overlap[i].GetComponentInParent<MapBuilding>();
                    if (building == null) continue;
                    clusters[open].Record = FindOrCreate(building);
                    clusters[open].Building = building;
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
            if (cluster.Record >= 0 && records[cluster.Record].Building != cluster.Building) cluster.Record = -1;
            if (cluster.Record < 0 || !Ready) return;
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
            if (record.Building == null || record.Building != cluster.Building || record.Collider == null) return;
            Vector3 centre = cluster.Center.ToLocalPosition();
            Vector3 normal = Flat(centre - record.Collider.bounds.center, Vector3.up);
            if (record.Collider.Raycast(new Ray(centre + normal * 2f, -normal), out RaycastHit hit, 6f)) { centre = hit.point; normal = hit.normal; }
            float pock = Mathf.Clamp(1f + 0.15f * cluster.Rounds, 1f, 2.5f);
            if (Ready) decals.Place(true, centre, normal, pock, pock, 0.9f, Random.Range(0f, 360f), 0.1f);
            float wear = HitEscalation.GunWear(cluster.Rounds, record.GunWear);
            record.GunWear += wear;
            record.Wear += wear;
            record.LastWear = Now;
            if (record.Hits == 0) { record.Breach = centre.ToGlobalPosition(); record.Normal = normal; }
            UpdateStage(ref record);
        }

        private void UpdateStage(ref Record record)
        {
            int stage = HitEscalation.Stage(record.Wear);
            if (stage <= record.Stage) return;
            record.Stage = stage;
            if (stage >= 3 && !record.FireShown)
            {
                record.FireShown = true;
                if (fires != null) fires.ShowFire(record.Breach, 180f, 180f, false, 1f);
            }
        }

        private int FindOrCreate(MapBuilding building)
        {
            int free = -1, evict = 0;
            for (int i = 0; i < MaxRecords; i++)
            {
                if (records[i].Building == building) return i;
                if (records[i].Building == null) { if (free < 0) free = i; continue; }
                ref Record r = ref records[i];
                ref Record e = ref records[evict];
                if (e.Building != null && (r.Stage < e.Stage || (r.Stage == e.Stage && r.LastWear < e.LastWear))) evict = i;
            }
            int slot = free >= 0 ? free : evict;
            records[slot] = new Record { Building = building, LastHit = Now, LastWear = Now };
            return slot;
        }

        private int Find(MapBuilding building)
        {
            for (int i = 0; i < MaxRecords; i++) if (records[i].Building == building) return i;
            return -1;
        }

        // ---------------------------------------------------------------- death

        internal DestructState BeforeDestruct(MapBuilding building, bool live)
        {
            var state = new DestructState { Valid = true, Live = live, Record = -1 };
            state.TreeRow = building.name.IndexOf("TreeRow", System.StringComparison.OrdinalIgnoreCase) >= 0;
            BuildingFootprint.Measure(building, null, out state.Ruin, out state.Half, out Vector3 scar);
            state.Scar = scar.ToGlobalPosition();
            int index = Find(building);
            state.Record = index;
            state.LastHit = -999f;
            Vector3 away = Vector3.zero;
            if (index >= 0)
            {
                state.Stage = records[index].Stage;
                state.LastHit = records[index].LastHit;
                away = records[index].Away;
            }
            if (live && !state.TreeRow && !GameManager.IsHeadless && Distance(state.Ruin) < HitEscalation.FarMetres && Ready)
                state.Collapsing = collapse.TryBegin(building, state.Ruin, state.Half, away, state.Stage, state.LastHit);
            return state;
        }

        internal void AfterDestruct(in DestructState state)
        {
            if (GameManager.IsHeadless) return;
            if (state.Record >= 0) records[state.Record] = default;
            float footprintX = state.Half.x * 2f, footprintZ = state.Half.y * 2f;
            float scar = state.TreeRow ? HitEscalation.TreeRowAshDiameter(footprintX, footprintZ)
                : HitEscalation.GroundScarDiameter(footprintX, footprintZ);
            if (Ready) decals.Place(false, state.Scar.ToLocalPosition(), Vector3.up, scar, scar, 1f, Random.Range(0f, 360f), state.Live ? 2f : 0f);
            if (!state.Live) { AddRuin(state.Ruin, state.Half, HitEscalation.ReplayRuinAge, false, true); return; }
            if (state.TreeRow) { AddRuin(state.Ruin, state.Half, 0f, false, false); return; }
            if (state.Collapsing) return;
            float width = 2f * Mathf.Max(state.Half.x, state.Half.y);
            PopDust(state.Ruin, state.Half, width);
            Land(state.Ruin, state.Half, width, state.Stage, state.LastHit);
        }

        private void PopDust(GlobalPosition at, Vector2 half, float width)
        {
            float distance = Distance(at);
            int tier = HitEscalation.Tier(distance);
            if (tier > 2 || !Ready) return;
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
            uint seed = Deterministic.Hash(Mathf.RoundToInt(center.x), Mathf.RoundToInt(center.y), Mathf.RoundToInt(center.z), 0x0f12e);
            bool burn = stage >= 2 || Now - lastHit < 10f || Deterministic.UnitFloat(seed) < 0.4f;
            if (burn && fires != null) fires.ShowFire(center, 240f, 240f, false, Mathf.Clamp(width / 20f, 1f, 3f));
        }

        // ---------------------------------------------------------------- ruins

        internal void AddRuin(GlobalPosition at, Vector2 half, float age, bool network) => AddRuin(at, half, age, network, false);

        private void AddRuin(GlobalPosition at, Vector2 half, float age, bool network, bool replay)
        {
            if (GameManager.IsHeadless) return;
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
            if (GameManager.IsHeadless) return;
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
            if (!GameManager.IsHeadless) collapse.Draw();
        }

        private void Fire(in Delayed due)
        {
            Vector3 local = due.At.ToLocalPosition();
            switch (due.Kind)
            {
                case Kind.Drizzle:
                    if (!Ready) return;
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
            if ((ruinCount == 0 && !AnyWounded()) || !Ready) return;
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
                float distance = Distance(ruin.At);
                if (distance > smokeRadius) continue;
                int tier = HitEscalation.Tier(distance);
                ruin.Accum += rate * HitEscalation.TierCount(tier);
                float size = HitEscalation.TierSize(tier);
                float width = 2f * Mathf.Max(ruin.Half.x, ruin.Half.y);
                bool hot = age < HitEscalation.HotRuinSeconds, warm = age < HitEscalation.WarmRuinSeconds;
                float scale = hot ? 1f : warm ? 0.8f : 0.6f;
                Color32 colour = hot ? new Color32(40, 38, 36, 200) : warm ? new Color32(120, 115, 110, 170) : new Color32(170, 165, 160, 110);
                for (; ruin.Accum >= 1f && budget > 0; ruin.Accum -= 1f, budget--)
                {
                    Vector3 at = ruin.At.AsVector3() + new Vector3(Random.Range(-ruin.Half.x, ruin.Half.x) * 0.5f, 2f,
                        Random.Range(-ruin.Half.y, ruin.Half.y) * 0.5f);
                    rig.Emit(hot ? BuildingFxRig.Fx.RuinDark : BuildingFxRig.Fx.RuinPlume, at,
                        Vector3.up * Random.Range(6f, 10f) + wind * 0.8f,
                        Mathf.Clamp(0.5f * width, 15f, 50f) * 0.5f * scale * size,
                        hot ? Random.Range(18f, 24f) : Random.Range(12f, 22f), colour);
                }
            }
            for (int i = 0; i < MaxRecords && budget > 0; i++)
            {
                ref Record record = ref records[i];
                if (record.Building == null || record.Stage < 2) continue;
                if (record.Stage == 2 && now - record.LastWear > 120f) continue;
                float distance = Distance(record.Breach);
                if (distance > smokeRadius) continue;
                int tier = HitEscalation.Tier(distance);
                float size = HitEscalation.TierSize(tier);
                Vector3 at = record.Breach.AsVector3() + record.Normal * 2f;
                Vector3 rise = Vector3.up * Random.Range(3f, 6f) + wind * 0.8f;
                if (record.Stage == 2)
                {
                    rig.Emit(BuildingFxRig.Fx.Plume, at, rise, Random.Range(6f, 10f) * 0.5f * size, 10f, new Color32(150, 145, 140, 170));
                    budget--;
                    continue;
                }
                int puffs = record.Stage >= 4 ? 2 : 1;
                float grow = record.Stage >= 4 ? 1.45f : 1f;
                for (int p = 0; p < puffs; p++, budget--)
                    rig.Emit(BuildingFxRig.Fx.Dark, at, rise, Random.Range(10f, 18f) * 0.5f * grow * size, 14f, new Color32(40, 38, 36, 210));
                if (tier == 0 || distance < 2000f)
                    for (int e = 0; e < 2; e++)
                        rig.Emit(BuildingFxRig.Fx.Embers, at, rise + Random.insideUnitSphere * 2f, Random.Range(0.3f, 0.6f), Random.Range(2f, 4f), Ember);
                if (record.Stage >= 4 && now >= record.NextDrizzle && tier <= 1 && record.Collider != null)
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
            smokeRadius = budget <= 0 ? smokeRadius * 0.9f : Mathf.Min(HitEscalation.FarMetres, smokeRadius * 1.05f);
        }

        private bool AnyWounded()
        {
            foreach (Record record in records) if (record.Building != null && record.Stage >= 2) return true;
            return false;
        }

        private static Vector3 Flat(Vector3 v, Vector3 fallback)
        {
            v.y = 0f;
            return v.sqrMagnitude > 0.0001f ? v.normalized : fallback;
        }
    }
}
