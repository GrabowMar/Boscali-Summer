using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Effects.Configuration;

namespace BoscaliSummer.Features.Effects.Buildings
{
    internal sealed class ImpactScorchManager : MonoBehaviour, ISceneService
    {
        private struct PendingExplosion
        {
            public GlobalPosition Position;
            public float BlastYield;
        }

        private struct PendingMark
        {
            public GlobalPosition Point;
            public Vector3 Normal;
            public float BlastYield;
            public int Owner;
        }

        public static ImpactScorchManager Instance { get; private set; }

        private static readonly int SeedSalt = 0x5c04c1;

        private const int MarksPerFrame = 3;

        private readonly Queue<PendingExplosion> pending = new Queue<PendingExplosion>(32);
        private readonly List<PendingMark> placements = new List<PendingMark>(8);
        private readonly Collider[] overlapBuffer = new Collider[32];
        private readonly List<GameObject> marks = new List<GameObject>(64);
        private readonly List<int> owners = new List<int>(64);
        private int ringHead;
        private bool loggedFirstMark, materialWarm;
        private float warmAt;

        private EffectsSettings Settings { get; set; }
        private DiagnosticSettings Diagnostics { get; set; }

        private int QueueCapacity => Settings.ImpactScorchQueue;
        private int PerFrame => FxBudget.ScaleCount(Settings.ImpactScorchesPerFrame, FxBus.Scales.Particles);
        private int MaximumMarks => Settings.MaximumImpactScorches;

        internal void Configure(EffectsSettings fire, DiagnosticSettings diagnostics)
        {
            Settings = fire;
            Diagnostics = diagnostics;
        }

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            Clear();
            if (Instance == this) Instance = null;
        }

        public void ResetForScene() => Clear();

        internal void SubmitExplosion(GlobalPosition position, float blastYield)
        {
            if (GameManager.IsHeadless ||
                !Settings.ImpactScorchEnabled.Value) return;

            if (pending.Count >= QueueCapacity) return;
            pending.Enqueue(new PendingExplosion { Position = position, BlastYield = blastYield });
        }

        private void Update()
        {
            if (pending.Count == 0 && placements.Count == 0)
            {
                if (!materialWarm && Time.unscaledTime >= warmAt && !GameManager.IsHeadless && Settings.ImpactScorchEnabled.Value)
                    materialWarm = ScorchDecalMaterialResolver.Step();
                return;
            }
            int budget = PerFrame;
            while (budget-- > 0 && pending.Count > 0 && placements.Count < MarksPerFrame)
                ProcessExplosion(pending.Dequeue());

            if (placements.Count > 0 && !ScorchDecalMaterialResolver.Step()) return;
            for (int stamped = 0; stamped < MarksPerFrame && placements.Count > 0; stamped++)
            {
                PendingMark next = placements[0];
                placements.RemoveAt(0);
                PlaceMark(next.Point.ToLocalPosition(), next.Normal, next.BlastYield, next.Owner);
            }
        }

        private void ProcessExplosion(PendingExplosion explosion)
        {
            if (GameAssets.i == null || GameAssets.i.scorchMarkDecal == null) return;

            Vector3 local = explosion.Position.ToLocalPosition();
            float searchRadius = Mathf.Clamp(8f + explosion.BlastYield * 0.8f, 8f, 40f);
            int count = Physics.OverlapSphereNonAlloc(
                local, searchRadius, overlapBuffer, PhysicsLayers.StaticsMask,
                QueryTriggerInteraction.Collide);

            Collider nearest = null;
            int owner = 0;
            float nearestSq = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                Collider collider = overlapBuffer[i];
                if (collider == null) continue;
                float distance = (collider.bounds.center - local).sqrMagnitude;
                if (distance >= nearestSq) continue;

                int candidate = OwnerOf(collider);
                if (candidate == 0) continue;
                nearestSq = distance;
                nearest = collider;
                owner = candidate;
            }
            if (nearest == null) return;

            Vector3 buildingCenter = nearest.bounds.center;
            Vector3 toCenter = (buildingCenter - local).normalized;
            if (toCenter.sqrMagnitude < 0.01f) toCenter = Vector3.forward;

            Vector3 point = local;
            Vector3 normal = -toCenter;

            if (Physics.Raycast(local - toCenter * 1.5f, toCenter, out RaycastHit hit, toCenter.magnitude + 40f, PhysicsLayers.StaticsMask))
            {
                point = hit.point;
                normal = hit.normal;
            }
            else
            {
                Vector3 toBlast = (local - buildingCenter).normalized;
                if (Physics.Raycast(buildingCenter + toBlast * 40f, -toBlast, out RaycastHit hitBack, 55f, PhysicsLayers.StaticsMask))
                {
                    point = hitBack.point;
                    normal = hitBack.normal;
                }
            }

            int markCount = ImpactScorchPolicy.DecalCount(explosion.BlastYield);
            EnqueueMark(point, normal, explosion.BlastYield, owner);
            if (markCount > 1)
            {
                Vector3 tangent = Vector3.Cross(normal, Vector3.up).normalized;
                if (tangent.sqrMagnitude < 0.01f) tangent = Vector3.right;
                Vector3 bitangent = Vector3.Cross(normal, tangent).normalized;
                float spread = ImpactScorchPolicy.DecalSize(explosion.BlastYield) * 0.32f;
                EnqueueMark(point + tangent * spread + bitangent * spread * 0.3f, normal, explosion.BlastYield * 0.45f, owner);
                if (markCount > 2)
                    EnqueueMark(point - tangent * spread * 0.75f - bitangent * spread * 0.45f, normal, explosion.BlastYield * 0.32f, owner);
            }
        }

        private void EnqueueMark(Vector3 localPoint, Vector3 normal, float blastYield, int owner) =>
            placements.Add(new PendingMark { Point = localPoint.ToGlobalPosition(), Normal = normal, BlastYield = blastYield, Owner = owner });

        internal void ReleaseForBuilding(int buildingId)
        {
            if (buildingId == 0) return;
            for (int i = placements.Count - 1; i >= 0; i--)
                if (placements[i].Owner == buildingId) placements.RemoveAt(i);
            for (int i = 0; i < marks.Count; i++)
            {
                if (i < owners.Count && owners[i] == buildingId)
                {
                    owners[i] = 0;
                    if (marks[i] != null) marks[i].SetActive(false);
                }
            }
        }

        private void PlaceMark(Vector3 point, Vector3 normal, float blastYield, int owner)
        {
            GameObject mark = AcquireMark();
            if (mark == null) return;
            int slot = marks.IndexOf(mark);
            if (slot >= 0)
            {
                while (owners.Count <= slot) owners.Add(0);
                owners[slot] = owner;
            }
            DecalProjector projector = mark.GetComponent<DecalProjector>();
            if (projector == null) return;

            uint seed = Deterministic.Hash(
                Mathf.RoundToInt(point.x), Mathf.RoundToInt(point.y), Mathf.RoundToInt(point.z),
                SeedSalt);

            float size = ImpactScorchPolicy.DecalSize(blastYield);
            float depth = Mathf.Clamp(size * 0.22f, 1.6f, 4.0f);

            Quaternion facing = Quaternion.LookRotation(-normal, Vector3.up);
            Quaternion roll = Quaternion.AngleAxis(ImpactScorchPolicy.RollDegrees(seed), -normal);
            Transform t = mark.transform;
            t.rotation = roll * facing;

            Vector3 position = point + normal * (depth * 0.45f);
            position += t.right * ImpactScorchPolicy.JitterOffset(
                size, ImpactScorchPolicy.TangentJitter(seed));
            position += t.up * ImpactScorchPolicy.JitterOffset(
                size, ImpactScorchPolicy.BitangentJitter(seed));
            t.position = position;

            projector.renderingLayerMask = ~0u;
            projector.size = new Vector3(size, size, depth);
            projector.startAngleFade = 45f;
            projector.endAngleFade = 70f;
            projector.fadeFactor = 0.98f;
            projector.drawDistance = 3500f;

            Material scorch = ScorchDecalMaterialResolver.Resolve();
            if (scorch != null) projector.material = scorch;

            if (!loggedFirstMark && Diagnostics.VerboseLogging.Value)
            {
                loggedFirstMark = true;
                Plugin.Logger.LogInfo(
                    $"Impact scorch: first mark placed at {point} (size {size:0.#}m, " +
                    $"material '{(projector.material != null ? projector.material.name : "null")}').");
            }
        }

        private GameObject AcquireMark()
        {
            if (marks.Count < MaximumMarks)
            {
                GameObject prefab = GameAssets.i != null ? GameAssets.i.scorchMarkDecal : null;
                if (prefab == null) return null;
                GameObject created = Object.Instantiate(prefab, Datum.origin, false);
                created.name = "BoscaliSummer.ImpactScorch";
                created.SetActive(true);
                marks.Add(created);
                return created;
            }

            GameObject oldest = marks[ringHead];
            ringHead = (ringHead + 1) % marks.Count;
            if (oldest != null) oldest.SetActive(true);
            return oldest;
        }

        private static int OwnerOf(Collider collider)
        {
            MapBuilding map = collider.GetComponentInParent<MapBuilding>();
            if (map != null) return map.GetInstanceID();
            Building network = collider.GetComponentInParent<Building>();
            return network != null ? network.GetInstanceID() : 0;
        }

        private void Clear()
        {
            for (int i = 0; i < marks.Count; i++)
                if (marks[i] != null) Object.Destroy(marks[i]);
            marks.Clear();
            owners.Clear();
            pending.Clear();
            placements.Clear();
            ringHead = 0;
            loggedFirstMark = false;
            materialWarm = false;
            warmAt = Time.unscaledTime + 2f;
            ScorchDecalMaterialResolver.ResetForScene();
        }
    }
}
